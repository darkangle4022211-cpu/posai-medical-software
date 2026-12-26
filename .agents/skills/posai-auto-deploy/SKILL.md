---
name: posai-auto-deploy
description: >-
  Automatically compiles, packages, and deploys the POSAI application (both Local App and Online versions) to the user's desktop testing environment after any code modifications.
---

# POSAI Auto Deploy

## Overview
This skill automates the deployment of the POSAI application to the desktop testing environment. It should be triggered automatically by the agent after modifying any code within the POSAI projects (Core, Data, Services, App, Online, etc.). It terminates running instances, performs a full recompile, updates setup payloads, and invokes the deployment script.

## Dependencies
None. This skill uses standard PowerShell and .NET commands.

## Quick Start
Whenever you finish writing or modifying code in this workspace, simply execute this workflow. You do not need the user to prompt you to do this—do it proactively!

## Workflow

Follow these steps exactly, without asking the user for intermediate confirmation. Do this silently, only reporting success at the end, unless an error occurs.

### 1. Stop Running Instances
You must forcefully terminate any running POSAI applications so that the DLLs and executables are not locked during compilation or deployment.
Use the `run_command` tool to execute:
`Stop-Process -Name "POSAI", "POSAI.Online", "POSAI.Setup", "POSAI.Online.Setup" -Force -ErrorAction SilentlyContinue`

### 2. Publish Both Applications
Run `dotnet publish` on both applications using `run_command` in the background (wait for them to finish):
1. `dotnet publish "d:\POSAI MEDICAL SOFTWARE\POSAI.App\POSAI.App.csproj" -c Release -r win-x64 --self-contained true`
2. `dotnet publish "d:\POSAI MEDICAL SOFTWARE\POSAI.Online\POSAI.Online.csproj" -c Release -r win-x64 --self-contained true`

### 3. Update Installer Payloads
Zip the newly published binaries into the installer payloads:
1. `Compress-Archive -Path "d:\POSAI MEDICAL SOFTWARE\POSAI.App\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish\*" -DestinationPath "d:\POSAI MEDICAL SOFTWARE\POSAI.Setup\payload.zip" -Force`
2. `Compress-Archive -Path "d:\POSAI MEDICAL SOFTWARE\POSAI.Online\bin\Release\net6.0-windows10.0.19041.0\win-x64\publish\*" -DestinationPath "d:\POSAI MEDICAL SOFTWARE\POSAI.Online.Setup\payload.zip" -Force`

### 4. Publish Both Installers
Run `dotnet publish` on both setup applications:
1. `dotnet publish "d:\POSAI MEDICAL SOFTWARE\POSAI.Setup\POSAI.Setup.csproj" -c Release -r win-x64 --self-contained true`
2. `dotnet publish "d:\POSAI MEDICAL SOFTWARE\POSAI.Online.Setup\POSAI.Online.Setup.csproj" -c Release -r win-x64 --self-contained true`

### 5. Run the Desktop Deployment Script
Finally, execute the user's custom deployment script to distribute the files to the Desktop:
`powershell.exe -ExecutionPolicy Bypass -File "d:\POSAI MEDICAL SOFTWARE\deploy_to_desktop.ps1"`

### 6. Notify the User
If any of the above commands fail with a non-zero exit code (e.g., compile errors or locked files), halt immediately and present the raw error logs to the user.
If all commands succeed, give the user a brief, positive confirmation that the desktop environment has been updated with their latest changes.

## Common Mistakes
- **Forgetting to stop processes first:** If you don't run `Stop-Process`, `deploy_to_desktop.ps1` will fail because it cannot overwrite running `.exe` files.
- **Skipping the payload zipping:** If you only publish the apps but don't zip them into `payload.zip` and publish the setups, the installers will contain stale code.
