#!/usr/bin/env bash
set -euo pipefail

packages=(dotnet-sdk-10.0 git git-lfs libfontconfig1 fonts-dejavu-core fonts-noto-color-emoji xvfb xdotool openbox wmctrl)

command -v apt-get >/dev/null || { echo "setup-dev: run it inside the distrobox dev" >&2; exit 1; }

missing=()
for package in "${packages[@]}"; do
    dpkg-query -W -f='${Status}' "$package" 2>/dev/null | grep -q ' installed$' || missing+=("$package")
done
if [ ${#missing[@]} -gt 0 ]; then
    sudo apt-get update
    sudo apt-get install -y "${missing[@]}"
fi

"$(dirname "$0")/install-hooks.sh"
