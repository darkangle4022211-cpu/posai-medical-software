using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Services.Settings;

namespace POSAI.App.ViewModels;

public partial class SupportViewModel : ViewModelBase
{
    private readonly ISettingsService _settings;

    [ObservableProperty] private string _supportEmail = "axovion.io@gmail.com";
    [ObservableProperty] private string _selectedCategory = "🐞 Bug Report / App Issue";
    [ObservableProperty] private string _senderName = string.Empty;
    [ObservableProperty] private string _senderEmail = string.Empty;
    [ObservableProperty] private string _messageText = string.Empty;
    [ObservableProperty] private bool _includeDiagnosticLog = true;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isSuccess = false;

    public string[] Categories { get; } = new[]
    {
        "🐞 Bug Report / App Issue",
        "📱 Mobile Scanner Connection Problem",
        "☁️ Cloud Backup & Restore Issue",
        "💡 Feature Request / Improvement Idea",
        "💳 License & Subscription Query",
        "❓ General Help & Inquiry"
    };

    private readonly POSAI.Services.Update.IAutoUpdateService? _updateService;

    public SupportViewModel(ISettingsService settings, POSAI.Services.Update.IAutoUpdateService? updateService = null)
    {
        _settings = settings;
        _updateService = updateService;
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        IsBusy = true;
        StatusMessage = "Checking online server for updates...";
        try
        {
            var updateSvc = _updateService ?? (POSAI.Services.Update.IAutoUpdateService)((POSAI.App.App)System.Windows.Application.Current).Services.GetService(typeof(POSAI.Services.Update.IAutoUpdateService))!;
            var check = await updateSvc.CheckForUpdatesAsync("1.0.0").ConfigureAwait(true);
            if (check.HasUpdate && check.Manifest != null)
            {
                StatusMessage = $"🚀 New update available: v{check.LatestVersion}!";
                var vm = new UpdateDialogViewModel(updateSvc, "1.0.0", check.Manifest);
                var win = new POSAI.App.Views.UpdateDialogWindow(vm);
                win.ShowDialog();
            }
            else if (!string.IsNullOrEmpty(check.ErrorMessage))
            {
                StatusMessage = "Update check info: " + check.ErrorMessage;
            }
            else
            {
                StatusMessage = "✅ You are running the latest version of POSAI Cloud (v1.0.0).";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to check for updates: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task InitializeAsync()
    {
        try
        {
            var store = await _settings.GetAsync("StoreName").ConfigureAwait(true);
            if (!string.IsNullOrEmpty(store))
            {
                SenderName = store;
            }
        }
        catch { }
    }

    [RelayCommand]
    private void CopyEmail()
    {
        try
        {
            Clipboard.SetText(SupportEmail);
            StatusMessage = "Email address copied to clipboard: axovion.io@gmail.com";
            IsSuccess = true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Could not copy: {ex.Message}";
            IsSuccess = false;
        }
    }

    [RelayCommand]
    private void OpenGmailWeb()
    {
        try
        {
            var gmailUrl = $"https://mail.google.com/mail/?view=cm&fs=1&to={SupportEmail}&su=POSAI%20Support%20Inquiry";
            OpenUrl(gmailUrl);
            StatusMessage = "Opened Gmail inbox compose window for axovion.io@gmail.com";
            IsSuccess = true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error opening Gmail: {ex.Message}";
            IsSuccess = false;
        }
    }

    [RelayCommand]
    private void OpenEmailClient()
    {
        try
        {
            OpenUrl($"mailto:{SupportEmail}?subject=POSAI%20Support%20Inquiry");
            StatusMessage = "Opened default email app for axovion.io@gmail.com";
            IsSuccess = true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error opening mail app: {ex.Message}";
            IsSuccess = false;
        }
    }

    [RelayCommand]
    private void SendSupportTicket()
    {
        if (string.IsNullOrWhiteSpace(MessageText))
        {
            StatusMessage = "Please describe the problem you are experiencing before submitting.";
            IsSuccess = false;
            return;
        }

        try
        {
            var sb = new StringBuilder();
            sb.AppendLine($"--- POSAI SUPPORT TICKET ---");
            sb.AppendLine($"Category: {SelectedCategory}");
            sb.AppendLine($"From: {(string.IsNullOrWhiteSpace(SenderName) ? "POSAI User" : SenderName)} <{(string.IsNullOrWhiteSpace(SenderEmail) ? "Not provided" : SenderEmail)}>");
            sb.AppendLine($"Date: {DateTime.Now:F}");
            sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
            sb.AppendLine($"App Version: 1.0.0 (POSAI Medical Software)");
            sb.AppendLine();
            sb.AppendLine($"--- PROBLEM DESCRIPTION ---");
            sb.AppendLine(MessageText.Trim());

            if (IncludeDiagnosticLog)
            {
                sb.AppendLine();
                sb.AppendLine($"--- DIAGNOSTIC INFORMATION ---");
                sb.AppendLine($"Machine: {Environment.MachineName}");
                sb.AppendLine($"User Domain: {Environment.UserDomainName}\\{Environment.UserName}");
                sb.AppendLine($".NET Runtime: {RuntimeInformation.FrameworkDescription}");
                sb.AppendLine($"Process ID: {Environment.ProcessId}");
            }

            var ticketText = sb.ToString();

            // Copy ticket to clipboard
            Clipboard.SetText(ticketText);

            // Open Gmail Web Compose window directly with subject & body preloaded!
            var subjectEscaped = Uri.EscapeDataString($"[POSAI Support] {SelectedCategory}");
            var bodyEscaped = Uri.EscapeDataString(ticketText);
            var gmailUrl = $"https://mail.google.com/mail/?view=cm&fs=1&to={SupportEmail}&su={subjectEscaped}&body={bodyEscaped}";

            OpenUrl(gmailUrl);

            StatusMessage = "✓ Ticket copied & Gmail Web opened! Simply click Send in Gmail to axovion.io@gmail.com.";
            IsSuccess = true;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error preparing support email: {ex.Message}";
            IsSuccess = false;
        }
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true
            });
        }
        catch
        {
            url = url.Replace("&", "^&");
            Process.Start(new ProcessStartInfo("cmd", $"/c start {url}") { CreateNoWindow = true });
        }
    }
}
