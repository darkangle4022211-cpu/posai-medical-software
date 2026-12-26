namespace POSAI.Core.DTOs;

public class FbrSystemSettingsDto
{
    public int SettingID { get; set; } = 1;
    public string FbrPosId { get; set; } = string.Empty;
    public string BearerToken { get; set; } = string.Empty;
    public bool IsSandboxMode { get; set; } = true;
    public bool IsFbrEnabled { get; set; } = false;
    public string DefaultPctCode { get; set; } = "3004.9000";
}
