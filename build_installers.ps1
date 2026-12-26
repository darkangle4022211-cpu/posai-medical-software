$ErrorActionPreference = "Stop"

Write-Host "=== 1. Publishing POSAI.App Payload ==="
dotnet publish "POSAI.App\POSAI.App.csproj" -c Release -r win-x64 --self-contained true

$appPublishDir = "POSAI.App\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish"
$appPayloadZip = "POSAI.Setup\payload.zip"

if (Test-Path $appPayloadZip) { Remove-Item $appPayloadZip -Force }
Write-Host "Creating payload.zip for POSAI.Setup..."
Compress-Archive -Path "$appPublishDir\*" -DestinationPath $appPayloadZip -Force

Write-Host "=== 2. Publishing POSAI.Online Payload ==="
dotnet publish "POSAI.Online\POSAI.Online.csproj" -c Release -r win-x64 --self-contained true

$onlinePublishDir = "POSAI.Online\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish"
$onlinePayloadZip = "POSAI.Online.Setup\payload.zip"

if (Test-Path $onlinePayloadZip) { Remove-Item $onlinePayloadZip -Force }
Write-Host "Creating payload.zip for POSAI.Online.Setup..."
Compress-Archive -Path "$onlinePublishDir\*" -DestinationPath $onlinePayloadZip -Force

Write-Host "=== 3. Building Standalone POSAI.Setup.exe Installer ==="
dotnet publish "POSAI.Setup\POSAI.Setup.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o "POSAI_Setup"
Copy-Item "POSAI_Setup\POSAI.Setup.exe" "POSAI.Setup.exe" -Force

Write-Host "=== 4. Building Standalone POSAI.Online.Setup.exe Installer ==="
dotnet publish "POSAI.Online.Setup\POSAI.Online.Setup.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o "dist\online_setup"

Write-Host "=== All Installers Built Successfully ==="
