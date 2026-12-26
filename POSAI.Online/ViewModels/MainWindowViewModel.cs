using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.Domain;

namespace POSAI.App.ViewModels;

/// <summary>
/// Shell view model. Owns the sidebar nav and the currently active child VM.
/// Each nav item holds a lazily-built child VM (so opening the Stock view
/// doesn't construct it until first click). Top-level status bar data
/// (cashier, store name, last backup) lives here too.
/// </summary>
public partial class MainWindowViewModel : ViewModelBase
{
    private readonly IServiceProvider _services;

    [ObservableProperty] private ViewModelBase? _currentView;
    [ObservableProperty] private string _activeNavKey = "billing";
    [ObservableProperty] private string _storeName = "POSAI Pharmacy";
    [ObservableProperty] private string _lastBackupText = "No backup yet";
    [ObservableProperty] private string _currentTime = string.Empty;
    [ObservableProperty] private User? _currentUser;
    [ObservableProperty] private string _cashierText = string.Empty;

    public ObservableCollection<NavItem> NavItems { get; } = new();
    public ObservableCollection<NavGroup> NavGroups { get; } = new();

    public MainWindowViewModel(IServiceProvider services)
    {
        _services = services;
        
        var scanner = _services.GetService(typeof(POSAI.Services.Scanner.IMobileScannerService)) as POSAI.Services.Scanner.IMobileScannerService;
        if (scanner != null)
        {
            scanner.ScanReceived += OnGlobalScanReceived;
        }
    }

    private void OnGlobalScanReceived(object? sender, POSAI.Services.Scanner.MobileScanEventArgs e)
    {
        if (System.Windows.Application.Current == null)
        {
            HandleGlobalScan(e);
        }
        else
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                HandleGlobalScan(e);
            });
        }
    }

    private void HandleGlobalScan(POSAI.Services.Scanner.MobileScanEventArgs e)
    {
        string currentUser = CurrentUser?.Username ?? string.Empty;
        string currentRole = CurrentUser?.UserRole ?? string.Empty;
        string currentManager = currentRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(CurrentUser?.CreatedBy)
            ? CurrentUser.CreatedBy
            : currentUser;

        if (!string.IsNullOrWhiteSpace(currentManager) && 
            !string.IsNullOrWhiteSpace(e.ManagerUsername) &&
            !e.ManagerUsername.Equals("Unknown", StringComparison.OrdinalIgnoreCase) && 
            !e.ManagerUsername.Equals("Admin", StringComparison.OrdinalIgnoreCase) && 
            !e.ManagerUsername.Equals(currentManager, StringComparison.OrdinalIgnoreCase) &&
            !e.ManagerUsername.Equals(currentUser, StringComparison.OrdinalIgnoreCase))
        {
            // Silently ignore scans explicitly targeted to a different manager/client
            return;
        }

        if (e.Destination.Equals("Assistant", StringComparison.OrdinalIgnoreCase))
        {
            if (ActiveNavKey != "ai")
            {
                Navigate("ai");
            }
            if (CurrentView is AiAssistantViewModel aiVm && aiVm.PendingAttachmentBytes != e.PayloadBytes)
            {
                aiVm.ProcessIncomingAssistantPayload(e.PayloadBytes);
            }
        }
        else
        {
            if (ActiveNavKey != "billing")
            {
                Navigate("billing");
                if (CurrentView is BillingCounterViewModel billVm)
                {
                    _ = billVm.ProcessIncomingCartPayloadAsync(e.PayloadBytes);
                }
            }
        }
    }

    public void InitializeSession(User user)
    {
        CurrentUser = user;
        CashierText = $"Cashier: {user.Username} ({user.UserRole})";

        var mongoDbContext = _services.GetService(typeof(POSAI.Online.Services.MongoDbContext)) as POSAI.Online.Services.MongoDbContext;
        mongoDbContext?.SetCurrentSessionUser(user);

        var scheduler = _services.GetService(typeof(POSAI.Services.Backup.IBackupScheduler)) as POSAI.Services.Backup.IBackupScheduler;
        if (scheduler != null)
        {
            string managerName = user.UserRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(user.CreatedBy)
                ? user.CreatedBy
                : user.Username;
            scheduler.CurrentManagerUsername = managerName;
        }

        NavItems.Clear();
        NavGroups.Clear();
        _cache.Clear();

        if (user.UserRole.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase))
        {
            var grpAdmin = new NavGroup("System & Admin", "\uE713");
            grpAdmin.Items.Add(new NavItem("users",          "Users",               "Ctrl+U", "\uE77B") { IsSelected = true });
            grpAdmin.Items.Add(new NavItem("cloud_licenses", "Cloud Subscriptions", "F12",    "\uE83B"));
            grpAdmin.Items.Add(new NavItem("ai",             "AI Assistant",        "F10",    "\uE9F0"));
            grpAdmin.Items.Add(new NavItem("support",        "Support & Help",      "Ctrl+H", "\uE897"));
            NavGroups.Add(grpAdmin);
            Navigate("users");
        }
        else if (user.UserRole.Equals("Manager", StringComparison.OrdinalIgnoreCase))
        {
            // 1. Billing & Sales
            var grpSales = new NavGroup("Billing & Sales", "\uE7BF");
            grpSales.Items.Add(new NavItem("billing",      "Billing",      "F1",     "\uE7BF") { IsSelected = true });
            grpSales.Items.Add(new NavItem("sales_record", "Sales Record", "Ctrl+S", "\uE8A5"));
            grpSales.Items.Add(new NavItem("returns",      "Returns",      "Ctrl+R", "\uE7B7"));
            grpSales.Items.Add(new NavItem("fbr_tax",      "FBR Tax Sheet", "Ctrl+T", "\uE8EF"));

            // 2. Stock & Inventory
            var grpStock = new NavGroup("Inventory", "\uE7C5");
            grpStock.Items.Add(new NavItem("stock",     "Stock",    "F6",     "\uE7C5"));
            grpStock.Items.Add(new NavItem("purchase",  "Purchase", "Ctrl+P", "\uE7BF"));
            grpStock.Items.Add(new NavItem("batches",   "Batches",  "F7",     "\uE7C3"));

            // 3. Parties & Directory
            var grpParties = new NavGroup("Parties", "\uE716");
            grpParties.Items.Add(new NavItem("customers", "Customers", "F8", "\uE716"));
            grpParties.Items.Add(new NavItem("suppliers", "Suppliers", "F9", "\uE7C8"));

            // 4. Reports & AI
            var grpReports = new NavGroup("Reports & AI", "\uE9F9");
            grpReports.Items.Add(new NavItem("reports", "Reports",      "F11", "\uE9F9"));
            grpReports.Items.Add(new NavItem("ai",      "AI Assistant", "F10", "\uE9F0"));

            // 5. System & Admin
            var grpSystem = new NavGroup("System & Admin", "\uE713");
            grpSystem.Items.Add(new NavItem("backup",  "Backup",         "F12",    "\uE895"));
            grpSystem.Items.Add(new NavItem("users",   "Users",          "Ctrl+U", "\uE77B"));
            grpSystem.Items.Add(new NavItem("support", "Support & Help", "Ctrl+H", "\uE897"));

            NavGroups.Add(grpSales);
            NavGroups.Add(grpStock);
            NavGroups.Add(grpParties);
            NavGroups.Add(grpReports);
            NavGroups.Add(grpSystem);

            foreach (var g in NavGroups)
                foreach (var item in g.Items)
                    NavItems.Add(item);

            Navigate("billing");
        }
        else // Employee
        {
            var grpSales = new NavGroup("Billing & Sales", "\uE7BF");
            grpSales.Items.Add(new NavItem("billing", "Billing", "F1", "\uE7BF") { IsSelected = true });
            grpSales.Items.Add(new NavItem("returns", "Returns", "Ctrl+R", "\uE7B7"));

            var grpStock = new NavGroup("Inventory", "\uE7C5");
            grpStock.Items.Add(new NavItem("stock",    "Stock",    "F6",     "\uE7C5"));
            grpStock.Items.Add(new NavItem("purchase", "Purchase", "Ctrl+P", "\uE7BF"));

            var grpReports = new NavGroup("Reports & AI", "\uE9F9");
            grpReports.Items.Add(new NavItem("ai", "AI Assistant", "F10", "\uE9F0"));

            var grpSystem = new NavGroup("System & Admin", "\uE713");
            grpSystem.Items.Add(new NavItem("support", "Support & Help", "Ctrl+H", "\uE897"));

            NavGroups.Add(grpSales);
            NavGroups.Add(grpStock);
            NavGroups.Add(grpReports);
            NavGroups.Add(grpSystem);

            foreach (var g in NavGroups)
                foreach (var item in g.Items)
                    NavItems.Add(item);

            Navigate("billing");
        }

        if (!user.Username.Equals("superadmin", StringComparison.OrdinalIgnoreCase))
        {
            _ = Task.Run(async () =>
            {
                var dataService = (POSAI.Data.Services.IPharmacyDataService)_services.GetService(typeof(POSAI.Data.Services.IPharmacyDataService))!;
                var licenseClient = (POSAI.Services.Security.SupabaseLicenseClient)_services.GetService(typeof(POSAI.Services.Security.SupabaseLicenseClient))!;
                
                int counter = 0;
                while (true)
                {
                    await Task.Delay(1000).ConfigureAwait(false);
                    try
                    {
                        var updatedUser = await dataService.GetUserAsync(user.Username).ConfigureAwait(false);
                        bool isLocked = false;
                        if (updatedUser == null || updatedUser.IsLocked == 1)
                        {
                            isLocked = true;
                        }
                        else if (updatedUser.UserRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(updatedUser.CreatedBy))
                        {
                            var creator = await dataService.GetUserAsync(updatedUser.CreatedBy).ConfigureAwait(false);
                            if (creator != null && creator.IsLocked == 1)
                            {
                                isLocked = true;
                            }
                        }

                        if (isLocked)
                        {
                            System.Windows.Application.Current.Dispatcher.Invoke(() =>
                            {
                                System.Windows.MessageBox.Show("Your session has been terminated because this account has been locked.", 
                                    "Account Locked", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Warning);
                                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.Environment.ProcessPath!) { UseShellExecute = true });
                                System.Windows.Application.Current.Shutdown();
                            });
                            break;
                        }
                        
                        // Check Supabase Cloud License every 60 seconds
                        counter++;
                        if (counter >= 60)
                        {
                            counter = 0;
                            bool isLicenseValid = await licenseClient.IsLicenseValidAsync().ConfigureAwait(false);
                            if (!isLicenseValid)
                            {
                                System.Windows.Application.Current.Dispatcher.Invoke(() =>
                                {
                                    System.Windows.MessageBox.Show("POSAI license has expired.", 
                                        "License Expired", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(System.Environment.ProcessPath!) { UseShellExecute = true });
                                    System.Windows.Application.Current.Shutdown();
                                });
                                break;
                            }
                        }
                    }
                    catch
                    {
                        // Ignore connection errors during background polling
                    }
                }
            });
        }
    }

    [RelayCommand]
    public void OpenSettings()
    {
        foreach (var grp in NavGroups)
        {
            grp.IsExpanded = true;
        }
        Navigate("backup");
    }

    [RelayCommand]
    public void Navigate(string key)
    {
        if (key == "settings") key = "backup";

        // Enforce role-based block on routing (shortcut navigation bypass protection)
        if (CurrentUser != null)
        {
            if (CurrentUser.UserRole.Equals("Employee", StringComparison.OrdinalIgnoreCase))
            {
                if (key != "billing" && key != "returns" && key != "stock" && key != "purchase" && key != "ai" && key != "support" && key != "backup")
                {
                    return;
                }
            }
            else if (CurrentUser.UserRole.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase))
            {
                if (key != "users" && key != "ai" && key != "cloud_licenses" && key != "support" && key != "backup")
                {
                    return;
                }
            }
        }

        ActiveNavKey = key;
        foreach (var item in NavItems)
        {
            item.IsSelected = (item.Key == key);
        }
        CurrentView = key switch
        {
            "billing"   => GetOrCreate<BillingCounterViewModel>(),
            "stock"     => GetOrCreate<StockListViewModel>(),
            "batches"   => GetOrCreate<BatchListViewModel>(),
            "customers" => GetOrCreate<CustomerListViewModel>(),
            "suppliers" => GetOrCreate<SupplierListViewModel>(),
            "purchase"  => GetOrCreate<PurchaseReceiptViewModel>(),
            "returns"   => GetOrCreate<ReturnViewModel>(),
            "sales_record" => GetOrCreate<SalesRecordViewModel>(),
            "reports"   => GetOrCreate<ReportsViewModel>(),
            "fbr_tax"   => GetOrCreate<FbrTaxSheetViewModel>(),
            "backup"    => GetOrCreate<BackupSettingsViewModel>(),
            "ai"        => GetOrCreate<AiAssistantViewModel>(),
            "users"     => GetOrCreate<UserManagementViewModel>(),
            "cloud_licenses" => GetOrCreate<CloudLicensesViewModel>(),
            "support"   => GetOrCreate<SupportViewModel>(),
            _           => CurrentView
        };
        
        // Auto-initialize / refresh ViewModels when navigated to
        if (CurrentView is CustomerListViewModel custVm)
        {
            _ = custVm.RefreshAsync();
        }
        else if (CurrentView is SupplierListViewModel suppVm)
        {
            _ = suppVm.RefreshAsync();
        }
        else if (CurrentView is CloudLicensesViewModel cloudVm)
        {
            _ = cloudVm.InitializeAsync();
        }
    }

    private readonly Dictionary<string, ViewModelBase> _cache = new();
    private T GetOrCreate<T>() where T : ViewModelBase
    {
        var key = typeof(T).FullName!;
        if (_cache.TryGetValue(key, out var existing)) return (T)existing;
        var vm = (T)ActivatorUtilitiesLite.Create(_services, typeof(T));
        _cache[key] = vm;
        return vm;
    }
}

/// <summary>One row in the sidebar nav.</summary>
public class NavItem : ObservableObject
{
    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public NavItem(string key, string label, string hotkey, string iconGlyph)
    {
        Key = key; Label = label; Hotkey = hotkey; IconGlyph = iconGlyph;
    }
    public string Key       { get; }
    public string Label     { get; }
    public string Hotkey    { get; }
    public string IconGlyph { get; }
}

/// <summary>Group category containing sub-nav items for accordion navigation.</summary>
public partial class NavGroup : ObservableObject
{
    private bool _isExpanded;
    public bool IsExpanded
    {
        get => _isExpanded;
        set => SetProperty(ref _isExpanded, value);
    }

    public string CategoryName { get; }
    public string CategoryIcon { get; }
    public ObservableCollection<NavItem> Items { get; } = new();

    public NavGroup(string categoryName, string categoryIcon)
    {
        CategoryName = categoryName;
        CategoryIcon = categoryIcon;
    }

    [RelayCommand]
    public void ToggleExpand()
    {
        IsExpanded = !IsExpanded;
    }
}

/// <summary>
/// Microsoft.Extensions.DependencyInjection's <c>ActivatorUtilities</c>
/// lives in <c>Microsoft.Extensions.DependencyInjection.Abstractions</c>;
/// to keep the .App csproj light, this is a tiny re-implementation that
/// pulls constructor arguments from the IServiceProvider.
/// </summary>
internal static class ActivatorUtilitiesLite
{
    public static object Create(IServiceProvider sp, Type type)
    {
        var ctor = type.GetConstructors().OrderByDescending(c => c.GetParameters().Length).First();
        var args = ctor.GetParameters()
            .Select(p => sp.GetService(p.ParameterType) ?? throw new InvalidOperationException(
                $"Service of type {p.ParameterType.FullName} is not registered."))
            .ToArray();
        return ctor.Invoke(args);
    }
}
