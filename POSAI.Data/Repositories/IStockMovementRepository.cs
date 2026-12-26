using System.Collections.Generic;
using System.Threading.Tasks;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;

namespace POSAI.Data.Repositories;

public interface IStockMovementRepository
{
    Task<IReadOnlyList<StockMovement>> GetForMedicineAsync(int medicineId, int limit = 200);
    Task<IReadOnlyList<NearExpiryRow>>  GetNearExpiryAsync(int withinDays = 90);
    Task<IReadOnlyList<LowStockRow>>    GetLowStockAsync();
    Task<IReadOnlyList<NearExpiryRow>>  GetAllBatchesAsync(string query);
}
