using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Windows;

namespace POSAI.App.ViewModels;

public partial class LicenseSuspendedViewModel : ObservableObject
{
    [ObservableProperty]
    private string _errorMessage = "Your software license has been suspended or your subscription has expired.\n\nPlease contact your administrator to restore access.";

    [RelayCommand]
    private void ExitApp()
    {
        Application.Current.Shutdown();
    }
}
