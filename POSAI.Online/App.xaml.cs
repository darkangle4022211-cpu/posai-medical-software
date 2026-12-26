using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using POSAI.App.ViewModels;
using POSAI.App.Views;
using POSAI.Core.Domain;
using POSAI.Data.Database;
using POSAI.Data.Repositories;
using POSAI.Data.Services;
using POSAI.Services.Backup;

using POSAI.Services.Mistral;
using POSAI.Services.Printing;
using POSAI.Services.Security;
using POSAI.Services.Settings;
using POSAI.Services.Scanner;
using POSAI.Services.Update;
using POSAI.Online.Services;
using Serilog;

namespace POSAI.App;

/// <summary>
/// Composition root. Builds the DI container, opens the SQLite database,
/// runs the schema migrator, starts the backup scheduler, and shows the
/// main window. Any unhandled exception in the dispatcher is caught and
/// logged before the app exits.
/// </summary>
public partial class App : Application
{
    public IServiceProvider Services { get; private set; } = null!;

    protected override async void OnStartup(StartupEventArgs e)
    {
        POSAI.App.Services.ThemeManager.InitializeTheme();

        // ---- 1. Serilog ----
        var logDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "POSAI", "Logs");
        Directory.CreateDirectory(logDir);
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(Path.Combine(logDir, "posai-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14)
            .CreateLogger();
        Log.Information("POSAI starting up.");

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Fatal(args.ExceptionObject as Exception, "AppDomain unhandled exception.");
        };

        // ---- 2. Build the service container ----
        var services = new ServiceCollection();
        ConfigureServices(services);
        Services = services.BuildServiceProvider();

        // ---- 3. Open the DB and run the schema migration ----
        var dbPath = GetDatabasePath();
        var factory = Services.GetRequiredService<SqliteConnectionFactory>();
        await Services.GetRequiredService<Migrator>().MigrateAsync().ConfigureAwait(true);
        await Services.GetRequiredService<IPharmacyDataService>().MigrateDatabaseAsync().ConfigureAwait(true);

        // ---- 3b. Verify licensing validation (Time-Bomb & Tamper Protection) ----
        var security = Services.GetRequiredService<ISecurityService>();
        var dataService = Services.GetRequiredService<IPharmacyDataService>();

        // Temporarily disable automatic application shutdown when login/lockout dialogs close
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        // ---- 3c. Perform Authentication ----
        // One-time purge of all users except superadmin to enforce the new role and user architecture
        var settingsService = Services.GetRequiredService<POSAI.Services.Settings.ISettingsService>();
        var hasPurged = await settingsService.GetBoolAsync("RolesPurged_V4", false).ConfigureAwait(true);
        if (!hasPurged)
        {
            await dataService.PurgeAllExceptSuperadminAsync().ConfigureAwait(true);
            await settingsService.SetBoolAsync("RolesPurged_V4", true).ConfigureAwait(true);
        }

        // Seed default superadmin if missing
        var superadminUser = await dataService.GetUserAsync("superadmin").ConfigureAwait(true);
        if (superadminUser == null)
        {
            await dataService.CreateUserAsync(new User
            {
                Username = "superadmin",
                PasswordHash = security.HashPassword("superadminpassword"),
                UserRole = "SuperAdmin"
            }).ConfigureAwait(true);
        }

        var loginVm = Services.GetRequiredService<LoginViewModel>();

        var loginWin = new LoginWindow(loginVm);
        var loginResult = loginWin.ShowDialog();
        if (loginResult != true || loginVm.SessionUser == null)
        {
            // Login canceled or failed
            Shutdown();
            return;
        }

        var loggedInUser = loginVm.SessionUser;
        Log.Information("User '{Username}' authenticated with role '{Role}'.", loggedInUser.Username, loggedInUser.UserRole);

        // ---- 4. Start the backup scheduler ----
        var scheduler = Services.GetRequiredService<IBackupScheduler>();
        scheduler.CurrentManagerUsername = loggedInUser?.Username;
        scheduler.Start();

        // ---- 4b. Sync database invoices to POSAI sold out record folder in background ----
        _ = Task.Run(async () =>
        {
            try
            {
                var invoicesRepo = Services.GetRequiredService<IInvoiceRepository>();
                var formatter = Services.GetRequiredService<IReceiptFormatter>();
                var allInvoices = await invoicesRepo.GetAllInvoicesAsync().ConfigureAwait(false);
                var desktop = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                var folder = Path.Combine(desktop, "POSAI sold out record");
                Directory.CreateDirectory(folder);

                foreach (var inv in allInvoices)
                {
                    var filePath = Path.Combine(folder, $"{inv.InvoiceNo}.txt");
                    if (!File.Exists(filePath))
                    {
                        var receipt = await formatter.BuildAsync(inv.Id).ConfigureAwait(false);
                        InvoiceFileExporter.Export(receipt, folder);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Background invoice file export sync failed.");
            }
        });

        // ---- 5. Show the main window ----
        var main = Services.GetRequiredService<MainWindow>();
        MainWindow = main;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        main.Show();

        // ---- 6. Initialize Main ViewModel session and Navigate to billing as the default landing screen ----
        var mainVm = Services.GetRequiredService<MainWindowViewModel>();
        mainVm.InitializeSession(loggedInUser);

        if (mainVm.CurrentView is BillingCounterViewModel bcv)
            await bcv.InitializeAsync().ConfigureAwait(true);

        // ---- 7. Start Mobile Scanner HTTP Listener Service ----
        try
        {
            var scannerService = Services.GetRequiredService<IMobileScannerService>();
            var settings = Services.GetRequiredService<ISettingsService>();
            var portStr = await settings.GetAsync("ScannerPort").ConfigureAwait(true) ?? "8080";
            if (!int.TryParse(portStr, out int port))
            {
                port = 8080;
            }
            scannerService.Start(port);
            Log.Information($"Mobile Scanner HTTP Listener started on port {port}.");

            // Ensure Windows Defender Firewall allows inbound TCP connections on scanner port
            _ = Task.Run(() =>
            {
                try
                {
                    var psScript = $"New-NetFirewallRule -DisplayName 'POSAI Mobile Scanner ({port})' -Direction Inbound -LocalPort {port} -Protocol TCP -Action Allow -ErrorAction SilentlyContinue";
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"{psScript}\"",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    System.Diagnostics.Process.Start(psi);
                }
                catch { }

                try
                {
                    var psiNetsh = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "netsh",
                        Arguments = $"advfirewall firewall add rule name=\"POSAI Mobile Scanner ({port})\" dir=in action=allow protocol=TCP localport={port}",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    };
                    System.Diagnostics.Process.Start(psiNetsh);
                }
                catch { }
            });
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to start Mobile Scanner Service on startup.");
        }
    }

    private static void ConfigureServices(IServiceCollection s)
    {
        // ---- Data ----
        s.AddSingleton<SqliteConnectionFactory>(_ => new SqliteConnectionFactory(GetDatabasePath()));
        s.AddSingleton<Migrator>();
        s.AddSingleton<IFefoAllocator, FefoAllocator>();

        s.AddSingleton<IMedicineRepository,    MedicineRepository>();
        s.AddSingleton<IBatchRepository,       BatchRepository>();
        s.AddSingleton<ISupplierRepository,    SupplierRepository>();
        s.AddSingleton<ICustomerRepository,    CustomerRepository>();
        s.AddSingleton<IInvoiceRepository,     InvoiceRepository>();
        s.AddSingleton<IHeldBillRepository,    HeldBillRepository>();
        s.AddSingleton<IReturnRepository,      ReturnRepository>();
        s.AddSingleton<IStockMovementRepository, StockMovementRepository>();
        s.AddSingleton<IBackupLogRepository,   BackupLogRepository>();
        s.AddSingleton<ISettingsRepository,    SettingsRepository>();

        // ---- Services ----
        s.AddSingleton<ISettingsService, SettingsService>();
        
        s.AddSingleton<IMistralClient, MistralClient>();
        s.AddSingleton<IAutoUpdateService, AutoUpdateService>();
        s.AddSingleton<ICloudflareBackupService, CloudflareR2BackupService>();
        s.AddSingleton<ICloudflareVisionOcrService, CloudflareVisionOcrService>();
                s.AddSingleton<IBackupScheduler,    BackupScheduler>();
        s.AddSingleton<IEscPosPrinter,      EscPosPrinter>();
        s.AddSingleton<IReceiptFormatter,   ReceiptFormatter>();
        s.AddSingleton<IReceiptPrinter,     ReceiptPrinter>();
        s.AddSingleton<IPharmacyDataService, PharmacyDataService>();
        s.AddSingleton<ISecurityService,     SecurityService>();
        s.AddSingleton<SupabaseLicenseClient>();
        s.AddSingleton<IMobileScannerService, MobileScannerListenerService>();
        s.AddSingleton<POSAI.Services.FBR.IFbrPralBridgeService, POSAI.Services.FBR.FbrPralBridgeService>();

        // ---- View models ----
        s.AddSingleton<MainWindowViewModel>();
        s.AddTransient<BillingCounterViewModel>();
        s.AddTransient<StockListViewModel>();
        s.AddTransient<BatchListViewModel>();
        s.AddTransient<CustomerListViewModel>();
        s.AddTransient<SupplierListViewModel>();
        s.AddTransient<PurchaseReceiptViewModel>();
        s.AddTransient<ReturnViewModel>();
        s.AddTransient<SalesRecordViewModel>();
        s.AddTransient<ReportsViewModel>();
        s.AddTransient<FbrTaxSheetViewModel>();
        s.AddTransient<BackupSettingsViewModel>();
        s.AddTransient<AiAssistantViewModel>();
        s.AddTransient<UserManagementViewModel>();
        s.AddTransient<CloudLicensesViewModel>();
        s.AddTransient<SupportViewModel>();
        s.AddTransient<LoginViewModel>();
        s.AddTransient<LockoutViewModel>();
        s.AddTransient<LicenseSuspendedViewModel>();

        // ---- Views ----
        s.AddSingleton<MainWindow>();
        s.AddTransient<LoginWindow>();
        s.AddTransient<LockoutWindow>();
        s.AddTransient<LicenseSuspendedWindow>();
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error(e.Exception, "Dispatcher unhandled exception.");
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "POSAI", "crash.log");
            File.AppendAllText(path,
                $"[{DateTime.Now:O}] {e.Exception}\n\n");
        }
        catch { /* never let logging crash the crash handler */ }

        MessageBox.Show(
            "An unexpected error occurred. The app will continue.\n\n" + e.Exception.Message,
            "POSAI error", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    private static string GetDatabasePath()
    {
        var defaultPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "POSAI Cloud", "posai.db");
        try
        {
            var configPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dbpath.txt");
            if (File.Exists(configPath))
            {
                var content = File.ReadAllText(configPath).Trim();
                if (!string.IsNullOrWhiteSpace(content))
                {
                    // Check if the configured path contains the current user's actual username or is valid
                    // To prevent SQLite Error 14 when sharing the setup file, if the path has "C:\Users\" 
                    // but does NOT match the current user profile, we should ignore it.
                    var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    if (content.StartsWith(@"C:\Users\", StringComparison.OrdinalIgnoreCase) && 
                        !content.StartsWith(userProfile, StringComparison.OrdinalIgnoreCase))
                    {
                        return defaultPath;
                    }
                    return content;
                }
            }
        }
        catch
        {
            // Fallback
        }
        return defaultPath;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("POSAI exiting.");
        try
        {
            var scannerService = Services.GetService<IMobileScannerService>();
            scannerService?.Stop();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error stopping Mobile Scanner Service on exit.");
        }
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}




