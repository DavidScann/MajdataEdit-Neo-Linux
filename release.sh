#!/usr/bin/env bash
set -euo pipefail
#
# Usage: ./release.sh <tag> [unity-dir]
#
# Builds the .NET editor, combines it with the Unity player and binary assets,
# and creates a release ZIP.
#
# Arguments:
#   tag        - Git tag for this release (e.g. v6.0.0-linux.2)
#   unity-dir  - Directory containing the Unity IL2CPP build.
#                Default: ../MajdataViewX/build/Linux
#   --editor-only - Build the release without the Unity player (no View).
#
# Dependencies: dotnet, zip, gh (for GitHub release upload)

if [[ $# -lt 1 ]]; then
  echo "Usage: $0 <tag> [unity-dir] [--editor-only]" >&2
  exit 1
fi

TAG="$1"
EDITOR_ONLY=0
UNITY_DIR="${2:-"$(dirname "$0")/../MajdataViewX/build/Linux"}"
if [[ "$3" == "--editor-only" ]]; then
  EDITOR_ONLY=1
fi
REPO_ROOT="$(cd "$(dirname "$0")" && pwd)"
ASSETS_DIR="$REPO_ROOT/BinaryAssets"

OUTDIR="/tmp/majdata-release-$TAG"
OUTDIR_ZIP="${OUTDIR}/MajdataX-Linux-${TAG}"
mkdir -p "$OUTDIR_ZIP"

# 1. Build the .NET editor
echo "==> Building .NET editor..."
dotnet publish "$REPO_ROOT" -c Release -r linux-x64 --self-contained false -o "$OUTDIR_ZIP"

# 2. Copy Unity player + data
if [[ "$EDITOR_ONLY" -eq 0 ]]; then
  echo "==> Copying Unity player from $UNITY_DIR..."
  for f in MajdataViewX MajdataViewX_Data GameAssembly.so UnityPlayer.so; do
    if [[ -e "$UNITY_DIR/$f" ]]; then
      cp -r "$UNITY_DIR/$f" "$OUTDIR_ZIP/"
    else
      echo "ERROR: $UNITY_DIR/$f not found" >&2
      exit 1
    fi
  done

  # 3. Copy native dependencies that Unity needs (live next to the player build)
  for f in libdecor-0.so.0 libdecor-cairo.so; do
    if [[ -e "$UNITY_DIR/$f" ]]; then
      cp "$UNITY_DIR/$f" "$OUTDIR_ZIP/"
    else
      echo "WARNING: $f not found in Unity build directory" >&2
    fi
  done
else
  echo "==> Editor-only release (--editor-only), skipping Unity player..."
fi

# 4. Copy binary assets (Skin/, SFX/) from submodule
if [[ -d "$ASSETS_DIR/Skin" ]]; then
  echo "==> Copying Skin/ from $ASSETS_DIR..."
  cp -r "$ASSETS_DIR/Skin" "$OUTDIR_ZIP/"
else
  echo "WARNING: $ASSETS_DIR/Skin not found (submodule not initialized?)" >&2
fi
if [[ -d "$ASSETS_DIR/SFX" ]]; then
  echo "==> Copying SFX/ from $ASSETS_DIR..."
  cp -r "$ASSETS_DIR/SFX" "$OUTDIR_ZIP/"
else
  echo "WARNING: $ASSETS_DIR/SFX not found (submodule not initialized?)" >&2
fi

# 5. VERSION file
echo "$TAG" > "$OUTDIR_ZIP/VERSION"

# 6. Create ZIP
echo "==> Creating ZIP..."
ZIP_PATH="/tmp/MajdataX-Linux-${TAG}.zip"
(cd "$OUTDIR" && zip -r "$ZIP_PATH" "MajdataX-Linux-${TAG}/")
echo "==> ZIP created at $ZIP_PATH"

# 7. Push and create GitHub release
echo "==> Pushing tag and creating GitHub release..."
git -C "$REPO_ROOT" push origin main
git -C "$REPO_ROOT" tag -f "$TAG"
git -C "$REPO_ROOT" push origin "$TAG"
gh release create "$TAG" "$ZIP_PATH" \
  --title "MajdataX Linux $TAG" \
  --notes "See commits: https://github.com/DavidScann/MajdataEdit-Neo-Linux/commits/$TAG"

echo "==> Done! Release $TAG created."
