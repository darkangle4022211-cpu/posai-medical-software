using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using POSAI.Core.Domain;

namespace POSAI.Data.Repositories;

public sealed class BackupLogRepository : IBackupLogRepository
{
    private readonly Database.SqliteConnectionFactory _factory;
    public BackupLogRepository(Database.SqliteConnectionFactory factory) => _factory = factory;

    public async Task<int> InsertAsync(BackupLogEntry e)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            INSERT INTO BackupLog (BackupAt, LocalFilePath, RemoteFileId, RemoteUrl, Status, ErrorMessage)
            VALUES (datetime('now'), @LocalFilePath, @RemoteFileId, @RemoteUrl, @Status, @ErrorMessage);
            SELECT last_insert_rowid();";
        return await conn.ExecuteScalarAsync<int>(sql, new
        {
            LocalFilePath = e.LocalFilePath,
            RemoteFileId  = e.RemoteFileId,
            RemoteUrl     = e.RemoteUrl,
            Status        = e.Status.ToString(),
            ErrorMessage  = e.ErrorMessage
        }).ConfigureAwait(false);
    }

    public async Task UpdateRemoteInfoAsync(int id, string remoteFileId, string? remoteUrl)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await conn.ExecuteAsync(
            "UPDATE BackupLog SET RemoteFileId = @F, RemoteUrl = @U WHERE Id = @Id;",
            new { F = remoteFileId, U = remoteUrl, Id = id }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BackupLogEntry>> GetRecentAsync(int limit = 50)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<BackupLogEntry>(@"
            SELECT * FROM BackupLog ORDER BY BackupAt DESC LIMIT @L;",
            new { L = limit }).ConfigureAwait(false);
        return rows.ToList();
    }
}
