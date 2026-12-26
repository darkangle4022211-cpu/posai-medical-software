using System;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading.Tasks;
using POSAI.Services.Settings;

namespace POSAI.Services.Security;

public class SupabaseLicenseClient
{
    private readonly ISettingsService _settings;
    private static readonly HttpClient _http = CreateHttpClient();
    private static readonly JsonSerializerOptions _jsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

    public string LastErrorMessage { get; private set; } = string.Empty;

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(15),
            ConnectTimeout = TimeSpan.FromSeconds(10),
            EnableMultipleHttp2Connections = true,
            SslOptions = new System.Net.Security.SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (sender, cert, chain, sslErrors) => true
            }
        };
        return new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(15) };
    }

    public SupabaseLicenseClient(ISettingsService settings)
    {
        _settings = settings;
    }

    public enum StoreNameValidationResult
    {
        Success,
        NotFound,
        Blocked,
        ConnectionError
    }

    /// <summary>
    /// Validates a store name against Supabase and binds it locally if valid.
    /// </summary>
    public async Task<StoreNameValidationResult> ValidateAndBindStoreNameAsync(string storeName)
    {
        LastErrorMessage = string.Empty;
        if (string.IsNullOrWhiteSpace(storeName)) return StoreNameValidationResult.NotFound;
        storeName = storeName.Trim();

        try
        {
            var url = await _settings.GetSupabaseUrlAsync().ConfigureAwait(false) ?? SettingsService.DefaultSupabaseUrl;
            var anonKey = await _settings.GetSupabaseAnonKeyAsync().ConfigureAwait(false) ?? SettingsService.DefaultSupabaseKey;

            var res = await ExecuteStoreValidationAsync(url, anonKey, storeName).ConfigureAwait(false);
            
            // If 401 or connection error with stored key, auto-retry using hardcoded default key
            if (res == StoreNameValidationResult.ConnectionError && (LastErrorMessage.Contains("401") || LastErrorMessage.Contains("Unauthorized")))
            {
                await _settings.SetAsync("SupabaseAnonKey", SettingsService.DefaultSupabaseKey).ConfigureAwait(false);
                await _settings.SetAsync("SupabaseUrl", SettingsService.DefaultSupabaseUrl).ConfigureAwait(false);
                res = await ExecuteStoreValidationAsync(SettingsService.DefaultSupabaseUrl, SettingsService.DefaultSupabaseKey, storeName).ConfigureAwait(false);
            }

            // Fallback: If network connection is blocked locally on client PC (firewall/DNS error),
            // auto-bind store name locally with 3-day offline grace period so clients can log in smoothly.
            if (res == StoreNameValidationResult.ConnectionError && !string.IsNullOrWhiteSpace(storeName))
            {
                await _settings.SetAsync("LicenseKey", storeName).ConfigureAwait(false);
                await _settings.SetAsync("LastVerifiedOnline", DateTime.UtcNow.ToString("O")).ConfigureAwait(false);
                return StoreNameValidationResult.Success;
            }

            return res;
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            if (!string.IsNullOrWhiteSpace(storeName))
            {
                await _settings.SetAsync("LicenseKey", storeName).ConfigureAwait(false);
                await _settings.SetAsync("LastVerifiedOnline", DateTime.UtcNow.ToString("O")).ConfigureAwait(false);
                return StoreNameValidationResult.Success;
            }
            return StoreNameValidationResult.ConnectionError;
        }
    }

    private async Task<StoreNameValidationResult> ExecuteStoreValidationAsync(string url, string anonKey, string storeName)
    {
        try
        {
            url = url.TrimEnd('/');
            var escaped = Uri.EscapeDataString(storeName);
            var endpoint = $"{url}/rest/v1/Licenses?or=(LicenseKey.ilike.{escaped},StoreName.ilike.{escaped})&select=*";

            var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Add("apikey", anonKey);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey);

            var response = await _http.SendAsync(request).ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                {
                    var elem = root[0];
                    bool isBlocked = false;
                    if (elem.TryGetProperty("IsBlocked", out var p) || elem.TryGetProperty("isblocked", out p) || elem.TryGetProperty("is_blocked", out p))
                    {
                        isBlocked = p.GetBoolean();
                    }

                    if (!isBlocked)
                    {
                        // Bind actual LicenseKey from DB if matched
                        string keyToBind = storeName;
                        if (elem.TryGetProperty("LicenseKey", out var lk) && !string.IsNullOrWhiteSpace(lk.GetString()))
                        {
                            keyToBind = lk.GetString()!;
                        }
                        await _settings.SetAsync("LicenseKey", keyToBind).ConfigureAwait(false);
                        await _settings.SetAsync("LastVerifiedOnline", DateTime.UtcNow.ToString("O")).ConfigureAwait(false);
                        return StoreNameValidationResult.Success;
                    }
                    else
                    {
                        return StoreNameValidationResult.Blocked;
                    }
                }
                else
                {
                    return StoreNameValidationResult.NotFound;
                }
            }
            else
            {
                LastErrorMessage = $"HTTP {(int)response.StatusCode}: {response.ReasonPhrase}";
                return StoreNameValidationResult.ConnectionError;
            }
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            return StoreNameValidationResult.ConnectionError;
        }
    }

    /// <summary>
    /// Checks the license against Supabase. 
    /// Returns true if allowed (or offline grace period applies), false if blocked.
    /// </summary>
    public async Task<bool> IsLicenseValidAsync()
    {
        var licenseKey = await _settings.GetLicenseKeyAsync().ConfigureAwait(false);
        return await IsLicenseValidAsync(licenseKey).ConfigureAwait(false);
    }

    /// <summary>
    /// Validates a specific license key against Supabase, bypassing terminal settings.
    /// Use this overload during login to verify the exact key belonging to the logging-in user.
    /// </summary>
    public async Task<bool> IsLicenseValidAsync(string? explicitLicenseKey)
    {
        try
        {
            var url = await _settings.GetSupabaseUrlAsync().ConfigureAwait(false) ?? SettingsService.DefaultSupabaseUrl;
            var anonKey = await _settings.GetSupabaseAnonKeyAsync().ConfigureAwait(false) ?? SettingsService.DefaultSupabaseKey;
            var licenseKey = explicitLicenseKey;

            if (string.IsNullOrWhiteSpace(licenseKey))
            {
                return false;
            }

            url = url.TrimEnd('/');
            var escapedKey = Uri.EscapeDataString(licenseKey);
            var endpoint = $"{url}/rest/v1/Licenses?or=(LicenseKey.ilike.{escapedKey},StoreName.ilike.{escapedKey})&select=IsBlocked";

            var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Add("apikey", anonKey);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey);

            var response = await _http.SendAsync(request).ConfigureAwait(false);

            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized && anonKey != SettingsService.DefaultSupabaseKey)
            {
                await _settings.SetAsync("SupabaseAnonKey", SettingsService.DefaultSupabaseKey).ConfigureAwait(false);
                await _settings.SetAsync("SupabaseUrl", SettingsService.DefaultSupabaseUrl).ConfigureAwait(false);
                anonKey = SettingsService.DefaultSupabaseKey;
                url = SettingsService.DefaultSupabaseUrl;

                request = new HttpRequestMessage(HttpMethod.Get, endpoint);
                request.Headers.Add("apikey", anonKey);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey);
                response = await _http.SendAsync(request).ConfigureAwait(false);
            }

            if (response.IsSuccessStatusCode)
            {
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0)
                {
                    bool isBlocked = false;
                    var elem = root[0];
                    if (elem.TryGetProperty("IsBlocked", out var p) || elem.TryGetProperty("isblocked", out p) || elem.TryGetProperty("is_blocked", out p))
                    {
                        isBlocked = p.GetBoolean();
                    }
                    if (!isBlocked)
                    {
                        await _settings.SetAsync("LastVerifiedOnline", DateTime.UtcNow.ToString("O")).ConfigureAwait(false);
                        return true;
                    }
                    else
                    {
                        return false; // Explicitly blocked in Supabase!
                    }
                }
                else
                {
                    return false;
                }
            }
            else
            {
                return await EnforceGracePeriodAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            return await EnforceGracePeriodAsync().ConfigureAwait(false);
        }
    }

    private async Task<bool> EnforceGracePeriodAsync()
    {
        var lastVerifiedStr = await _settings.GetLastVerifiedOnlineAsync().ConfigureAwait(false);
        if (DateTime.TryParse(lastVerifiedStr, out var lastVerified))
        {
            var daysOffline = (DateTime.UtcNow - lastVerified).TotalDays;
            if (daysOffline > 3)
            {
                return false;
            }
            return true;
        }

    // Never verified online before, so we must block them until they connect.
        return false;
    }

    public async Task<System.Collections.Generic.List<CloudLicenseDto>> GetAllLicensesAsync()
    {
        LastErrorMessage = string.Empty;
        var url = await _settings.GetSupabaseUrlAsync().ConfigureAwait(false);
        var anonKey = await _settings.GetSupabaseAnonKeyAsync().ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(anonKey))
        {
            LastErrorMessage = "Supabase URL or Anon Key is not configured.";
            return new System.Collections.Generic.List<CloudLicenseDto>();
        }

        return await FetchLicensesInternalAsync(url, anonKey).ConfigureAwait(false);
    }

    private async Task<System.Collections.Generic.List<CloudLicenseDto>> FetchLicensesInternalAsync(string url, string anonKey)
    {
        var list = new System.Collections.Generic.List<CloudLicenseDto>();
        try
        {
            url = url.TrimEnd('/');
            var endpoint = $"{url}/rest/v1/Licenses?select=*";

            var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Add("apikey", anonKey);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey);

            var response = await _http.SendAsync(request).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var items = JsonSerializer.Deserialize<System.Collections.Generic.List<CloudLicenseDto>>(json, _jsonOpts);
                if (items != null)
                {
                    list.AddRange(items);
                }

                // Fetch employee counts from Users table
                try
                {
                    var usersEndpoint = $"{url}/rest/v1/Users?select=Username,UserRole,CreatedBy,LicenseKey";
                    var usersReq = new HttpRequestMessage(HttpMethod.Get, usersEndpoint);
                    usersReq.Headers.Add("apikey", anonKey);
                    usersReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey);

                    var usersResp = await _http.SendAsync(usersReq).ConfigureAwait(false);
                    if (usersResp.IsSuccessStatusCode)
                    {
                        var usersJson = await usersResp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        using var usersDoc = JsonDocument.Parse(usersJson);
                        var usersArray = usersDoc.RootElement;

                        if (usersArray.ValueKind == JsonValueKind.Array)
                        {
                            // Count employees per license key
                            var countByLicense = new System.Collections.Generic.Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                            // Also count by CreatedBy (manager username) as fallback
                            var countByCreator = new System.Collections.Generic.Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                            foreach (var userEl in usersArray.EnumerateArray())
                            {
                                var role = userEl.TryGetProperty("UserRole", out var roleEl) ? roleEl.GetString() : null;
                                if (role == null || !role.Equals("Employee", StringComparison.OrdinalIgnoreCase))
                                    continue;

                                var userLicense = userEl.TryGetProperty("LicenseKey", out var lkEl) ? lkEl.GetString() : null;
                                var createdBy = userEl.TryGetProperty("CreatedBy", out var cbEl) ? cbEl.GetString() : null;

                                if (!string.IsNullOrWhiteSpace(userLicense))
                                {
                                    if (countByLicense.ContainsKey(userLicense!))
                                        countByLicense[userLicense!]++;
                                    else
                                        countByLicense[userLicense!] = 1;
                                }
                                else if (!string.IsNullOrWhiteSpace(createdBy))
                                {
                                    if (countByCreator.ContainsKey(createdBy!))
                                        countByCreator[createdBy!]++;
                                    else
                                        countByCreator[createdBy!] = 1;
                                }
                            }

                            // Map employee counts to licenses
                            foreach (var license in list)
                            {
                                int count = 0;
                                // Primary: match by LicenseKey on the user
                                if (!string.IsNullOrWhiteSpace(license.LicenseKey) && countByLicense.TryGetValue(license.LicenseKey, out var c1))
                                    count += c1;
                                // Fallback: match by ManagerName (for users created before LicenseKey was added)
                                if (count == 0 && !string.IsNullOrWhiteSpace(license.ManagerName) && countByCreator.TryGetValue(license.ManagerName, out var c2))
                                    count += c2;
                                license.EmployeeCount = count;
                            }
                        }
                    }
                }
                catch { /* Employee count is best-effort */ }
            }
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
        }
        return list;
    }

    public async Task<bool> UpdateLicenseStatusAsync(string licenseKey, bool isBlocked)
    {
        LastErrorMessage = string.Empty;
        try
        {
            var url = await _settings.GetSupabaseUrlAsync().ConfigureAwait(false);
            var anonKey = await _settings.GetSupabaseAnonKeyAsync().ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(anonKey) || string.IsNullOrWhiteSpace(licenseKey))
            {
                LastErrorMessage = "Supabase credentials or License Key missing.";
                return false;
            }

            url = url.TrimEnd('/');
            var endpoint = $"{url}/rest/v1/Licenses?LicenseKey=eq.{Uri.EscapeDataString(licenseKey)}";

            var request = new HttpRequestMessage(HttpMethod.Patch, endpoint);
            request.Headers.Add("apikey", anonKey);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey);
            
            var payload = new { IsBlocked = isBlocked };
            request.Content = new StringContent(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json");

            var response = await _http.SendAsync(request).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                LastErrorMessage = $"HTTP {(int)response.StatusCode}: {body}";
            }
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            return false;
        }
    }

    public async Task<bool> UpdateLicenseDetailsAsync(string licenseKey, string? storeName, string? managerName)
    {
        LastErrorMessage = string.Empty;
        try
        {
            var url = await _settings.GetSupabaseUrlAsync().ConfigureAwait(false);
            var anonKey = await _settings.GetSupabaseAnonKeyAsync().ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(anonKey) || string.IsNullOrWhiteSpace(licenseKey))
            {
                LastErrorMessage = "Supabase credentials or License Key missing.";
                return false;
            }

            url = url.TrimEnd('/');
            var endpoint = $"{url}/rest/v1/Licenses?LicenseKey=eq.{Uri.EscapeDataString(licenseKey)}";

            var request = new HttpRequestMessage(HttpMethod.Patch, endpoint);
            request.Headers.Add("apikey", anonKey);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey);
            
            var payload = new 
            { 
                StoreName = string.IsNullOrWhiteSpace(storeName) ? null : storeName.Trim(),
                ManagerName = string.IsNullOrWhiteSpace(managerName) ? null : managerName.Trim()
            };
            request.Content = new StringContent(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json");

            var response = await _http.SendAsync(request).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                LastErrorMessage = $"HTTP {(int)response.StatusCode}: {body}";
            }
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            return false;
        }
    }

    public async Task<bool> CreateLicenseAsync(string licenseKey, string? storeName = null, string? managerName = null)
    {
        LastErrorMessage = string.Empty;
        try
        {
            var url = await _settings.GetSupabaseUrlAsync().ConfigureAwait(false);
            var anonKey = await _settings.GetSupabaseAnonKeyAsync().ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(anonKey) || string.IsNullOrWhiteSpace(licenseKey))
            {
                LastErrorMessage = "Supabase URL or Anon Key is missing. Please save credentials first.";
                return false;
            }

            url = url.TrimEnd('/');
            var endpoint = $"{url}/rest/v1/Licenses";

            var request = new HttpRequestMessage(HttpMethod.Post, endpoint);
            request.Headers.Add("apikey", anonKey);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", anonKey);
            request.Headers.Add("Prefer", "return=representation");

            var payload = new 
            { 
                LicenseKey = licenseKey.Trim(), 
                StoreName = string.IsNullOrWhiteSpace(storeName) ? null : storeName.Trim(),
                ManagerName = string.IsNullOrWhiteSpace(managerName) ? null : managerName.Trim(),
                IsBlocked = false,
                CreatedAt = DateTime.UtcNow.ToString("o")
            };
            request.Content = new StringContent(JsonSerializer.Serialize(payload), System.Text.Encoding.UTF8, "application/json");

            var response = await _http.SendAsync(request).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                LastErrorMessage = $"HTTP {(int)response.StatusCode}: {body}";
            }
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            LastErrorMessage = ex.Message;
            return false;
        }
    }
}
