using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using POSAI.Core.Enums;
using POSAI.Core.Domain;
using POSAI.Data.Repositories;
using POSAI.Data.Services;
using POSAI.Services.Settings;

namespace POSAI.Services.Backup;

/// <summary>
/// Wraps a one-way push of a SQLite snapshot to the user's Google Drive.
/// Uses an OAuth refresh token (issued externally) to mint a short-lived
/// access token on every backup, so the access token is never persisted.
///
/// Upload uses Drive's multipart upload endpoint with the
/// <c>https://www.googleapis.com/auth/drive.file</c> scope (only files
/// this app creates are accessible).
/// </summary>
public interface IDriveBackupService
{
    Task<BackupResult> UploadAsync(string localFilePath, string displayName, CancellationToken ct = default);
    Task<bool> IsConfiguredAsync();
}

public class BackupResult
{
    public bool    Success        { get; set; }
    public string? RemoteFileId   { get; set; }
    public string? RemoteUrl      { get; set; }
    public string? ErrorMessage   { get; set; }
}

public sealed class GoogleDriveBackupService : IDriveBackupService
{
    private const string TokenEndpoint  = "https://oauth2.googleapis.com/token";
    private const string UploadEndpoint = "https://www.googleapis.com/upload/drive/v3/files?uploadType=multipart";

    private readonly ISettingsService  _settings;
    private readonly IBackupLogRepository _log;
    private readonly IPharmacyDataService _dataService;
    private readonly HttpClient _http;

    public GoogleDriveBackupService(ISettingsService settings, IBackupLogRepository log, IPharmacyDataService dataService, HttpClient? http = null)
    {
        _settings    = settings;
        _log         = log;
        _dataService = dataService;
        _http        = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
    }

    public async Task<bool> IsConfiguredAsync()
    {
        var refresh = await _settings.GetAsync("GoogleRefreshToken").ConfigureAwait(false);
        var client  = await _settings.GetAsync("GoogleClientId").ConfigureAwait(false);
        var secret  = await _settings.GetAsync("GoogleClientSecret").ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(refresh)
            && !string.IsNullOrWhiteSpace(client)
            && !string.IsNullOrWhiteSpace(secret);
    }

    public async Task<BackupResult> UploadAsync(string localFilePath, string displayName, CancellationToken ct = default)
    {
        var result = new BackupResult();
        var entry  = new BackupLogEntry { LocalFilePath = localFilePath };

        try
        {
            if (!File.Exists(localFilePath))
                throw new FileNotFoundException("Backup file not found.", localFilePath);

            var refresh = await _settings.GetAsync("GoogleRefreshToken").ConfigureAwait(false);
            if (refresh != null && refresh.Trim().Equals("mock", StringComparison.OrdinalIgnoreCase))
            {
                var mockDestDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "POSAI", "SimulatedCloud");
                Directory.CreateDirectory(mockDestDir);
                var mockDestPath = Path.Combine(mockDestDir, displayName);
                File.Copy(localFilePath, mockDestPath, true);

                var mockFileId = "mock_drive_file_id_" + Guid.NewGuid().ToString("N");
                var mockUrl = "file:///" + mockDestPath.Replace('\\', '/');

                result.Success      = true;
                result.RemoteFileId = mockFileId;
                result.RemoteUrl    = mockUrl;

                entry.Status       = BackupStatus.Success;
                entry.RemoteFileId = mockFileId;
                entry.RemoteUrl    = mockUrl;

                await _log.InsertAsync(entry).ConfigureAwait(false);
                return result;
            }

            var accessToken = await GetAccessTokenAsync(ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(accessToken))
                throw new InvalidOperationException(
                    "Google Drive is not configured. Set Client ID, Client Secret, and Refresh Token in Settings.");

            var folderId = await _settings.GetBackupFolderIdAsync().ConfigureAwait(false);
            var storeName = await _settings.GetStoreNameAsync().ConfigureAwait(false);

            string managerName = await _settings.GetAsync("ManagerName").ConfigureAwait(false) ?? "";
            if (string.IsNullOrWhiteSpace(managerName))
            {
                try
                {
                    var allUsers = await _dataService.GetAllUsersAsync().ConfigureAwait(false);
                    var manager = allUsers.FirstOrDefault(u => u.UserRole.Equals("Manager", StringComparison.OrdinalIgnoreCase));
                    if (manager != null)
                    {
                        managerName = manager.Username;
                    }
                    else
                    {
                        var emp = allUsers.FirstOrDefault(u => !string.IsNullOrEmpty(u.CreatedBy));
                        if (emp != null) managerName = emp.CreatedBy!;
                    }
                }
                catch
                {
                    // Fallback if DB is temporarily locked/inaccessible
                }
            }

            if (string.IsNullOrWhiteSpace(managerName))
            {
                managerName = "Manager";
            }

            string folderName = managerName.Trim();
            if (!string.IsNullOrWhiteSpace(storeName) && !storeName.Equals("POSAI Pharmacy", StringComparison.OrdinalIgnoreCase))
            {
                folderName = $"{managerName.Trim()} ({storeName.Trim()})";
            }

            var storeFolderId = await GetOrCreateClientFolderAsync(accessToken, folderId, folderName, ct).ConfigureAwait(false);
            
            // Determine MIME type based on file extension
            string mimeType = "application/octet-stream";
            var ext = Path.GetExtension(localFilePath).ToLowerInvariant();
            if (ext == ".db" || ext == ".sqlite")
            {
                mimeType = "application/x-sqlite3";
            }
            else if (ext == ".pdf")
            {
                mimeType = "application/pdf";
            }
            else if (ext == ".txt")
            {
                mimeType = "text/plain";
            }

            var metadata = new Dictionary<string, object>
            {
                ["name"]    = displayName,
                ["mimeType"] = mimeType
            };
            if (!string.IsNullOrWhiteSpace(storeFolderId))
                metadata["parents"] = new[] { storeFolderId };

            // Multipart body: metadata JSON + file bytes separated by boundary.
            var boundary = "posai-backup-" + Guid.NewGuid().ToString("N");
            using var fs   = File.OpenRead(localFilePath);
            using var ms   = new MemoryStream();
            var metaJson   = JsonSerializer.Serialize(metadata);

            var preamble =
                $"--{boundary}\r\n" +
                "Content-Type: application/json; charset=UTF-8\r\n\r\n" +
                metaJson + "\r\n" +
                $"--{boundary}\r\n" +
                $"Content-Type: {mimeType}\r\n\r\n";
            var preambleBytes = Encoding.UTF8.GetBytes(preamble);
            await ms.WriteAsync(preambleBytes, ct).ConfigureAwait(false);
            await fs.CopyToAsync(ms, ct).ConfigureAwait(false);
            var closing = $"\r\n--{boundary}--";
            var closingBytes = Encoding.UTF8.GetBytes(closing);
            await ms.WriteAsync(closingBytes, ct).ConfigureAwait(false);
            ms.Position = 0;

            using var content = new StreamContent(ms);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("multipart/related")
            {
                Parameters = { new System.Net.Http.Headers.NameValueHeaderValue("boundary", boundary) }
            };

            using var msg = new HttpRequestMessage(HttpMethod.Post, UploadEndpoint)
            {
                Content = content
            };
            msg.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

            using var resp = await _http.SendAsync(msg, ct).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException(
                    $"Drive upload failed: HTTP {(int)resp.StatusCode} — {Truncate(body, 300)}");

            using var doc = JsonDocument.Parse(body);
            var fileId = doc.RootElement.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
            var url    = doc.RootElement.TryGetProperty("webViewLink", out var urlEl) ? urlEl.GetString() : null;

            result.Success      = true;
            result.RemoteFileId = fileId;
            result.RemoteUrl    = url;

            entry.Status       = BackupStatus.Success;
            entry.RemoteFileId = fileId;
            entry.RemoteUrl    = url;
            await _log.InsertAsync(entry).ConfigureAwait(false);
            if (fileId is not null)
                await _log.UpdateRemoteInfoAsync(entry.Id, fileId, url).ConfigureAwait(false);
            return result;
        }
        catch (Exception ex)
        {
            result.Success      = false;
            result.ErrorMessage = ex.Message;
            entry.Status        = BackupStatus.Failed;
            entry.ErrorMessage  = ex.Message;
            try { await _log.InsertAsync(entry).ConfigureAwait(false); } catch { /* never let logging break a backup */ }
            return result;
        }
    }

    private async Task<string?> GetAccessTokenAsync(CancellationToken ct)
    {
        var refresh = await _settings.GetAsync("GoogleRefreshToken").ConfigureAwait(false);
        var client  = await _settings.GetAsync("GoogleClientId").ConfigureAwait(false);
        var secret  = await _settings.GetAsync("GoogleClientSecret").ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(refresh) || string.IsNullOrWhiteSpace(client) || string.IsNullOrWhiteSpace(secret))
            return null;

        using var msg = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"]     = client!,
                ["client_secret"] = secret!,
                ["refresh_token"] = refresh!,
                ["grant_type"]    = "refresh_token"
            })
        };
        using var resp = await _http.SendAsync(msg, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode)
            throw new InvalidOperationException(
                $"Google token exchange failed: HTTP {(int)resp.StatusCode} — {Truncate(body, 300)}");

        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.TryGetProperty("access_token", out var t) ? t.GetString() : null;
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s.Substring(0, max) + "…";

    private async Task<string> GetOrCreateClientFolderAsync(string accessToken, string? parentFolderId, string storeName, CancellationToken ct)
    {
        var name = string.IsNullOrWhiteSpace(storeName) ? "Unknown Client" : storeName.Trim();
        var parentQuery = !string.IsNullOrWhiteSpace(parentFolderId) ? $"'{parentFolderId}'" : "'root'";
        var query = $"mimeType = 'application/vnd.google-apps.folder' and name = '{name.Replace("'", "\\'")}' and {parentQuery} in parents and trashed = false";
        var searchUrl = $"https://www.googleapis.com/drive/v3/files?q={Uri.EscapeDataString(query)}&fields={Uri.EscapeDataString("files(id)")}";

        using var req = new HttpRequestMessage(HttpMethod.Get, searchUrl);
        req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        if (resp.IsSuccessStatusCode)
        {
            var searchBody = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(searchBody);
            if (doc.RootElement.TryGetProperty("files", out var filesEl) && filesEl.ValueKind == JsonValueKind.Array && filesEl.GetArrayLength() > 0)
            {
                var folderId = filesEl[0].GetProperty("id").GetString();
                if (!string.IsNullOrWhiteSpace(folderId))
                {
                    return folderId;
                }
            }
        }

        // Create folder
        var createUrl = "https://www.googleapis.com/drive/v3/files";
        var metadata = new Dictionary<string, object>
        {
            ["name"] = name,
            ["mimeType"] = "application/vnd.google-apps.folder"
        };
        if (!string.IsNullOrWhiteSpace(parentFolderId))
        {
            metadata["parents"] = new[] { parentFolderId };
        }

        var json = JsonSerializer.Serialize(metadata);
        using var createReq = new HttpRequestMessage(HttpMethod.Post, createUrl)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        createReq.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);

        using var createResp = await _http.SendAsync(createReq, ct).ConfigureAwait(false);
        var createBody = await createResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!createResp.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"Failed to create folder '{name}' in Drive: {createBody}");
        }

        using var createDoc = JsonDocument.Parse(createBody);
        return createDoc.RootElement.GetProperty("id").GetString() ?? throw new InvalidOperationException("Did not receive new folder ID.");
    }
}
