using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using POSAI.Core.Domain;

namespace POSAI.Data.Repositories;

public interface IBatchRepository
{
    Task<Batch?>                       GetByIdAsync(int id);
    Task<IReadOnlyList<Batch>>         GetBatchesForMedicineAsync(int medicineId);
    Task                               DecrementQuantityAsync(SqliteConnection conn, SqliteTransaction tx, int batchId, int qty);
    Task                               IncrementQuantityAsync(SqliteConnection conn, SqliteTransaction tx, int batchId, int qty);
    Task<int>                          InsertAsync(SqliteConnection conn, SqliteTransaction? tx, Batch b);
    Task                               UpdateAsync(SqliteConnection conn, SqliteTransaction? tx, Batch b);
    Task<int>                          InsertAsync(Batch b);
    Task                               UpdateAsync(Batch b);
}
