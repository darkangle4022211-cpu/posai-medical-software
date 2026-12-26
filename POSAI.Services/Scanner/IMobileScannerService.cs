using System;

namespace POSAI.Services.Scanner;

public class MobileScanEventArgs : EventArgs
{
    public string Destination { get; }
    public string ManagerUsername { get; }
    public byte[] PayloadBytes { get; }

    public MobileScanEventArgs(string destination, string managerUsername, byte[] payloadBytes)
    {
        Destination = destination;
        ManagerUsername = managerUsername;
        PayloadBytes = payloadBytes;
    }
}

public interface IMobileScannerService
{
    event EventHandler<MobileScanEventArgs>? ScanReceived;
    event EventHandler<string>? DeviceConnected;
    event EventHandler<int>? DeviceCountChanged;
    int ConnectedDevicesCount { get; }
    void Start(int port);
    void Stop();
}
