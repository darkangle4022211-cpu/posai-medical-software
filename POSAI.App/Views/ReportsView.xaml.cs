using System.Windows.Controls;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class ReportsView : UserControl
{
    public ReportsView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is ReportsViewModel vm) await vm.InitializeAsync();
        };
    }
}
