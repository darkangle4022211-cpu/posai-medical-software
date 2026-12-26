using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using POSAI.App.ViewModels;
using POSAI.Core.DTOs;

namespace POSAI.App.Views;

public partial class BillingCounterView : UserControl
{
    public BillingCounterView()
    {
        InitializeComponent();
        Loaded += (_, _) => BarcodeTextBox.Focus();
    }

    private void BarcodeTextBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (DataContext is not BillingCounterViewModel vm) return;
            if (vm.IsSearchPopupOpen && SearchGrid.Items.Count > 0)
            {
                var selected = SearchGrid.SelectedItem as MedicineSearchResult;
                if (selected != null)
                {
                    vm.AddSearchResultCommand.Execute(selected);
                    e.Handled = true;
                    return;
                }
            }
            if (vm.ScanBarcodeCommand.CanExecute(null))
                vm.ScanBarcodeCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            if (SearchPopup.IsOpen && SearchGrid.Items.Count > 0)
            {
                if (SearchGrid.SelectedIndex < SearchGrid.Items.Count - 1)
                {
                    SearchGrid.SelectedIndex++;
                    SearchGrid.ScrollIntoView(SearchGrid.SelectedItem);
                }
                else if (SearchGrid.SelectedIndex == -1)
                {
                    SearchGrid.SelectedIndex = 0;
                    SearchGrid.ScrollIntoView(SearchGrid.SelectedItem);
                }
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Up)
        {
            if (SearchPopup.IsOpen && SearchGrid.Items.Count > 0)
            {
                if (SearchGrid.SelectedIndex > 0)
                {
                    SearchGrid.SelectedIndex--;
                    SearchGrid.ScrollIntoView(SearchGrid.SelectedItem);
                }
                e.Handled = true;
            }
        }
    }

    private void SearchInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (DataContext is not BillingCounterViewModel vm) return;
        if (sender is TextBox tb)
            vm.SearchMedicineCommand.Execute(tb.Text);
    }

    private void SearchGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is not BillingCounterViewModel vm) return;
        if (sender is DataGrid dg && dg.SelectedItem is MedicineSearchResult r)
            vm.AddSearchResultCommand.Execute(r);
    }

    private void SearchGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (DataContext is not BillingCounterViewModel vm) return;
            if (SearchGrid.SelectedItem is MedicineSearchResult r)
            {
                vm.AddSearchResultCommand.Execute(r);
                SearchPopup.StaysOpen = false;
                BarcodeTextBox.Focus();
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Escape)
        {
            SearchPopup.StaysOpen = false;
            BarcodeTextBox.Focus();
            if (DataContext is not BillingCounterViewModel vm) return;
            vm.IsSearchPopupOpen = false;
            e.Handled = true;
        }
        else if (e.Key == Key.Up && SearchGrid.SelectedIndex == 0)
        {
            // Return focus to barcode text box when pressing Up on the first item
            SearchPopup.StaysOpen = false;
            BarcodeTextBox.Focus();
            e.Handled = true;
        }
    }

    private void SuppliersGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is DataGrid grid && grid.SelectedItem is not null)
        {
            grid.ScrollIntoView(grid.SelectedItem);
        }
    }

    private async void LoadDraftButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn) return;
        
        if (DataContext is not BillingCounterViewModel vm)
        {
            MessageBox.Show("DataContext is not BillingCounterViewModel");
            return;
        }

        if (btn.Tag is null)
        {
            vm.StatusBanner = "Error: Button Tag is null!";
            return;
        }

        if (btn.Tag is not POSAI.Data.Services.DraftInvoiceDto draft)
        {
            vm.StatusBanner = $"Error: Button Tag is type {btn.Tag.GetType().FullName}, not DraftInvoiceDto";
            return;
        }

        vm.StatusBanner = $"Loading draft: {draft.InvoiceNo}...";
        try
        {
            await vm.MissingFeatures.LoadDraftAsync(draft);
        }
        catch (Exception ex)
        {
            vm.StatusBanner = $"Exception calling LoadDraftAsync: {ex.Message}";
        }
    }
}
