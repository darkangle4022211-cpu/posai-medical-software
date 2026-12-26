using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using POSAI.App.ViewModels;
using POSAI.Data.Repositories;

namespace POSAI.App.Views;

public partial class ReturnView : UserControl
{
    public ReturnView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is ReturnViewModel vm) await vm.InitializeAsync();
        };
    }

    private void InvoiceNo_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (DataContext is ReturnViewModel vm && vm.LoadInvoiceCommand.CanExecute(null))
            vm.LoadInvoiceCommand.Execute(null);
    }

    private async void CommitReturnButton_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        Focus();
        if (DataContext is ReturnViewModel vm)
        {
            await vm.CommitAsync();
        }
    }

    private async void GridReturns_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Focus();
            if (DataContext is ReturnViewModel vm)
            {
                await vm.CommitAsync();
            }
        }
    }

    private async void TodayReturnsGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is DataGrid grid && grid.SelectedItem is ReturnSummaryItem summary)
        {
            if (DataContext is ReturnViewModel vm)
            {
                var items = await vm.GetReturnItemsAsync(summary.ReturnNo);
                var detailsWindow = new ReturnDetailsWindow(summary, items);
                detailsWindow.Owner = Window.GetWindow(this);
                detailsWindow.ShowDialog();
            }
        }
    }
}
