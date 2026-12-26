namespace POSAI.Core.Domain;

public class User
{
    public int UserID { get; set; }
    public string Username { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string UserRole { get; set; } = "Employee"; // "Admin" or "Employee"
    public string? CreatedBy { get; set; }
    public string? LicenseKey { get; set; }
    public int IsLocked { get; set; } = 0;

    public string StatusText => IsLocked == 1 ? "Locked" : "Active";
    public string DisplayStatus { get; set; } = "Active";

    public string DisplayName => UserRole.Equals("Employee", System.StringComparison.OrdinalIgnoreCase)
        ? $"   ↳ {Username}"
        : Username;
}
