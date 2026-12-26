using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using POSAI.App.ViewModels;
using POSAI.Core.DTOs;

namespace POSAI.App.Views;

public partial class StockListView : UserControl
{
    public StockListView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is StockListViewModel vm) await vm.InitializeAsync();
        };
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (DataContext is StockListViewModel vm && vm.SearchCommand.CanExecute(null))
            vm.SearchCommand.Execute(null);
    }

    private void BatchesGrid_RowEditEnding(object sender, DataGridRowEditEndingEventArgs e)
    {
        if (DataContext is not StockListViewModel vm) return;
        if (e.Row.Item is POSAI.Core.Domain.Batch b)
        {
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                if (vm.SaveBatchCommand.CanExecute(b))
                    await vm.SaveBatchCommand.ExecuteAsync(b);
            }), System.Windows.Threading.DispatcherPriority.Background);
        }
    }

    private void StockGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (DataContext is not StockListViewModel vm) return;
        if (e.EditAction != DataGridEditAction.Commit) return;
        if (e.Row.Item is MedicineSearchResult med)
        {
            Dispatcher.BeginInvoke(new Action(async () =>
            {
                if (vm.UpdateStockCommand.CanExecute(med))
                    await vm.UpdateStockCommand.ExecuteAsync(med);
            }), System.Windows.Threading.DispatcherPriority.Background);
        }
    }
}
