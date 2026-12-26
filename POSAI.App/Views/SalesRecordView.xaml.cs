using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using POSAI.App.ViewModels;
using POSAI.Core.Domain;

namespace POSAI.App.Views;

public partial class SalesRecordView : UserControl
{
    public SalesRecordView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is SalesRecordViewModel vm)
            {
                await vm.InitializeAsync();
            }
        };
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (DataContext is SalesRecordViewModel vm && vm.SearchInvoicesCommand.CanExecute(null))
        {
            vm.SearchInvoicesCommand.Execute(null);
        }
    }

    private async void InvoicesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is DataGrid grid && grid.SelectedItem is Invoice invoice)
        {
            if (DataContext is SalesRecordViewModel vm)
            {
                var items = await vm.GetInvoiceItemsAsync(invoice.Id);
                var detailsWindow = new InvoiceDetailsWindow(invoice, items)
                {
                    Owner = Window.GetWindow(this)
                };
                detailsWindow.ShowDialog();
            }
        }
    }
}
