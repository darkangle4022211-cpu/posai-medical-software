---
name: open-desktop-app
description: >-
  Opens a desktop application on the user's PC using PowerShell when the user asks to "open [app]".
---

# Open Desktop App

## Overview
When the user asks you to "open [app]" (e.g. "open whatsapp", "open chrome"), you must use PowerShell to open the application on their PC.

## Instructions
1. Determine the process name or executable name for the requested app (e.g., `whatsapp`, `chrome`, `msedge`, `calc`).
2. Use the `run_command` tool to execute `Start-Process "<appname>"`. If it is a Windows Store app like WhatsApp, you might use `Start-Process "whatsapp:"`.
3. If it fails, try searching for the executable or launching via shell.
4. Confirm to the user that the app has been opened.
