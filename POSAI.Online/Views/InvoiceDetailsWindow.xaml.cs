using System;
using System.Collections.Generic;
using System.Windows;
using POSAI.Core.Domain;

namespace POSAI.App.Views;

public partial class InvoiceDetailsWindow : Window
{
    public InvoiceDetailsWindow(Invoice invoice, IEnumerable<InvoiceItem> items)
    {
        InitializeComponent();
        
        TxtInvoiceNo.Text = invoice.InvoiceNo;
        TxtDate.Text = invoice.InvoiceDate.ToString("yyyy-MM-dd HH:mm:ss");
        TxtCustomer.Text = string.IsNullOrEmpty(invoice.CustomerName) 
            ? "Walk-in" 
            : $"{invoice.CustomerName} ({invoice.CustomerPhone ?? "N/A"})";
        TxtPaymentMethod.Text = invoice.PaymentMethod.ToString();
        TxtPaymentStatus.Text = invoice.PaymentStatus.ToString();

        if (!string.IsNullOrWhiteSpace(invoice.FbrInvoiceNumber))
        {
            TxtFbrInvoiceNo.Text = $"FBR Inv #{invoice.FbrInvoiceNumber}";
            PillFbrBadge.Visibility = Visibility.Visible;
        }
        else
        {
            PillFbrBadge.Visibility = Visibility.Collapsed;
        }
        
        TxtGrandTotal.Text = $"Rs. {invoice.GrandTotal:N2}";
        TxtNotes.Text = string.IsNullOrEmpty(invoice.Notes) ? string.Empty : $"Notes: {invoice.Notes}";
        
        GridItems.ItemsSource = items;
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
