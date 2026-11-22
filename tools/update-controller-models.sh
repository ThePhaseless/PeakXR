#!/usr/bin/env bash
# Re-download the webxr-input-profiles controller models and trim them into assets/controllers/ (`mise run models`).
#
# Source: npm package @webxr-input-profiles/assets (MIT, Copyright (c) 2019 Amazon). tools/GlbTrim keeps only
# POSITION, NORMAL, indices and the node tree; textures, materials and extras are dropped. The output is committed,
# so the build never touches the network; commit what this script writes. Rerunning it changes nothing.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
OUT="$ROOT/assets/controllers"

# Pinned together: bump the version and the tarball's sha256 in the same change.
VERSION="1.0.20"
SHA256="30df2a2268220fc0d0e034bed1550aabdd7a2500573c5216f64fc70d59c3d91e"
URL="https://registry.npmjs.org/@webxr-input-profiles/assets/-/assets-$VERSION.tgz"

# The shipped profiles; src/PeakXR.Core's ControllerProfiles.Shipped must list the same files.
FILES=(
    valve-index/left.glb
    valve-index/right.glb
    oculus-touch-v3/left.glb
    oculus-touch-v3/right.glb
    meta-quest-touch-plus/left.glb
    meta-quest-touch-plus/right.glb
    meta-quest-touch-pro/left.glb
    meta-quest-touch-pro/right.glb
    htc-vive/none.glb
    hp-mixed-reality/left.glb
    hp-mixed-reality/right.glb
    generic-trigger-squeeze-thumbstick/left.glb
    generic-trigger-squeeze-thumbstick/right.glb
)

log() { printf '\033[1;34m[models]\033[0m %s\n' "$*" >&2; }
die() { printf '\033[1;31m[models] error:\033[0m %s\n' "$*" >&2; exit 1; }

for tool in curl tar sha256sum; do
    command -v "$tool" >/dev/null || die "missing tool: $tool"
done
command -v dotnet >/dev/null || die "dotnet not on PATH; run through 'mise run models' or 'mise exec --'"

TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

log "downloading $URL"
curl -fsSL --retry 3 -o "$TMP/assets.tgz" "$URL"
echo "$SHA256  $TMP/assets.tgz" | sha256sum -c --quiet - || die "sha256 mismatch for assets-$VERSION.tgz"

members=(package/LICENSE.md)
for f in "${FILES[@]}"; do members+=("package/dist/profiles/$f"); done
mkdir "$TMP/src"
tar -xzf "$TMP/assets.tgz" -C "$TMP/src" --no-same-owner --no-same-permissions "${members[@]}"

log "building GlbTrim"
dotnet build "$ROOT/tools/GlbTrim/GlbTrim.csproj" -c Release -o "$TMP/bin" --nologo -v quiet >&2

triples=()
for f in "${FILES[@]}"; do
    mkdir -p "$OUT/$(dirname "$f")"
    triples+=("$TMP/src/package/dist/profiles/$f" "$OUT/$f" "@webxr-input-profiles/assets $VERSION dist/profiles/$f")
done
dotnet "$TMP/bin/GlbTrim.dll" "${triples[@]}" >/dev/null
cp "$TMP/src/package/LICENSE.md" "$OUT/LICENSE.md"

for f in LICENSE.md "${FILES[@]}"; do
    printf '  %9s  assets/controllers/%s\n' "$(stat -c %s "$OUT/$f")" "$f"
done
log "done; commit assets/controllers/"
