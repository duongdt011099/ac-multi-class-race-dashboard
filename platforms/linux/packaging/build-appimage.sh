#!/usr/bin/env bash
# Builds EnduranceRaceDashboard-<version>-x86_64.AppImage into <repo>/installer. Needs Linux, curl and the .NET 10 SDK.
#   --publish-dir DIR   use an existing linux-x64 publish instead of making one (then the SDK is not needed)
#   --appdir-only DIR   stop after laying out the AppImage's folder in DIR; downloads nothing
set -euo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
repo=$(cd "$here/../../.." && pwd)
name=endurance-race-dashboard
publish='' appdir_only=''

while [ $# -gt 0 ]; do
    case $1 in
        --publish-dir) publish=$(cd "$2" && pwd); shift 2 ;;
        --appdir-only) appdir_only=$2; shift 2 ;;
        *) echo "Unknown option: $1" >&2; exit 2 ;;
    esac
done

# The tools are pinned by checksum: what they write is what users run.
tool_url=https://github.com/AppImage/appimagetool/releases/download/1.9.1/appimagetool-x86_64.AppImage
tool_sha=ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0
runtime_url=https://github.com/AppImage/type2-runtime/releases/download/20251108/runtime-x86_64
runtime_sha=2fca8b443c92510f1483a883f60061ad09b46b978b2631c807cd873a47ec260d

fetch() { # url sha256 file
    curl -fsSL --retry 3 -o "$3" "$1"
    echo "$2  $3" | sha256sum --check --quiet
}

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$repo/Directory.Build.props")
[ -n "$version" ] || { echo "No <Version> in Directory.Build.props" >&2; exit 1; }

if [ -z "$publish" ]; then
    publish=$work/publish
    dotnet publish "$repo/platforms/linux/MulticlassRace.Linux.csproj" -c Release -r linux-x64 --self-contained true -o "$publish"
fi

appdir=${appdir_only:-$work/AppDir}
mkdir -p "$appdir/usr/lib/$name"
cp -r "$publish/." "$appdir/usr/lib/$name/"
rm -f "$appdir/usr/lib/$name/"*.pdb "$appdir/usr/lib/$name/appsettings.Development.json"

# A publish made on Windows has no Linux permissions.
find "$appdir" -type d -exec chmod 755 {} +
find "$appdir" -type f -exec chmod 644 {} +
chmod 755 "$appdir/usr/lib/$name/$name"
install -m 755 "$here/AppRun" "$appdir/AppRun"
install -m 644 "$here/$name.desktop" "$appdir/$name.desktop"
install -m 644 "$publish/$name.png" "$appdir/$name.png"
ln -sf "$name.png" "$appdir/.DirIcon"

[ -z "$appdir_only" ] || exit 0

fetch "$tool_url" "$tool_sha" "$work/appimagetool"
fetch "$runtime_url" "$runtime_sha" "$work/runtime"
chmod +x "$work/appimagetool"

mkdir -p "$repo/installer"
output=$repo/installer/EnduranceRaceDashboard-$version-x86_64.AppImage

# Extracting instead of mounting itself: build machines often have no FUSE.
ARCH=x86_64 "$work/appimagetool" --appimage-extract-and-run --no-appstream --runtime-file "$work/runtime" "$appdir" "$output"
echo "$output"
