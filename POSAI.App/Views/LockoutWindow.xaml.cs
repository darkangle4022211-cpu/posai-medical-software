using System.Windows;
using System.Windows.Input;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class LockoutWindow : Window
{
    private bool _canClose = false;

    public LockoutWindow(LockoutViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        // Hook key down to catch escape or other system keys
        KeyDown += LockoutWindow_KeyDown;

        viewModel.RequestUnlock += () =>
        {
            _canClose = true;
            DialogResult = true;
            Close();
        };
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Application.Current.Shutdown();
    }

    private void LockoutWindow_KeyDown(object sender, KeyEventArgs e)
    {
        // Intercept Alt+F4 or escape and exit application
        if (e.Key == Key.System && e.SystemKey == Key.F4)
        {
            Application.Current.Shutdown();
        }
        else if (e.Key == Key.Escape)
        {
            Application.Current.Shutdown();
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!_canClose)
        {
            Application.Current.Shutdown();
        }
        base.OnClosing(e);
    }
}
