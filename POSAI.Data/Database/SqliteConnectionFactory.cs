using System;
using System.Data;
using System.IO;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;

namespace POSAI.Data.Database;

/// <summary>
/// Single point of truth for SQLite connection strings and connection creation.
/// All repositories pull from here so the connection string, pooling, and PRAGMAs
/// are configured in one place.
///
/// The connection string sets:
///   - Foreign Keys = ON (cascade / restrict enforced)
///   - Journal = WAL  (concurrent reads while a writer is in flight)
///   - Pooling = true (Microsoft.Data.Sqlite pools by default)
///
/// Caller is responsible for disposing the connection (use <c>await using</c>).
/// </summary>
public sealed class SqliteConnectionFactory
{
    static SqliteConnectionFactory()
    {
        SqlMapper.AddTypeHandler(new SqliteDecimalHandler());
    }

    private class SqliteDecimalHandler : SqlMapper.TypeHandler<decimal>
    {
        public override void SetValue(IDbDataParameter parameter, decimal value)
        {
            parameter.Value = value;
        }

        public override decimal Parse(object value)
        {
            return Convert.ToDecimal(value);
        }
    }

    public string DatabasePath { get; }
    public string ConnectionString { get; }

    public SqliteConnectionFactory(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
            throw new ArgumentException("Database path is required.", nameof(databasePath));

        DatabasePath = databasePath;
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        var b = new SqliteConnectionStringBuilder
        {
            DataSource            = databasePath,
            Mode                  = SqliteOpenMode.ReadWriteCreate,
            Cache                 = SqliteCacheMode.Shared,
            ForeignKeys           = true,
            Pooling               = true
        };
        ConnectionString = b.ToString();
    }

    public IDbConnection Open()
    {
        var conn = new SqliteConnection(ConnectionString);
        conn.Open();
        // Belt-and-braces PRAGMAs in case a connection string flag is missed.
        using (var pragma = conn.CreateCommand())
        {
            pragma.CommandText =
                "PRAGMA foreign_keys = ON; " +
                "PRAGMA journal_mode = WAL; " +
                "PRAGMA synchronous = NORMAL; " +
                "PRAGMA temp_store = MEMORY;";
            pragma.ExecuteNonQuery();
        }
        return conn;
    }

    public async Task<SqliteConnection> OpenAsync()
    {
        var conn = new SqliteConnection(ConnectionString);
        await conn.OpenAsync().ConfigureAwait(false);
        await using (var pragma = conn.CreateCommand())
        {
            pragma.CommandText =
                "PRAGMA foreign_keys = ON; " +
                "PRAGMA journal_mode = WAL; " +
                "PRAGMA synchronous = NORMAL; " +
                "PRAGMA temp_store = MEMORY;";
            await pragma.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        return conn;
    }
}
