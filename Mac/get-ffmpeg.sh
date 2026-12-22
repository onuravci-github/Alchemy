#!/bin/bash
# Fetches the ffmpeg that goes into the Mac package:  Mac/get-ffmpeg.sh <arm64|x64> <folder>
# Pinned builds by Martin Riedl (https://ffmpeg.martin-riedl.de), FFmpeg 9.1, GPL v3; build script: https://git.martin-riedl.de/ffmpeg/build-script
# A new version: change the two addresses and the four SHA-256 values (published next to each file as <address>.sha256), and THIRD-PARTY.txt.
set -euo pipefail
arch="$1"; mkdir -p "$2"; to="$(cd "$2" && pwd)"
case "$arch" in
  arm64) base=https://ffmpeg.martin-riedl.de/download/macos/arm64/1795207104_9.1
         ffmpeg=1f66e9a690a7f1c9e60b012379f8869c11818d1797f45b21dbb2f2564ba61ae1; ffprobe=6ef2df5f575042923a28537ab37adf936f28bf3e7b85de23a1447ed447ec1dbd ;;
  x64)   base=https://ffmpeg.martin-riedl.de/download/macos/amd64/1795212433_9.1
         ffmpeg=35b3d82cccc2c1d644d49d15f5e57eb913a08ef68f798042c90eecec62c51f1e; ffprobe=41ca7b7cba7992e33f1da3f1bf54db8ec103a4d387b1bfac3162062e8b1074ad ;;
  *) echo "arm64 or x64" >&2; exit 2 ;;
esac
# downloads are kept (FFMPEG_CACHE, not in git), so a package can still be built if the site drops an old build
cache="${FFMPEG_CACHE:-$(cd "$(dirname "$0")/.." && pwd)/deps/ffmpeg-mac}"; mkdir -p "$cache"
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT
for tool in ffmpeg ffprobe; do
  zip="$cache/$tool-$arch-${!tool}.zip"
  if [ ! -f "$zip" ]; then curl -fL --retry 3 --silent --show-error -o "$work/$tool.zip" "$base/$tool.zip"; else cp "$zip" "$work/$tool.zip"; fi
  echo "${!tool}  $work/$tool.zip" | shasum -a 256 -c - >/dev/null || { echo "$tool ($arch): SHA-256 does not match, not used" >&2; exit 1; }
  [ -f "$zip" ] || cp "$work/$tool.zip" "$zip"
  mkdir -p "$work/$tool"; unzip -q -o "$work/$tool.zip" -d "$work/$tool"
  bin=$(find "$work/$tool" -type f -name "$tool" | head -1); [ -n "$bin" ] || { echo "$tool is not in the zip" >&2; exit 1; }
  install -m 755 "$bin" "$to/$tool"
done
