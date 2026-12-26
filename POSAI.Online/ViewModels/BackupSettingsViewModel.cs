using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using POSAI.App.Infrastructure;
using POSAI.Core.Enums;
using POSAI.Data.Repositories;
using POSAI.Services.Backup;
using POSAI.Services.Settings;

namespace POSAI.App.ViewModels;

public partial class BackupSettingsViewModel : ViewModelBase
{
    private readonly ISettingsService    _settings;
    private readonly IBackupLogRepository _log;
    private readonly IBackupScheduler     _scheduler;
    private readonly Data.Database.SqliteConnectionFactory _factory;
    private readonly POSAI.Online.Services.MongoDbContext _mongoDb;

    [ObservableProperty] private string _storeName          = string.Empty;
    [ObservableProperty] private string? _storeAddress;
    [ObservableProperty] private string? _storePhone;
    [ObservableProperty] private string? _taxId;
    [ObservableProperty] private bool   _backupEnabled      = true;
    [ObservableProperty] private string _backupTime         = "02:00";
    [ObservableProperty] private string? _backupFolderId;
    [ObservableProperty] private string? _googleClientId;
    [ObservableProperty] private string? _googleClientSecret;
    [ObservableProperty] private string? _googleRefreshToken;
    [ObservableProperty] private string? _cloudflareAccountId;
    [ObservableProperty] private string? _cloudflareAccessKeyId;
    [ObservableProperty] private string? _cloudflareSecretAccessKey;
    [ObservableProperty] private string? _cloudflareBucketName = "posai-backups";
    [ObservableProperty] private string? _GrokApiKey;
    [ObservableProperty] private string? _MistralApiKey;
    [ObservableProperty] private string? _supabaseUrl;
    [ObservableProperty] private string? _supabaseAnonKey;
    [ObservableProperty] private string? _licenseKey;
    [ObservableProperty] private string? _updateManifestUrl;
    [ObservableProperty] private string _lastBackupText     = string.Empty;
    [ObservableProperty] private string? _selectedPrinter;
    [ObservableProperty] private string _restoreFilePath = string.Empty;

    // Password Access Settings
    [ObservableProperty] private bool _isDeveloperSettingsUnlocked = false;
    [ObservableProperty] private bool _isPasswordSetupRequired = true;
    [ObservableProperty] private string _passwordInput = string.Empty;
    [ObservableProperty] private string _newPassword = string.Empty;
    [ObservableProperty] private string _securityQuestion = "What is your store's Tax ID?";
    [ObservableProperty] private string _securityAnswer = string.Empty;
    [ObservableProperty] private string _resetSecurityAnswerInput = string.Empty;
    [ObservableProperty] private bool _isResetMode = false;
    [ObservableProperty] private string _unlockErrorMessage = string.Empty;

    // Theme Settings
    [ObservableProperty] private bool _isLightTheme = Services.ThemeManager.CurrentTheme == "Light";
    [ObservableProperty] private bool _isDarkTheme = Services.ThemeManager.CurrentTheme == "Dark";

    partial void OnIsLightThemeChanged(bool value)
    {
        if (value)
        {
            Services.ThemeManager.ApplyTheme("Light");
            _isDarkTheme = false;
            OnPropertyChanged(nameof(IsDarkTheme));
        }
    }

    partial void OnIsDarkThemeChanged(bool value)
    {
        if (value)
        {
            Services.ThemeManager.ApplyTheme("Dark");
            _isLightTheme = false;
            OnPropertyChanged(nameof(IsLightTheme));
        }
    }

    [RelayCommand]
    private void SwitchTheme(string themeMode)
    {
        Services.ThemeManager.ApplyTheme(themeMode);
        IsLightTheme = Services.ThemeManager.CurrentTheme == "Light";
        IsDarkTheme = Services.ThemeManager.CurrentTheme == "Dark";
    }

    public ObservableCollection<string> Printers { get; } = new();
    private readonly ICloudflareBackupService? _cloudflareBackup;
    private readonly MainWindowViewModel? _mainVm;

    public BackupSettingsViewModel(
        ISettingsService settings, IBackupLogRepository log,
        IBackupScheduler scheduler,
        Data.Database.SqliteConnectionFactory factory,
        POSAI.Online.Services.MongoDbContext mongoDb,
        MainWindowViewModel? mainVm = null,
        ICloudflareBackupService? cloudflareBackup = null)
    {
        _settings  = settings;
        _log       = log;
        _scheduler = scheduler;
        _factory   = factory;
        _mongoDb   = mongoDb;
        _mainVm    = mainVm;
        _cloudflareBackup = cloudflareBackup;
    }

    private bool _isInitializing;

    public async Task InitializeAsync()
    {
        _isInitializing = true;
        try
        {
            StoreName          = await _settings.GetStoreNameAsync().ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(StoreName))
            {
                var mgr = _mainVm?.CurrentUser?.UserRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) == true && !string.IsNullOrWhiteSpace(_mainVm.CurrentUser.CreatedBy)
                    ? _mainVm.CurrentUser.CreatedBy
                    : (_mainVm?.CurrentUser?.Username ?? _scheduler?.CurrentManagerUsername ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(mgr))
                {
                    StoreName = mgr;
                }
            }

            StoreAddress       = await _settings.GetStoreAddressAsync().ConfigureAwait(true);
            StorePhone         = await _settings.GetStorePhoneAsync().ConfigureAwait(true);
            TaxId              = await _settings.GetTaxIdAsync().ConfigureAwait(true);
            BackupEnabled      = await _settings.IsBackupEnabledAsync().ConfigureAwait(true);
            BackupTime         = await _settings.GetBackupTimeAsync().ConfigureAwait(true);
            BackupFolderId     = await _settings.GetBackupFolderIdAsync().ConfigureAwait(true);
            GoogleClientId     = await _settings.GetAsync("GoogleClientId").ConfigureAwait(true);
            GoogleClientSecret = await _settings.GetAsync("GoogleClientSecret").ConfigureAwait(true);
            GoogleRefreshToken = await _settings.GetAsync("GoogleRefreshToken").ConfigureAwait(true);
            CloudflareAccountId = await _settings.GetAsync("CloudflareAccountId").ConfigureAwait(true);
            CloudflareAccessKeyId = await _settings.GetAsync("CloudflareAccessKeyId").ConfigureAwait(true);
            CloudflareSecretAccessKey = await _settings.GetAsync("CloudflareSecretAccessKey").ConfigureAwait(true);
            CloudflareBucketName = (await _settings.GetAsync("CloudflareBucketName").ConfigureAwait(true)) ?? "posai-backups";
            MistralApiKey          = await _settings.GetMistralApiKeyAsync().ConfigureAwait(true);
            SupabaseUrl        = await _settings.GetSupabaseUrlAsync().ConfigureAwait(true);
            SupabaseAnonKey    = await _settings.GetSupabaseAnonKeyAsync().ConfigureAwait(true);
            LicenseKey         = await _settings.GetLicenseKeyAsync().ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(LicenseKey))
            {
                LicenseKey = _mainVm?.CurrentUser?.LicenseKey;
            }
            UpdateManifestUrl  = await _settings.GetAsync("UpdateManifestUrl").ConfigureAwait(true);
            if (string.IsNullOrWhiteSpace(UpdateManifestUrl) || UpdateManifestUrl.Contains("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase))
            {
                UpdateManifestUrl = "https://pub-dd4da815f16a462f869b5fb3c53fa755.r2.dev/version.json";
                await _settings.SetAsync("UpdateManifestUrl", UpdateManifestUrl).ConfigureAwait(true);
            }

            // Access settings password checks
            var storedPwd = await _settings.GetAsync("SettingsPassword").ConfigureAwait(true);
            IsPasswordSetupRequired = string.IsNullOrEmpty(storedPwd);
            SecurityQuestion = await _settings.GetAsync("SettingsSecurityQuestion").ConfigureAwait(true) ?? "What is your store's Tax ID?";
            SecurityAnswer = await _settings.GetAsync("SettingsSecurityAnswer").ConfigureAwait(true) ?? string.Empty;

            Printers.Clear();
            foreach (string printer in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
            {
                Printers.Add(printer);
            }

            var recent = await _log.GetRecentAsync(1).ConfigureAwait(true);
            LastBackupText = recent.Count == 0
                ? "No backup yet."
                : $"Last: {recent[0].BackupAt:yyyy-MM-dd HH:mm} — {recent[0].Status}";
        }
        finally
        {
            _isInitializing = false;
        }
    }

    partial void OnBackupEnabledChanged(bool value)
    {
        if (_isInitializing) return;
        Task.Run(async () =>
        {
            await _settings.SetBoolAsync("BackupEnabled", value).ConfigureAwait(false);
        });
    }

    partial void OnMistralApiKeyChanged(string? value)
    {
        if (_isInitializing) return;
        _ = Task.Run(async () =>
        {
            await _settings.SetAsync("MistralApiKey", value ?? string.Empty).ConfigureAwait(false);
        });
    }

    [RelayCommand]
    public async Task SaveAsync()
    {
        await _settings.SetAsync("StoreName", StoreName).ConfigureAwait(true);
        await _settings.SetAsync("StoreAddress", StoreAddress ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("StorePhone", StorePhone ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("TaxId", TaxId ?? string.Empty).ConfigureAwait(true);
        await _settings.SetBoolAsync("BackupEnabled", BackupEnabled).ConfigureAwait(true);
        await _settings.SetAsync("BackupTime", BackupTime).ConfigureAwait(true);
        await _settings.SetBackupFolderIdAsync(BackupFolderId).ConfigureAwait(true);
        await _settings.SetAsync("GoogleClientId", GoogleClientId ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("GoogleClientSecret", GoogleClientSecret ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("GoogleRefreshToken", GoogleRefreshToken ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("CloudflareAccountId", CloudflareAccountId ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("CloudflareAccessKeyId", CloudflareAccessKeyId ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("CloudflareSecretAccessKey", CloudflareSecretAccessKey ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("CloudflareBucketName", CloudflareBucketName ?? "posai-backups").ConfigureAwait(true);
        await _settings.SetAsync("MistralApiKey", MistralApiKey ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("SupabaseUrl", SupabaseUrl ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("SupabaseAnonKey", SupabaseAnonKey ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("LicenseKey", LicenseKey ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("UpdateManifestUrl", UpdateManifestUrl ?? string.Empty).ConfigureAwait(true);
        await _settings.SetAsync("PrinterName", SelectedPrinter ?? string.Empty).ConfigureAwait(true);
        StatusMessage = "Settings saved.";
    }

    [RelayCommand]
    public async Task BackupNowAsync()
    {
        IsBusy = true;
        StatusMessage = "Starting backup upload to Cloudflare R2...";
        try
        {
            // First save typed credentials
            await SaveAsync().ConfigureAwait(true);

            if (_cloudflareBackup == null || !await _cloudflareBackup.IsConfiguredAsync().ConfigureAwait(true))
            {
                StatusMessage = "❌ Backup Failed: Cloudflare R2 Account ID, Access Key ID, and Secret Key are missing or incomplete.";
                LastBackupText = $"Last: {DateTime.Now:yyyy-MM-dd HH:mm} — FAILED (Missing Credentials)";
                return;
            }

            // Create local backup file snapshot with manager name
            string managerTag = "Manager";
            if (_mainVm?.CurrentUser != null)
            {
                if (_mainVm.CurrentUser.UserRole.Equals("Employee", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(_mainVm.CurrentUser.CreatedBy))
                {
                    managerTag = _mainVm.CurrentUser.CreatedBy;
                }
                else if (!string.IsNullOrWhiteSpace(_mainVm.CurrentUser.Username))
                {
                    managerTag = _mainVm.CurrentUser.Username;
                }
            }
            else if (!string.IsNullOrWhiteSpace(_scheduler?.CurrentManagerUsername))
            {
                managerTag = _scheduler.CurrentManagerUsername;
            }
            else if (!string.IsNullOrWhiteSpace(StoreName))
            {
                managerTag = StoreName;
            }

            var cleanManagerTag = System.Text.RegularExpressions.Regex.Replace(managerTag.Trim(), @"[^a-zA-Z0-9_-]", "");
            if (string.IsNullOrWhiteSpace(cleanManagerTag)) cleanManagerTag = "Manager";

            var dbPath = _factory.DatabasePath;
            var appDir = System.IO.Path.GetDirectoryName(dbPath) ?? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "POSAI");
            var backupsDir = System.IO.Path.Combine(appDir, "Backups", DateTime.Today.ToString("yyyy-MM"));
            System.IO.Directory.CreateDirectory(backupsDir);
            var fileName = $"posai-medical-{cleanManagerTag}-{DateTime.Now:yyyy-MM-dd-HHmm}.db";
            var snapshotPath = System.IO.Path.Combine(backupsDir, fileName);

            if (System.IO.File.Exists(dbPath))
            {
                // Perform online backup or file snapshot of real database
                try
                {
                    var connStr = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                    {
                        DataSource = snapshotPath,
                        Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate,
                        Pooling = false
                    }.ToString();

                    using (var src = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}"))
                    using (var dst = new Microsoft.Data.Sqlite.SqliteConnection(connStr))
                    {
                        await src.OpenAsync().ConfigureAwait(true);
                        await dst.OpenAsync().ConfigureAwait(true);

                        using (var chk = src.CreateCommand())
                        {
                            chk.CommandText = "PRAGMA wal_checkpoint(FULL);";
                            try { await chk.ExecuteNonQueryAsync().ConfigureAwait(true); } catch { }
                        }

                        src.BackupDatabase(dst);
                    }
                }
                catch
                {
                    System.IO.File.Copy(dbPath, snapshotPath, overwrite: true);
                }
            }
            else
            {
                if (System.IO.File.Exists(snapshotPath)) System.IO.File.Delete(snapshotPath);
                var emptyConnStr = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                {
                    DataSource = snapshotPath,
                    Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate,
                    Pooling = false
                }.ToString();
                using (var emptyConn = new Microsoft.Data.Sqlite.SqliteConnection(emptyConnStr))
                {
                    await emptyConn.OpenAsync().ConfigureAwait(true);
                    using (var cmd = emptyConn.CreateCommand())
                    {
                        cmd.CommandText = "CREATE TABLE IF NOT EXISTS Settings (Key TEXT PRIMARY KEY, Value TEXT);";
                        await cmd.ExecuteNonQueryAsync().ConfigureAwait(true);
                    }
                }
            }

            var uploadResult = await _cloudflareBackup.UploadAsync(snapshotPath, fileName).ConfigureAwait(true);
            if (uploadResult.Success)
            {
                var fileInfo = new System.IO.FileInfo(snapshotPath);
                double sizeKb = fileInfo.Length / 1024.0;
                StatusMessage = $"✅ Cloudflare R2 Backup Successful! File '{fileName}' ({sizeKb:F1} KB) uploaded to bucket '{CloudflareBucketName ?? "posai-backups"}'.";
                LastBackupText = $"Last: {DateTime.Now:yyyy-MM-dd HH:mm} — SUCCESS ({fileName})";
            }
            else
            {
                StatusMessage = $"❌ Cloudflare R2 Backup Failed: {uploadResult.ErrorMessage}";
                LastBackupText = $"Last: {DateTime.Now:yyyy-MM-dd HH:mm} — FAILED: {uploadResult.ErrorMessage}";
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "❌ Backup Failed: " + ex.Message;
            LastBackupText = $"Last: {DateTime.Now:yyyy-MM-dd HH:mm} — FAILED: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public void BrowseRestoreFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "SQLite Database Files (*.db)|*.db|All Files (*.*)|*.*",
            Title = "Select POSAI Backup File"
        };
        if (dlg.ShowDialog() == true)
        {
            RestoreFilePath = dlg.FileName;
        }
    }

    [RelayCommand]
    public async Task RestoreAsync()
    {
        if (string.IsNullOrWhiteSpace(RestoreFilePath))
        {
            StatusMessage = "Please select a backup file first.";
            return;
        }

        if (!System.IO.File.Exists(RestoreFilePath))
        {
            StatusMessage = "The selected backup file does not exist.";
            return;
        }

        // Pre-validate that RestoreFilePath is a valid, non-corrupted SQLite database file
        try
        {
            var testConnStr = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = RestoreFilePath,
                Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();

            using (var testConn = new Microsoft.Data.Sqlite.SqliteConnection(testConnStr))
            {
                await testConn.OpenAsync().ConfigureAwait(false);
                using (var testCmd = testConn.CreateCommand())
                {
                    testCmd.CommandText = "PRAGMA quick_check;";
                    var checkResult = Convert.ToString(await testCmd.ExecuteScalarAsync().ConfigureAwait(false));
                    if (!string.Equals(checkResult, "ok", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException($"The backup file failed SQLite integrity check: '{checkResult}'.");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            StatusMessage = "Invalid backup file: " + ex.Message;
            System.Windows.MessageBox.Show(
                $"The selected file '{System.IO.Path.GetFileName(RestoreFilePath)}' is not a valid SQLite database file or is corrupted.\n\nDetails: {ex.Message}\n\nPlease select a valid .db backup file.",
                "Restore Error",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
            return;
        }

        var confirm = System.Windows.MessageBox.Show(
            "WARNING: Restoring will overwrite all current sales, medicines, and inventory data with the data from the backup file.\n\nExisting user accounts (including Manager & Admin logins) will be preserved.\n\nAre you sure you want to proceed?",
            "Confirm Restore",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Warning);

        if (confirm != System.Windows.MessageBoxResult.Yes) return;

        IsBusy = true;
        try
        {
            var targetDbPath = _factory.DatabasePath;

            // 1. Read existing users from current database to preserve credentials
            var existingUsers = new System.Collections.Generic.List<(string Username, string PasswordHash, string UserRole, string? CreatedBy, string? LicenseKey, int IsLocked)>();
            try
            {
                await using (var currentConn = await _factory.OpenAsync().ConfigureAwait(false))
                {
                    await using (var cmd = currentConn.CreateCommand())
                    {
                        cmd.CommandText = "SELECT Username, PasswordHash, UserRole, CreatedBy, LicenseKey, IsLocked FROM Users";
                        await using (var reader = await cmd.ExecuteReaderAsync().ConfigureAwait(false))
                        {
                            while (await reader.ReadAsync().ConfigureAwait(false))
                            {
                                existingUsers.Add((
                                    reader.GetString(0),
                                    reader.GetString(1),
                                    reader.GetString(2),
                                    reader.IsDBNull(3) ? null : reader.GetString(3),
                                    reader.IsDBNull(4) ? null : reader.GetString(4),
                                    reader.IsDBNull(5) ? 0 : reader.GetInt32(5)
                                ));
                            }
                        }
                    }
                }
            }
            catch { }

            // 2. Clear all connection pools to release file handles
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            GC.Collect();
            GC.WaitForPendingFinalizers();

            // 3. Delete existing WAL/SHM sidecars if present
            var walFile = targetDbPath + "-wal";
            var shmFile = targetDbPath + "-shm";
            if (System.IO.File.Exists(walFile)) try { System.IO.File.Delete(walFile); } catch { }
            if (System.IO.File.Exists(shmFile)) try { System.IO.File.Delete(shmFile); } catch { }

            // 4. Copy the selected backup file over the active database file
            System.IO.File.Copy(RestoreFilePath, targetDbPath, overwrite: true);

            // 5. Open new database connection, run migrations & restore user accounts
            var newConnStr = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = targetDbPath,
                Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate,
                Pooling = false
            }.ToString();

            await using (var freshConn = new Microsoft.Data.Sqlite.SqliteConnection(newConnStr))
            {
                await freshConn.OpenAsync().ConfigureAwait(false);

                // Ensure Users table exists in restored DB
                await using (var cmd = freshConn.CreateCommand())
                {
                    cmd.CommandText = @"
                        CREATE TABLE IF NOT EXISTS Users (
                            UserID INTEGER PRIMARY KEY AUTOINCREMENT,
                            Username TEXT NOT NULL UNIQUE,
                            PasswordHash TEXT NOT NULL,
                            UserRole TEXT NOT NULL,
                            CreatedBy TEXT,
                            LicenseKey TEXT,
                            IsLocked INTEGER DEFAULT 0
                        );";
                    await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                // Preserve & merge existing users into restored DB
                foreach (var u in existingUsers)
                {
                    await using (var cmd = freshConn.CreateCommand())
                    {
                        cmd.CommandText = @"
                            INSERT INTO Users (Username, PasswordHash, UserRole, CreatedBy, LicenseKey, IsLocked)
                            VALUES (@u, @p, @r, @c, @l, @k)
                            ON CONFLICT(Username) DO UPDATE SET
                                PasswordHash = excluded.PasswordHash,
                                UserRole = excluded.UserRole,
                                CreatedBy = excluded.CreatedBy,
                                LicenseKey = excluded.LicenseKey,
                                IsLocked = excluded.IsLocked;";
                        cmd.Parameters.AddWithValue("@u", u.Username);
                        cmd.Parameters.AddWithValue("@p", u.PasswordHash);
                        cmd.Parameters.AddWithValue("@r", u.UserRole);
                        cmd.Parameters.AddWithValue("@c", (object?)u.CreatedBy ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@l", (object?)u.LicenseKey ?? DBNull.Value);
                        cmd.Parameters.AddWithValue("@k", u.IsLocked);
                        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                    }
                }

                // Ensure RolesPurged_V4 flag is set in restored DB settings
                await using (var setCmd = freshConn.CreateCommand())
                {
                    setCmd.CommandText = "INSERT OR REPLACE INTO Settings (Key, Value) VALUES ('RolesPurged_V4', 'true');";
                    await setCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                // Flush WAL checkpoint to disk
                await using (var chkCmd = freshConn.CreateCommand())
                {
                    chkCmd.CommandText = "PRAGMA wal_checkpoint(FULL);";
                    await chkCmd.ExecuteNonQueryAsync().ConfigureAwait(false);
                }

                // --- MIGRATION: SQLite to MongoDB ---
                // POSAI Online reads core data from MongoDB. The restored SQLite backup must be synced to the active Mongo tenant database.
                await MigrateSqliteToMongoAsync(freshConn).ConfigureAwait(false);
            }

            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

            System.Windows.MessageBox.Show(
                "Data restored successfully! All medicines, batches, and records have been updated, and your existing manager logins have been preserved.\n\nThe application will now close. Please restart it to log in with your manager account.",
                "Restore Completed",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Information);

            System.Windows.Application.Current.Shutdown();
        }
        catch (Exception ex)
        {
            StatusMessage = "Restore failed: " + ex.Message;
            System.Windows.MessageBox.Show(
                "Failed to restore database: " + ex.Message,
                "Restore Error",
                System.Windows.MessageBoxButton.OK,
                System.Windows.MessageBoxImage.Error);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    public async Task SetupPasswordAsync()
    {
        if (string.IsNullOrWhiteSpace(NewPassword))
        {
            UnlockErrorMessage = "Password cannot be empty.";
            return;
        }
        if (string.IsNullOrWhiteSpace(SecurityAnswer))
        {
            UnlockErrorMessage = "Security answer is required.";
            return;
        }

        try
        {
            await _settings.SetAsync("SettingsPassword", NewPassword.Trim()).ConfigureAwait(true);
            await _settings.SetAsync("SettingsSecurityQuestion", SecurityQuestion.Trim()).ConfigureAwait(true);
            await _settings.SetAsync("SettingsSecurityAnswer", SecurityAnswer.Trim()).ConfigureAwait(true);
            
            NewPassword = string.Empty;
            UnlockErrorMessage = string.Empty;
            IsPasswordSetupRequired = false;
            IsDeveloperSettingsUnlocked = true;
            StatusMessage = "Security password and recovery configured.";
        }
        catch (Exception ex)
        {
            UnlockErrorMessage = "Setup failed: " + ex.Message;
        }
    }

    [RelayCommand]
    public async Task UnlockSettingsAsync()
    {
        try
        {
            var storedPwd = await _settings.GetAsync("SettingsPassword").ConfigureAwait(true);
            if (string.Equals(PasswordInput?.Trim(), storedPwd?.Trim(), StringComparison.Ordinal))
            {
                IsDeveloperSettingsUnlocked = true;
                UnlockErrorMessage = string.Empty;
                PasswordInput = string.Empty;
                StatusMessage = "Developer settings unlocked.";
            }
            else
            {
                UnlockErrorMessage = "Incorrect password.";
            }
        }
        catch (Exception ex)
        {
            UnlockErrorMessage = "Unlock error: " + ex.Message;
        }
    }

    [RelayCommand]
    public void GoToResetMode()
    {
        IsResetMode = true;
        UnlockErrorMessage = string.Empty;
        ResetSecurityAnswerInput = string.Empty;
    }

    [RelayCommand]
    public void CancelReset()
    {
        IsResetMode = false;
        UnlockErrorMessage = string.Empty;
        ResetSecurityAnswerInput = string.Empty;
    }

    [RelayCommand]
    public async Task ResetPasswordAsync()
    {
        if (string.IsNullOrWhiteSpace(ResetSecurityAnswerInput))
        {
            UnlockErrorMessage = "Security answer is required.";
            return;
        }

        if (string.Equals(ResetSecurityAnswerInput.Trim(), SecurityAnswer?.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            await _settings.SetAsync("SettingsPassword", string.Empty).ConfigureAwait(true);
            IsPasswordSetupRequired = true;
            IsResetMode = false;
            UnlockErrorMessage = string.Empty;
            ResetSecurityAnswerInput = string.Empty;
            StatusMessage = "Password reset. Please set a new security password.";
        }
        else
        {
            UnlockErrorMessage = "Incorrect security answer.";
        }
    }

    [RelayCommand]
    public void LockSettings()
    {
        IsDeveloperSettingsUnlocked = false;
        PasswordInput = string.Empty;
        StatusMessage = "Developer settings locked.";
    }

    private async Task MigrateSqliteToMongoAsync(Microsoft.Data.Sqlite.SqliteConnection sqliteConn)
    {
        var db = _mongoDb.Database;
        var storeId = ""; 

        try {
            var medsCol = db.GetCollection<POSAI.Online.Services.MongoMedicineDoc>("Medicines");
            await medsCol.DeleteManyAsync(new MongoDB.Bson.BsonDocument());
            var sqliteMeds = await Dapper.SqlMapper.QueryAsync<POSAI.Core.Domain.Medicine>(sqliteConn, "SELECT * FROM Medicines");
            if (sqliteMeds.Any()) {
                var docs = sqliteMeds.Select(m => new POSAI.Online.Services.MongoMedicineDoc {
                    MedId = m.Id,
                    Name = m.Name,
                    Barcode = m.Barcode,
                    Manufacturer = m.Manufacturer,
                    Composition = m.Composition,
                    PackSize = m.PackSize,
                    PackUnit = m.PackUnit,
                    Category = string.IsNullOrWhiteSpace(m.Category) ? "Medical" : m.Category,
                    TaxRatePct = m.TaxRatePct,
                    ReorderLevel = m.ReorderLevel,
                    IsActive = m.IsActive,
                    StoreId = storeId
                }).ToList();
                await medsCol.InsertManyAsync(docs);
            }
        } catch { }

        try {
            var batchesCol = db.GetCollection<POSAI.Online.Services.MongoBatchDoc>("Batches");
            await batchesCol.DeleteManyAsync(new MongoDB.Bson.BsonDocument());
            var sqliteBatches = await Dapper.SqlMapper.QueryAsync<POSAI.Core.Domain.Batch>(sqliteConn, "SELECT * FROM Batches");
            if (sqliteBatches.Any()) {
                var docs = sqliteBatches.Select(b => new POSAI.Online.Services.MongoBatchDoc {
                    BatchId = b.Id,
                    MedicineId = b.MedicineId,
                    BatchNo = b.BatchNo,
                    ExpiryDate = b.ExpiryDate,
                    PurchasePrice = b.PurchasePrice,
                    MRP = b.MRP,
                    QuantityOnHand = b.QuantityOnHand,
                    SupplierId = b.SupplierId,
                    PaymentMethod = b.PaymentMethod,
                    IsActive = true,
                    StoreId = storeId
                }).ToList();
                await batchesCol.InsertManyAsync(docs);
            }
        } catch { }
        
        try {
            var custCol = db.GetCollection<POSAI.Online.Services.MongoCustomerDoc>("Customers");
            await custCol.DeleteManyAsync(new MongoDB.Bson.BsonDocument());
            var sqliteCust = await Dapper.SqlMapper.QueryAsync<POSAI.Core.Domain.Customer>(sqliteConn, "SELECT * FROM Customers");
            if (sqliteCust.Any()) {
                var docs = sqliteCust.Select(c => new POSAI.Online.Services.MongoCustomerDoc {
                    CustId = c.Id,
                    Name = c.Name,
                    Phone = c.Phone ?? "",
                    Address = c.Address,
                    OpeningBalance = c.OpeningBalance,
                    CurrentBalance = c.CurrentBalance,
                    IsActive = c.IsActive,
                    StoreId = storeId
                }).ToList();
                await custCol.InsertManyAsync(docs);
            }
        } catch { }

        try {
            var suppCol = db.GetCollection<POSAI.Online.Services.MongoSupplierDoc>("Suppliers");
            await suppCol.DeleteManyAsync(new MongoDB.Bson.BsonDocument());
            var sqliteSupp = await Dapper.SqlMapper.QueryAsync<POSAI.Core.Domain.Supplier>(sqliteConn, "SELECT * FROM Suppliers");
            if (sqliteSupp.Any()) {
                var docs = sqliteSupp.Select(s => new POSAI.Online.Services.MongoSupplierDoc {
                    SuppId = s.Id,
                    Name = s.Name,
                    ContactPerson = s.ContactPerson,
                    Phone = s.Phone,
                    Address = s.Address,
                    OpeningBalance = s.OpeningBalance,
                    CurrentBalance = s.CurrentBalance,
                    IsActive = s.IsActive,
                    StoreId = storeId
                }).ToList();
                await suppCol.InsertManyAsync(docs);
            }
        } catch { }
    }
}
