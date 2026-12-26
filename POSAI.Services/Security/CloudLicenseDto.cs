using System;
using System.Text.Json.Serialization;

namespace POSAI.Services.Security;

public class CloudLicenseDto
{
    [JsonPropertyName("LicenseKey")]
    public string LicenseKey { get; set; } = string.Empty;

    [JsonPropertyName("ManagerName")]
    public string? ManagerName { get; set; }

    [JsonPropertyName("StoreName")]
    public string? StoreName { get; set; }

    [JsonPropertyName("EmployeeCount")]
    public int EmployeeCount { get; set; }

    public string EmployeeCountText => $"{EmployeeCount} Employee{(EmployeeCount == 1 ? "" : "s")}";

    [JsonPropertyName("IsBlocked")]
    public bool IsBlocked { get; set; }

    [JsonPropertyName("CreatedAt")]
    public DateTime CreatedAt { get; set; }
}
