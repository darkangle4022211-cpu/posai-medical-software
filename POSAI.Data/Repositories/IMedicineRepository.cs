using System.Collections.Generic;
using System.Threading.Tasks;
using POSAI.Core.Domain;
using POSAI.Core.DTOs;

namespace POSAI.Data.Repositories;

public interface IMedicineRepository
{
    Task<Medicine?>               GetByIdAsync(int id);
    Task<Medicine?>               GetByBarcodeAsync(string barcode);
    Task<IReadOnlyList<Medicine>> SearchAsync(string query, int limit = 50);
    Task<IReadOnlyList<Medicine>> GetAllActiveAsync();
    Task<int>                     InsertAsync(Medicine m);
    Task                          UpdateAsync(Medicine m);
    Task                          SetActiveAsync(int id, bool active);
    Task<IReadOnlyList<MedicineSearchResult>> SearchWithStockAsync(string query, int limit = 50);
    Task<(IReadOnlyList<MedicineSearchResult> Items, int TotalCount)> SearchWithStockPagedAsync(string query, string category, int page, int pageSize);
    Task<IReadOnlyList<MedicineSearchResult>> GetSoldOutItemsAsync();
}
