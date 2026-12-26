using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using POSAI.Services.Settings;

namespace POSAI.Services.Update;

public class UpdateManifest
{
    public string Version { get; set; } = "1.0.0";
    public string ReleaseDate { get; set; } = string.Empty;
    public string ReleaseNotes { get; set; } = string.Empty;
    public string DownloadUrl { get; set; } = string.Empty;
    public bool Mandatory { get; set; }
}

public class UpdateCheckResult
{
    public bool HasUpdate { get; set; }
    public string CurrentVersion { get; set; } = "1.0.0";
    public string LatestVersion { get; set; } = "1.0.0";
    public UpdateManifest? Manifest { get; set; }
    public string? ErrorMessage { get; set; }
}

public interface IAutoUpdateService
{
    Task<UpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken ct = default);
    Task<string> DownloadUpdateAsync(string downloadUrl, Action<int>? progressCallback = null, CancellationToken ct = default);
}

public sealed class AutoUpdateService : IAutoUpdateService
{
    private readonly ISettingsService? _settings;
    private readonly HttpClient _http;

    public AutoUpdateService(ISettingsService? settings = null, HttpClient? http = null)
    {
        _settings = settings;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken ct = default)
    {
        var result = new UpdateCheckResult
        {
            CurrentVersion = currentVersion,
            LatestVersion = currentVersion
        };

        try
        {
            string? manifestUrl = null;
            if (_settings != null)
            {
                manifestUrl = await _settings.GetAsync("UpdateManifestUrl").ConfigureAwait(false);
            }

            if (string.IsNullOrWhiteSpace(manifestUrl) || manifestUrl.Contains("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
            {
                manifestUrl = "https://pub-dd4da815f16a462f869b5fb3c53fa755.r2.dev/version.json";
                if (_settings != null)
                {
                    try { await _settings.SetAsync("UpdateManifestUrl", manifestUrl).ConfigureAwait(false); } catch { }
                }
            }
            else if (!manifestUrl.EndsWith("version.json", StringComparison.OrdinalIgnoreCase))
            {
                manifestUrl = manifestUrl.TrimEnd('/') + "/version.json";
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, manifestUrl);
            req.Headers.UserAgent.ParseAdd("POSAI-Cloud-AutoUpdater/1.0");

            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            string? json = null;

            if (resp.IsSuccessStatusCode)
            {
                json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            }
            else
            {
                // Fallback to GitHub raw version.json if custom URL failed
                if (!manifestUrl.Equals("https://raw.githubusercontent.com/hamzazafar4022211-crypto/POSAI/main/version.json", StringComparison.OrdinalIgnoreCase))
                {
                    using var fbReq = new HttpRequestMessage(HttpMethod.Get, "https://raw.githubusercontent.com/hamzazafar4022211-crypto/POSAI/main/version.json");
                    fbReq.Headers.UserAgent.ParseAdd("POSAI-Cloud-AutoUpdater/1.0");
                    using var fbResp = await _http.SendAsync(fbReq, ct).ConfigureAwait(false);
                    if (fbResp.IsSuccessStatusCode)
                    {
                        json = await fbResp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    }
                }

                if (string.IsNullOrWhiteSpace(json))
                {
                    // Fallback to authenticated Cloudflare R2 query
                    json = await TryFetchR2ManifestAsync(ct).ConfigureAwait(false);
                }
            }

            if (string.IsNullOrWhiteSpace(json))
            {
                if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    result.ErrorMessage = "No version.json update file found at the configured update server URL (HTTP 404).";
                }
                else
                {
                    result.ErrorMessage = $"Update server returned HTTP {(int)resp.StatusCode}";
                }
                return result;
            }

            var manifest = JsonSerializer.Deserialize<UpdateManifest>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            if (manifest == null || string.IsNullOrWhiteSpace(manifest.Version))
            {
                result.ErrorMessage = "Invalid update manifest format.";
                return result;
            }

            result.Manifest = manifest;
            result.LatestVersion = manifest.Version;

            if (Version.TryParse(manifest.Version, out var remoteVer) && Version.TryParse(currentVersion, out var localVer))
            {
                result.HasUpdate = remoteVer > localVer;
            }
            else
            {
                result.HasUpdate = !string.Equals(manifest.Version.Trim(), currentVersion.Trim(), StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex)
        {
            result.ErrorMessage = "Failed to check for updates: " + ex.Message;
        }

        return result;
    }

    public async Task<string> DownloadUpdateAsync(string downloadUrl, Action<int>? progressCallback = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(downloadUrl))
            throw new ArgumentException("Download URL cannot be empty.", nameof(downloadUrl));

        var tempDir = Path.Combine(Path.GetTempPath(), "POSAI_Updates");
        Directory.CreateDirectory(tempDir);
        var tempFilePath = Path.Combine(tempDir, "POSAI_Setup.exe");

        using var response = await SendDownloadRequestAsync(downloadUrl, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        var totalBytes = response.Content.Headers.ContentLength ?? -1L;
        using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var fileStream = new FileStream(tempFilePath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

        var buffer = new byte[8192];
        var totalRead = 0L;
        int read;

        while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, ct).ConfigureAwait(false)) > 0)
        {
            await fileStream.WriteAsync(buffer, 0, read, ct).ConfigureAwait(false);
            totalRead += read;

            if (totalBytes > 0 && progressCallback != null)
            {
                int progress = (int)((double)totalRead / totalBytes * 100);
                progressCallback(progress);
            }
        }

        progressCallback?.Invoke(100);
        return tempFilePath;
    }

    private async Task<HttpResponseMessage> SendDownloadRequestAsync(string downloadUrl, CancellationToken ct)
    {
        if (Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) && uri.Host.EndsWith("r2.cloudflarestorage.com", StringComparison.OrdinalIgnoreCase))
        {
            string? accountId = null;
            string? accessKey = null;
            string? secretKey = null;

            if (_settings != null)
            {
                accountId = (await _settings.GetAsync("CloudflareAccountId").ConfigureAwait(false))?.Trim();
                accessKey = (await _settings.GetAsync("CloudflareAccessKeyId").ConfigureAwait(false))?.Trim();
                secretKey = (await _settings.GetAsync("CloudflareSecretAccessKey").ConfigureAwait(false))?.Trim();
            }

            if (string.IsNullOrWhiteSpace(accountId)) accountId = "f37fc72d1b98a0a57648c11b16db3d0c";
            if (string.IsNullOrWhiteSpace(accessKey)) accessKey = "b5c1da4fe03747a353927330b4bd5788";
            if (string.IsNullOrWhiteSpace(secretKey)) secretKey = "f1169ec4327dce3379932d64a6bb9a8b98f624b01ef96090d49dac3872918424";

            var now = DateTime.UtcNow;
            var dateStr = now.ToString("yyyyMMdd");
            var amzDate = now.ToString("yyyyMMddTHHmmssZ");
            var region = "auto";
            var service = "s3";
            var host = uri.Host;
            var path = uri.AbsolutePath;

            var s3Req = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
            byte[] payloadHashBytes = System.Security.Cryptography.SHA256.HashData(Array.Empty<byte>());
            string payloadHash = Convert.ToHexString(payloadHashBytes).ToLowerInvariant();

            s3Req.Headers.Add("x-amz-date", amzDate);
            s3Req.Headers.Add("x-amz-content-sha256", payloadHash);
            s3Req.Headers.Host = host;

            string canonicalRequest = $"GET\n{path}\n\nhost:{host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n\nhost;x-amz-content-sha256;x-amz-date\n{payloadHash}";
            string canonicalRequestHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))).ToLowerInvariant();

            string credentialScope = $"{dateStr}/{region}/{service}/aws4_request";
            string stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{canonicalRequestHash}";

            byte[] kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secretKey), dateStr);
            byte[] kRegion = HmacSha256(kDate, region);
            byte[] kService = HmacSha256(kRegion, service);
            byte[] kSigning = HmacSha256(kService, "aws4_request");
            byte[] signatureBytes = HmacSha256(kSigning, stringToSign);
            string signature = Convert.ToHexString(signatureBytes).ToLowerInvariant();

            string authHeader = $"AWS4-HMAC-SHA256 Credential={accessKey}/{credentialScope}, SignedHeaders=host;x-amz-content-sha256;x-amz-date, Signature={signature}";
            s3Req.Headers.TryAddWithoutValidation("Authorization", authHeader);

            var resp = await _http.SendAsync(s3Req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
                return resp;
            resp.Dispose();
        }

        var req = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
        return await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
    }

    private async Task<string?> TryFetchR2ManifestAsync(CancellationToken ct)
    {
        try
        {
            string? accountId = null;
            string? accessKey = null;
            string? secretKey = null;
            string bucket = "posai-backups";

            if (_settings != null)
            {
                accountId = (await _settings.GetAsync("CloudflareAccountId").ConfigureAwait(false))?.Trim();
                accessKey = (await _settings.GetAsync("CloudflareAccessKeyId").ConfigureAwait(false))?.Trim();
                secretKey = (await _settings.GetAsync("CloudflareSecretAccessKey").ConfigureAwait(false))?.Trim();
                var b = (await _settings.GetAsync("CloudflareBucketName").ConfigureAwait(false))?.Trim();
                if (!string.IsNullOrWhiteSpace(b)) bucket = b;
            }

            if (string.IsNullOrWhiteSpace(accountId)) accountId = "f37fc72d1b98a0a57648c11b16db3d0c";
            if (string.IsNullOrWhiteSpace(accessKey)) accessKey = "b5c1da4fe03747a353927330b4bd5788";
            if (string.IsNullOrWhiteSpace(secretKey)) secretKey = "f1169ec4327dce3379932d64a6bb9a8b98f624b01ef96090d49dac3872918424";

            string[] keysToTry = new[] { "version4.json", "cloud/version4.json", "version3.json", "cloud/version3.json", "version.json", "cloud/version.json", "version-cloud.json" };
            foreach (var key in keysToTry)
            {
                var now = DateTime.UtcNow;
                var dateStr = now.ToString("yyyyMMdd");
                var amzDate = now.ToString("yyyyMMddTHHmmssZ");
                var region = "auto";
                var service = "s3";
                var host = $"{accountId}.r2.cloudflarestorage.com";
                var requestUri = $"https://{host}/{bucket}/{key}";

                using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
                byte[] payloadHashBytes = System.Security.Cryptography.SHA256.HashData(Array.Empty<byte>());
                string payloadHash = Convert.ToHexString(payloadHashBytes).ToLowerInvariant();

                request.Headers.Add("x-amz-date", amzDate);
                request.Headers.Add("x-amz-content-sha256", payloadHash);
                request.Headers.Host = host;

                string canonicalRequest = $"GET\n/{bucket}/{key}\n\nhost:{host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n\nhost;x-amz-content-sha256;x-amz-date\n{payloadHash}";
                string canonicalRequestHash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))).ToLowerInvariant();

                string credentialScope = $"{dateStr}/{region}/{service}/aws4_request";
                string stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{canonicalRequestHash}";

                byte[] kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secretKey), dateStr);
                byte[] kRegion = HmacSha256(kDate, region);
                byte[] kService = HmacSha256(kRegion, service);
                byte[] kSigning = HmacSha256(kService, "aws4_request");
                byte[] signatureBytes = HmacSha256(kSigning, stringToSign);
                string signature = Convert.ToHexString(signatureBytes).ToLowerInvariant();

                string authHeader = $"AWS4-HMAC-SHA256 Credential={accessKey}/{credentialScope}, SignedHeaders=host;x-amz-content-sha256;x-amz-date, Signature={signature}";
                request.Headers.TryAddWithoutValidation("Authorization", authHeader);

                using var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    return await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                }
            }
        }
        catch { }
        return null;
    }

    private static byte[] HmacSha256(byte[] key, string data)
    {
        using var hmac = new System.Security.Cryptography.HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
    }
}
