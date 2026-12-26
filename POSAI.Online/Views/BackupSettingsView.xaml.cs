using System.Windows.Controls;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class BackupSettingsView : UserControl
{
    public BackupSettingsView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is BackupSettingsViewModel vm) await vm.InitializeAsync();
        };
    }
}
