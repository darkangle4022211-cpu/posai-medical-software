using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;

namespace POSAI.Data.Repositories;

public interface IHeldBillRepository
{
    Task<int>                                InsertAsync(SqliteConnection conn, SqliteTransaction tx, HeldBill h);
    Task<int>                                InsertAsync(HeldBill h);
    Task<HeldBill?>                          GetByIdAsync(int id);
    Task<IReadOnlyList<HeldBillSummary>>     GetSummariesAsync(int limit = 50);
    Task                                     DeleteAsync(int id);
}
