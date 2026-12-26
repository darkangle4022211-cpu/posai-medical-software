using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.Services.Update;

namespace POSAI.App.ViewModels;

public partial class UpdateDialogViewModel : ObservableObject
{
    private readonly IAutoUpdateService _updateService;
    private readonly UpdateManifest _manifest;

    [ObservableProperty] private string _currentVersion = "1.0.0";
    [ObservableProperty] private string _latestVersion = "1.0.1";
    [ObservableProperty] private string _releaseDate = string.Empty;
    [ObservableProperty] private string _releaseNotes = string.Empty;
    [ObservableProperty] private int _downloadProgress = 0;
    [ObservableProperty] private bool _isDownloading = false;
    [ObservableProperty] private bool _isNotDownloading = true;
    [ObservableProperty] private string _statusMessage = string.Empty;
    [ObservableProperty] private bool _isMandatory = false;

    public event Action? RequestClose;

    public UpdateDialogViewModel(IAutoUpdateService updateService, string currentVersion, UpdateManifest manifest)
    {
        _updateService = updateService;
        _manifest = manifest;
        CurrentVersion = currentVersion;
        LatestVersion = manifest.Version;
        ReleaseDate = manifest.ReleaseDate;
        ReleaseNotes = string.IsNullOrWhiteSpace(manifest.ReleaseNotes)
            ? "• General performance enhancements and security updates."
            : manifest.ReleaseNotes;
        IsMandatory = manifest.Mandatory;
        StatusMessage = "New version available. Click update to proceed.";
    }

    [RelayCommand]
    public async Task StartUpdateAsync()
    {
        if (IsDownloading) return;

        IsDownloading = true;
        IsNotDownloading = false;
        StatusMessage = "Downloading POSAI Cloud update package...";
        DownloadProgress = 0;

        try
        {
            var setupPath = await _updateService.DownloadUpdateAsync(
                _manifest.DownloadUrl,
                progress =>
                {
                    Application.Current.Dispatcher.Invoke(() =>
                    {
                        DownloadProgress = progress;
                        StatusMessage = $"Downloading update... {progress}%";
                    });
                }
            ).ConfigureAwait(true);

            StatusMessage = "Download completed! Launching installer...";

            if (File.Exists(setupPath))
            {
                // Launch installer executable asynchronously
                Process.Start(new ProcessStartInfo
                {
                    FileName = setupPath,
                    UseShellExecute = true
                });

                // Shutdown current POSAI instance so files update cleanly without locks
                Application.Current.Dispatcher.Invoke(() =>
                {
                    Application.Current.Shutdown();
                });
            }
            else
            {
                StatusMessage = "Update error: Installer binary not found after download.";
                IsDownloading = false;
                IsNotDownloading = true;
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "Failed to download update: " + ex.Message;
            IsDownloading = false;
            IsNotDownloading = true;
        }
    }

    [RelayCommand]
    public void Cancel()
    {
        if (IsMandatory)
        {
            MessageBox.Show("This update is required to continue using POSAI Cloud.", "Mandatory Update", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        RequestClose?.Invoke();
    }
}
