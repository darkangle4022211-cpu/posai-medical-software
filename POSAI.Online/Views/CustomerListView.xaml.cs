using System.Windows.Controls;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class CustomerListView : UserControl
{
    public CustomerListView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is CustomerListViewModel vm) await vm.InitializeAsync();
        };
    }

    private void DataGrid_RowEditEnding(object sender, DataGridRowEditEndingEventArgs e)
    {
        if (DataContext is not CustomerListViewModel vm) return;
        if (e.Row.Item is POSAI.Core.Domain.Customer c)
        {
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                if (vm.SaveCommand.CanExecute(c))
                    await vm.SaveCommand.ExecuteAsync(c);
            }), System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private void AmountPaid_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Enter)
        {
            if (DataContext is CustomerListViewModel vm)
            {
                _ = vm.SavePaymentAsync();
                e.Handled = true;
            }
        }
    }
}
