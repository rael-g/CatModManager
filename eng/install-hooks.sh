#!/bin/sh
set -e
source=$(cd "$(dirname "$0")/hooks" && pwd)
target=$(git -C "${1:-$source}" rev-parse --path-format=absolute --git-path hooks)

for hook in "$source"/*; do
    installed=$target/${hook##*/}
    if [ -e "$installed" ] && ! grep -qx ': cmm-hook' "$installed"; then
        echo "install-hooks: $installed exists and is not ours; nothing installed" >&2
        exit 1
    fi
done

mkdir -p "$target"
for hook in "$source"/*; do
    install -m 755 "$hook" "$target/${hook##*/}"
done
