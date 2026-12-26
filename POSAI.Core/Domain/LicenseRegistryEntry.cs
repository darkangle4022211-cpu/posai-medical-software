namespace POSAI.Core.Domain;

public class LicenseRegistryEntry
{
    public int LicenseID { get; set; }
    public string EncryptedKey { get; set; } = string.Empty;
    public string ExpirationDate { get; set; } = string.Empty; // YYYY-MM-DD
    public int IsBlocked { get; set; } // 0 or 1
}
