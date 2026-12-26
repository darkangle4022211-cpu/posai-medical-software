using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace POSAI.Services.Security;

public interface ISecurityService
{
    string HashPassword(string password);
    bool VerifyPassword(string password, string hashedPassword);
    string DecryptLicenseKey(string cipherText);
    string EncryptLicenseKey(string plainText);
    string GetMachineHardwareId();
}

public class SecurityService : ISecurityService
{
    private static readonly byte[] AesKey = Encoding.UTF8.GetBytes("POSAI-SECURE-LIC-KEY-2026-SALT32"); // 32 bytes
    private static readonly byte[] AesIv  = Encoding.UTF8.GetBytes("POSAI-INIT-VEC16");              // 16 bytes

    public string HashPassword(string password)
    {
        using var sha256 = SHA256.Create();
        var bytes = Encoding.UTF8.GetBytes(password);
        var hashBytes = sha256.ComputeHash(bytes);
        var sb = new StringBuilder();
        foreach (var b in hashBytes)
        {
            sb.Append(b.ToString("x2"));
        }
        return sb.ToString();
    }

    public bool VerifyPassword(string password, string hashedPassword)
    {
        var hash = HashPassword(password);
        return string.Equals(hash, hashedPassword, StringComparison.OrdinalIgnoreCase);
    }

    public string DecryptLicenseKey(string cipherText)
    {
        if (string.IsNullOrWhiteSpace(cipherText))
            return string.Empty;

        try
        {
            var buffer = Convert.FromBase64String(cipherText);
            using var aes = Aes.Create();
            aes.Key = AesKey;
            aes.IV = AesIv;
            aes.Padding = PaddingMode.PKCS7;

            using var decryptor = aes.CreateDecryptor();
            using var ms = new MemoryStream(buffer);
            using var cs = new CryptoStream(ms, decryptor, CryptoStreamMode.Read);
            using var sr = new StreamReader(cs, Encoding.UTF8);
            return sr.ReadToEnd();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Decryption failed: {ex.Message}");
            return string.Empty;
        }
    }

    public string EncryptLicenseKey(string plainText)
    {
        if (string.IsNullOrWhiteSpace(plainText))
            return string.Empty;

        try
        {
            using var aes = Aes.Create();
            aes.Key = AesKey;
            aes.IV = AesIv;
            aes.Padding = PaddingMode.PKCS7;

            using var encryptor = aes.CreateEncryptor();
            using var ms = new MemoryStream();
            using (var cs = new CryptoStream(ms, encryptor, CryptoStreamMode.Write))
            using (var sw = new StreamWriter(cs, Encoding.UTF8))
            {
                sw.Write(plainText);
            }
            return Convert.ToBase64String(ms.ToArray());
        }
        catch
        {
            return string.Empty;
        }
    }

    public string GetMachineHardwareId()
    {
        string guid = string.Empty;
        try
        {
            using (var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography"))
            {
                guid = key?.GetValue("MachineGuid")?.ToString() ?? string.Empty;
            }
        }
        catch { }

        if (string.IsNullOrWhiteSpace(guid))
        {
            guid = Environment.MachineName + "#" + Environment.ProcessorCount;
        }

        using (var sha256 = SHA256.Create())
        {
            var hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(guid));
            var hex = BitConverter.ToString(hash).Replace("-", "").ToUpper();
            return $"{hex.Substring(0, 4)}-{hex.Substring(4, 4)}-{hex.Substring(8, 4)}-{hex.Substring(12, 4)}";
        }
    }
}
