#!/usr/bin/env bash
# Starts the built application on a virtual display and closes it. With no argument: with empty data
# and with content, loading the plugins of the repository as ones in development. With
# "installed <package>...": with those packages, served as nuget.org would, installed and nothing else.
set -euo pipefail
if [ ! -e /run/.containerenv ] && [ ! -e /.dockerenv ]; then
    exec distrobox enter dev -- "$(realpath "$0")" "$@"
fi

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
app=$root/src/CatModManager.Ui/bin/Debug/net10.0/CatModManager
tests=$root/tests/CatModManager.Tests/bin/Debug/net10.0/CatModManager.Tests.dll
[ -x "$app" ] && [ -f "$tests" ] || { echo "app: build the solution first" >&2; exit 1; }

# Short on purpose: the instance pipe is a socket under TMPDIR, and socket paths have a length limit.
work=$(mktemp -d /tmp/cmm-app.XXXXXX)
started=()
cleanup() {
    [ ${#started[@]} = 0 ] || kill "${started[@]}" 2>/dev/null || true
    wait 2>/dev/null || true
    rm -rf "$work"
}
trap cleanup EXIT
trap 'exit 130' INT TERM

export HOME=$work/home TMPDIR=$work/tmp
mkdir -p "$HOME" "$TMPDIR"
unset DBUS_SESSION_BUS_ADDRESS WAYLAND_DISPLAY WINEPREFIX no_proxy NO_PROXY
unset XDG_CONFIG_HOME XDG_DATA_HOME XDG_STATE_HOME XDG_CACHE_HOME CMM_DEV_PLUGINS
# A proxy nobody listens on: the application is checked as it behaves with no network.
export http_proxy=http://127.0.0.1:9 https_proxy=http://127.0.0.1:9
export HTTP_PROXY=$http_proxy HTTPS_PROXY=$https_proxy
# Nor is nuget.org asked: the application is given an address of its own.
export CMM_PLUGIN_FEED=https://127.0.0.1:9/v3/index.json

fail() {
    echo "app: $*" >&2
    for file in "$work"/*.out "$work"/*/logs/cmm.log "$work"/content/data/logs/cmm.log; do
        [ -f "$file" ] && { echo "--- ${file#"$work"/}" >&2; tail -n 40 "$file" >&2; }
    done
    exit 1
}

await() {
    local what=$1 deadline=$((SECONDS + 180))
    shift
    until "$@" >/dev/null 2>&1; do
        [ $SECONDS -lt $deadline ] || fail "never happened: $what"
        sleep 0.1
    done
}

window_of() { wmctrl -lp | awk -v pid="$1" '$3 == pid { print $1; found = 1 } END { exit !found }'; }
gone() { ! kill -0 "$1" 2>/dev/null; }
settled() { gone "$1" || { window_of "$1" && grep -q '\[Update\]' "$2" && grep -q "${3:-.}" "$2"; }; }

start_and_close() {
    local label=$1 data=$2 expected=${3:-} pid status=0 log=$2/logs/cmm.log

    CMM_DATA_HOME=$data "$app" >"$work/$label.out" 2>&1 &
    pid=$!
    started+=("$pid")

    await "$label: a window and the update check" settled "$pid" "$log" "$expected"
    gone "$pid" && fail "$label: the application ended before it was asked to close"

    wmctrl -i -c "$(window_of "$pid")"
    await "$label: the application closes when asked" gone "$pid"
    wait "$pid" || status=$?

    [ "$status" = 0 ] || fail "$label: exit code $status"
    ! grep -q '^\[[0-9:]*\] ERROR:' "$log" || fail "$label: cmm.log has an error"
    echo "app: $label ok"
}

Xvfb -displayfd 3 -screen 0 1440x900x24 -nolisten tcp 3>"$work/display" >"$work/xvfb.out" 2>&1 &
started+=($!)
await "a virtual display" test -s "$work/display"
export DISPLAY=:$(<"$work/display")
openbox >"$work/openbox.out" 2>&1 &
started+=($!)
await "a window manager" wmctrl -m

loaded() { grep -c '^\[[0-9:]*\] Plugin loaded: ' "$1/logs/cmm.log" || true; }

expect_loaded() {
    local data=$1 wanted=$2
    [ "$(loaded "$data")" = "$wanted" ] || fail "$(loaded "$data") plugins loaded, not $wanted"
}

# Runs one of the explicit tests that prepare what the application is started over.
prepare() {
    local method=$1
    shift
    env "$@" dotnet "$tests" -method "CatModManager.Tests.Ui.Plugins.InstallsForTheRealApplication.$method" \
        -explicit only >"$work/install.out" 2>&1 || fail "$method did not pass"
}

if [ "${1:-}" = installed ]; then
    shift
    export CMM_PACKAGES
    CMM_PACKAGES=$(IFS=:; echo "$*")
    mkdir "$work/feed"
    # The one server there is to reach is on this computer.
    export no_proxy=127.0.0.1
    python3 -u -m http.server 0 --bind 127.0.0.1 --directory "$work/feed" >"$work/feed.out" 2>&1 &
    started+=($!)
    await "a server for the feed" grep -q ' port [0-9]' "$work/feed.out"
    export CMM_PLUGIN_FEED=http://127.0.0.1:$(sed -n 's/.* port \([0-9]*\).*/\1/p' "$work/feed.out")/v3/index.json
    prepare TheNamedPackagesAreWrittenAsAFeed CMM_FEED_FOLDER="$work/feed"
    prepare OursAreInstalledByTheFirstRunAndTheOtherBySearch CMM_INSTALL_DATA="$work/installed"
    CMM_DEV_PLUGINS= start_and_close installed "$work/installed" 'Checked for updates: 0 found'
    expect_loaded "$work/installed" $#
    grep -q 'Plugin loaded: Sample Plugin .*inspector tab' "$work/installed/logs/cmm.log" \
        || fail "the tab of the sample is not there"
    echo "app: installed from the feed ok"
    exit 0
fi

start_and_close empty "$work/empty"
expect_loaded "$work/empty" "$(find "$root/src/plugins" -name '*.csproj' | wc -l)"

CMM_SEED_ROOT=$work/content CMM_DATA_HOME=$work/content/data dotnet "$tests" \
    -method CatModManager.Tests.Pictures.ScreenPicturesTests.SeedsTheContent -explicit only >"$work/seed.out" 2>&1 \
    || fail "the content could not be written"
[ -f "$work/content/data/cmm.db" ] || fail "the content was not written"
start_and_close content "$work/content/data"
