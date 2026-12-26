using System.Collections.Generic;
using System.Windows;
using POSAI.Data.Repositories;

namespace POSAI.App.Views;

/// <summary>
/// Interaction logic for ReturnDetailsWindow.xaml
/// </summary>
public partial class ReturnDetailsWindow : Window
{
    public ReturnDetailsWindow(ReturnSummaryItem summary, IReadOnlyList<ReturnItemDetail> items)
    {
        InitializeComponent();

        TxtReturnNo.Text = summary.ReturnNo;
        TxtDate.Text = summary.ReturnDate.ToString("yyyy-MM-dd HH:mm:ss");
        TxtInvoiceNo.Text = summary.InvoiceNo;
        TxtCustomer.Text = string.IsNullOrWhiteSpace(summary.CustomerName) ? "Walk-in Customer" : summary.CustomerName;
        TxtRefund.Text = $"Rs. {summary.RefundAmount:N2}";
        TxtNotes.Text = string.IsNullOrWhiteSpace(summary.Notes) ? "None" : summary.Notes;

        GridItems.ItemsSource = items;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
