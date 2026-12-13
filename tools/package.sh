#!/usr/bin/env bash
# Build the Thunderstore package: dist/PeakXR-<version>.zip plus an unpacked copy in dist/PeakXR/.
# Expects `mise run build` (Release) and `mise run deps` to have run; `mise run package` does both.
#
# Layout:
#   manifest.json README.md CHANGELOG.md LICENSE icon.png
#   BepInEx/plugins/PeakXR/PeakXR*.dll
#   BepInEx/plugins/PeakXR/RuntimeDeps/*.dll                 managed XR assemblies
#   BepInEx/plugins/PeakXR/licenses/*                        upstream licenses of the XR deps and models
#   BepInEx/plugins/PeakXR/controllers/<profile>/*.glb       controller models (webxr-input-profiles, MIT)
#   BepInEx/patchers/PeakXR/PeakXR.Preloader.dll
#   BepInEx/patchers/PeakXR/RuntimeDeps/{OpenXR,OpenVR}/*    native plugins + subsystem manifests
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
DIST="$ROOT/dist"
STAGE="$DIST/PeakXR"
CONFIG="${CONFIG:-Release}"
WEBSITE="https://github.com/ThePhaseless/PeakXR"
DESCRIPTION="Play PEAK in VR. Climb by grabbing the rock, pick things up with your hands, eat by lifting food to your mouth and climb ropes hand over hand. Friends without the mod can still play with you. Early release, mostly tested on SteamVR."

log() { printf '\033[1;34m[package]\033[0m %s\n' "$*" >&2; }
die() { printf '\033[1;31m[package] error:\033[0m %s\n' "$*" >&2; exit 1; }

command -v zip >/dev/null || die "missing tool: zip"

VERSION="$(grep -m1 -oP '(?<=<Version>)[^<]+' "$ROOT/Directory.Build.props" || true)"
[[ "$VERSION" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || die "Directory.Build.props <Version> must be Major.Minor.Patch for Thunderstore (got '${VERSION}')"
# thunderstore.toml follows the same version, so a later tcli publish cannot drift from the zip.
sed -i "s/^versionNumber = .*/versionNumber = \"$VERSION\"/" "$ROOT/thunderstore.toml"

PLUGIN_BIN="$(dirname "$(find "$ROOT/src/PeakXR/bin/$CONFIG" -name PeakXR.dll -print -quit 2>/dev/null || true)")"
PRELOADER_BIN="$(dirname "$(find "$ROOT/src/PeakXR.Preloader/bin/$CONFIG" -name PeakXR.Preloader.dll -print -quit 2>/dev/null || true)")"
[[ -f "$PLUGIN_BIN/PeakXR.dll" ]] || die "PeakXR.dll not built; run 'mise run build'"
[[ -f "$PRELOADER_BIN/PeakXR.Preloader.dll" ]] || die "PeakXR.Preloader.dll not built; run 'mise run build'"
[[ -f "$ROOT/deps/xr/managed/Unity.XR.OpenXR.dll" ]] || die "XR deps missing; run 'mise run deps'"
[[ -f "$ROOT/assets/controllers/LICENSE.md" ]] || die "assets/controllers is missing; run 'mise run models'"

rm -rf "$STAGE"
PLUGIN_DIR="$STAGE/BepInEx/plugins/PeakXR"
PATCHER_DIR="$STAGE/BepInEx/patchers/PeakXR"
mkdir -p "$PLUGIN_DIR/RuntimeDeps" "$PLUGIN_DIR/licenses" "$PATCHER_DIR/RuntimeDeps/OpenXR"

# Plugin and our own libraries (PeakXR.Core etc.); never the game's or BepInEx's DLLs.
for f in "$PLUGIN_BIN"/PeakXR*.dll; do
    [[ "$(basename "$f")" == "PeakXR.Preloader.dll" ]] && continue
    cp "$f" "$PLUGIN_DIR/"
done
cp "$PRELOADER_BIN/PeakXR.Preloader.dll" "$PATCHER_DIR/"

# Managed XR assemblies, loaded by the plugin.
cp "$ROOT"/deps/xr/managed/*.dll "$PLUGIN_DIR/RuntimeDeps/"
# Native runtimes, installed into <Game>_Data by the preloader.
cp "$ROOT"/deps/xr/native/* "$PATCHER_DIR/RuntimeDeps/OpenXR/"
# The preloader's Auto detection loads RuntimeDeps/OpenVR/openvr_api.dll, so a package without it never starts VR.
if [[ -f "$ROOT/deps/openvr/managed/Unity.XR.OpenVR.dll" && -f "$ROOT/deps/openvr/native/openvr_api.dll" ]]; then
    mkdir -p "$PATCHER_DIR/RuntimeDeps/OpenVR"
    cp "$ROOT"/deps/openvr/managed/*.dll "$PLUGIN_DIR/RuntimeDeps/"
    cp "$ROOT"/deps/openvr/native/* "$PATCHER_DIR/RuntimeDeps/OpenVR/"
else
    die "OpenVR deps missing; Auto detection needs openvr_api.dll; run 'mise run deps'"
fi
cp "$ROOT"/deps/licenses/* "$PLUGIN_DIR/licenses/"
# Controller models, committed in assets/controllers/ by `mise run models`.
mkdir -p "$PLUGIN_DIR/controllers"
for d in "$ROOT"/assets/controllers/*/; do
    cp -r "${d%/}" "$PLUGIN_DIR/controllers/"
done
cp "$ROOT/assets/controllers/LICENSE.md" "$PLUGIN_DIR/licenses/webxr-input-profiles-LICENSE.md"

# Thunderstore metadata. CHANGELOG.md fills the page's Changelog tab (wiki.thunderstore.io/mods/updating-a-package).
cp "$ROOT/LICENSE" "$STAGE/LICENSE"
cp "$ROOT/CHANGELOG.md" "$STAGE/CHANGELOG.md"
cp "$ROOT/LICENSE" "$PLUGIN_DIR/licenses/PeakXR-LICENSE"
if [[ -f "$ROOT/assets/thunderstore-README.md" ]]; then
    cp "$ROOT/assets/thunderstore-README.md" "$STAGE/README.md"
else
    # TODO: write assets/thunderstore-README.md (shown on the Thunderstore page).
    cat >"$STAGE/README.md" <<EOF
# PeakXR

$DESCRIPTION

Work in progress. See $WEBSITE for install notes and launch options.

PeakXR is MIT licensed. The bundled Unity XR assemblies and native plugins (OpenXR, XR Management) are under
the Unity Companion License, Valve's OpenVR plugin under BSD-3-Clause and the controller models
(webxr-input-profiles) under MIT; see BepInEx/plugins/PeakXR/licenses/.
EOF
fi
[[ -f "$ROOT/assets/icon.png" ]] || die "assets/icon.png is missing; export a 256x256 PNG from assets/icon.svg"
cp "$ROOT/assets/icon.png" "$STAGE/icon.png"

cat >"$STAGE/manifest.json" <<EOF
{
  "name": "PeakXR",
  "version_number": "$VERSION",
  "website_url": "$WEBSITE",
  "description": "$DESCRIPTION",
  "dependencies": [
    "BepInEx-BepInExPack_PEAK-5.4.75301"
  ]
}
EOF
(( ${#DESCRIPTION} <= 250 )) || die "Thunderstore description is longer than 250 characters"

ZIP="$DIST/PeakXR-$VERSION.zip"
rm -f "$ZIP"
# Every file gets the packaged commit's time (SOURCE_DATE_EPOCH when set), so the zip stays reproducible and each
# release's PeakXR.dll has a new modified time. BepInEx's plugin cache (BepInEx/cache) reuses a DLL's attribute scan
# while that time is unchanged, so one fixed date for every release kept 0.1.0's metadata on later ones (#153).
# TZ=UTC: zip stores local DOS times, which would otherwise depend on the packaging machine's time zone.
STAMP="${SOURCE_DATE_EPOCH:-$(git -C "$ROOT" log -1 --format=%ct 2>/dev/null || true)}"
[[ "$STAMP" =~ ^[0-9]+$ ]] || die "no commit time for the file dates; package from a git checkout or set SOURCE_DATE_EPOCH"
(cd "$STAGE" && find . -exec touch -h -d "@$STAMP" {} + && TZ=UTC zip -qrX "$ZIP" .)

log "packaged $ZIP"
(cd "$STAGE" && find . -type f | sort | while read -r f; do
    printf '  %s  %9s  %s\n' "$(sha256sum "$f" | cut -c1-16)" "$(stat -c %s "$f")" "${f#./}"
done)
