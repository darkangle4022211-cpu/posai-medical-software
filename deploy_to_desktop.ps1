$ErrorActionPreference = "Stop"

Write-Host "=== 0. Stopping running apps ==="
Stop-Process -Name "POSAI" -Force -ErrorAction SilentlyContinue
Stop-Process -Name "POSAI.Online" -Force -ErrorAction SilentlyContinue

Write-Host "=== 1. Ensuring Fresh Publish Builds ==="
dotnet publish "POSAI.App\POSAI.App.csproj" -c Release -r win-x64 --self-contained true
dotnet publish "POSAI.Online\POSAI.Online.csproj" -c Release -r win-x64 --self-contained true

Write-Host "=== 2. Updating Installer Payloads ==="
Compress-Archive -Path "d:\POSAI MEDICAL SOFTWARE\POSAI.App\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish\*" -DestinationPath "d:\POSAI MEDICAL SOFTWARE\POSAI.Setup\payload.zip" -Force
Compress-Archive -Path "d:\POSAI MEDICAL SOFTWARE\POSAI.Online\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish\*" -DestinationPath "d:\POSAI MEDICAL SOFTWARE\POSAI.Online.Setup\payload.zip" -Force

Write-Host "=== 3. Publishing Installers ==="
dotnet publish "POSAI.Setup\POSAI.Setup.csproj" -c Release -r win-x64 --self-contained true
dotnet publish "POSAI.Online.Setup\POSAI.Online.Setup.csproj" -c Release -r win-x64 --self-contained true

$appPublishDir = "d:\POSAI MEDICAL SOFTWARE\POSAI.App\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish"
$onlinePublishDir = "d:\POSAI MEDICAL SOFTWARE\POSAI.Online\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish"
$setupExe = "d:\POSAI MEDICAL SOFTWARE\POSAI.Setup\bin\Release\net6.0-windows\win-x64\publish\POSAI.Setup.exe"
$onlineSetupExe = "d:\POSAI MEDICAL SOFTWARE\POSAI.Online.Setup\bin\Release\net6.0-windows\win-x64\publish\POSAI.Online.Setup.exe"

$desktopFolders = @('C:\Users\9.CO\Desktop', 'C:\Users\9.CO\OneDrive\Desktop')

Write-Host "=== 2. Updating Desktop Installers ==="
foreach ($df in $desktopFolders) {
    if (Test-Path $df) {
        Copy-Item -Path $setupExe -Destination "$df\POSAI.Setup.exe" -Force
        Copy-Item -Path $setupExe -Destination "$df\POSAI Setup.exe" -Force -ErrorAction SilentlyContinue
        Copy-Item -Path $onlineSetupExe -Destination "$df\POSAI Online Setup.exe" -Force
    }
}

Write-Host "=== 3. Deploying App Binaries directly to Installed Directories & Desktop Folders ==="
$targetOnlineDirs = @(
    'C:\Users\9.CO\OneDrive\Desktop\POSAI Cloud Software',
    'C:\POSAI Online'
)

$targetAppDirs = @(
    'C:\POSAI',
    'C:\Users\9.CO\AppData\Local\Programs\POSAI'
)

foreach ($dir in $targetOnlineDirs) {
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force }
    Write-Host "Updating POSAI Online in $dir..."
    Copy-Item -Path "$onlinePublishDir\*" -Destination $dir -Recurse -Force
}

foreach ($dir in $targetAppDirs) {
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force }
    Write-Host "Updating POSAI App in $dir..."
    Copy-Item -Path "$appPublishDir\*" -Destination $dir -Recurse -Force
}

Write-Host "=== 4. Updating Desktop Shortcuts ==="
$sh = New-Object -ComObject WScript.Shell

foreach ($df in $desktopFolders) {
    if (Test-Path $df) {
        # POSAI Cloud Software.lnk
        $lnk1 = $sh.CreateShortcut("$df\POSAI Cloud Software.lnk")
        $lnk1.TargetPath = 'C:\Users\9.CO\OneDrive\Desktop\POSAI Cloud Software\POSAI.Online.exe'
        $lnk1.WorkingDirectory = 'C:\Users\9.CO\OneDrive\Desktop\POSAI Cloud Software'
        if (Test-Path 'C:\Users\9.CO\OneDrive\Desktop\POSAI Cloud Software\Assets\posai_cloud_icon.ico') {
            $lnk1.IconLocation = 'C:\Users\9.CO\OneDrive\Desktop\POSAI Cloud Software\Assets\posai_cloud_icon.ico,0'
        }
        $lnk1.Save()

        # POSAI Online.lnk
        $lnk2 = $sh.CreateShortcut("$df\POSAI Online.lnk")
        $lnk2.TargetPath = 'C:\POSAI Online\POSAI.Online.exe'
        $lnk2.WorkingDirectory = 'C:\POSAI Online'
        $lnk2.Save()

        # POSAI Pharmacy.lnk
        $lnk3 = $sh.CreateShortcut("$df\POSAI Pharmacy.lnk")
        $lnk3.TargetPath = 'C:\POSAI\POSAI.exe'
        $lnk3.WorkingDirectory = 'C:\POSAI'
        $lnk3.Save()
    }
}

Write-Host "=== Complete Desktop Deployment Successful! ==="
