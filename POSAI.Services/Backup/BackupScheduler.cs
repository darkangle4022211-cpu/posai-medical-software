using System;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using POSAI.Data.Database;
using POSAI.Services.Settings;

namespace POSAI.Services.Backup;

/// <summary>
/// Watches the clock and triggers a weekly local snapshot + Cloudflare R2 push
/// every Sunday at the configured time (default 02:00). Includes active manager username in filename.
/// </summary>
public interface IBackupScheduler : IDisposable
{
    string? CurrentManagerUsername { get; set; }
    void Start();
    Task TriggerNowAsync(string? managerUsername = null, CancellationToken ct = default);
}

public sealed class BackupScheduler : IBackupScheduler
{
    public string? CurrentManagerUsername { get; set; }

    private readonly SqliteConnectionFactory _factory;
    private readonly ICloudflareBackupService _cloudflare;
    private readonly ISettingsService        _settings;
    private readonly System.Timers.Timer     _timer;
    private DateTime                         _lastRunDate = DateTime.MinValue;
    private readonly SemaphoreSlim            _runLock     = new(1, 1);

    public BackupScheduler(
        ICloudflareBackupService cloudflare,
        ISettingsService        settings,
        SqliteConnectionFactory? factory = null)
    {
        _factory    = factory;
        _cloudflare = cloudflare;
        _settings   = settings;
        _timer      = new System.Timers.Timer(60_000) { AutoReset = true };   // tick every minute
        _timer.Elapsed += async (_, _) => await OnTickAsync().ConfigureAwait(false);
    }

    public void Start() => _timer.Start();

    public void Dispose() => _timer.Dispose();

    private async Task OnTickAsync()
    {
        try
        {
            if (!await _settings.IsBackupEnabledAsync().ConfigureAwait(false)) return;
            var time = await _settings.GetBackupTimeAsync().ConfigureAwait(false);
            if (!TimeSpan.TryParse(time, out var targetTime)) return;

            var now = DateTime.Now;
            // Weekly backup check: run every Sunday at targetTime, or if 7+ days have passed
            if (_lastRunDate != DateTime.MinValue && (now - _lastRunDate).TotalDays < 7) return;
            if (now.DayOfWeek != DayOfWeek.Sunday) return;
            if (now.Hour != targetTime.Hours || now.Minute != targetTime.Minutes) return;

            await TriggerNowAsync().ConfigureAwait(false);
        }
        catch { /* never let the timer crash the app */ }
    }

    public async Task TriggerNowAsync(string? managerUsername = null, CancellationToken ct = default)
    {
        if (!await _runLock.WaitAsync(0, ct).ConfigureAwait(false)) return; // single-flight
        try
        {
            _lastRunDate = DateTime.Today;
            var activeUser = !string.IsNullOrWhiteSpace(managerUsername) ? managerUsername : CurrentManagerUsername;
            var local = await SnapshotLocalAsync(activeUser, ct).ConfigureAwait(false);
            var name = Path.GetFileName(local);

            // Cloudflare R2 backup ONLY
            if (await _cloudflare.IsConfiguredAsync().ConfigureAwait(false))
            {
                await _cloudflare.UploadAsync(local, name, ct).ConfigureAwait(false);
            }
        }
        catch { /* logged inside services */ }
        finally { _runLock.Release(); }
    }

    private async Task<string> SnapshotLocalAsync(string? managerUsername, CancellationToken ct)
    {
        var userTag = !string.IsNullOrWhiteSpace(managerUsername)
            ? Regex.Replace(managerUsername.Trim(), @"[^a-zA-Z0-9_-]", "")
            : "manager";

        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "POSAI", "Backups", DateTime.Today.ToString("yyyy-MM"));
        Directory.CreateDirectory(dir);
        var dest = Path.Combine(dir, $"posai-{userTag}-{DateTime.Now:yyyy-MM-dd-HHmm}.db");

        if (_factory == null)
        {
            var destDummy = Path.Combine(dir, $"posai-{userTag}-{DateTime.Now:yyyy-MM-dd-HHmm}.cloud");
            await File.WriteAllTextAsync(destDummy, $"POSAI Cloud Backup Timestamp: {DateTime.Now:O}", ct).ConfigureAwait(false);
            return destDummy;
        }

        // Use SQLite's online backup API so we get a consistent snapshot even
        // while the main DB is being written to.
        await using (var src = await _factory.OpenAsync().ConfigureAwait(false))
        {
            var connStr = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = dest,
                Mode       = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate,
                Pooling    = false
            }.ToString();

            await using (var dst = new Microsoft.Data.Sqlite.SqliteConnection(connStr))
            {
                await dst.OpenAsync(ct).ConfigureAwait(false);
                src.BackupDatabase(dst);
            }
        }
        return dest;
    }
}
