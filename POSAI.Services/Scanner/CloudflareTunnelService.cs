using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace POSAI.Services.Scanner;

public interface ICloudflareTunnelService
{
    string? PublicUrl { get; }
    Task<string?> EnsureTunnelStartedAsync(int localPort);
    void StopTunnel();
}

public sealed class CloudflareTunnelService : ICloudflareTunnelService, IDisposable
{
    private Process? _tunnelProcess;
    public string? PublicUrl { get; private set; }

    public async Task<string?> EnsureTunnelStartedAsync(int localPort)
    {
        if (!string.IsNullOrEmpty(PublicUrl) && _tunnelProcess != null && !_tunnelProcess.HasExited)
        {
            return PublicUrl;
        }

        StopTunnel();

        var exePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "POSAI", "cloudflared.exe");

        // Copy from C:\POSAI\cloudflared.exe if present
        if (!File.Exists(exePath))
        {
            var installPath = @"C:\POSAI\cloudflared.exe";
            if (File.Exists(installPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(exePath)!);
                File.Copy(installPath, exePath, true);
            }
        }

        if (!File.Exists(exePath))
        {
            return null;
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = $"tunnel --url http://localhost:{localPort}",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            var tcs = new TaskCompletionSource<string?>();
            _tunnelProcess = new Process { StartInfo = psi };

            DataReceivedEventHandler handler = (sender, e) =>
            {
                if (string.IsNullOrEmpty(e.Data)) return;

                var match = Regex.Match(e.Data, @"https://[a-zA-Z0-9-]+\.trycloudflare\.com");
                if (match.Success)
                {
                    PublicUrl = match.Value;
                    tcs.TrySetResult(PublicUrl);
                }
            };

            _tunnelProcess.OutputDataReceived += handler;
            _tunnelProcess.ErrorDataReceived += handler;

            _tunnelProcess.Start();
            _tunnelProcess.BeginOutputReadLine();
            _tunnelProcess.BeginErrorReadLine();

            // Wait up to 12 seconds for tunnel URL
            var completedTask = await Task.WhenAny(tcs.Task, Task.Delay(12000)).ConfigureAwait(false);
            if (completedTask == tcs.Task)
            {
                return await tcs.Task.ConfigureAwait(false);
            }
        }
        catch { }

        return PublicUrl;
    }

    public void StopTunnel()
    {
        try
        {
            if (_tunnelProcess != null && !_tunnelProcess.HasExited)
            {
                _tunnelProcess.Kill();
                _tunnelProcess.Dispose();
            }
        }
        catch { }
        finally
        {
            _tunnelProcess = null;
        }
    }

    public void Dispose() => StopTunnel();
}
