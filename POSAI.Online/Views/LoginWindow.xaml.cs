using System.Windows;
using System.Windows.Input;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class LoginWindow : Window
{
    public LoginWindow(LoginViewModel viewModel)
    {
        InitializeComponent();
        DataContext = viewModel;

        try
        {
            var iconUri = new System.Uri("pack://application:,,,/Assets/posai_cloud_icon.png", System.UriKind.RelativeOrAbsolute);
            this.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(iconUri);
        }
        catch { }

        viewModel.RequestClose += () =>
        {
            DialogResult = true;
            Close();
        };
    }

    private void Header_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            DragMove();
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
