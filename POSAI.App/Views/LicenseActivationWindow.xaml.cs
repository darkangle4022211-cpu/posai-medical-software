using System;
using System.Windows;
using POSAI.Services.Security;

namespace POSAI.App.Views;

public partial class LicenseActivationWindow : Window
{
    private readonly SupabaseLicenseClient _licenseClient;

    public string? EnteredStoreName { get; private set; }

    public LicenseActivationWindow(SupabaseLicenseClient licenseClient)
    {
        InitializeComponent();
        _licenseClient = licenseClient;
        StoreNameTextBox.Focus();
    }

    private async void ActivateButton_Click(object sender, RoutedEventArgs e)
    {
        string storeName = StoreNameTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(storeName))
        {
            ShowError("Please enter your registered Store Name.");
            return;
        }

        ActivateButton.IsEnabled = false;
        ErrorMessageTextBlock.Visibility = Visibility.Collapsed;

        try
        {
            var result = await _licenseClient.ValidateAndBindStoreNameAsync(storeName).ConfigureAwait(true);

            switch (result)
            {
                case SupabaseLicenseClient.StoreNameValidationResult.Success:
                    EnteredStoreName = storeName;
                    DialogResult = true;
                    Close();
                    break;
                case SupabaseLicenseClient.StoreNameValidationResult.Blocked:
                    ShowError("This Store License is currently suspended or blocked by the administrator.");
                    break;
                case SupabaseLicenseClient.StoreNameValidationResult.NotFound:
                    ShowError($"Store Name '{storeName}' was not found in the Cloud Registry. Please check spelling.");
                    break;
                case SupabaseLicenseClient.StoreNameValidationResult.ConnectionError:
                    string details = string.IsNullOrWhiteSpace(_licenseClient.LastErrorMessage) ? "" : $" [{_licenseClient.LastErrorMessage}]";
                    ShowError("Cloud connection error" + details + ". Please ensure internet is connected.");
                    break;
            }
        }
        catch (Exception ex)
        {
            ShowError("Activation error: " + ex.Message);
        }
        finally
        {
            ActivateButton.IsEnabled = true;
        }
    }

    private void ShowError(string msg)
    {
        ErrorMessageTextBlock.Text = msg;
        ErrorMessageTextBlock.Visibility = Visibility.Visible;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
