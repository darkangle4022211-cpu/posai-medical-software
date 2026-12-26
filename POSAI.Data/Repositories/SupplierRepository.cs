using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using POSAI.Core.Domain;

namespace POSAI.Data.Repositories;

public sealed class SupplierRepository : ISupplierRepository
{
    private readonly Database.SqliteConnectionFactory _factory;
    public SupplierRepository(Database.SqliteConnectionFactory factory) => _factory = factory;

    public async Task<Supplier?> GetByIdAsync(int id)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<Supplier>(
            "SELECT * FROM Suppliers WHERE Id = @Id;", new { Id = id }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Supplier>> GetAllActiveAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<Supplier>(
            "SELECT * FROM Suppliers WHERE IsActive = 1 ORDER BY Name COLLATE NOCASE;").ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<Supplier>> SearchAsync(string query, int limit = 50)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var like = "%" + (query ?? string.Empty).Trim() + "%";
        var rows = await conn.QueryAsync<Supplier>(@"
            SELECT * FROM Suppliers
             WHERE IsActive = 1
               AND (Name LIKE @Q COLLATE NOCASE OR Phone LIKE @Q COLLATE NOCASE)
             ORDER BY Name COLLATE NOCASE
             LIMIT @Lim;", new { Q = like, Lim = limit }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<int> InsertAsync(Supplier s)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            INSERT INTO Suppliers (Name, ContactPerson, Phone, Address, OpeningBalance, CurrentBalance, IsActive, CreatedAt)
            VALUES (@Name, @ContactPerson, @Phone, @Address, @OpeningBalance, @CurrentBalance, @IsActive, datetime('now'));
            SELECT last_insert_rowid();";
        return await conn.ExecuteScalarAsync<int>(sql, s).ConfigureAwait(false);
    }

    public async Task UpdateAsync(Supplier s)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            UPDATE Suppliers
               SET Name = @Name, ContactPerson = @ContactPerson,
                   Phone = @Phone, Address = @Address,
                   OpeningBalance = @OpeningBalance, CurrentBalance = @CurrentBalance,
                   IsActive = @IsActive
             WHERE Id = @Id;";
        await conn.ExecuteAsync(sql, s).ConfigureAwait(false);
    }
}
