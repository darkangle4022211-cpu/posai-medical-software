using System.Windows.Controls;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class SupportView : UserControl
{
    public SupportView()
    {
        InitializeComponent();
        Loaded += async (s, e) =>
        {
            if (DataContext is SupportViewModel vm)
            {
                await vm.InitializeAsync();
            }
        };
    }
}
