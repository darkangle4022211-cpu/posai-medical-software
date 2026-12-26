$ErrorActionPreference = "Stop"
Write-Host "=== 0. Stopping running apps ==="
Stop-Process -Name "POSAI", "POSAI.Setup" -Force -ErrorAction SilentlyContinue

Write-Host "=== 1. Ensuring Fresh Publish Builds ==="
dotnet publish "POSAI.App\POSAI.App.csproj" -c Release -r win-x64 --self-contained true

Write-Host "=== 2. Updating Installer Payloads ==="
Compress-Archive -Path "d:\POSAI MEDICAL SOFTWARE\POSAI.App\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish\*" -DestinationPath "d:\POSAI MEDICAL SOFTWARE\POSAI.Setup\payload.zip" -Force

Write-Host "=== 3. Publishing Installers ==="
dotnet publish "POSAI.Setup\POSAI.Setup.csproj" -c Release -r win-x64 --self-contained true

$appPublishDir = "d:\POSAI MEDICAL SOFTWARE\POSAI.App\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish"
$setupExe = "d:\POSAI MEDICAL SOFTWARE\POSAI.Setup\bin\Release\net6.0-windows\win-x64\publish\POSAI.Setup.exe"

$desktopFolders = @('C:\Users\9.CO\Desktop', 'C:\Users\9.CO\OneDrive\Desktop')

Write-Host "=== 4. Updating Desktop Installers ==="
foreach ($df in $desktopFolders) {
    if (Test-Path $df) {
        Copy-Item -Path $setupExe -Destination "$df\POSAI.Setup.exe" -Force
        Copy-Item -Path $setupExe -Destination "$df\POSAI Setup.exe" -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "=== 5. Deploying App Binaries ==="
$targetAppDirs = @('C:\POSAI', 'C:\Users\9.CO\AppData\Local\Programs\POSAI')

foreach ($dir in $targetAppDirs) {
    if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force }
    Write-Host "Updating POSAI App in $dir..."
    Copy-Item -Path "$appPublishDir\*" -Destination $dir -Recurse -Force
}

Write-Host "=== 6. Updating Desktop Shortcuts ==="
$sh = New-Object -ComObject WScript.Shell
foreach ($df in $desktopFolders) {
    if (Test-Path $df) {
        $lnk3 = $sh.CreateShortcut("$df\POSAI Pharmacy.lnk")
        $lnk3.TargetPath = 'C:\POSAI\POSAI.exe'
        $lnk3.WorkingDirectory = 'C:\POSAI'
        $lnk3.Save()
    }
}

Write-Host "=== Offline Deployment Successful! ==="
