using System.Windows.Controls;
using POSAI.App.ViewModels;

namespace POSAI.App.Views;

public partial class PurchaseReceiptView : UserControl
{
    public PurchaseReceiptView()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            if (DataContext is PurchaseReceiptViewModel vm) await vm.InitializeAsync();
        };
    }

    private void OrderLowStock_Click(object sender, System.Windows.RoutedEventArgs e)
    {
        if (sender is Button btn && btn.DataContext is POSAI.Core.DTOs.LowStockRow row)
        {
            if (DataContext is PurchaseReceiptViewModel vm)
            {
                var med = System.Linq.Enumerable.FirstOrDefault(vm.Medicines, m => m.Id == row.MedicineId);
                if (med is not null)
                {
                    vm.Medicine = med;
                    vm.StatusMessage = $"Selected '{med.Name}' for restocking.";
                }
            }
        }
    }
}
