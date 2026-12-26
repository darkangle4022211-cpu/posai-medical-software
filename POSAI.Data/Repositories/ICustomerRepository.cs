using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;

namespace POSAI.Data.Repositories;

public interface ICustomerRepository
{
    Task<Customer?>               GetByIdAsync(int id);
    Task<IReadOnlyList<Customer>>  GetAllActiveAsync();
    Task<IReadOnlyList<Customer>>  SearchAsync(string query, int limit = 50);
    Task<int>                      InsertAsync(Customer c);
    Task                           UpdateAsync(Customer c);
    Task                           SetActiveAsync(int id, bool active);
    Task                           AdjustBalanceAsync(SqliteConnection conn, SqliteTransaction tx, int customerId, decimal delta);
    Task                           RecordPaymentAsync(SqliteConnection conn, SqliteTransaction? tx, CustomerPayment p);
    Task                           RecordCustomerPaymentTransactionAsync(int customerId, decimal amountPaid, string? notes);
    Task                           RecordCustomerTransactionAsync(int customerId, decimal amount, string transactionType, string? notes);
    Task<IReadOnlyList<CustomerOutstandingRow>> GetOutstandingAsync();
    Task<IReadOnlyList<CustomerPayment>> GetPaymentsAsync(int customerId, int limit = 100);
}
