using System;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace POSAI.Data.Database;

/// <summary>
/// Idempotent schema migrator. Reads <c>POSAI.Data.Database.Schema.sql</c> from
/// the assembly's embedded resources and executes it on first run (and on every
/// run, harmlessly, because the SQL is written with <c>IF NOT EXISTS</c>).
/// </summary>
public sealed class Migrator
{
    private readonly SqliteConnectionFactory _factory;

    public Migrator(SqliteConnectionFactory factory) => _factory = factory;

    public async Task MigrateAsync()
    {
        var sql = LoadEmbeddedSchema();
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await using var cmd  = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);

        // Add Category column to Medicines if missing in existing user DB
        try
        {
            await using var cmdCol = conn.CreateCommand();
            cmdCol.CommandText = "ALTER TABLE Medicines ADD COLUMN Category TEXT NOT NULL DEFAULT 'Medical';";
            await cmdCol.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch (SqliteException) { }

        // Add PiecesPerPack column
        try
        {
            await using var cmdCol = conn.CreateCommand();
            cmdCol.CommandText = "ALTER TABLE Medicines ADD COLUMN PiecesPerPack INTEGER NOT NULL DEFAULT 1;";
            await cmdCol.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch (SqliteException) { }

        // Add CreatedAt column
        try
        {
            await using var cmdCol = conn.CreateCommand();
            cmdCol.CommandText = "ALTER TABLE Medicines ADD COLUMN CreatedAt TEXT NOT NULL DEFAULT '2024-01-01 00:00:00';";
            await cmdCol.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch (SqliteException) { }

        // Add UpdatedAt column
        try
        {
            await using var cmdCol = conn.CreateCommand();
            cmdCol.CommandText = "ALTER TABLE Medicines ADD COLUMN UpdatedAt TEXT NOT NULL DEFAULT '2024-01-01 00:00:00';";
            await cmdCol.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch (SqliteException) { }

        // Add PaymentMethod column if missing in existing user DB
        try
        {
            await using var cmdCol = conn.CreateCommand();
            cmdCol.CommandText = "ALTER TABLE Batches ADD COLUMN PaymentMethod TEXT;";
            await cmdCol.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch (SqliteException) { }

        // Add OpeningBalance and CurrentBalance to Suppliers if missing in existing user DB
        try
        {
            await using var cmdCol = conn.CreateCommand();
            cmdCol.CommandText = "ALTER TABLE Suppliers ADD COLUMN OpeningBalance REAL NOT NULL DEFAULT 0.0;";
            await cmdCol.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch (SqliteException) { }

        try
        {
            await using var cmdCol = conn.CreateCommand();
            cmdCol.CommandText = "ALTER TABLE Suppliers ADD COLUMN CurrentBalance REAL NOT NULL DEFAULT 0.0;";
            await cmdCol.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch (SqliteException) { }

        // Add LicenseKey column to Users if missing in existing user DB
        try
        {
            await using var cmdCol = conn.CreateCommand();
            cmdCol.CommandText = "ALTER TABLE Users ADD COLUMN LicenseKey TEXT;";
            await cmdCol.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch (SqliteException) { }

        // Add PiecesPerPack column to Medicines if missing in existing user DB
        try
        {
            await using var cmdCol = conn.CreateCommand();
            cmdCol.CommandText = "ALTER TABLE Medicines ADD COLUMN PiecesPerPack INTEGER NOT NULL DEFAULT 1;";
            await cmdCol.ExecuteNonQueryAsync().ConfigureAwait(false);
        }
        catch (SqliteException) { }
    }

    private static string LoadEmbeddedSchema()
    {
        var asm = typeof(Migrator).Assembly;
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("Schema.sql", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                "Schema.sql is not embedded in " + asm.GetName().Name +
                ". Check the <EmbeddedResource> item in POSAI.Data.csproj.");
        using var s = asm.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("Embedded resource stream was null: " + name);
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
