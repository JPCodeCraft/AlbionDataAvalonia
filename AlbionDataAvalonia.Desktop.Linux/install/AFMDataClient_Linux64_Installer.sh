#!/bin/bash

set -e
TARGET_FOLDER="$HOME/AFMDataClient/"
FILE_NAME="AFMDataClient_Linux64"
FULL_PATH="$TARGET_FOLDER$FILE_NAME"
AUTO_START_FOLDER="/etc/xdg/autostart/"
AUTO_START_FILE="afmdataclient.desktop"
DOWNLOAD_URL="https://github.com/JPCodeCraft/AlbionDataAvalonia/releases/latest/download/$FILE_NAME"

echo "Welcome to the Albion Data Client installation / update script!"

echo "Creating directory $TARGET_FOLDER..."
mkdir -p "$TARGET_FOLDER"

if ! command -v curl >/dev/null; then
    echo "Installing curl..."
    if command -v apt-get >/dev/null; then
        sudo apt-get install -y curl
    elif command -v dnf >/dev/null; then
        sudo dnf install -y curl
    elif command -v yum >/dev/null; then
        sudo yum install -y curl
    elif command -v pacman >/dev/null; then
        sudo pacman -S --noconfirm curl
    else
        echo "Install curl and run the installer again." >&2
        exit 1
    fi
fi

echo "Downloading the app..."
TEMP_FILE=$(mktemp "$FULL_PATH.XXXXXX")
trap 'rm -f -- "$TEMP_FILE"' EXIT
curl --fail --location --proto '=https' --progress-bar --output "$TEMP_FILE" "$DOWNLOAD_URL"
if [[ $(od -An -tx1 -N4 "$TEMP_FILE" | tr -d '[:space:]') != 7f454c46 ]]; then
    echo "The download was not a Linux executable. The installed app is unchanged." >&2
    exit 1
fi

chmod 755 "$TEMP_FILE"
sudo setcap cap_net_admin,cap_net_raw+eip "$TEMP_FILE"

# Only stop this installation, and only once its replacement is ready.
for pid in $(pgrep -f "$FILE_NAME" || true); do
    if [[ /proc/$pid/exe -ef "$FULL_PATH" ]]; then
        kill "$pid" 2>/dev/null || true
    fi
done
mv -f -- "$TEMP_FILE" "$FULL_PATH"
trap - EXIT

echo "Setting the app to run on system startup..."
echo "[Desktop Entry]
Type=Application
Exec=$FULL_PATH
Hidden=false
NoDisplay=false
X-GNOME-Autostart-enabled=true
Name[en_US]=AFMDataClient
Name=AFMDataClient
Comment[en_US]=Albion Data Client
Comment=Albion Data Client" >$AUTO_START_FILE

echo "Moving the desktop (auto start) entry to $AUTO_START_FOLDER..."
sudo mv $AUTO_START_FILE $AUTO_START_FOLDER

echo "Starting the app..."
nohup "$FULL_PATH" > /dev/null 2>&1 &

read -r -p "Press Enter to finish . . ." || true
