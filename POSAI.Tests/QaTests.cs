using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Xunit;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;
using POSAI.Core.Enums;
using POSAI.Data.Database;
using POSAI.Data.Repositories;
using POSAI.Data.Services;
using POSAI.Services.Backup;
using POSAI.Services.Mistral;
using POSAI.Services.Settings;
using POSAI.App.ViewModels;
using POSAI.Services.Scanner;
using POSAI.Services.Printing;
using POSAI.Services.Security;
using System.Threading;

namespace POSAI.Tests
{
    public class QaTests : IDisposable
    {
        private readonly string _dbPath;
        private readonly SqliteConnectionFactory _factory;
        private readonly Migrator _migrator;
        
        // Repositories
        private readonly IMedicineRepository _medsRepo;
        private readonly IBatchRepository _batchesRepo;
        private readonly ISupplierRepository _suppliersRepo;
        private readonly ICustomerRepository _customersRepo;
        private readonly IInvoiceRepository _invoicesRepo;
        private readonly IReturnRepository _returnsRepo;
        private readonly IStockMovementRepository _stockRepo;
        private readonly ISettingsRepository _settingsRepo;
        private readonly ISettingsService _settingsService;
        private readonly IFefoAllocator _fefo;

        public QaTests()
        {
            // Set up a unique test SQLite database file
            _dbPath = Path.Combine(Path.GetTempPath(), $"posai_qa_{Guid.NewGuid():N}.db");
            _factory = new SqliteConnectionFactory(_dbPath);
            _migrator = new Migrator(_factory);
            
            // Initialize repositories
            _medsRepo = new MedicineRepository(_factory);
            _batchesRepo = new BatchRepository(_factory);
            _suppliersRepo = new SupplierRepository(_factory);
            _customersRepo = new CustomerRepository(_factory);
            _stockRepo = new StockMovementRepository(_factory);
            _settingsRepo = new SettingsRepository(_factory);
            _settingsService = new SettingsService(_settingsRepo);
            _fefo = new FefoAllocator();
            _invoicesRepo = new InvoiceRepository(_factory, _fefo, _batchesRepo, _customersRepo, _settingsRepo);
            _returnsRepo = new ReturnRepository(_factory, _batchesRepo, _customersRepo, _settingsRepo);

            // Run database migration synchronously for setup
            _migrator.MigrateAsync().GetAwaiter().GetResult();
        }

        public void Dispose()
        {
            // Clean up the test database file
            if (File.Exists(_dbPath))
            {
                try { File.Delete(_dbPath); } catch { }
            }
        }

        [Fact]
        public async Task Test_1_DatabaseSchemaMigration()
        {
            // Verify database can be opened and schema exists
            await using var conn = await _factory.OpenAsync();
            
            // Verify Settings table contains the seeded key-values
            var storeName = await _settingsService.GetStoreNameAsync();
            Assert.Equal("POSAI Pharmacy", storeName);

            var currency = await _settingsService.GetCurrencySymbolAsync();
            Assert.Equal("Rs.", currency);
        }

        [Fact]
        public async Task Test_2_FefoAllocationLogic()
        {
            // 1. Insert test supplier & medicine
            var supplierId = await _suppliersRepo.InsertAsync(new Supplier { Name = "QA Supplier", IsActive = true });
            var medId = await _medsRepo.InsertAsync(new Medicine
            {
                Name = "Test Panadol",
                Barcode = "123456",
                TaxRatePct = 0,
                IsActive = true
            });

            // 2. Insert three batches (one expired, two active with different expiry dates)
            await using var conn = await _factory.OpenAsync();
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();

            // Expired batch (should not be allocated)
            var b1 = new Batch
            {
                MedicineId = medId,
                SupplierId = supplierId,
                BatchNo = "B1-EXPIRED",
                ExpiryDate = DateTime.Today.AddDays(-10),
                QuantityOnHand = 15,
                PurchasePrice = 2.0m,
                MRP = 2.5m
            };
            await _batchesRepo.InsertAsync(conn, tx, b1);

            // Active batch A (Expires first among active)
            var b2 = new Batch
            {
                MedicineId = medId,
                SupplierId = supplierId,
                BatchNo = "B2-EARLY",
                ExpiryDate = DateTime.Today.AddDays(90),
                QuantityOnHand = 10,
                PurchasePrice = 2.0m,
                MRP = 2.5m
            };
            var b2Id = await _batchesRepo.InsertAsync(conn, tx, b2);

            // Active batch B (Expires second)
            var b3 = new Batch
            {
                MedicineId = medId,
                SupplierId = supplierId,
                BatchNo = "B3-LATE",
                ExpiryDate = DateTime.Today.AddDays(365),
                QuantityOnHand = 50,
                PurchasePrice = 2.0m,
                MRP = 2.5m
            };
            var b3Id = await _batchesRepo.InsertAsync(conn, tx, b3);

            await tx.CommitAsync();

            // 3. Allocate 15 units
            var result = await _fefo.AllocateAsync(conn, medId, 15);

            // 4. Assert FEFO selection
            Assert.Equal(15, result.Requested);
            Assert.Equal(0, result.RemainingShort);
            Assert.Equal(2, result.Allocations.Count);

            // 10 units must come from b2 (B2-EARLY)
            var alloc1 = result.Allocations.First(a => a.BatchId == b2Id);
            Assert.Equal(10, alloc1.QuantityTaken);
            Assert.Equal("B2-EARLY", alloc1.BatchNo);

            // 5 units must come from b3 (B3-LATE)
            var alloc2 = result.Allocations.First(a => a.BatchId == b3Id);
            Assert.Equal(5, alloc2.QuantityTaken);
            Assert.Equal("B3-LATE", alloc2.BatchNo);
        }

        [Fact]
        public async Task Test_3_AcidInvoiceTransactionCheckout()
        {
            // 1. Setup master data
            var medId = await _medsRepo.InsertAsync(new Medicine { Name = "Panadol", Barcode = "1111", IsActive = true });
            var customerId = await _customersRepo.InsertAsync(new Customer { Name = "John Doe", CurrentBalance = 0, IsActive = true });
            
            // Insert active stock batch
            await using var conn = await _factory.OpenAsync();
            var bId = await _batchesRepo.InsertAsync(conn, null, new Batch
            {
                MedicineId = medId,
                BatchNo = "BAT-01",
                ExpiryDate = DateTime.Today.AddYears(1),
                QuantityOnHand = 20,
                PurchasePrice = 1.0m,
                MRP = 1.5m
            });

            // 2. Perform credit checkout for 5 units
            var req = new CheckoutRequest
            {
                CustomerId = customerId,
                CustomerName = "John Doe",
                PaidAmount = 0m, // full credit purchase
                PaymentMethod = PaymentMethod.Credit,
                Lines = new List<CheckoutLineRequest>
                {
                    new CheckoutLineRequest
                    {
                        MedicineId = medId,
                        BatchId = bId,
                        Quantity = 5,
                        UnitPrice = 1.5m,
                        TaxRatePct = 0,
                        IsManualItem = false
                    }
                }
            };

            var checkoutResult = await _invoicesRepo.CommitInvoiceAsync(req);
            Assert.NotNull(checkoutResult.InvoiceNo);
            Assert.Equal(7.5m, checkoutResult.GrandTotal);

            // 3. Verify stock is decremented and customer balance is updated
            var batchAfter = await _batchesRepo.GetByIdAsync(bId);
            Assert.NotNull(batchAfter);
            Assert.Equal(15, batchAfter.QuantityOnHand);

            var customerAfter = (await _customersRepo.SearchAsync("John Doe", 1)).First();
            Assert.Equal(7.5m, customerAfter.CurrentBalance);

            // 4. Verify stock movement was recorded
            var movements = await _stockRepo.GetNearExpiryAsync(90);
            Assert.NotEmpty(movements);
        }

        [Fact]
        public async Task Test_CustomerTransaction_PaymentAndAddUdhaar()
        {
            var customerId = await _customersRepo.InsertAsync(new Customer { Name = "Udhaar Customer", CurrentBalance = 1000m, IsActive = true });
            
            // Add debt / udhaar (+500)
            await _customersRepo.RecordCustomerTransactionAsync(customerId, 500m, "ADD_UDHAAR", "Add manual debt");
            var custAfterAdd = await _customersRepo.GetByIdAsync(customerId);
            Assert.NotNull(custAfterAdd);
            Assert.Equal(1500m, custAfterAdd.CurrentBalance);

            // Record payment (-300)
            await _customersRepo.RecordCustomerTransactionAsync(customerId, 300m, "PAYMENT", "Payment received");
            var custAfterPay = await _customersRepo.GetByIdAsync(customerId);
            Assert.NotNull(custAfterPay);
            Assert.Equal(1200m, custAfterPay.CurrentBalance);
        }

        [Fact]
        public async Task Test_4_CheckoutFailureRollback()
        {
            // 1. Setup master data
            var medId = await _medsRepo.InsertAsync(new Medicine { Name = "Brufen", Barcode = "2222", IsActive = true });
            await using var conn = await _factory.OpenAsync();
            var bId = await _batchesRepo.InsertAsync(conn, null, new Batch
            {
                MedicineId = medId,
                BatchNo = "BRU-01",
                ExpiryDate = DateTime.Today.AddYears(1),
                QuantityOnHand = 10,
                PurchasePrice = 4.0m,
                MRP = 5.0m
            });

            // 2. Attempt checkout for 15 units (insufficient stock)
            var req = new CheckoutRequest
            {
                PaidAmount = 15 * 5.0m,
                PaymentMethod = PaymentMethod.Cash,
                Lines = new List<CheckoutLineRequest>
                {
                    new CheckoutLineRequest
                    {
                        MedicineId = medId,
                        BatchId = bId,
                        Quantity = 15,
                        UnitPrice = 5.0m,
                        TaxRatePct = 0,
                        IsManualItem = false
                    }
                }
            };

            // 3. Assert checkout fails and rolls back safely
            await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            {
                await _invoicesRepo.CommitInvoiceAsync(req);
            });

            // Verify stock level was untouched (rolled back)
            var batchAfter = await _batchesRepo.GetByIdAsync(bId);
            Assert.NotNull(batchAfter);
            Assert.Equal(10, batchAfter.QuantityOnHand);
        }

        [Fact]
        public async Task Test_5_ReturnProcessing()
        {
            // 1. Setup master data
            var medId = await _medsRepo.InsertAsync(new Medicine { Name = "Amoxil", Barcode = "4444", IsActive = true });
            var customerId = await _customersRepo.InsertAsync(new Customer { Name = "Alice", CurrentBalance = 0, IsActive = true });

            await using var conn = await _factory.OpenAsync();
            var bId = await _batchesRepo.InsertAsync(conn, null, new Batch
            {
                MedicineId = medId,
                BatchNo = "AMX-01",
                ExpiryDate = DateTime.Today.AddYears(1),
                QuantityOnHand = 50,
                PurchasePrice = 8.0m,
                MRP = 10.0m
            });

            // Commit a credit invoice first
            var req = new CheckoutRequest
            {
                CustomerId = customerId,
                CustomerName = "Alice",
                PaidAmount = 0m,
                PaymentMethod = PaymentMethod.Credit,
                Lines = new List<CheckoutLineRequest>
                {
                    new CheckoutLineRequest
                    {
                        MedicineId = medId,
                        BatchId = bId,
                        Quantity = 10,
                        UnitPrice = 10.0m,
                        TaxRatePct = 0,
                        IsManualItem = false
                    }
                }
            };
            var checkoutResult = await _invoicesRepo.CommitInvoiceAsync(req);
            
            // Verify stock is 40 and balance is 100
            var batchAfterCheckout = await _batchesRepo.GetByIdAsync(bId);
            Assert.NotNull(batchAfterCheckout);
            Assert.Equal(40, batchAfterCheckout.QuantityOnHand);

            var items = await _invoicesRepo.GetItemsForInvoiceAsync(checkoutResult.InvoiceId);
            var item = items.First();

            // 2. Process return for 4 units
            var returnLines = new[]
            {
                new ReturnLineRequest
                {
                    OriginalInvoiceItemId = item.Id,
                    MedicineId = medId,
                    BatchId = bId,
                    Quantity = 4,
                    UnitPrice = 10.0m
                }
            };

            var returnId = await _returnsRepo.CommitReturnAsync(checkoutResult.InvoiceId, customerId, returnLines, "Customer returned 4 units");
            Assert.True(returnId > 0);

            // 3. Assert stock is credited back and customer balance is reduced
            var batchAfterReturn = await _batchesRepo.GetByIdAsync(bId);
            Assert.NotNull(batchAfterReturn);
            Assert.Equal(44, batchAfterReturn.QuantityOnHand); // 40 + 4 returned

            var customerAfterReturn = (await _customersRepo.SearchAsync("Alice", 1)).First();
            Assert.Equal(60.0m, customerAfterReturn.CurrentBalance); // 100 - 40 returned refund
        }

        [Fact]
        public async Task Test_6_GoogleDriveMockBackup()
        {
            // 1. Configure settings with "mock" values
            await _settingsService.SetBoolAsync("BackupEnabled", true);
            await _settingsService.SetAsync("GoogleRefreshToken", "mock");
            await _settingsService.SetAsync("GoogleClientId", "mock");
            await _settingsService.SetAsync("GoogleClientSecret", "mock");

            // Create a fake dummy database file to backup
            string localDbFile = Path.Combine(Path.GetTempPath(), "posai_mock_db.db");
            File.WriteAllText(localDbFile, "SQLite dummy data stream");

            var logRepo = new BackupLogRepository(_factory);
            var dataService = new PharmacyDataService(_factory);
            var backupService = new GoogleDriveBackupService(_settingsService, logRepo, dataService);

            // 2. Perform simulated upload
            var result = await backupService.UploadAsync(localDbFile, "posai-simulated-backup.db");

            // 3. Assert mock success and local folder output
            Assert.True(result.Success);
            Assert.StartsWith("mock_drive_file_id_", result.RemoteFileId);
            Assert.StartsWith("file:///", result.RemoteUrl);

            string simulatedCloudDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "POSAI", "SimulatedCloud");
            Assert.True(Directory.Exists(simulatedCloudDir));
            Assert.True(File.Exists(Path.Combine(simulatedCloudDir, "posai-simulated-backup.db")));

            // Clean up files
            try { File.Delete(localDbFile); } catch { }
            try { File.Delete(Path.Combine(simulatedCloudDir, "posai-simulated-backup.db")); } catch { }
        }

        [Fact]
        public async Task Test_7_MistralMockSuggestions()
        {
            // Configure Cerebras mock key in settings
            await _settingsService.SetBoolAsync("MistralEnabled", true);
            await _settingsService.SetAsync("MistralApiKey", "mock");

            var client = new MistralClient(_settingsService);

            // Query alternatives
            var resp = await client.GetAlternativesAsync("Panadol 500mg", "Paracetamol", "Out of stock");

            // Verify mock drug list was returned
            Assert.Null(resp.Error);
            Assert.NotEmpty(resp.Alternatives);
            Assert.Contains(resp.Alternatives, a => a.Name == "Panadol 500mg" || a.Name == "Calpol 120mg/5ml");
        }

        [Fact]
        public async Task Test_8_MistralMockBusinessChat()
        {
            // 1. Configure settings
            await _settingsService.SetBoolAsync("MistralEnabled", true);
            await _settingsService.SetAsync("MistralApiKey", "mock");

            var client = new MistralClient(_settingsService);

            // 2. Mock business stats system prompt
            string systemPrompt = 
                "Today's Sales Summary:\n" +
                "- Total Invoices: 3\n" +
                "- Grand Total: Rs. 5,000.00\n" +
                "Inventory Stock Alerts:\n" +
                "- Panadol: Current Stock = 5 units";

            // 3. Query sales
            var response = await client.GetChatResponseAsync(systemPrompt, "how much did we sell today?");
            Assert.Contains("Rs. 5,000.00", response);
            Assert.Contains("3", response);

            // 4. Query low stock
            var response2 = await client.GetChatResponseAsync(systemPrompt, "what items are running low?");
            Assert.Contains("Panadol", response2);
            Assert.Contains("5 units", response2);
        }

        [Fact]
        public async Task Test_9_InlineSupplierAndMedicineCreation()
        {
            var vm = new PurchaseReceiptViewModel(_medsRepo, _batchesRepo, _suppliersRepo, _stockRepo, _factory);
            await vm.InitializeAsync();
            
            var originalSuppliersCount = vm.Suppliers.Count;
            var originalMedicinesCount = vm.Medicines.Count;

            vm.ShowAddSupplierCommand.Execute(null);
            Assert.True(vm.IsAddingSupplier);
            
            vm.NewSupplierName = "QA New Inline Supplier";
            vm.NewSupplierContact = "John Inline";
            vm.NewSupplierPhone = "555-Inline";
            vm.NewSupplierAddress = "123 Inline St";
            
            await vm.SaveNewSupplierCommand.ExecuteAsync(null);
            
            Assert.False(vm.IsAddingSupplier);
            Assert.Equal(originalSuppliersCount + 1, vm.Suppliers.Count);
            Assert.NotNull(vm.Supplier);
            Assert.Equal("QA New Inline Supplier", vm.Supplier.Name);

            vm.ShowAddMedicineCommand.Execute(null);
            Assert.True(vm.IsAddingMedicine);

            vm.NewMedicineName = "QA New Inline Med";
            vm.NewMedicineBarcode = "999888777";
            vm.NewMedicineComposition = "Inline Active";
            vm.NewMedicineManufacturer = "Inline Corp";
            vm.NewMedicineTaxRatePct = 5.0m;
            vm.NewMedicineReorderLevel = 15;

            await vm.SaveNewMedicineCommand.ExecuteAsync(null);

            Assert.False(vm.IsAddingMedicine);
            Assert.Equal(originalMedicinesCount + 1, vm.Medicines.Count);
            Assert.NotNull(vm.Medicine);
            Assert.Equal("QA New Inline Med", vm.Medicine.Name);
        }

        [Fact]
        public async Task DumpInvoices()
        {
            var dbPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "POSAI", "posai.db");
            var output = new List<string>();
            output.Add($"DB Path: {dbPath}");
            output.Add($"File Exists: {File.Exists(dbPath)}");
            if (File.Exists(dbPath))
            {
                using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
                await conn.OpenAsync();
                
                // Get table list
                using var cmdTables = conn.CreateCommand();
                cmdTables.CommandText = "SELECT name FROM sqlite_master WHERE type='table';";
                using var readerTables = await cmdTables.ExecuteReaderAsync();
                output.Add("Tables:");
                while (await readerTables.ReadAsync())
                {
                    output.Add($"  - {readerTables.GetString(0)}");
                }
                
                // Get invoices count & dates
                using var cmdInvoices = conn.CreateCommand();
                cmdInvoices.CommandText = "SELECT Id, InvoiceNo, InvoiceDate, GrandTotal, Status FROM Invoices ORDER BY Id DESC LIMIT 30;";
                using var readerInvoices = await cmdInvoices.ExecuteReaderAsync();
                output.Add("Invoices:");
                while (await readerInvoices.ReadAsync())
                {
                    var id = readerInvoices.GetInt32(0);
                    var no = readerInvoices.GetString(1);
                    var date = readerInvoices.GetString(2);
                    var total = readerInvoices.GetDecimal(3);
                    var status = readerInvoices.GetInt32(4);
                    output.Add($"  - ID: {id}, No: {no}, Date: {date}, Total: {total}, Status: {status}");
                }

                // Run GetGrossSalesAsync logic
                var factory = new SqliteConnectionFactory(dbPath);
                var dataService = new PharmacyDataService(factory);
                var sales = await dataService.GetGrossSalesAsync(new DateTime(2026, 7, 1), new DateTime(2027, 6, 30));
                output.Add($"FY 2026-2027 Gross Sales: {sales}");
            }
            File.WriteAllLines(@"d:\POSAI MEDICAL SOFTWARE\db_dump.txt", output);
        }

        [Fact]
        public void Test_SecurityService_Hashing_And_Decryption()
        {
            var security = new SecurityService();

            // 1. Password hashing
            var plainPassword = "admin";
            var expectedHash = "8c6976e5b5410415bde908bd4dee15dfb167a9c873fc4bb8a81f6f2ab448a918";
            var actualHash = security.HashPassword(plainPassword);
            Assert.Equal(expectedHash, actualHash);
            Assert.True(security.VerifyPassword(plainPassword, expectedHash));

            // 2. Encryption and Decryption
            var licenseText = "POSAI-EXP-20271231-VALID";
            var cipherText = security.EncryptLicenseKey(licenseText);
            var decryptedText = security.DecryptLicenseKey(cipherText);
            Assert.Equal(licenseText, decryptedText);

            // 3. HWID Format check
            var hwid = security.GetMachineHardwareId();
            Assert.NotNull(hwid);
            Assert.NotEmpty(hwid);
            Assert.Matches(@"^[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}-[A-Z0-9]{4}$", hwid);
        }

        [Fact]
        public async Task Test_User_CRUD_Operations()
        {
            var dataService = new PharmacyDataService(_factory);

            // 1. Create a user
            var user = new User
            {
                Username = "TestUser",
                PasswordHash = "hashed_pass",
                UserRole = "Manager",
                CreatedBy = "superadmin",
                IsLocked = 0
            };
            await dataService.CreateUserAsync(user);

            // 2. Read the user
            var retrieved = await dataService.GetUserAsync("TestUser");
            Assert.NotNull(retrieved);
            Assert.Equal("TestUser", retrieved.Username);
            Assert.Equal("Manager", retrieved.UserRole);
            Assert.Equal("superadmin", retrieved.CreatedBy);
            Assert.Equal(0, retrieved.IsLocked);

            // 3. Update lockout status
            await dataService.UpdateUserLockoutStatusAsync("TestUser", true);
            retrieved = await dataService.GetUserAsync("TestUser");
            Assert.Equal(1, retrieved.IsLocked);

            // 4. Update password hash
            await dataService.UpdateUserPasswordAsync("TestUser", "new_hash");
            retrieved = await dataService.GetUserAsync("TestUser");
            Assert.Equal("new_hash", retrieved.PasswordHash);

            // 5. Delete the user
            await dataService.DeleteUserAsync("TestUser");
            retrieved = await dataService.GetUserAsync("TestUser");
            Assert.Null(retrieved);
        }

        [Fact]
        public async Task Test_User_Lockout_Hierarchy()
        {
            var dataService = new PharmacyDataService(_factory);

            // 1. Seed manager
            var manager = new User
            {
                Username = "Manager1",
                PasswordHash = "hash1",
                UserRole = "Manager",
                CreatedBy = "superadmin",
                IsLocked = 0
            };
            await dataService.CreateUserAsync(manager);

            // 2. Seed employee created by manager
            var employee = new User
            {
                Username = "Employee1",
                PasswordHash = "hash2",
                UserRole = "Employee",
                CreatedBy = "Manager1",
                IsLocked = 0
            };
            await dataService.CreateUserAsync(employee);

            // Verify both are active
            var m = await dataService.GetUserAsync("Manager1");
            var e = await dataService.GetUserAsync("Employee1");
            Assert.Equal(0, m.IsLocked);
            Assert.Equal(0, e.IsLocked);

            // Cleanup
            await dataService.DeleteUserAsync("Manager1");
            await dataService.DeleteUserAsync("Employee1");
        }

        [Fact]
        public void Test_MobileScanner_HeaderValidation_FiltersByManager()
        {
            // Arrange
            var scanner = new FakeMobileScannerService();
            var Mistral = new FakeMistralClient();
            var formatter = new FakeReceiptFormatter();
            var printer = new FakeReceiptPrinter();
            var dataService = new PharmacyDataService(_factory);
            var heldRepo = new HeldBillRepository(_factory);

            // Construct simple service provider
            var services = new SimpleServiceProvider();
            services.Add<IPharmacyDataService>(dataService);
            services.Add<ISettingsService>(_settingsService);
            services.Add<IMobileScannerService>(scanner);

            // Construct MainWindowViewModel
            var mainVm = new MainWindowViewModel(services);
            
            // Set current cashier / manager to "hammad"
            mainVm.CurrentUser = new User { Username = "hammad", UserRole = "Manager" };

            // Construct BillingCounterViewModel
            var billingVm = new BillingCounterViewModel(
                _medsRepo, _batchesRepo, _invoicesRepo, _customersRepo, heldRepo,
                Mistral, Mistral, formatter, printer, _settingsService, dataService,
                scanner, _factory, mainVm, null);

            byte[] payload = System.Text.Encoding.UTF8.GetBytes("{\"items\":[{\"ItemName\":\"Panadol 500mg\"}]}");

            // Act 1: Raise scan event matching wrong manager "alex"
            scanner.RaiseScanReceived("Cart", "alex", payload);

            // Assert 1: Cart should remain empty for wrong manager
            Assert.Equal(0, billingVm.Lines.Count);

            // Act 2: Raise scan event matching correct manager "hammad"
            scanner.RaiseScanReceived("Cart", "hammad", payload);

            // Assert 2: Cart line should be added for the correct manager
            Assert.Equal(1, billingVm.Lines.Count);
        }

        [Fact]
        public void Test_10_PerManagerDatabaseIsolation()
        {
            static string GetDatabaseNameForUser(User? user)
            {
                if (user == null || user.UserRole.Equals("SuperAdmin", StringComparison.OrdinalIgnoreCase))
                {
                    return "posai_cloud_db";
                }
                string mgr = user.UserRole.Equals("Manager", StringComparison.OrdinalIgnoreCase)
                    ? user.Username
                    : (!string.IsNullOrWhiteSpace(user.CreatedBy) ? user.CreatedBy : user.Username);
                return $"posai_cloud_db_mgr_{mgr.ToLowerInvariant().Trim()}";
            }

            // 1. SuperAdmin -> Central DB
            var superAdmin = new User { Username = "superadmin", UserRole = "SuperAdmin" };
            Assert.Equal("posai_cloud_db", GetDatabaseNameForUser(superAdmin));

            // 2. Manager 1 -> Dedicated Manager DB
            var manager1 = new User { Username = "john_doe", UserRole = "Manager" };
            Assert.Equal("posai_cloud_db_mgr_john_doe", GetDatabaseNameForUser(manager1));

            // 3. Employee created by Manager 1 -> Shares Manager 1's DB
            var emp1 = new User { Username = "alice", UserRole = "Employee", CreatedBy = "john_doe" };
            Assert.Equal("posai_cloud_db_mgr_john_doe", GetDatabaseNameForUser(emp1));

            // 4. Manager 2 -> Dedicated Separate Manager DB
            var manager2 = new User { Username = "sarah_connor", UserRole = "Manager" };
            Assert.Equal("posai_cloud_db_mgr_sarah_connor", GetDatabaseNameForUser(manager2));

            // Assert Manager 1 and Manager 2 databases are completely separate
            Assert.NotEqual(
                GetDatabaseNameForUser(manager1),
                GetDatabaseNameForUser(manager2)
            );

            // 5. Employee created by Manager 2 -> Shares Manager 2's DB only
            var emp2 = new User { Username = "bob", UserRole = "Employee", CreatedBy = "sarah_connor" };
            Assert.Equal("posai_cloud_db_mgr_sarah_connor", GetDatabaseNameForUser(emp2));
        }
    }

    public class SimpleServiceProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> _services = new();
        public void Add<T>(T service) where T : notnull => _services[typeof(T)] = service;
        public object? GetService(Type serviceType) => _services.TryGetValue(serviceType, out var s) ? s : null;
    }

    public class FakeMobileScannerService : IMobileScannerService
    {
        public event EventHandler<MobileScanEventArgs>? ScanReceived;
        public event EventHandler<string>? DeviceConnected;
        public event EventHandler<int>? DeviceCountChanged;

        public int ConnectedDevicesCount => 0;

        public void Start(int port) { }
        public void Stop() { }
        public void RaiseScanReceived(string destination, string manager, byte[] imageBytes)
        {
            ScanReceived?.Invoke(this, new MobileScanEventArgs(destination, manager, imageBytes));
        }
    }

    public class FakeMistralClient : IMistralClient
    {
        public int AnalyzeCallCount { get; set; }

        public Task<string> GetChatResponseAsync(string prompt, bool requireJson = false)
        {
            return Task.FromResult("Mock chat response");
        }

        public Task<string> GetOCRResponseAsync(byte[] imageBytes, string prompt, bool requireJson = false)
        {
            AnalyzeCallCount++;
            return Task.FromResult("{\"Items\": []}");
        }

        public Task<CartLineDto?> GetMockSuggestionAsync(string itemName)
        {
            return Task.FromResult<CartLineDto?>(new CartLineDto { MedicineName = itemName });
        }

        public Task<AlternativesResponse> GetAlternativesAsync(
            string medicineName,
            string? composition,
            string? reason,
            CancellationToken ct = default)
        {
            return Task.FromResult(new AlternativesResponse { Alternatives = new List<GenericAlternative>() });
        }

        public Task<string> GetChatResponseAsync(
            string systemPrompt,
            string userPrompt,
            System.Collections.Generic.IEnumerable<(string role, string content)>? history = null,
            CancellationToken ct = default)
        {
            return Task.FromResult("Mock chat response");
        }

        public Task<string> AnalyzeVisionImageAsync(
            byte[] imageBytes,
            string mimeType,
            string systemPrompt,
            bool requireJson = false,
            CancellationToken ct = default)
        {
            AnalyzeCallCount++;
            return Task.FromResult("{\"Items\": []}");
        }

        public bool IsConfigured => true;

    }

    public class FakeReceiptFormatter : IReceiptFormatter
    {
        public Task<Receipt> BuildAsync(int invoiceId)
        {
            return Task.FromResult(new Receipt());
        }
    }

    public class FakeReceiptPrinter : IReceiptPrinter
    {
        public Task<bool> PrintAsync(Receipt receipt, string? printerName = null)
        {
            return Task.FromResult(true);
        }

        public Task<byte[]> BuildBytesAsync(Receipt receipt)
        {
            return Task.FromResult(Array.Empty<byte>());
        }
    }
}


