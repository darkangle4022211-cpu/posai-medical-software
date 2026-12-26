using System.Windows;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class LicenseSuspendedWindow : Window
{
    public LicenseSuspendedWindow(LicenseSuspendedViewModel vm)
    {
        InitializeComponent();
        DataContext = vm;
    }
}
