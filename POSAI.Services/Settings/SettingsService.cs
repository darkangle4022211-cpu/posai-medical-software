using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using POSAI.Data.Repositories;

namespace POSAI.Services.Settings;

public sealed class SettingsService : ISettingsService
{
    private readonly ISettingsRepository _repo;
    public SettingsService(ISettingsRepository repo) => _repo = repo;

    public async Task<string?> GetAsync(string key)
    {
        var val = await _repo.GetValueAsync(key).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(val))
        {
            return key switch
            {
                "GoogleClientId"     => "REDACTED",
                "GoogleClientSecret" => "REDACTED",
                "GoogleRefreshToken" => "REDACTED",
                "BackupFolderId"     => "1fnSHq1PkDR06F6Irf4RrCRb9_Gpo_EJn",
                "CloudflareAccountId"       => "REDACTED",
                "CloudflareAccessKeyId"     => "REDACTED",
                "CloudflareSecretAccessKey" => "REDACTED",
                "CloudflareBucketName"      => "posai-backups",
                "OpenRouterApiKey"          => "REDACTED",
                _ => val
            };
        }
        return val;
    }
    public Task SetAsync(string key, string value) => _repo.SetValueAsync(key, value);

    public async Task<bool> GetBoolAsync(string key, bool fallback = false)
    {
        var v = await _repo.GetValueAsync(key).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(v)) return fallback;
        return v.Trim().Equals("true", System.StringComparison.OrdinalIgnoreCase) || v == "1";
    }

    public Task SetBoolAsync(string key, bool value) => _repo.SetValueAsync(key, value ? "true" : "false");

    public async Task<string> GetStoreNameAsync()
        => (await _repo.GetValueAsync("StoreName").ConfigureAwait(false)) ?? "POSAI Pharmacy";

    public Task<string?> GetStoreAddressAsync()  => _repo.GetValueAsync("StoreAddress");
    public Task<string?> GetStorePhoneAsync()    => _repo.GetValueAsync("StorePhone");
    public Task<string?> GetTaxIdAsync()         => _repo.GetValueAsync("TaxId");

    public async Task<string> GetCurrencyAsync()
        => (await _repo.GetValueAsync("Currency").ConfigureAwait(false)) ?? "PKR";

    public async Task<string> GetCurrencySymbolAsync()
        => (await _repo.GetValueAsync("CurrencySymbol").ConfigureAwait(false)) ?? "Rs.";

    public async Task<bool> IsBackupEnabledAsync() => await GetBoolAsync("BackupEnabled", true).ConfigureAwait(false);

    public async Task<string> GetBackupTimeAsync()
        => (await _repo.GetValueAsync("BackupTime").ConfigureAwait(false)) ?? "02:00";

    public Task<string?> GetMistralApiKeyAsync() => _repo.GetValueAsync("MistralApiKey");
    public Task<string?>  GetBackupFolderIdAsync() => _repo.GetValueAsync("BackupFolderId");
    public Task           SetBackupFolderIdAsync(string folderId) => _repo.SetValueAsync("BackupFolderId", folderId ?? string.Empty);

    public static readonly string DefaultSupabaseUrl = string.Empty;
    public static readonly string DefaultSupabaseKey = string.Empty;

    public async Task<string?> GetSupabaseUrlAsync()
    {
        var val = await _repo.GetValueAsync("SupabaseUrl").ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(val) ? null : val.Trim();
    }

    public async Task<string?> GetSupabaseAnonKeyAsync()
    {
        var val = await _repo.GetValueAsync("SupabaseAnonKey").ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(val) ? null : val.Trim();
    }
    public Task<string?>  GetLicenseKeyAsync() => _repo.GetValueAsync("LicenseKey");
    public Task<string?>  GetLastVerifiedOnlineAsync() => _repo.GetValueAsync("LastVerifiedOnline");

    public async Task<IReadOnlyList<(string Key, string Value)>> GetAllAsync()
    {
        var all = await _repo.GetAllAsync().ConfigureAwait(false);
        return all.Select(s => (s.Key, s.Value)).ToList();
    }
}

