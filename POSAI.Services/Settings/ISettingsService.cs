using System.Collections.Generic;
using System.Threading.Tasks;

namespace POSAI.Services.Settings;

/// <summary>Typed wrapper around the key-value Settings table.</summary>
public interface ISettingsService
{
    Task<string?>  GetAsync(string key);
    Task           SetAsync(string key, string value);
    Task<bool>     GetBoolAsync(string key, bool fallback = false);
    Task           SetBoolAsync(string key, bool value);
    Task<string>   GetStoreNameAsync();
    Task<string?>  GetStoreAddressAsync();
    Task<string?>  GetStorePhoneAsync();
    Task<string?>  GetTaxIdAsync();
    Task<string>   GetCurrencyAsync();
    Task<string>   GetCurrencySymbolAsync();
    Task<bool>     IsBackupEnabledAsync();
    Task<string>   GetBackupTimeAsync();
    Task<string?>  GetMistralApiKeyAsync();
    Task<string?>  GetBackupFolderIdAsync();
    Task           SetBackupFolderIdAsync(string folderId);
    Task<string?>  GetSupabaseUrlAsync();
    Task<string?>  GetSupabaseAnonKeyAsync();
    Task<string?>  GetLicenseKeyAsync();
    Task<string?>  GetLastVerifiedOnlineAsync();
    Task<IReadOnlyList<(string Key, string Value)>> GetAllAsync();
}
