#!/usr/bin/env bash
# One-time setup of the build and install tools on a Mac (Apple Silicon or Intel). Everything goes into .tools/
# (git-ignored); deleting that folder removes it all. Downloads are pinned and checked by SHA-256.
#   scripts/setup.sh
# Needs: curl, unzip, shasum (macOS has them), Rosetta 2 on Apple Silicon (sdb is x86_64 only), Google Chrome for
# tools/shot.py and tools/assets/gen.py. Not here on purpose: the Samsung certificates (~/.config/navi-tizen,
# scripts/cert.sh, see docs/setup.md). Then scripts/doctor.sh says what is still missing.
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/env.sh

DOTNET_VERSION=8.0.428   # .NET SDK; Tizen.NET.Sdk/1.2.1 comes from NuGet at the first build
SDB_URL=https://download.tizen.org/sdk/tizenstudio/official/binary/sdb_2.2.91_macos-64.zip
SDB_SHA256=ae193ba89820fc820cbdb533bf024e5a675fee672d7ac322917eb91179ba6390
FONT_URL="https://raw.githubusercontent.com/google/fonts/6183fc0d26361f6ddfd6f6b7a736e1467c6d8a43/ofl/roboto/Roboto%5Bwdth,wght%5D.ttf"
FONT_SHA256=d7598e12c5dbef095ff8272cfc55da0250bd07fbdecbac8a530b9b277872a134

CACHE="$NAVI_TOOLS/cache"; mkdir -p "$CACHE" "$DOTNET_CLI_HOME"
fetch() { # url file sha256
  if [ ! -f "$2" ] || ! echo "$3  $2" | shasum -a 256 -c - >/dev/null 2>&1; then curl -fsSL -o "$2" "$1"; fi
  echo "$3  $2" | shasum -a 256 -c - >/dev/null || { echo "checksum mismatch: $1" >&2; rm -f "$2"; exit 1; }
}

# .NET SDK (Microsoft's official installer script, into .tools/dotnet, no PATH or profile changes)
if [ "$("$DOTNET_ROOT/dotnet" --version 2>/dev/null || true)" != "$DOTNET_VERSION" ]; then
  curl -fsSL -o "$CACHE/dotnet-install.sh" https://dot.net/v1/dotnet-install.sh
  bash "$CACHE/dotnet-install.sh" --version "$DOTNET_VERSION" --install-dir "$DOTNET_ROOT" --no-path >/dev/null
fi
echo ".NET SDK  $(dotnet --version)"

# sdb (Samsung's Smart Development Bridge) 2.2.91: the version tested with the TVs; newer ones are x86_64 too
if [ ! -x "$SDB" ]; then
  fetch "$SDB_URL" "$CACHE/sdb.zip" "$SDB_SHA256"
  rm -rf "$CACHE/sdb-unz" && mkdir -p "$CACHE/sdb-unz" && (cd "$CACHE/sdb-unz" && unzip -q ../sdb.zip)
  mkdir -p "$(dirname "$SDB")" && cp "$CACHE/sdb-unz/data/tools/sdb" "$SDB" && chmod +x "$SDB"
fi
if [ "$(uname -m)" = arm64 ] && ! /usr/bin/arch -x86_64 /usr/bin/true 2>/dev/null; then
  echo "sdb needs Rosetta 2: softwareupdate --install-rosetta --agree-to-license" >&2
else
  echo "sdb       $("$SDB" version | head -1)"
fi

# Roboto for tools/shot.py (the TV renders with its own font; the reconstruction uses Roboto)
fetch "$FONT_URL" "$NAVI_TOOLS/Roboto.ttf" "$FONT_SHA256"
echo "font      .tools/Roboto.ttf"

[ -d "/Applications/Google Chrome.app" ] || echo "tools/shot.py and tools/assets/gen.py also need Google Chrome" >&2
[ -f "$NAVI_CERT/author.p12" ] || echo "no Samsung certificate yet: scripts/cert.sh <tv-ip> (docs/setup.md)" >&2
echo "ready: scripts/doctor.sh [tv-ip] (what is missing)   ·   scripts/deploy.sh [tv-ip]   ·   scripts/check.sh"
