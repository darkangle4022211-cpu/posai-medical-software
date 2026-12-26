using System.Windows.Controls;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class SupplierListView : UserControl
{
    public SupplierListView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is SupplierListViewModel vm) await vm.InitializeAsync();
        };
    }

    private void DataGrid_RowEditEnding(object sender, DataGridRowEditEndingEventArgs e)
    {
        if (DataContext is not SupplierListViewModel vm) return;
        if (e.Row.Item is POSAI.Core.Domain.Supplier s)
        {
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                if (vm.SaveCommand.CanExecute(s))
                    await vm.SaveCommand.ExecuteAsync(s);
            }), System.Windows.Threading.DispatcherPriority.Background);
        }
    }
}
