using System.Collections.Generic;
using System.Threading.Tasks;
using POSAI.Core.Domain;

namespace POSAI.Data.Repositories;

public interface ISupplierRepository
{
    Task<Supplier?>              GetByIdAsync(int id);
    Task<IReadOnlyList<Supplier>> GetAllActiveAsync();
    Task<IReadOnlyList<Supplier>> SearchAsync(string query, int limit = 50);
    Task<int>                     InsertAsync(Supplier s);
    Task                          UpdateAsync(Supplier s);
}
