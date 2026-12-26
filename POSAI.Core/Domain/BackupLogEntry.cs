using System;
using POSAI.Core.Enums;

namespace POSAI.Core.Domain;

/// <summary>One row per backup attempt. <see cref="RemoteFileId"/> is set on Drive upload.</summary>
public class BackupLogEntry
{
    public int         Id            { get; set; }
    public DateTime    BackupAt      { get; set; }
    public string      LocalFilePath { get; set; } = string.Empty;
    public string?     RemoteFileId  { get; set; }
    public string?     RemoteUrl     { get; set; }
    public BackupStatus Status       { get; set; }
    public string?     ErrorMessage  { get; set; }
}
