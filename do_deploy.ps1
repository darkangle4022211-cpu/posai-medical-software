Stop-Process -Name "POSAI", "POSAI.Online", "POSAI.Setup", "POSAI.Online.Setup" -Force -ErrorAction SilentlyContinue

echo "=== 1. Publishing Applications ==="
dotnet publish "d:\POSAI MEDICAL SOFTWARE\POSAI.App\POSAI.App.csproj" -c Release -r win-x64 --self-contained true
dotnet publish "d:\POSAI MEDICAL SOFTWARE\POSAI.Online\POSAI.Online.csproj" -c Release -r win-x64 --self-contained true

echo "=== 2. Updating Installer Payloads ==="
Compress-Archive -Path "d:\POSAI MEDICAL SOFTWARE\POSAI.App\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish\*" -DestinationPath "d:\POSAI MEDICAL SOFTWARE\POSAI.Setup\payload.zip" -Force
Compress-Archive -Path "d:\POSAI MEDICAL SOFTWARE\POSAI.Online\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish\*" -DestinationPath "d:\POSAI MEDICAL SOFTWARE\POSAI.Online.Setup\payload.zip" -Force

echo "=== 3. Publishing Installers ==="
dotnet publish "d:\POSAI MEDICAL SOFTWARE\POSAI.Setup\POSAI.Setup.csproj" -c Release -r win-x64 --self-contained true
dotnet publish "d:\POSAI MEDICAL SOFTWARE\POSAI.Online.Setup\POSAI.Online.Setup.csproj" -c Release -r win-x64 --self-contained true

echo "=== 4. Running Deployment Script ==="
powershell.exe -ExecutionPolicy Bypass -File "d:\POSAI MEDICAL SOFTWARE\deploy_to_desktop.ps1"
