#!/bin/sh
# Adds FTP Photo Sort to the applications menu for this user. Run it again if you move the folder.
#   ./add-to-menu.sh            add
#   ./add-to-menu.sh --remove   take it out again
set -e
here=$(cd "$(dirname "$0")" && pwd)
apps="${XDG_DATA_HOME:-$HOME/.local/share}/applications"
entry="$apps/ftp-photo-sort.desktop"

if [ "$1" = "--remove" ]; then
    rm -f "$entry"
    echo "Removed FTP Photo Sort from the applications menu."
    exit 0
fi

# In a .desktop file, Exec needs \ " ` $ escaped twice over, and % doubled.
exec_path=$(printf '%s' "$here/FtpPhotoSort" | sed -e 's/[\\"`$]/\\\\&/g' -e 's/%/%%/g')
mkdir -p "$apps"
cat > "$entry" <<EOF
[Desktop Entry]
Type=Application
Name=FTP Photo Sort
Comment=Group similar photos, keep the best and remove the rest
Exec="$exec_path" %f
Icon=$here/ftp-photo-sort.png
Terminal=false
Categories=Graphics;Photography;
StartupWMClass=FtpPhotoSort
EOF
chmod +x "$here/FtpPhotoSort"
echo "Added FTP Photo Sort to the applications menu."
