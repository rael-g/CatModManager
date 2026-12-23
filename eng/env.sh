if [ ! -e /run/.containerenv ] && [ ! -e /.dockerenv ]; then
    exec distrobox enter dev -- "$(realpath "$0")" "$@"
fi

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0 UseSharedCompilation=false
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
export NUGET_PACKAGES=${NUGET_PACKAGES:-$HOME/.nuget/packages}
export DOTNET_CLI_HOME=${DOTNET_CLI_HOME:-$HOME}
unset XDG_CONFIG_HOME XDG_DATA_HOME XDG_STATE_HOME XDG_CACHE_HOME

work=$(mktemp -d -t cmm.XXXXXX)
trap 'kill $(jobs -p) 2>/dev/null; rm -rf "$work"' EXIT
trap 'exit 130' INT TERM

checks=()

start() {
    local name=$1 dir=$work/$1
    shift
    checks+=("$name")
    mkdir -p "$dir"/{home,tmp,data,results}
    (
        export HOME=$dir/home TMPDIR=$dir/tmp CMM_DATA_HOME=$dir/data results=$dir/results
        SECONDS=0
        "$@" >"$dir/log" 2>&1
        echo "$? $SECONDS" >"$dir/status"
    ) &
}

report() {
    local name status seconds failed=()
    wait
    for name in "${checks[@]}"; do
        read -r status seconds <"$work/$name/status" || status=1
        if [ "$status" = 0 ]; then
            printf 'PASS  %-18s %4ss\n' "$name" "$seconds"
        else
            printf 'FAIL  %-18s %4ss\n' "$name" "$seconds"
            failed+=("$name")
        fi
    done
    for name in "${failed[@]}"; do
        printf '\n----- %s -----\n' "$name"
        cat "$work/$name/log"
    done
    [ ${#failed[@]} = 0 ]
}

build() {
    local restore=(--ignore-failed-sources) feed
    feed=$(git -C "$root" rev-parse --path-format=absolute --git-common-dir)/../../Lilmihe/artifacts/localfeed
    [ -d "$feed" ] && restore+=("-p:RestoreAdditionalProjectSources=$(cd "$feed" && pwd)")
    dotnet build "$root/CatModManager.slnx" "${restore[@]}"
}

tests() {
    dotnet test "$root/tests/CatModManager.Tests" --no-build --results-directory "$results" \
        --filter "$1" -- RunConfiguration.TreatNoTestsAsError=true
}

build_or_stop() {
    start build build
    wait
    grep -q '^0 ' "$work/build/status" && return
    report
    exit 1
}
