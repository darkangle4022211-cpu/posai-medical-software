using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace POSAI.Data.Repositories;

public interface ISettingsRepository
{
    Task<string?>             GetValueAsync(string key);
    Task<string?>             GetValueAsync(SqliteConnection conn, SqliteTransaction? tx, string key);
    Task                      SetValueAsync(string key, string value);
    Task                      IncrementSequenceAsync(SqliteConnection conn, SqliteTransaction? tx, string key);
    Task<System.Collections.Generic.IReadOnlyList<SettingEntry>> GetAllAsync();
}

public class SettingEntry
{
    public string Key   { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}
