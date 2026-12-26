using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dapper;
using Microsoft.Data.Sqlite;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;

namespace POSAI.Data.Repositories;

public sealed class CustomerRepository : ICustomerRepository
{
    private readonly Database.SqliteConnectionFactory _factory;
    public CustomerRepository(Database.SqliteConnectionFactory factory) => _factory = factory;

    public async Task<Customer?> GetByIdAsync(int id)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        return await conn.QuerySingleOrDefaultAsync<Customer>(
            "SELECT * FROM Customers WHERE Id = @Id;", new { Id = id }).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Customer>> GetAllActiveAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<Customer>(
            "SELECT * FROM Customers WHERE IsActive = 1 ORDER BY Name COLLATE NOCASE;").ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<Customer>> SearchAsync(string query, int limit = 50)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var like = "%" + (query ?? string.Empty).Trim() + "%";
        var rows = await conn.QueryAsync<Customer>(@"
            SELECT * FROM Customers
             WHERE IsActive = 1
               AND (Name LIKE @Q COLLATE NOCASE OR Phone LIKE @Q COLLATE NOCASE)
             ORDER BY Name COLLATE NOCASE
             LIMIT @Lim;", new { Q = like, Lim = limit }).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<int> InsertAsync(Customer c)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            INSERT INTO Customers (Name, Phone, Address, OpeningBalance, CurrentBalance, IsActive, CreatedAt, UpdatedAt)
            VALUES (@Name, @Phone, @Address, @OpeningBalance, @CurrentBalance, @IsActive, datetime('now'), datetime('now'));
            SELECT last_insert_rowid();";
        return await conn.ExecuteScalarAsync<int>(sql, c).ConfigureAwait(false);
    }

    public async Task UpdateAsync(Customer c)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            UPDATE Customers
               SET Name = @Name, Phone = @Phone, Address = @Address,
                   OpeningBalance = @OpeningBalance, CurrentBalance = @CurrentBalance,
                   IsActive = @IsActive, UpdatedAt = datetime('now')
             WHERE Id = @Id;";
        await conn.ExecuteAsync(sql, c).ConfigureAwait(false);
    }

    public async Task SetActiveAsync(int id, bool active)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await conn.ExecuteAsync(
            "UPDATE Customers SET IsActive = @A, UpdatedAt = datetime('now') WHERE Id = @Id;",
            new { A = active ? 1 : 0, Id = id }).ConfigureAwait(false);
    }

    public async Task AdjustBalanceAsync(SqliteConnection conn, SqliteTransaction tx, int customerId, decimal delta)
    {
        await conn.ExecuteAsync(
            "UPDATE Customers SET CurrentBalance = CurrentBalance + @D, UpdatedAt = datetime('now') WHERE Id = @Id;",
            new { D = delta, Id = customerId }, tx).ConfigureAwait(false);
    }

    public async Task RecordPaymentAsync(SqliteConnection conn, SqliteTransaction? tx, CustomerPayment p)
    {
        const string sql = @"
            INSERT INTO CustomerPayments (CustomerId, Amount, PaymentDate, Notes)
            VALUES (@CustomerId, @Amount, datetime('now'), @Notes);
            SELECT last_insert_rowid();";
        await conn.ExecuteScalarAsync<int>(sql, p, tx).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CustomerOutstandingRow>> GetOutstandingAsync()
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        const string sql = @"
            SELECT c.Id            AS CustomerId,
                   c.Name          AS CustomerName,
                   c.Phone         AS Phone,
                   c.CurrentBalance AS CurrentBalance,
                   (SELECT COUNT(*) FROM Invoices
                     WHERE CustomerId = c.Id AND PaymentStatus IN ('Partial','Credit')) AS UnpaidInvoiceCount,
                   (SELECT MAX(InvoiceDate) FROM Invoices WHERE CustomerId = c.Id) AS LastInvoiceDate
              FROM Customers c
             WHERE c.IsActive = 1 AND c.CurrentBalance > 0
             ORDER BY c.CurrentBalance DESC;";
        var rows = await conn.QueryAsync<CustomerOutstandingRow>(sql).ConfigureAwait(false);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<CustomerPayment>> GetPaymentsAsync(int customerId, int limit = 100)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        var rows = await conn.QueryAsync<CustomerPayment>(@"
            SELECT * FROM CustomerPayments
             WHERE CustomerId = @C
             ORDER BY PaymentDate DESC
             LIMIT @L;", new { C = customerId, L = limit }).ConfigureAwait(false);
        return rows.ToList();
    }

    public Task RecordCustomerPaymentTransactionAsync(int customerId, decimal amountPaid, string? notes)
    {
        return RecordCustomerTransactionAsync(customerId, amountPaid, "PAYMENT", notes);
    }

    public async Task RecordCustomerTransactionAsync(int customerId, decimal amount, string transactionType, string? notes)
    {
        await using var conn = await _factory.OpenAsync().ConfigureAwait(false);
        await using var tx   = (SqliteTransaction)await conn.BeginTransactionAsync().ConfigureAwait(false);
        try
        {
            bool isAdd = transactionType == "ADD_UDHAAR" || transactionType == "CHARGE" || transactionType == "Add Debt / Udhaar";
            decimal balanceDelta = isAdd ? amount : -amount;
            decimal payRecordAmount = isAdd ? -amount : amount;

            const string sqlPay = @"
                INSERT INTO CustomerPayments (CustomerId, Amount, PaymentDate, Notes)
                VALUES (@CustomerId, @Amount, datetime('now'), @Notes);";
            await conn.ExecuteAsync(sqlPay, new { CustomerId = customerId, Amount = payRecordAmount, Notes = notes }, tx).ConfigureAwait(false);

            const string sqlCust = @"
                UPDATE Customers
                   SET CurrentBalance = MAX(0, CurrentBalance + @Delta),
                       UpdatedAt      = datetime('now')
                 WHERE Id = @CustomerId;";
            await conn.ExecuteAsync(sqlCust, new { CustomerId = customerId, Delta = balanceDelta }, tx).ConfigureAwait(false);

            await tx.CommitAsync().ConfigureAwait(false);
        }
        catch
        {
            try { await tx.RollbackAsync().ConfigureAwait(false); } catch { }
            throw;
        }
    }
}
