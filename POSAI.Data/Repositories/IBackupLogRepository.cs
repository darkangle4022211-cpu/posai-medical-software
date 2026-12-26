using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using POSAI.Core.Domain;

namespace POSAI.Data.Repositories;

public interface IBackupLogRepository
{
    Task<int>                            InsertAsync(BackupLogEntry e);
    Task                                 UpdateRemoteInfoAsync(int id, string remoteFileId, string? remoteUrl);
    Task<IReadOnlyList<BackupLogEntry>>  GetRecentAsync(int limit = 50);
}
