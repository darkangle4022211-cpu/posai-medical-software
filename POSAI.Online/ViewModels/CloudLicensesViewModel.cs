using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Services.Security;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using System.Windows;
using System.Linq;

using POSAI.Services.Settings;

namespace POSAI.App.ViewModels;

public partial class CloudLicensesViewModel : ViewModelBase
{
    private readonly SupabaseLicenseClient _licenseClient;
    private readonly ISettingsService _settings;

    public ObservableCollection<CloudLicenseDto> Licenses { get; } = new();

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    private string _supabaseUrl = string.Empty;

    [ObservableProperty]
    private string _supabaseAnonKey = string.Empty;

    [ObservableProperty]
    private string _newLicenseKey = string.Empty;

    [ObservableProperty]
    private string _newStoreName = string.Empty;

    [ObservableProperty]
    private string _newManagerName = string.Empty;

    public CloudLicensesViewModel(SupabaseLicenseClient licenseClient, ISettingsService settings)
    {
        _licenseClient = licenseClient;
        _settings = settings;
    }

    public async Task InitializeAsync()
    {
        SupabaseUrl = await _settings.GetSupabaseUrlAsync().ConfigureAwait(true) ?? string.Empty;
        SupabaseAnonKey = await _settings.GetSupabaseAnonKeyAsync().ConfigureAwait(true) ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(SupabaseUrl) && !string.IsNullOrWhiteSpace(SupabaseAnonKey))
        {
            await LoadLicensesAsync().ConfigureAwait(true);
        }
        else
        {
            StatusMessage = "Please enter your Supabase Project URL and Public Anon Key above, then click 'Save & Connect'.";
        }
    }

    [RelayCommand]
    private async Task SaveSupabaseConfigAsync()
    {
        if (string.IsNullOrWhiteSpace(SupabaseUrl) || string.IsNullOrWhiteSpace(SupabaseAnonKey))
        {
            MessageBox.Show("Please provide a valid Supabase URL and Anon Key.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        await _settings.SetAsync("SupabaseUrl", SupabaseUrl.Trim()).ConfigureAwait(true);
        await _settings.SetAsync("SupabaseAnonKey", SupabaseAnonKey.Trim()).ConfigureAwait(true);

        StatusMessage = "Saved Supabase Cloud credentials. Connecting & loading licenses...";
        await LoadLicensesAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private async Task CreateLicenseAsync()
    {
        if (string.IsNullOrWhiteSpace(NewLicenseKey))
        {
            MessageBox.Show("Please enter a valid License Key / ID.", "Validation Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        string keyToCreate = NewLicenseKey.Trim();
        StatusMessage = $"Creating store license '{keyToCreate}' in Supabase...";

        bool success = await _licenseClient.CreateLicenseAsync(keyToCreate, NewStoreName, NewManagerName).ConfigureAwait(true);
        if (success)
        {
            StatusMessage = $"Successfully created store license '{keyToCreate}'!";
            NewLicenseKey = string.Empty;
            NewStoreName = string.Empty;
            NewManagerName = string.Empty;
            await LoadLicensesAsync().ConfigureAwait(true);
        }
        else
        {
            StatusMessage = string.IsNullOrWhiteSpace(_licenseClient.LastErrorMessage)
                ? $"Failed to create store license '{keyToCreate}'. Key might already exist or network error."
                : $"Failed to create license: {_licenseClient.LastErrorMessage}";
        }
    }

    [RelayCommand]
    private async Task SaveLicenseDetailsAsync(CloudLicenseDto license)
    {
        if (license == null || string.IsNullOrWhiteSpace(license.LicenseKey)) return;

        StatusMessage = $"Saving details for {license.LicenseKey}...";
        bool success = await _licenseClient.UpdateLicenseDetailsAsync(license.LicenseKey, license.StoreName, license.ManagerName).ConfigureAwait(true);

        if (success)
        {
            StatusMessage = $"Successfully updated details for {license.LicenseKey}!";
            await LoadLicensesAsync().ConfigureAwait(true);
        }
        else
        {
            StatusMessage = string.IsNullOrWhiteSpace(_licenseClient.LastErrorMessage)
                ? $"Failed to update details for {license.LicenseKey}. Please check network connection."
                : $"Failed to update details: {_licenseClient.LastErrorMessage}";
        }
    }

    [RelayCommand]
    private async Task LoadLicensesAsync()
    {
        StatusMessage = "Loading licenses from Supabase...";

        var list = await _licenseClient.GetAllLicensesAsync().ConfigureAwait(false);

        if (Application.Current != null)
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                Licenses.Clear();

                if (list == null || list.Count == 0)
                {
                    StatusMessage = string.IsNullOrWhiteSpace(_licenseClient.LastErrorMessage)
                        ? "Connected to Supabase! No licenses found in the database yet (create one above)."
                        : $"Supabase connection error: {_licenseClient.LastErrorMessage}";
                    return;
                }

                foreach (var item in list.OrderBy(x => x.LicenseKey))
                {
                    Licenses.Add(item);
                }

                StatusMessage = $"Loaded {list.Count} licenses from Cloud.";
            });
        }
    }

    [RelayCommand]
    private async Task ToggleLockoutAsync(CloudLicenseDto license)
    {
        if (license == null) return;

        bool newBlockedStatus = !license.IsBlocked;
        string action = newBlockedStatus ? "Block" : "Unblock";

        var result = MessageBox.Show(
            $"Are you sure you want to {action} store/branch '{license.LicenseKey}'?",
            "Confirm Action",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result != MessageBoxResult.Yes) return;

        StatusMessage = $"Updating {license.LicenseKey}...";

        bool success = await _licenseClient.UpdateLicenseStatusAsync(license.LicenseKey, newBlockedStatus).ConfigureAwait(true);
        
        if (success)
        {
            StatusMessage = $"Successfully updated {license.LicenseKey}.";
            // Refresh list
            await LoadLicensesAsync().ConfigureAwait(true);
        }
        else
        {
            StatusMessage = $"Failed to update {license.LicenseKey}. Please check connection and configuration.";
        }
    }
}
