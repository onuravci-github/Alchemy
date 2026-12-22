#!/bin/bash
# Builds Alchemy.app for Apple Silicon and Intel and packs it (run on a Mac):  Mac/package.sh [output folder]
# Result: Alchemy-<version>-Mac-<arm64|x64>.dmg (for people) and .zip + .sha256 (for the in-app update).
#
# SIGN_ID         name of a code-signing certificate. Without one the app is signed "ad hoc": every version is a new app to macOS.
# NOTARY_PROFILE  with an Apple "Developer ID Application" certificate: the name saved by "xcrun notarytool store-credentials".
#                 Turns on what Apple asks for and has the app checked by Apple, so it opens without a warning.
set -euo pipefail
cd "$(dirname "$0")"
out="${1:-../Dist/Mac}"; mkdir -p "$out"; out="$(cd "$out" && pwd)"
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' ../Alchemy.csproj | tr -d '\r' | head -1)
work=$(mktemp -d); trap 'rm -rf "$work"' EXIT

# icon in all sizes from the 512 px picture
mkdir "$work/Alchemy.iconset"
for s in 16 32 128 256; do
  sips -z $s $s ../Assets/Alchemy-512.png --out "$work/Alchemy.iconset/icon_${s}x${s}.png" >/dev/null
  sips -z $((s*2)) $((s*2)) ../Assets/Alchemy-512.png --out "$work/Alchemy.iconset/icon_${s}x${s}@2x.png" >/dev/null
done
cp ../Assets/Alchemy-512.png "$work/Alchemy.iconset/icon_512x512.png"
iconutil -c icns "$work/Alchemy.iconset" -o "$work/Alchemy.icns"

# only for notarization: Apple's hardened runtime, and what .NET (compiling while running) needs under it
cat > "$work/entitlements.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict><key>com.apple.security.cs.allow-jit</key><true/></dict></plist>
PLIST
if [ -n "${NOTARY_PROFILE:-}" ] && [ -z "${SIGN_ID:-}" ]; then echo "NOTARY_PROFILE needs SIGN_ID" >&2; exit 1; fi
sign() {  # sign <file or app> [more options, used for notarization only]
  local what="$1"; shift
  if [ -n "${NOTARY_PROFILE:-}" ]; then codesign --force --options runtime --timestamp -s "$SIGN_ID" "$@" "$what"
  else codesign --force -s "${SIGN_ID:--}" "$what"; fi
}

for arch in arm64 x64; do
  dotnet publish Alchemy.Mac.csproj -c Release -r osx-$arch --self-contained true -p:PublishSingleFile=true -p:DebugType=none -o "$work/$arch" -nologo -v quiet
  app="$work/pack-$arch/Alchemy.app"; mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$app/Contents/Helpers"
  cp -R "$work/$arch/" "$app/Contents/MacOS/"
  cp "$work/Alchemy.icns" "$app/Contents/Resources/"
  cp -R en.lproj tr.lproj "$app/Contents/Resources/"
  cp THIRD-PARTY.txt LICENSE-FFmpeg.txt "$app/Contents/Resources/"
  bash get-ffmpeg.sh $arch "$app/Contents/Helpers"
  chmod +x "$app/Contents/MacOS/Alchemy"
  # the oldest macOS every part runs on (at least 14.0, the oldest for .NET 10): macOS then says so instead of ffmpeg failing later
  minos=$( (echo 14.0; for b in "$app"/Contents/Helpers/ff* "$app"/Contents/MacOS/*.dylib; do vtool -show-build "$b" | awk '/minos/ {print $2}'; done) | sort -t. -k1,1n -k2,2n | tail -1)
  echo "$arch: needs macOS $minos"
  sed -e "s/@VERSION@/$version/g" -e "s/@MINOS@/$minos/g" Info.plist > "$app/Contents/Info.plist"
  # inside out (Apple Silicon needs at least an ad-hoc signature)
  sign "$app/Contents/Helpers/ffmpeg"; sign "$app/Contents/Helpers/ffprobe"
  find "$app/Contents/MacOS" -name '*.dylib' -print0 | while IFS= read -r -d '' lib; do sign "$lib"; done
  sign "$app" --entitlements "$work/entitlements.plist"
  codesign --verify --strict --deep "$app"
  if [ -n "${NOTARY_PROFILE:-}" ]; then
    ditto -c -k --keepParent "$app" "$work/notary-$arch.zip"
    xcrun notarytool submit "$work/notary-$arch.zip" --keychain-profile "$NOTARY_PROFILE" --wait
    xcrun stapler staple "$app"   # fails if Apple refused the app, and with it this script
  fi
  name="Alchemy-$version-Mac-$arch"
  ditto -c -k --keepParent "$app" "$out/$name.zip"
  (cd "$out" && shasum -a 256 "$name.zip" > "$name.zip.sha256")
  ln -s /Applications "$work/pack-$arch/Applications"
  # hdiutil sometimes answers "Resource busy" on build machines while the system looks into the new image: try again (-ov replaces a half-made one)
  for try in 1 2 3 4 5 6 7 8; do
    if hdiutil create -ov -volname "Alchemy $version" -size "$(( $(du -sm "$work/pack-$arch" | cut -f1) * 5 / 4 + 60 ))m" -srcfolder "$work/pack-$arch" -format UDZO "$out/$name.dmg"; then break; fi
    if [ "$try" = 8 ]; then echo "The disk image could not be made" >&2; exit 1; fi
    sleep $((try * 3))
  done
done
ls -lh "$out"
