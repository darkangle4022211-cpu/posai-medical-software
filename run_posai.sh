#!/usr/bin/env bash
# ==============================================================================
# POSAI Medical Software - Linux Launcher
# ==============================================================================
set -e

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
APP_DIR="$SCRIPT_DIR/POSAI.App/bin/Release/net6.0-windows10.0.19041.0/win-x64/publish"
EXE_PATH="$APP_DIR/POSAI.exe"

# 1. Kill any hung or frozen instances first
killall -9 POSAI.exe 2>/dev/null || true

# 2. Check Wine availability
WINE_CMD=""
if command -v wine64 >/dev/null 2>&1; then
    WINE_CMD="wine64"
elif command -v wine >/dev/null 2>&1; then
    WINE_CMD="wine"
elif flatpak info org.winehq.Wine >/dev/null 2>&1; then
    WINE_CMD="flatpak run org.winehq.Wine"
fi

if [ -z "$WINE_CMD" ]; then
    MSG="Wine is required to run POSAI on Linux.\n\nPlease open your terminal and run:\n  sudo apt update && sudo apt install -y wine64"
    echo "============================================================"
    echo " [ERROR] Wine is not installed!"
    echo "------------------------------------------------------------"
    echo -e "$MSG"
    echo "============================================================"
    if command -v zenity >/dev/null 2>&1 && [ -n "${DISPLAY:-}${WAYLAND_DISPLAY:-}" ]; then
        zenity --error --title="POSAI - Wine Required" \
            --text="<b>POSAI requires Wine to run on Linux.</b>\n\nPlease run this command in terminal to install it:\n\n<tt>sudo apt update &amp;&amp; sudo apt install -y wine64</tt>" \
            --width=460 2>/dev/null || true
    fi
    exit 1
fi

if [ ! -f "$EXE_PATH" ]; then
    echo "[-] POSAI.exe not found at: $EXE_PATH"
    exit 1
fi

# 3. 1920x1080 canvas accommodates the full 1366x800 dashboard with zero clipping
DESKTOP_RES="1920x1080"

echo "[+] Launching POSAI Medical Software in Full Desktop Canvas (${DESKTOP_RES})..."
cd "$APP_DIR"
exec "$WINE_CMD" explorer /desktop=POSAI,${DESKTOP_RES} "$EXE_PATH" "$@"
