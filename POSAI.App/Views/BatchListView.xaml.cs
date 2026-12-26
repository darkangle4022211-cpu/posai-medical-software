using System.Windows.Controls;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class BatchListView : UserControl
{
    public BatchListView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is BatchListViewModel vm) await vm.InitializeAsync();
        };
    }
}
