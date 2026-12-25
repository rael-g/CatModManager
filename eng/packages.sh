#!/usr/bin/env bash
# Packs the SDK, our plugins and a plugin of somebody else, checks what each package holds, that they
# install and load in the application, and that packing refuses what cannot be published. Needs the
# solution built.
set -euo pipefail
if [ ! -e /run/.containerenv ] && [ ! -e /.dockerenv ]; then
    exec distrobox enter dev -- "$(realpath "$0")" "$@"
fi

root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
work=$(mktemp -d -t cmm-packages.XXXXXX)
trap 'rm -rf "$work"' EXIT
trap 'exit 130' INT TERM
feed=$work/feed
cache=${NUGET_PACKAGES:-$HOME/.nuget/packages}

fail() {
    echo "packages: $*" >&2
    exit 1
}

quietly() {
    "$@" >"$work/out" 2>&1 || { cat "$work/out" >&2; fail "$* failed"; }
}

. "$root/eng/package-checks.sh"

version=$(sdk_version "$root")
range=$(sdk_range "$version")

quietly dotnet pack "$root/src/CatModManager.PluginSdk.Package" -c Debug --no-build -o "$feed"
sdk=$feed/CatModManager.PluginSdk.$version.nupkg
expect_sdk "$sdk"

packing=()
for project in "$root"/src/plugins/*/; do
    dotnet pack "$project" -c Debug --no-build -o "$feed" >"$work/$(basename "$project").log" 2>&1 &
    packing+=("$!:$(basename "$project")")
done
for job in "${packing[@]}"; do
    wait "${job%:*}" || { cat "$work/${job#*:}.log" >&2; fail "${job#*:} did not pack"; }
done

! compgen -G "$feed/CmmPlugin.SaveManager.*" >/dev/null || fail "SaveManager is not to be packed"
for name in BethesdaTools FomodInstaller NexusCollections NexusMods REEngine; do
    id=CmmPlugin.$name
    expect_ours "$(echo "$feed/$id".[0-9]*.nupkg)" "$id" "$range"
done

# The guide to writing a plugin shows that of somebody else: every file of it and nothing else as code.
python3 -I - "$root/docs/plugins.md" "$root/tests/SamplePlugin" <<'PYTHON' || fail "docs/plugins.md is stale"
import pathlib, re, sys

guide = pathlib.Path(sys.argv[1]).read_text(encoding="utf-8")
files = {p.read_text(encoding="utf-8").strip(): p.name for p in pathlib.Path(sys.argv[2]).iterdir() if p.is_file()}
shown = set()
for language, body in re.findall(r"^```(.*?)\n(.*?)^```$", guide, re.M | re.S):
    if language == "bash":
        continue
    if body.strip() not in files:
        sys.exit("a block of code is no file of tests/SamplePlugin:\n" + body)
    shown.add(files[body.strip()])
if shown != set(files.values()):
    sys.exit("not shown: " + ", ".join(sorted(set(files.values()) - shown)))
PYTHON

# Somebody else's plugin: out of the repository, with nothing of it but the packages. The package
# folder starts empty, so that no SDK packed before stands in for the one packed here.
sample=$work/SamplePlugin
cp -r "$root/tests/SamplePlugin" "$sample"
rm -rf "$sample/bin" "$sample/obj"
cat >"$work/nuget.config" <<CONFIG
<configuration>
  <packageSources>
    <clear />
    <add key="made-here" value="$feed" />
    <add key="cache" value="$cache" />
    <add key="nuget.org" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="made-here"><package pattern="CatModManager.*" /></packageSource>
    <packageSource key="cache"><package pattern="*" /></packageSource>
    <packageSource key="nuget.org"><package pattern="*" /></packageSource>
  </packageSourceMapping>
</configuration>
CONFIG
export NUGET_PACKAGES=$work/packages
quietly dotnet restore "$sample" --ignore-failed-sources
quietly dotnet pack "$sample" --no-restore -o "$work/sample"
expect_plugin "$work/sample/SamplePlugin.1.0.0.nupkg" SamplePlugin "$range"
expect_files "$work/sample/SamplePlugin.1.0.0.nupkg" "plugin/SamplePlugin.dll plugin/SamplePlugin.deps.json"

# The application and the tests that install are those built with the repository's own packages.
NUGET_PACKAGES=$cache bash "$root/eng/app.sh" installed "$feed"/CmmPlugin.*.nupkg "$work/sample/SamplePlugin.1.0.0.nupkg" \
    || fail "the packages do not load in the application"

refused() {
    local code=$1 what=$2
    shift 2
    ! dotnet pack "$sample" --no-restore -o "$work/refused" "$@" >"$work/out" 2>&1 || fail "$what was packed"
    grep -qE "error $code:" "$work/out" || { cat "$work/out" >&2; fail "$what: no error $code"; }
}

refused CMM001 "an id that is not the assembly name" -p:PackageId=Another.Id
refused CMM003 "a plugin with no author" -p:Authors=
refused CMM004 "a plugin with no description" -p:Description=

printf 'CatModManager.PluginSdk %s\nAvalonia 12.0.0\n' "$version" >"$work/earlier.txt"
refused CMM005 "a shared library later than the SDK's" -p:CmmSharedLibrariesFile="$work/earlier.txt"

sed -i '/<Version>/d' "$sample/SamplePlugin.csproj"
refused CMM002 "a plugin with no version"
cp "$root/tests/SamplePlugin/SamplePlugin.csproj" "$sample/"

sed -i 's/ : ICmmPlugin$//' "$sample/SamplePlugin.cs"
refused CMM006 "a plugin with no ICmmPlugin"
cp "$root/tests/SamplePlugin/SamplePlugin.cs" "$sample/"

cat >"$sample/Second.cs" <<'SOURCE'
using CatModManager.PluginSdk;

namespace SamplePlugin;

public abstract class Base : ICmmPlugin
{
    public void Initialize(IPluginContext context) { }
}

public sealed class Second : Base;
SOURCE
refused CMM007 "a plugin with two ICmmPlugin"

echo "packages: the SDK $version, ours and a plugin from outside are as they should be"
