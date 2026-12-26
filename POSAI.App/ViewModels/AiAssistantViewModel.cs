using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Data.Repositories;

using POSAI.Services.Mistral;
using POSAI.Services.Settings;
using POSAI.Services.Scanner;

namespace POSAI.App.ViewModels;

public class ChatMessage
{
    public string Sender { get; set; } = string.Empty; // "User" or "AI"
    public string Content { get; set; } = string.Empty;
    public DateTime Timestamp { get; set; } = DateTime.Now;
    public bool IsUser => Sender == "User";
}

public partial class AiAssistantViewModel : ViewModelBase
{
    private const string AppKnowledgeBase = @"
[POSAI SYSTEM MANUAL & USER GUIDE]
- Keyboard Navigation: F1 (Billing), F2 (Hold Bill), F3 (Search Medicine), F4 (Pay & Checkout), F5 (Reprint), F6 (Stock Master). Escape (Clear Cart), Delete (Remove Item).
- Billing: Scan barcodes or search. Out-of-stock items show generic alternatives via Grok AI. Manually add custom items. Pay via Cash or Credit.
- Batches & Inventory: Follows FEFO (First Expiring, First Out). Near-Expiry alerts for 90 days. Low-Stock alerts when quantity drops below reorder level.
- Customers & Credit (Udhaar): Track outstanding balances. Credit sales automatically update customer ledger.
- Returns: Process sales returns via original Invoice Number, restocking directly into correct batches.
- Reports: Daily Summary, Top Items, Expiry Report.
- Settings: Manual Cloud Backup to Supabase, License Key verification.
";

    private readonly IInvoiceRepository _invoices;
    private readonly IStockMovementRepository _stock;
    private readonly ICustomerRepository _customers;
    private readonly IMedicineRepository _meds;
    private readonly ISupplierRepository _suppliers;
    private readonly IMistralClient _grok;
    private readonly IMistralClient _mistralOcr;
    private readonly ISettingsService _settings;
    private readonly IMobileScannerService _scanner;
    private readonly MainWindowViewModel _mainVm;

    [ObservableProperty]
    private string _userInput = string.Empty;

    [ObservableProperty]
    private byte[]? _pendingAttachmentBytes;

    public bool HasPendingAttachment => PendingAttachmentBytes != null;

    public ObservableCollection<ChatMessage> Messages { get; } = new();

    public AiAssistantViewModel(
        IInvoiceRepository invoices,
        IStockMovementRepository stock,
        ICustomerRepository customers,
        IMedicineRepository meds,
        ISupplierRepository suppliers,
        IMistralClient grok,
        IMistralClient mistralOcr,
        ISettingsService settings,
        IMobileScannerService scanner,
        MainWindowViewModel mainVm)
    {
        _invoices = invoices;
        _stock = stock;
        _customers = customers;
        _meds = meds;
        _suppliers = suppliers;
        _grok = grok;
        _mistralOcr = mistralOcr;
        _settings = settings;
        _scanner = scanner;
        _mainVm = mainVm;

        // Welcome greeting
        Messages.Add(new ChatMessage
        {
            Sender = "AI",
            Content = "Hello! I am your POSAI Business Assistant. I can help you monitor today's sales progress, inventory stock alerts, upcoming batches expiry, and outstanding customer debt.\n\nWhat would you like to know about your business today?"
        });

        _scanner.ScanReceived += OnScanReceived;
    }

    [RelayCommand]
    public async Task SendMessageAsync()
    {
        if (string.IsNullOrWhiteSpace(UserInput) || IsBusy)
            return;

        var userText = UserInput.Trim();
        UserInput = string.Empty;

        // 1. Add user message
        Messages.Add(new ChatMessage { Sender = "User", Content = userText });

        IsBusy = true;
        try
        {
            // 2. Fetch live data summaries
            var salesContext = await GetTodaySalesContextAsync();
            var stockContext = await GetLowStockContextAsync();
            var expiryContext = await GetNearExpiryContextAsync();
            var creditContext = await GetOutstandingCreditContextAsync();
            
            // Combine last 3 user messages to ensure we don't lose context for database lookup on follow-up questions like "Check again"
            var recentUserText = string.Join(" ", Messages
                .Where(m => m.IsUser)
                .TakeLast(3)
                .Select(m => m.Content));
            
            var dbContext = await GetDatabaseContextAsync(recentUserText);

            // 3. Construct system prompt
            var systemPrompt = new StringBuilder();
            systemPrompt.AppendLine("You are POSAI Business AI, a smart assistant for a pharmacy store. POSAI is a comprehensive software for billing, inventory management, customer tracking, and tax reporting.");
            systemPrompt.AppendLine(AppKnowledgeBase);
            systemPrompt.AppendLine("You have access to the live store status summaries and database query results below.");
            systemPrompt.AppendLine("Answer the user's questions about sales, stock, expiries, outstanding balances, customers, suppliers, medicines, or general business status using ONLY this data.");
            systemPrompt.AppendLine("Be friendly, professional, and clear. DO NOT use Markdown formatting (no stars, no asterisks, no hash tags, no markdown tables). Use plain text and simple spacing or newlines for formatting.");
            systemPrompt.AppendLine("Do not mention that you got the data from a system prompt or system context. Act as if you are connected directly to the database.");
            systemPrompt.AppendLine("CRITICAL RULE: Never output <think> tags or internal thoughts. Just output the final response.");
            systemPrompt.AppendLine();
            systemPrompt.AppendLine("[LIVE BUSINESS DATA SUMMARY]");
            systemPrompt.AppendLine(salesContext);
            systemPrompt.AppendLine(stockContext);
            systemPrompt.AppendLine(expiryContext);
            systemPrompt.AppendLine(creditContext);
            systemPrompt.AppendLine();
            systemPrompt.AppendLine("[DATABASE QUERY RESULTS (MATCHED RECORDS)]");
            systemPrompt.AppendLine(dbContext);

            // 4. Request Grok/Mistral completion (vision or chat)
            string response;
            if (PendingAttachmentBytes != null)
            {
                systemPrompt.AppendLine();
                systemPrompt.AppendLine("[VISION TASK]");
                systemPrompt.AppendLine("The user has uploaded an image of a prescription slip or medicine box.");
                systemPrompt.AppendLine("IMPORTANT VISION RULES:");
                systemPrompt.AppendLine("1. ONLY extract, read, and list the MEDICINES from the image.");
                systemPrompt.AppendLine("2. CRITICAL: Do NOT transcribe or read other irrelevant text like patient names, doctor names, hospital addresses, dates, signatures, or random numbers. Strict privacy compliance required.");
                systemPrompt.AppendLine($"3. Answer their specific request: '{userText}'.");
                
                response = await _mistralOcr.AnalyzeVisionImageAsync(PendingAttachmentBytes, "image/jpeg", systemPrompt.ToString());
                
                PendingAttachmentBytes = null;
                OnPropertyChanged(nameof(HasPendingAttachment));
            }
            else
            {
                var historyTuples = Messages
                    .Take(Messages.Count - 1)
                    .Where(m => !m.Content.StartsWith("Hello! I am your POSAI") && !m.Content.StartsWith("[System]:"))
                    .TakeLast(10)
                    .Select(m => (m.Sender, m.Content));

                response = await _grok.GetChatResponseAsync(systemPrompt.ToString(), userText, historyTuples);
            }

            // Strip out <think> tags if the model still generated them
            if (!string.IsNullOrWhiteSpace(response))
            {
                string cleanResponse = response;
                int thinkStart = cleanResponse.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
                while (thinkStart != -1)
                {
                    int thinkEnd = cleanResponse.IndexOf("</think>", thinkStart, StringComparison.OrdinalIgnoreCase);
                    if (thinkEnd != -1)
                    {
                        cleanResponse = cleanResponse.Remove(thinkStart, (thinkEnd + 8) - thinkStart).Trim();
                    }
                    else
                    {
                        // Malformed tag, just remove from <think> to end
                        cleanResponse = cleanResponse.Substring(0, thinkStart).Trim();
                    }
                    thinkStart = cleanResponse.IndexOf("<think>", StringComparison.OrdinalIgnoreCase);
                }

                // If stripping left us with nothing, the model probably got cut off or only outputted a thought block.
                // In that case, we should just show the raw response so the user isn't left with an empty bubble.
                if (!string.IsNullOrWhiteSpace(cleanResponse))
                {
                    response = cleanResponse;
                }
            }

            // 5. Add assistant response
            Messages.Add(new ChatMessage { Sender = "AI", Content = response });
        }
        catch (Exception ex)
        {
            Messages.Add(new ChatMessage
            {
                Sender = "AI",
                Content = $"Sorry, I encountered an error while retrieving database information: {ex.Message}"
            });
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task<string> GetDatabaseContextAsync(string userText)
    {
        var sb = new StringBuilder();
        var words = userText.Split(new[] { ' ', ',', '.', '?', '!', ';' }, StringSplitOptions.RemoveEmptyEntries);
        
        bool mentionsMedicine = userText.Contains("medicine", StringComparison.OrdinalIgnoreCase) ||
                                userText.Contains("stock", StringComparison.OrdinalIgnoreCase) ||
                                userText.Contains("qty", StringComparison.OrdinalIgnoreCase) ||
                                userText.Contains("expiry", StringComparison.OrdinalIgnoreCase) ||
                                userText.Contains("batch", StringComparison.OrdinalIgnoreCase);

        var matchedMeds = new List<MedicineSearchResult>();
        foreach (var word in words)
        {
            if (word.Length < 3) continue;
            if (new[] { "the", "and", "for", "what", "show", "list", "have", "with", "this", "that" }.Contains(word.ToLower())) continue;
            
            var list = await _meds.SearchWithStockAsync(word, 10).ConfigureAwait(true);
            foreach (var item in list)
            {
                if (!matchedMeds.Any(m => m.MedicineId == item.MedicineId))
                    matchedMeds.Add(item);
            }
        }

        if (matchedMeds.Count > 0)
        {
            sb.AppendLine("Matched Medicines in Database:");
            foreach (var m in matchedMeds)
            {
                sb.AppendLine($"- ID: {m.MedicineId}, Name: {m.Name}, Barcode: {m.Barcode ?? "N/A"}, Stock: {m.TotalOnHand} units, MRP: Rs. {m.MRP:F2}, Composition: {m.Composition ?? "N/A"}");
            }
            sb.AppendLine();
        }
        else if (mentionsMedicine)
        {
            var list = await _meds.SearchWithStockAsync(string.Empty, 30).ConfigureAwait(true);
            sb.AppendLine("Top Medicines in Database:");
            foreach (var m in list)
            {
                sb.AppendLine($"- Name: {m.Name}, Barcode: {m.Barcode ?? "N/A"}, Stock: {m.TotalOnHand} units, MRP: Rs. {m.MRP:F2}");
            }
            sb.AppendLine();
        }

        bool mentionsCustomer = userText.Contains("customer", StringComparison.OrdinalIgnoreCase) ||
                                userText.Contains("debt", StringComparison.OrdinalIgnoreCase) ||
                                userText.Contains("balance", StringComparison.OrdinalIgnoreCase) ||
                                userText.Contains("udhaar", StringComparison.OrdinalIgnoreCase);

        var matchedCustomers = new List<Customer>();
        foreach (var word in words)
        {
            if (word.Length < 3) continue;
            if (new[] { "the", "and", "for", "what", "show", "list", "have", "with", "this", "that" }.Contains(word.ToLower())) continue;
            
            var list = await _customers.SearchAsync(word, 10).ConfigureAwait(true);
            foreach (var c in list)
            {
                if (!matchedCustomers.Any(x => x.Id == c.Id))
                    matchedCustomers.Add(c);
            }
        }

        if (matchedCustomers.Count > 0)
        {
            sb.AppendLine("Matched Customers in Database:");
            foreach (var c in matchedCustomers)
            {
                sb.AppendLine($"- ID: {c.Id}, Name: {c.Name}, Phone: {c.Phone ?? "N/A"}, Outstanding Balance: Rs. {c.CurrentBalance:F2}");
            }
            sb.AppendLine();
        }
        else if (mentionsCustomer)
        {
            var list = await _customers.SearchAsync(string.Empty, 30).ConfigureAwait(true);
            sb.AppendLine("All Customers in Database:");
            foreach (var c in list)
            {
                sb.AppendLine($"- Name: {c.Name}, Phone: {c.Phone ?? "N/A"}, Outstanding Balance: Rs. {c.CurrentBalance:F2}");
            }
            sb.AppendLine();
        }

        bool mentionsSupplier = userText.Contains("supplier", StringComparison.OrdinalIgnoreCase) ||
                                userText.Contains("vendor", StringComparison.OrdinalIgnoreCase) ||
                                userText.Contains("purchase", StringComparison.OrdinalIgnoreCase);

        var matchedSuppliers = new List<Supplier>();
        foreach (var word in words)
        {
            if (word.Length < 3) continue;
            if (new[] { "the", "and", "for", "what", "show", "list", "have", "with", "this", "that" }.Contains(word.ToLower())) continue;
            
            var list = await _suppliers.SearchAsync(word, 10).ConfigureAwait(true);
            foreach (var s in list)
            {
                if (!matchedSuppliers.Any(x => x.Id == s.Id))
                    matchedSuppliers.Add(s);
            }
        }

        if (matchedSuppliers.Count > 0)
        {
            sb.AppendLine("Matched Suppliers in Database:");
            foreach (var s in matchedSuppliers)
            {
                sb.AppendLine($"- ID: {s.Id}, Name: {s.Name}, Contact Person: {s.ContactPerson ?? "N/A"}, Phone: {s.Phone ?? "N/A"}, Address: {s.Address ?? "N/A"}");
            }
            sb.AppendLine();
        }
        else if (mentionsSupplier)
        {
            var list = await _suppliers.SearchAsync(string.Empty, 30).ConfigureAwait(true);
            sb.AppendLine("All Suppliers in Database:");
            foreach (var s in list)
            {
                sb.AppendLine($"- Name: {s.Name}, Contact Person: {s.ContactPerson ?? "N/A"}, Phone: {s.Phone ?? "N/A"}");
            }
            sb.AppendLine();
        }

        bool mentionsInvoice = userText.Contains("invoice", StringComparison.OrdinalIgnoreCase) ||
                               userText.Contains("bill", StringComparison.OrdinalIgnoreCase) ||
                               userText.Contains("sale", StringComparison.OrdinalIgnoreCase);
        if (mentionsInvoice)
        {
            var todaysInvoices = await _invoices.GetInvoicesForDateAsync(DateTime.Today).ConfigureAwait(true);
            if (todaysInvoices.Count > 0)
            {
                sb.AppendLine("Recent Today's Invoices:");
                foreach (var inv in todaysInvoices.OrderByDescending(x => x.InvoiceDate).Take(10))
                {
                    sb.AppendLine($"- Inv No: {inv.InvoiceNo}, Time: {inv.InvoiceDate:HH:mm}, Total: Rs. {inv.GrandTotal:N2}, Method: {inv.PaymentMethod}");
                }
                sb.AppendLine();
            }
        }

        return sb.ToString();
    }

    private async Task<string> GetTodaySalesContextAsync()
    {
        try
        {
            var summaries = await _invoices.GetDailySummaryAsync(DateTime.Today, DateTime.Today);
            var today = summaries.FirstOrDefault();
            if (today == null)
            {
                return "Today's Sales Summary:\n- No invoices generated today. Sales Total: Rs. 0.00";
            }

            return $"Today's Sales Summary:\n" +
                   $"- Total Invoices: {today.InvoiceCount}\n" +
                   $"- Subtotal: Rs. {today.Subtotal:N2}\n" +
                   $"- Tax Collected: Rs. {today.TaxTotal:N2}\n" +
                   $"- Discounts Given: Rs. {today.DiscountTotal:N2}\n" +
                   $"- Grand Total: Rs. {today.GrandTotal:N2}\n" +
                   $"- Cash Volume: Rs. {today.CashTotal:N2}\n" +
                   $"- Credit (Udhaar) Volume: Rs. {today.CreditTotal:N2}";
        }
        catch
        {
            return "Today's Sales Summary: Unavailable due to query failure.";
        }
    }

    private async Task<string> GetLowStockContextAsync()
    {
        try
        {
            var anyMeds = await _meds.SearchWithStockAsync("", 1);
            if (anyMeds.Count == 0)
            {
                return "Inventory Stock Alerts:\n- The inventory is completely empty. No medicines exist in the database.";
            }

            var lowStock = await _stock.GetLowStockAsync();
            if (lowStock.Count == 0)
            {
                return "Inventory Stock Alerts:\n- All items are above reorder safety levels. No low stock alerts.";
            }

            var sb = new StringBuilder();
            sb.AppendLine($"Inventory Stock Alerts: {lowStock.Count} items are running low:");
            foreach (var item in lowStock.Take(10))
            {
                sb.AppendLine($"- {item.MedicineName}: Current Stock = {item.TotalOnHand} units (Reorder Safety Level = {item.ReorderLevel})");
            }
            if (lowStock.Count > 10)
            {
                sb.AppendLine($"- ... and {lowStock.Count - 10} other items.");
            }
            return sb.ToString();
        }
        catch
        {
            return "Inventory Stock Alerts: Unavailable.";
        }
    }

    private async Task<string> GetNearExpiryContextAsync()
    {
        try
        {
            var nearExpiry = await _stock.GetNearExpiryAsync(90);
            if (nearExpiry.Count == 0)
            {
                return "Near-Expiry Alerts:\n- No active batches are expiring within the next 90 days.";
            }

            var sb = new StringBuilder();
            sb.AppendLine($"Near-Expiry Alerts: {nearExpiry.Count} batches expiring within 90 days:");
            foreach (var b in nearExpiry.Take(10))
            {
                sb.AppendLine($"- {b.MedicineName} (Batch: {b.BatchNo}): Expiring on {b.ExpiryDate:yyyy-MM-dd} ({b.QuantityOnHand} units remaining)");
            }
            if (nearExpiry.Count > 10)
            {
                sb.AppendLine($"- ... and {nearExpiry.Count - 10} other batches.");
            }
            return sb.ToString();
        }
        catch
        {
            return "Near-Expiry Alerts: Unavailable.";
        }
    }

    private async Task<string> GetOutstandingCreditContextAsync()
    {
        try
        {
            var outstanding = await _customers.GetOutstandingAsync();
            var totalDebt = outstanding.Sum(o => o.CurrentBalance);
            if (outstanding.Count == 0 || totalDebt <= 0)
            {
                return "Outstanding Customer Credit (Udhaar):\n- No customers have outstanding balances.";
            }

            var sb = new StringBuilder();
            sb.AppendLine($"Outstanding Customer Credit (Udhaar): Total Debt = Rs. {totalDebt:N2} across {outstanding.Count} customers:");
            foreach (var o in outstanding.OrderByDescending(x => x.CurrentBalance).Take(10))
            {
                sb.AppendLine($"- {o.CustomerName}: Balance = Rs. {o.CurrentBalance:N2} (Last sale date: {(o.LastInvoiceDate?.ToString("yyyy-MM-dd") ?? "N/A")})");
            }
            if (outstanding.Count > 10)
            {
                sb.AppendLine($"- ... and {outstanding.Count - 10} other debtors.");
            }
            return sb.ToString();
        }
        catch
        {
            return "Outstanding Customer Credit (Udhaar): Unavailable.";
        }
    }

    private void OnScanReceived(object? sender, MobileScanEventArgs e)
    {
        if (!e.Destination.Equals("Assistant", StringComparison.OrdinalIgnoreCase))
            return;

        if (System.Windows.Application.Current == null)
        {
            ProcessIncomingAssistantPayload(e.PayloadBytes);
        }
        else
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                ProcessIncomingAssistantPayload(e.PayloadBytes);
            });
        }
    }

    public void ProcessIncomingAssistantPayload(byte[] payloadBytes)
    {
        if (payloadBytes == null || payloadBytes.Length == 0) return;

        PendingAttachmentBytes = payloadBytes;
        OnPropertyChanged(nameof(HasPendingAttachment));
        Messages.Add(new ChatMessage 
        { 
            Sender = "AI", 
            Content = "[System]: 📷 Mobile photo attached. Analyzing image..." 
        });
        UserInput = "Identify ONLY the medicine names and dosages in this image. Ignore all store headers, dates, and non-medicine text.";
        _ = SendMessageAsync();
    }
}








