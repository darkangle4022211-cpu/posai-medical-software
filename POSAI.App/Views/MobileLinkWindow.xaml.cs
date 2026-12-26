using QRCoder;
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using POSAI.Services.Scanner;

namespace POSAI.App.Views;

public partial class MobileLinkWindow : Window
{
    private readonly IMobileScannerService? _scanner;
    private readonly string _managerUsername;

    public MobileLinkWindow(string managerUsername, int port, IMobileScannerService scanner, string mistralApiKey, string mistralModel)
    {
        InitializeComponent();
        _managerUsername = managerUsername;
        _scanner = scanner;

        if (_scanner != null)
        {
            _scanner.ScanReceived += OnScanReceived;
            _scanner.DeviceCountChanged += OnDeviceCountChanged;
            DeviceCountText.Text = _scanner.ConnectedDevicesCount.ToString();
        }

        ManagerText.Text = managerUsername;
        PortText.Text = port.ToString();

        string localIp = GetLocalIpAddress();
        IpText.Text = localIp;

        // Try getting active Cloudflare HTTPS Tunnel URL
        string? cloudflareTunnelUrl = null;
        try
        {
            var tunnelService = new POSAI.Services.Scanner.CloudflareTunnelService();
            cloudflareTunnelUrl = tunnelService.EnsureTunnelStartedAsync(port).GetAwaiter().GetResult();
        }
        catch { }

        string targetBaseUrl = !string.IsNullOrEmpty(cloudflareTunnelUrl)
            ? cloudflareTunnelUrl
            : $"http://{localIp}:{port}";

        if (!string.IsNullOrEmpty(cloudflareTunnelUrl))
        {
            IpText.Text = cloudflareTunnelUrl;
        }

        // Compose URL payload
        string payloadJson = $"{targetBaseUrl}/app-v3?manager={Uri.EscapeDataString(managerUsername)}";

        try
        {
            using var qrGenerator = new QRCodeGenerator();
            using var qrCodeData = qrGenerator.CreateQrCode(payloadJson, QRCodeGenerator.ECCLevel.Q);
            using var qrCode = new QRCode(qrCodeData);
            using var qrCodeImage = qrCode.GetGraphic(20);

            using var ms = new MemoryStream();
            qrCodeImage.Save(ms, ImageFormat.Png);
            ms.Position = 0;

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = ms;
            bitmap.EndInit();
            bitmap.Freeze();

            QrCodeImage.Source = bitmap;
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Failed to generate QR Code: {ex.Message}", "QR Error", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnScanReceived(object? sender, MobileScanEventArgs e)
    {
        if (e.Destination.Equals("Test", StringComparison.OrdinalIgnoreCase) || 
            e.Destination.Equals("Cart", StringComparison.OrdinalIgnoreCase) || 
            e.Destination.Equals("Assistant", StringComparison.OrdinalIgnoreCase))
        {
            Dispatcher.Invoke(async () =>
            {
                if (SuccessOverlay.Visibility != Visibility.Visible)
                {
                    SuccessOverlay.Visibility = Visibility.Visible;
                    await System.Threading.Tasks.Task.Delay(2500);
                    try { Close(); } catch { }
                }
            });
        }
    }

    private void OnDeviceCountChanged(object? sender, int count)
    {
        Dispatcher.Invoke(() =>
        {
            DeviceCountText.Text = count.ToString();
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_scanner != null)
        {
            _scanner.ScanReceived -= OnScanReceived;
            _scanner.DeviceCountChanged -= OnDeviceCountChanged;
        }
        base.OnClosed(e);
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

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void Window_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
        {
            DragMove();
        }
    }
}

