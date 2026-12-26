#!/usr/bin/env bash
# ==============================================================================
# POSAI Medical Software - Linux .deb Package Builder
# ==============================================================================
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
WORKSPACE_ROOT="$SCRIPT_DIR"

APP_NAME="posai"
DISPLAY_NAME="POSAI Medical Software"
VERSION="1.0.2"
ARCH="amd64"
PKG_NAME="${APP_NAME}_${VERSION}_${ARCH}"

SOURCE_PUBLISH_DIR="$WORKSPACE_ROOT/POSAI.App/bin/Release/net6.0-windows10.0.19041.0/win-x64/publish"
OUTPUT_DIR="$WORKSPACE_ROOT/dist/deb"
DEB_OUTPUT="$OUTPUT_DIR/${PKG_NAME}.deb"
ROOT_DEB_OUTPUT="$WORKSPACE_ROOT/${PKG_NAME}.deb"

echo "============================================================"
echo " Building Debian package for: ${DISPLAY_NAME} v${VERSION}"
echo "============================================================"

# 1. Validate Source Files
if [ ! -d "$SOURCE_PUBLISH_DIR" ] || [ ! -f "$SOURCE_PUBLISH_DIR/POSAI.exe" ]; then
    echo "[-] Publish directory or POSAI.exe not found at:"
    echo "    $SOURCE_PUBLISH_DIR"
    echo "    Checking if fallback payload exists..."
    
    if [ -f "$WORKSPACE_ROOT/POSAI.Setup/payload.zip" ]; then
        echo "[+] Found payload.zip. Extracting to temporary publish directory..."
        FALLBACK_DIR="/tmp/posai_publish_extracted"
        rm -rf "$FALLBACK_DIR"
        mkdir -p "$FALLBACK_DIR"
        unzip -q "$WORKSPACE_ROOT/POSAI.Setup/payload.zip" -d "$FALLBACK_DIR"
        SOURCE_PUBLISH_DIR="$FALLBACK_DIR"
    else
        echo "[!] Error: No pre-compiled binaries found to package."
        exit 1
    fi
fi

echo "[+] Using source binaries from: $SOURCE_PUBLISH_DIR"

# 2. Setup Staging Directory in /tmp (guarantees native Linux permissions)
STAGING_DIR="$(mktemp -d /tmp/posai_deb_staging.XXXXXX)"
cleanup() {
    rm -rf "$STAGING_DIR"
    if [ -d "/tmp/posai_publish_extracted" ]; then
        rm -rf "/tmp/posai_publish_extracted"
    fi
}
trap cleanup EXIT

echo "[+] Created staging directory: $STAGING_DIR"

# 3. Create Package Directory Tree
mkdir -p "$STAGING_DIR/DEBIAN"
mkdir -p "$STAGING_DIR/opt/posai"
mkdir -p "$STAGING_DIR/usr/bin"
mkdir -p "$STAGING_DIR/usr/share/applications"
mkdir -p "$STAGING_DIR/usr/share/pixmaps"

for size in 16 32 48 64 128 256 512; do
    mkdir -p "$STAGING_DIR/usr/share/icons/hicolor/${size}x${size}/apps"
done

# 4. Copy Application Payload into /opt/posai
echo "[+] Copying application binaries to /opt/posai..."
cp -r "$SOURCE_PUBLISH_DIR"/* "$STAGING_DIR/opt/posai/"

# Set appropriate permissions
find "$STAGING_DIR/opt/posai" -type d -exec chmod 755 {} +
find "$STAGING_DIR/opt/posai" -type f -exec chmod 644 {} +
chmod 755 "$STAGING_DIR/opt/posai/POSAI.exe"
if [ -f "$STAGING_DIR/opt/posai/createdump.exe" ]; then
    chmod 755 "$STAGING_DIR/opt/posai/createdump.exe"
fi

# 5. Generate and Install Application Icons
ICON_SRC="$WORKSPACE_ROOT/POSAI.App/Assets/logo.png"
if [ -f "$ICON_SRC" ]; then
    echo "[+] Generating desktop icons from $ICON_SRC..."
    python3 - <<EOF
from PIL import Image
import os

src_path = "$ICON_SRC"
staging = "$STAGING_DIR"
sizes = [16, 32, 48, 64, 128, 256, 512]

with Image.open(src_path) as img:
    # Save pixmaps icon
    img.resize((256, 256), Image.Resampling.LANCZOS).save(os.path.join(staging, "usr/share/pixmaps/posai.png"))
    
    # Save hicolor icons
    for s in sizes:
        dest_dir = os.path.join(staging, f"usr/share/icons/hicolor/{s}x{s}/apps")
        dest_path = os.path.join(dest_dir, "posai.png")
        img.resize((s, s), Image.Resampling.LANCZOS).save(dest_path)
EOF
else
    echo "[!] Warning: logo.png not found, creating placeholder icon..."
    touch "$STAGING_DIR/usr/share/pixmaps/posai.png"
fi

# 6. Create Desktop Launcher Entry
cat > "$STAGING_DIR/usr/share/applications/posai.desktop" << 'EOF'
[Desktop Entry]
Version=1.0
Type=Application
Name=POSAI Medical Software
GenericName=Pharmacy & Clinic POS Management
Comment=Intelligent pharmacy and medical POS management software (Offline)
Exec=posai %U
Icon=posai
Terminal=false
Categories=Office;MedicalSoftware;Database;Finance;
StartupNotify=true
StartupWMClass=POSAI.exe
Keywords=posai;medical;pharmacy;pos;billing;clinic;
EOF
chmod 644 "$STAGING_DIR/usr/share/applications/posai.desktop"

# 7. Create Binary Launcher Wrapper (/usr/bin/posai)
cat > "$STAGING_DIR/usr/bin/posai" << 'EOF'
#!/usr/bin/env bash
# ==============================================================================
# POSAI Medical Software - Linux Launcher
# ==============================================================================
set -e

APP_NAME="POSAI Medical Software"
OPT_DIR="/opt/posai"
EXE_PATH="${OPT_DIR}/POSAI.exe"

# 1. Locate Wine
WINE_CMD=""
if command -v wine64 >/dev/null 2>&1; then
    WINE_CMD="wine64"
elif command -v wine >/dev/null 2>&1; then
    WINE_CMD="wine"
fi

if [ -z "$WINE_CMD" ]; then
    MSG="POSAI Medical Software requires Wine to run on Linux.\n\nPlease install Wine by running:\n  sudo apt update && sudo apt install -y wine wine64"
    echo -e "\n[ERROR] ${MSG}\n" >&2

    if [ -n "$DISPLAY" ] || [ -n "$WAYLAND_DISPLAY" ]; then
        if command -v zenity >/dev/null 2>&1; then
            zenity --error --title="POSAI - Dependency Missing" \
                --text="<b>POSAI Medical Software requires Wine.</b>\n\nPlease run the following command in your terminal to install it:\n\n<tt>sudo apt update && sudo apt install -y wine wine64</tt>" \
                --width=450 2>/dev/null || true
        elif command -v kdialog >/dev/null 2>&1; then
            kdialog --error "POSAI Medical Software requires Wine.\n\nPlease run:\nsudo apt update && sudo apt install -y wine wine64" 2>/dev/null || true
        elif command -v notify-send >/dev/null 2>&1; then
            notify-send -u critical "POSAI Error" "Wine is required. Run: sudo apt install wine" 2>/dev/null || true
        fi
    fi
    exit 1
fi

# 2. Setup isolated user Wineprefix
XDG_DATA_HOME="${XDG_DATA_HOME:-$HOME/.local/share}"
POSAI_HOME="${XDG_DATA_HOME}/posai"
POSAI_WINEPREFIX="${POSAI_HOME}/wineprefix"
POSAI_DATA_LINK="${POSAI_HOME}/data"
POSAI_LOGS_LINK="${POSAI_HOME}/logs"

mkdir -p "${POSAI_HOME}"

export WINEPREFIX="${POSAI_WINEPREFIX}"
export WINEARCH="win64"
export WINEDEBUG="-all"

# Initialize wine prefix if running for the first time
if [ ! -d "${POSAI_WINEPREFIX}" ]; then
    echo "[POSAI] Initializing POSAI environment for first launch... Please wait."
    if command -v wineboot >/dev/null 2>&1; then
        wineboot -u >/dev/null 2>&1 || true
    fi
fi

# POSAI data directory inside wine AppData
WINE_USER="$(whoami 2>/dev/null || echo "user")"
WINE_APPDATA_POSAI="${POSAI_WINEPREFIX}/drive_c/users/${WINE_USER}/AppData/Local/POSAI"
mkdir -p "${WINE_APPDATA_POSAI}" 2>/dev/null || true

# Symlink user-friendly data paths
if [ ! -e "${POSAI_DATA_LINK}" ] && [ -d "${WINE_APPDATA_POSAI}" ]; then
    ln -s "${WINE_APPDATA_POSAI}" "${POSAI_DATA_LINK}" 2>/dev/null || true
fi
if [ ! -e "${POSAI_LOGS_LINK}" ] && [ -d "${WINE_APPDATA_POSAI}/Logs" ]; then
    ln -s "${WINE_APPDATA_POSAI}/Logs" "${POSAI_LOGS_LINK}" 2>/dev/null || true
fi

# 3. Launch POSAI
cd "${OPT_DIR}"
exec "${WINE_CMD}" "${EXE_PATH}" "$@"
EOF
chmod 755 "$STAGING_DIR/usr/bin/posai"

# 8. Create DEBIAN/control
INSTALLED_SIZE="$(du -s --exclude=DEBIAN "$STAGING_DIR" | awk '{print $1}')"

cat > "$STAGING_DIR/DEBIAN/control" << EOF
Package: ${APP_NAME}
Version: ${VERSION}
Section: utils
Priority: optional
Architecture: ${ARCH}
Maintainer: POSAI Team <hamza@posai.local>
Depends: wine | wine64 | wine-stable | wine-development
Recommends: zenity
Installed-Size: ${INSTALLED_SIZE}
Homepage: https://posai.local
Description: POSAI Medical Software (Offline Version)
 POSAI is an intelligent pharmacy and medical clinic management software
 featuring fast point-of-sale billing, inventory tracking, batch expiry
 management, and offline SQLite database storage.
EOF
chmod 644 "$STAGING_DIR/DEBIAN/control"

# 9. Create DEBIAN/postinst
cat > "$STAGING_DIR/DEBIAN/postinst" << 'EOF'
#!/bin/sh
set -e

# Update desktop application database
if [ -x /usr/bin/update-desktop-database ]; then
    update-desktop-database -q /usr/share/applications || true
fi

# Update icon cache
if [ -x /usr/bin/gtk-update-icon-cache ]; then
    gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
fi

exit 0
EOF
chmod 755 "$STAGING_DIR/DEBIAN/postinst"

# 10. Create DEBIAN/postrm
cat > "$STAGING_DIR/DEBIAN/postrm" << 'EOF'
#!/bin/sh
set -e

if [ "$1" = "remove" ] || [ "$1" = "purge" ]; then
    if [ -x /usr/bin/update-desktop-database ]; then
        update-desktop-database -q /usr/share/applications || true
    fi
    if [ -x /usr/bin/gtk-update-icon-cache ]; then
        gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
    fi
fi

exit 0
EOF
chmod 755 "$STAGING_DIR/DEBIAN/postrm"

# 11. Build the Debian Package
mkdir -p "$OUTPUT_DIR"
echo "[+] Building .deb package with dpkg-deb..."
dpkg-deb --build --root-owner-group "$STAGING_DIR" "$DEB_OUTPUT"

# Copy package to root directory as well for easy access
cp -f "$DEB_OUTPUT" "$ROOT_DEB_OUTPUT"

echo "============================================================"
echo " SUCCESS! Package generated successfully:"
echo " - $DEB_OUTPUT"
echo " - $ROOT_DEB_OUTPUT"
echo "============================================================"
ls -lh "$ROOT_DEB_OUTPUT"
