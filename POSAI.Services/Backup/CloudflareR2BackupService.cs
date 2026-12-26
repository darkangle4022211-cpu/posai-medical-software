using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using POSAI.Core.Domain;
using POSAI.Core.Enums;
using POSAI.Data.Repositories;
using POSAI.Services.Settings;

namespace POSAI.Services.Backup;

public interface ICloudflareBackupService
{
    Task<BackupResult> UploadAsync(string localFilePath, string displayName, CancellationToken ct = default);
    Task<bool> UploadCustomFileAsync(string localFilePath, string remoteKey, string contentType = "application/octet-stream", CancellationToken ct = default);
    Task<bool> IsConfiguredAsync();
}

public sealed class CloudflareR2BackupService : ICloudflareBackupService
{
    private readonly ISettingsService _settings;
    private readonly IBackupLogRepository _log;
    private readonly HttpClient _http;

    public CloudflareR2BackupService(ISettingsService settings, IBackupLogRepository log, HttpClient? http = null)
    {
        _settings = settings;
        _log = log;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
    }

    public async Task<bool> IsConfiguredAsync()
    {
        var accountId = await _settings.GetAsync("CloudflareAccountId").ConfigureAwait(false);
        var accessKey = await _settings.GetAsync("CloudflareAccessKeyId").ConfigureAwait(false);
        var secretKey = await _settings.GetAsync("CloudflareSecretAccessKey").ConfigureAwait(false);
        var bucket = await _settings.GetAsync("CloudflareBucketName").ConfigureAwait(false);

        return !string.IsNullOrWhiteSpace(accountId) &&
               !string.IsNullOrWhiteSpace(accessKey) &&
               !string.IsNullOrWhiteSpace(secretKey) &&
               !string.IsNullOrWhiteSpace(bucket);
    }

    public async Task<BackupResult> UploadAsync(string localFilePath, string displayName, CancellationToken ct = default)
    {
        var result = new BackupResult();
        var entry = new BackupLogEntry { LocalFilePath = localFilePath };

        try
        {
            if (!File.Exists(localFilePath))
                throw new FileNotFoundException("Backup file not found.", localFilePath);

            var accountId = (await _settings.GetAsync("CloudflareAccountId").ConfigureAwait(false))?.Trim();
            var accessKey = (await _settings.GetAsync("CloudflareAccessKeyId").ConfigureAwait(false))?.Trim();
            var secretKey = (await _settings.GetAsync("CloudflareSecretAccessKey").ConfigureAwait(false))?.Trim();
            var bucket = (await _settings.GetAsync("CloudflareBucketName").ConfigureAwait(false))?.Trim() ?? "posai-backups";

            if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey))
            {
                throw new InvalidOperationException("Cloudflare R2 credentials (Account ID, Access Key, Secret Key) are not configured.");
            }

            // Read file bytes
            var fileBytes = await File.ReadAllBytesAsync(localFilePath, ct).ConfigureAwait(false);
            
            // Generate S3 SigV4 PUT request
            var now = DateTime.UtcNow;
            var dateStr = now.ToString("yyyyMMdd");
            var amzDate = now.ToString("yyyyMMddTHHmmssZ");
            var region = "auto";
            var service = "s3";
            
            var host = $"{accountId}.r2.cloudflarestorage.com";
            var requestUri = $"https://{host}/{bucket}/{Uri.EscapeDataString(displayName)}";

            using var request = new HttpRequestMessage(HttpMethod.Put, requestUri);
            request.Content = new ByteArrayContent(fileBytes);
            request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");

            // Calculate payload hash
            byte[] payloadHashBytes = SHA256.HashData(fileBytes);
            string payloadHash = Convert.ToHexString(payloadHashBytes).ToLowerInvariant();

            request.Headers.Add("x-amz-date", amzDate);
            request.Headers.Add("x-amz-content-sha256", payloadHash);
            request.Headers.Host = host;

            // Calculate Canonical Request & Signature
            string canonicalHeaders = $"host:{host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n";
            string signedHeaders = "host;x-amz-content-sha256;x-amz-date";

            string canonicalRequest = $"PUT\n/{bucket}/{Uri.EscapeDataString(displayName)}\n\nhost:{host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n\n{signedHeaders}\n{payloadHash}";
            string canonicalRequestHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))).ToLowerInvariant();

            string credentialScope = $"{dateStr}/{region}/{service}/aws4_request";
            string stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{canonicalRequestHash}";

            byte[] kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secretKey), dateStr);
            byte[] kRegion = HmacSha256(kDate, region);
            byte[] kService = HmacSha256(kRegion, service);
            byte[] kSigning = HmacSha256(kService, "aws4_request");
            byte[] signatureBytes = HmacSha256(kSigning, stringToSign);
            string signature = Convert.ToHexString(signatureBytes).ToLowerInvariant();

            string authHeader = $"AWS4-HMAC-SHA256 Credential={accessKey}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}";
            request.Headers.TryAddWithoutValidation("Authorization", authHeader);

            var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                result.Success = true;
                result.RemoteFileId = displayName;
                result.RemoteUrl = requestUri;

                entry.Status = BackupStatus.Success;
                entry.RemoteFileId = displayName;
                entry.RemoteUrl = requestUri;
                await _log.InsertAsync(entry).ConfigureAwait(false);
                return result;
            }
            else
            {
                var errContent = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                throw new HttpRequestException($"Cloudflare R2 responded with HTTP {(int)response.StatusCode}: {errContent}");
            }
        }
        catch (Exception ex)
        {
            result.Success = false;
            result.ErrorMessage = ex.Message;

            entry.Status = BackupStatus.Failed;
            entry.ErrorMessage = ex.Message;
            await _log.InsertAsync(entry).ConfigureAwait(false);
            return result;
        }
    }

    public async Task<bool> UploadCustomFileAsync(string localFilePath, string remoteKey, string contentType = "application/octet-stream", CancellationToken ct = default)
    {
        if (!File.Exists(localFilePath)) return false;

        var accountId = (await _settings.GetAsync("CloudflareAccountId").ConfigureAwait(false))?.Trim();
        var accessKey = (await _settings.GetAsync("CloudflareAccessKeyId").ConfigureAwait(false))?.Trim();
        var secretKey = (await _settings.GetAsync("CloudflareSecretAccessKey").ConfigureAwait(false))?.Trim();
        var bucket = (await _settings.GetAsync("CloudflareBucketName").ConfigureAwait(false))?.Trim() ?? "posai-backups";

        if (string.IsNullOrWhiteSpace(accountId) || string.IsNullOrWhiteSpace(accessKey) || string.IsNullOrWhiteSpace(secretKey))
            return false;

        var fileBytes = await File.ReadAllBytesAsync(localFilePath, ct).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var dateStr = now.ToString("yyyyMMdd");
        var amzDate = now.ToString("yyyyMMddTHHmmssZ");
        var region = "auto";
        var service = "s3";

        var host = $"{accountId}.r2.cloudflarestorage.com";
        var requestUri = $"https://{host}/{bucket}/{Uri.EscapeDataString(remoteKey)}";

        using var request = new HttpRequestMessage(HttpMethod.Put, requestUri);
        request.Content = new ByteArrayContent(fileBytes);
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);

        byte[] payloadHashBytes = SHA256.HashData(fileBytes);
        string payloadHash = Convert.ToHexString(payloadHashBytes).ToLowerInvariant();

        request.Headers.Add("x-amz-date", amzDate);
        request.Headers.Add("x-amz-content-sha256", payloadHash);
        request.Headers.Host = host;

        string canonicalHeaders = $"host:{host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n";
        string signedHeaders = "host;x-amz-content-sha256;x-amz-date";

        string canonicalRequest = $"PUT\n/{bucket}/{Uri.EscapeDataString(remoteKey)}\n\nhost:{host}\nx-amz-content-sha256:{payloadHash}\nx-amz-date:{amzDate}\n\n{signedHeaders}\n{payloadHash}";
        string canonicalRequestHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalRequest))).ToLowerInvariant();

        string credentialScope = $"{dateStr}/{region}/{service}/aws4_request";
        string stringToSign = $"AWS4-HMAC-SHA256\n{amzDate}\n{credentialScope}\n{canonicalRequestHash}";

        byte[] kDate = HmacSha256(Encoding.UTF8.GetBytes("AWS4" + secretKey), dateStr);
        byte[] kRegion = HmacSha256(kDate, region);
        byte[] kService = HmacSha256(kRegion, service);
        byte[] kSigning = HmacSha256(kService, "aws4_request");
        byte[] signatureBytes = HmacSha256(kSigning, stringToSign);
        string signature = Convert.ToHexString(signatureBytes).ToLowerInvariant();

        string authHeader = $"AWS4-HMAC-SHA256 Credential={accessKey}/{credentialScope}, SignedHeaders={signedHeaders}, Signature={signature}";
        request.Headers.TryAddWithoutValidation("Authorization", authHeader);

        var response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        return response.IsSuccessStatusCode;
    }

    private static byte[] HmacSha256(byte[] key, string data)
    {
        using var hmac = new HMACSHA256(key);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
    }
}
