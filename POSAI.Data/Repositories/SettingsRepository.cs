using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;

namespace POSAI.Data.Repositories;

public sealed class SettingsRepository : ISettingsRepository
{
    private readonly Database.SqliteConnectionFactory _factory;
    public SettingsRepository(Database.SqliteConnectionFactory factory) => _factory = factory;

    public async Task<string?> GetValueAsync(string key)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<string?>(
            "SELECT Value FROM Settings WHERE Key = @K;", new { K = key }).ConfigureAwait(false);
    }

    public async Task<string?> GetValueAsync(SqliteConnection conn, SqliteTransaction? tx, string key)
    {
        return await conn.QuerySingleOrDefaultAsync<string?>(
            "SELECT Value FROM Settings WHERE Key = @K;", new { K = key }, tx).ConfigureAwait(false);
    }

    public async Task SetValueAsync(string key, string value)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            INSERT INTO Settings (Key, Value, UpdatedAt)
            VALUES (@K, @V, datetime('now'))
            ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value, UpdatedAt = datetime('now');";
        await conn.ExecuteAsync(sql, new { K = key, V = value }).ConfigureAwait(false);
    }

    public async Task IncrementSequenceAsync(SqliteConnection conn, SqliteTransaction? tx, string key)
    {
        const string sql = @"
            UPDATE Settings
               SET Value     = CAST(CAST(Value AS INTEGER) + 1 AS TEXT),
                   UpdatedAt = datetime('now')
             WHERE Key = @K;";
        await conn.ExecuteAsync(sql, new { K = key }, tx).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SettingEntry>> GetAllAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<SettingEntry>(
            "SELECT Key, Value FROM Settings;").ConfigureAwait(false);
        return rows.ToList();
    }
}
