using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace POSAI.Services.Scanner;

public sealed class MobileScannerListenerService : IMobileScannerService, IDisposable
{
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private bool _isRunning;
    private int _port;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _activeDevices = new();

    public event EventHandler<MobileScanEventArgs>? ScanReceived;
    public event EventHandler<string>? DeviceConnected;
    public event EventHandler<int>? DeviceCountChanged;

    public int ConnectedDevicesCount => System.Linq.Enumerable.Count(_activeDevices, kv => (DateTime.Now - kv.Value).TotalSeconds < 15);

    public void Start(int port)
    {
        if (_isRunning) return;

        _port = port;

        // Try to bind with SO_REUSEADDR to handle TIME_WAIT from previous instance
        if (!TryStartListener(port))
        {
            // Port still held — kill any leftover POSAI processes and wait briefly
            try
            {
                foreach (var proc in System.Diagnostics.Process.GetProcessesByName("POSAI"))
                {
                    if (proc.Id != Environment.ProcessId)
                    {
                        try { proc.Kill(); } catch { }
                    }
                }
                Thread.Sleep(500);
            }
            catch { }

            // Second attempt after clearing the port
            if (!TryStartListener(port))
            {
                throw new InvalidOperationException(
                    $"Failed to start scanner TCP listener on port {port}. " +
                    $"The port is still in use by another application.");
            }
        }
    }

    private bool TryStartListener(int port)
    {
        try
        {
            _listener = new TcpListener(IPAddress.Any, port);
            _listener.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _listener.Start();
            _isRunning = true;
            _cts = new CancellationTokenSource();
            Task.Run(() => ListenLoopAsync(_cts.Token));
            return true;
        }
        catch
        {
            _listener = null;
            return false;
        }
    }

    private async Task ListenLoopAsync(CancellationToken ct)
    {
        while (_isRunning && _listener != null)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                _ = Task.Run(() => HandleClientAsync(client), ct);
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (Exception)
            {
                // Continue listening
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client)
    {
        using (client)
        using (var stream = client.GetStream())
        {
            try
            {
                // Read headers until double CRLF
                var headerBuffer = new List<byte>();
                var tempBuffer = new byte[1];
                var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

                while (true)
                {
                    int read;
                    try
                    {
                        read = await stream.ReadAsync(tempBuffer, 0, 1, cts.Token).ConfigureAwait(false);
                    }
                    catch
                    {
                        return; // Timeout or cancelled
                    }

                    if (read == 0) return;
                    headerBuffer.Add(tempBuffer[0]);

                    // Fast-fail if the first byte isn't a valid HTTP method character (e.g., TLS Handshake 0x16)
                    if (headerBuffer.Count == 1 && (headerBuffer[0] < 65 || headerBuffer[0] > 90))
                    {
                        return; // Not a valid HTTP method
                    }

                    if (headerBuffer.Count >= 4 &&
                        headerBuffer[headerBuffer.Count - 4] == 13 && // \r
                        headerBuffer[headerBuffer.Count - 3] == 10 && // \n
                        headerBuffer[headerBuffer.Count - 2] == 13 && // \r
                        headerBuffer[headerBuffer.Count - 1] == 10)   // \n
                    {
                        break;
                    }
                }

                var headerStr = Encoding.UTF8.GetString(headerBuffer.ToArray());
                var lines = headerStr.Split(new[] { "\r\n" }, StringSplitOptions.None);
                
                string requestLine = lines.Length > 0 ? lines[0] : "";
                string clientIp = ((IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString();
                int oldCount = ConnectedDevicesCount;
                _activeDevices[clientIp] = DateTime.Now;
                if (ConnectedDevicesCount != oldCount) DeviceCountChanged?.Invoke(this, ConnectedDevicesCount);
                
                if (requestLine.StartsWith("OPTIONS"))
                {
                    // Handle CORS preflight
                    var corsResponse = "HTTP/1.1 204 No Content\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: POST, GET, OPTIONS\r\nAccess-Control-Allow-Headers: *\r\nConnection: close\r\n\r\n";
                    var corsBytes = Encoding.UTF8.GetBytes(corsResponse);
                    await stream.WriteAsync(corsBytes, 0, corsBytes.Length).ConfigureAwait(false);
                    return;
                }

                if (requestLine.StartsWith("GET /ping"))
                {
                    DeviceConnected?.Invoke(this, "Mobile device connected");
                    var pingResponse = "{\"status\":\"ok\"}";
                    var pingBytes = Encoding.UTF8.GetBytes(pingResponse);
                    var pingHeader = $"HTTP/1.1 200 OK\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\nAccess-Control-Allow-Headers: *\r\nContent-Type: application/json\r\nContent-Length: {pingBytes.Length}\r\nConnection: close\r\n\r\n";
                    var pingHeaderBytes = Encoding.UTF8.GetBytes(pingHeader);
                    await stream.WriteAsync(pingHeaderBytes, 0, pingHeaderBytes.Length).ConfigureAwait(false);
                    await stream.WriteAsync(pingBytes, 0, pingBytes.Length).ConfigureAwait(false);
                    return;
                }
                
                if (requestLine.StartsWith("GET ") && !requestLine.StartsWith("GET /ping"))
                {
                    DeviceConnected?.Invoke(this, "Mobile device connected");
                    string html = WebAppTemplate.GetHtml(GetLocalIpAddress(), _port);
                    var htmlBytes = Encoding.UTF8.GetBytes(html);
                    var htmlHeader = $"HTTP/1.1 200 OK\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\nAccess-Control-Allow-Headers: *\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {htmlBytes.Length}\r\nConnection: close\r\n\r\n";
                    var htmlHeaderBytes = Encoding.UTF8.GetBytes(htmlHeader);
                    
                    await stream.WriteAsync(htmlHeaderBytes, 0, htmlHeaderBytes.Length).ConfigureAwait(false);
                    await stream.WriteAsync(htmlBytes, 0, htmlBytes.Length).ConfigureAwait(false);
                    return;
                }

                if (!requestLine.StartsWith("POST "))
                {
                    // Ignore GET /favicon.ico, OPTIONS, etc.
                    var okHeader = "HTTP/1.1 200 OK\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\nAccess-Control-Allow-Headers: *\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    var okBytes = Encoding.UTF8.GetBytes(okHeader);
                    await stream.WriteAsync(okBytes, 0, okBytes.Length).ConfigureAwait(false);
                    return;
                }

                // Parse headers & query string
                long contentLength = 0;
                string destination = "Cart";
                string managerUsername = "Unknown";

                if (requestLine.Contains("?"))
                {
                    try
                    {
                        int qIdx = requestLine.IndexOf('?');
                        int spIdx = requestLine.IndexOf(' ', qIdx);
                        string queryString = spIdx != -1 ? requestLine.Substring(qIdx + 1, spIdx - qIdx - 1) : requestLine.Substring(qIdx + 1);
                        var queryPairs = queryString.Split('&', StringSplitOptions.RemoveEmptyEntries);
                        foreach (var pair in queryPairs)
                        {
                            var parts = pair.Split('=', 2);
                            if (parts.Length == 2)
                            {
                                var key = Uri.UnescapeDataString(parts[0]);
                                var val = Uri.UnescapeDataString(parts[1]);
                                if (key.Equals("destination", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(val))
                                    destination = val;
                                else if (key.Equals("manager", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(val))
                                    managerUsername = val;
                            }
                        }
                    }
                    catch { }
                }

                foreach (var line in lines)
                {
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    {
                        long.TryParse(line.Substring("Content-Length:".Length).Trim(), out contentLength);
                    }
                    else if (line.StartsWith("X-Target-Destination:", StringComparison.OrdinalIgnoreCase))
                    {
                        var val = line.Substring("X-Target-Destination:".Length).Trim();
                        if (!string.IsNullOrWhiteSpace(val)) destination = val;
                    }
                    else if (line.StartsWith("X-Manager-Username:", StringComparison.OrdinalIgnoreCase))
                    {
                        var val = line.Substring("X-Manager-Username:".Length).Trim();
                        if (!string.IsNullOrWhiteSpace(val)) managerUsername = val;
                    }
                }

                if (contentLength >= 0)
                {
                    var bodyBytes = new byte[contentLength];
                    int totalRead = 0;
                    if (contentLength > 0)
                    {
                        while (totalRead < contentLength)
                        {
                            int read = await stream.ReadAsync(bodyBytes, totalRead, (int)contentLength - totalRead).ConfigureAwait(false);
                            if (read == 0) break;
                            totalRead += read;
                        }
                    }

                    if (totalRead == contentLength)
                    {
                        ScanReceived?.Invoke(this, new MobileScanEventArgs(destination, managerUsername, bodyBytes));

                        // Send success response
                        var responseBody = "{\"success\":true}";
                        var responseBytes = Encoding.UTF8.GetBytes(responseBody);
                        var responseHeader = $"HTTP/1.1 200 OK\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\nAccess-Control-Allow-Headers: *\r\nContent-Type: application/json\r\nContent-Length: {responseBytes.Length}\r\nConnection: close\r\n\r\n";
                        var responseHeaderBytes = Encoding.UTF8.GetBytes(responseHeader);

                        await stream.WriteAsync(responseHeaderBytes, 0, responseHeaderBytes.Length).ConfigureAwait(false);
                        await stream.WriteAsync(responseBytes, 0, responseBytes.Length).ConfigureAwait(false);
                    }
                    else
                    {
                        SendError(stream, 400, "Incomplete payload");
                    }
                }
                else
                {
                    SendError(stream, 400, "Invalid payload length");
                }
            }
            catch (Exception ex)
            {
                SendError(stream, 500, ex.Message);
            }
        }
    }

    private void SendError(NetworkStream stream, int statusCode, string message)
    {
        try
        {
            var responseBody = $"{{\"error\":\"{message}\"}}";
            var responseBytes = Encoding.UTF8.GetBytes(responseBody);
            var statusText = statusCode == 400 ? "Bad Request" : "Internal Server Error";
            var responseHeader = $"HTTP/1.1 {statusCode} {statusText}\r\nAccess-Control-Allow-Origin: *\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\nAccess-Control-Allow-Headers: *\r\nContent-Type: application/json\r\nContent-Length: {responseBytes.Length}\r\nConnection: close\r\n\r\n";
            var responseHeaderBytes = Encoding.UTF8.GetBytes(responseHeader);

            stream.Write(responseHeaderBytes, 0, responseHeaderBytes.Length);
            stream.Write(responseBytes, 0, responseBytes.Length);
        }
        catch { }
    }

    public void Stop()
    {
        _isRunning = false;
        _cts?.Cancel();
        try
        {
            _listener?.Stop();
        }
        catch { }
    }

    public void Dispose()
    {
        Stop();
    }

    private static string GetLocalIpAddress()
    {
        try
        {
            string? fallbackIp = null;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus == OperationalStatus.Up && 
                    ni.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                {
                    string name = ni.Name.ToLowerInvariant();
                    string desc = ni.Description.ToLowerInvariant();

                    if (name.Contains("vmware") || desc.Contains("vmware") ||
                        name.Contains("virtual") || desc.Contains("virtual") ||
                        name.Contains("vethernet") || desc.Contains("vethernet") ||
                        name.Contains("hyper-v") || desc.Contains("hyper-v") ||
                        name.Contains("wsl") || desc.Contains("wsl") ||
                        name.Contains("zerotier") || desc.Contains("zerotier") ||
                        name.Contains("docker") || desc.Contains("docker") ||
                        name.Contains("tap") || desc.Contains("vpn"))
                    {
                        continue;
                    }

                    var props = ni.GetIPProperties();
                    foreach (var addr in props.UnicastAddresses)
                    {
                        if (addr.Address.AddressFamily == AddressFamily.InterNetwork)
                        {
                            string ip = addr.Address.ToString();
                            if (ip.StartsWith("127.") || ip.StartsWith("169.254.")) continue;

                            if (props.GatewayAddresses.Count > 0 && System.Linq.Enumerable.Any(props.GatewayAddresses, g => g.Address != null && g.Address.ToString() != "0.0.0.0"))
                            {
                                return ip;
                            }

                            fallbackIp ??= ip;
                        }
                    }
                }
            }
            if (!string.IsNullOrEmpty(fallbackIp)) return fallbackIp;
        }
        catch { }

        try
        {
            var host = Dns.GetHostEntry(Dns.GetHostName());
            foreach (var ip in host.AddressList)
            {
                if (ip.AddressFamily == AddressFamily.InterNetwork)
                {
                    string ipStr = ip.ToString();
                    if (!ipStr.StartsWith("127.") && !ipStr.StartsWith("169.254."))
                    {
                        return ipStr;
                    }
                }
            }
        }
        catch { }

        return "127.0.0.1";
    }
}
