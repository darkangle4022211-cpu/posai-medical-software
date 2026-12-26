using System;
using System.Globalization;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.Domain;
using POSAI.Data.Services;
using POSAI.Services.Security;

namespace POSAI.App.ViewModels;

public partial class LockoutViewModel : ViewModelBase
{
    private readonly IPharmacyDataService _dataService;
    private readonly ISecurityService _security;

    [ObservableProperty] private string _licenseKey = string.Empty;
    [ObservableProperty] private string _generatedActivationKey = string.Empty;
    
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuccess))]
    private string _successMessage = string.Empty;

    public bool HasError => !string.IsNullOrEmpty(ErrorMessage);
    public bool HasSuccess => !string.IsNullOrEmpty(SuccessMessage);

    public event Action? RequestUnlock;

    public string MachineHwid => _security.GetMachineHardwareId();

    public LockoutViewModel(IPharmacyDataService dataService, ISecurityService security)
    {
        _dataService = dataService;
        _security = security;
        ErrorMessage = "Licensing validation failure. Please contact your Super Admin Developer to acquire a valid reactivation key.";
    }

    [RelayCommand]
    public async Task ActivateAsync()
    {
        ErrorMessage = string.Empty;
        SuccessMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(LicenseKey))
        {
            ErrorMessage = "License key cannot be empty.";
            return;
        }

        IsBusy = true;
        try
        {
            // Decrypt key (POSAI-EXP-YYYYMMDD-HWIDS-VALID)
            var decrypted = _security.DecryptLicenseKey(LicenseKey.Trim());
            if (string.IsNullOrWhiteSpace(decrypted) || !decrypted.StartsWith("POSAI-EXP-") || !decrypted.EndsWith("-VALID"))
            {
                ErrorMessage = "Invalid license key format or signature.";
                return;
            }

            var content = decrypted.Substring(10, decrypted.Length - 16); // YYYYMMDD-HWIDS
            if (content.Length < 10 || content[8] != '-')
            {
                ErrorMessage = "Invalid license key structure.";
                return;
            }

            var dateStr = content.Substring(0, 8); // YYYYMMDD
            var hwidsStr = content.Substring(9);   // HWIDS

            if (!DateTime.TryParseExact(dateStr, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expirationDate))
            {
                ErrorMessage = "Invalid expiration date embedded in key.";
                return;
            }

            // Verify HWID
            var localHwid = MachineHwid;
            var hwidsList = hwidsStr.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            bool hwidMatch = false;
            foreach (var hw in hwidsList)
            {
                if (string.Equals(hw.Trim(), localHwid, StringComparison.OrdinalIgnoreCase))
                {
                    hwidMatch = true;
                    break;
                }
            }

            if (!hwidMatch)
            {
                ErrorMessage = $"This license key is not registered for this machine (HWID mismatch). Current Machine HWID: {localHwid}";
                return;
            }

            // Expiry Check
            if (expirationDate <= DateTime.Today)
            {
                ErrorMessage = $"The provided activation key expired on {expirationDate:yyyy-MM-dd}.";
                return;
            }

            // Tamper / Clock manipulation check
            var lastInvoiceDate = await _dataService.GetLastInvoiceDateAsync().ConfigureAwait(true);
            if (lastInvoiceDate.HasValue && DateTime.Now < lastInvoiceDate.Value)
            {
                ErrorMessage = $"System clock manipulation detected. The system clock is currently set to {DateTime.Now:yyyy-MM-dd HH:mm:ss}, which is before the last transaction date ({lastInvoiceDate.Value:yyyy-MM-dd HH:mm:ss}). Please restore correct clock settings.";
                return;
            }

            // Save license key
            var entity = new LicenseRegistryEntry
            {
                EncryptedKey = LicenseKey.Trim(),
                ExpirationDate = expirationDate.ToString("yyyy-MM-dd"),
                IsBlocked = 0
            };

            await _dataService.SaveLicenseAsync(entity).ConfigureAwait(true);
            SuccessMessage = $"System activated successfully! Expiration date: {expirationDate:yyyy-MM-dd}. Re-opening app...";
            
            // Allow user to see the success message for 1.5s
            await Task.Delay(1500).ConfigureAwait(true);
            RequestUnlock?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorMessage = "Activation failed: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }
}
