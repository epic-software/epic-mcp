#!/bin/sh
set -eu

repo=https://github.com/epic-software/epic-mcp
api=https://api.github.com/repos/epic-software/epic-mcp/releases
case "$(uname -s)-$(uname -m)" in
  Linux-x86_64) rid=linux-x64 ;;
  Linux-aarch64|Linux-arm64) rid=linux-arm64 ;;
  Darwin-x86_64) rid=osx-x64 ;;
  Darwin-arm64) rid=osx-arm64 ;;
  *) echo 'Unsupported operating system or architecture.' >&2; exit 1 ;;
esac
command -v python3 >/dev/null || { echo 'Python 3 is required to select a release.' >&2; exit 1; }
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT HUP INT TERM
# Search all pages: publication order can differ from main build order.
page=1
: > "$tmp/tags"
while :; do
  curl -fsSL "$api?per_page=100&page=$page" -o "$tmp/releases.json"
  count=$(python3 -c 'import json,sys; data=json.load(open(sys.argv[1])); print(len(data)); [print(x["tag_name"], file=open(sys.argv[2], "a")) for x in data if not x["draft"] and x["prerelease"] and __import__("re").fullmatch(r"main-[0-9]+-[0-9]+", x["tag_name"])]' "$tmp/releases.json" "$tmp/tags")
  [ "$count" -eq 100 ] || break
  page=$((page + 1))
done
tag=$(sort -t- -k2,2nr -k3,3nr "$tmp/tags" | head -n 1)
[ -n "$tag" ] || { echo 'No successful main release found.' >&2; exit 1; }
asset="epic-$rid.tar.gz"
curl -fsSL "$repo/releases/download/$tag/$asset" -o "$tmp/$asset"
curl -fsSL "$repo/releases/download/$tag/$asset.sha256" -o "$tmp/checksum"
expected=$(awk '{print $1}' "$tmp/checksum")
actual=$(python3 -c 'import hashlib,sys; print(hashlib.sha256(open(sys.argv[1], "rb").read()).hexdigest())' "$tmp/$asset")
[ "$actual" = "$expected" ] || { echo 'Checksum verification failed.' >&2; exit 1; }
base="${XDG_DATA_HOME:-$HOME/.local/share}/epic-mcp"
mkdir -p "$base"
stage=$(mktemp -d "$base/.install.XXXXXXXX")
trap 'rm -rf "$tmp" "$stage"' EXIT HUP INT TERM
tar -xzf "$tmp/$asset" -C "$stage"
[ -f "$stage/Epic.Mcp.Host" ] && [ -d "$stage/modules" ] || { echo 'Invalid release bundle.' >&2; exit 1; }
chmod +x "$stage/Epic.Mcp.Host"
printf '%s\n' "$tag" > "$stage/VERSION"
current="$base/current"
backup="$base/.previous-$$"
if [ -e "$current" ]; then mv "$current" "$backup"; fi
if ! mv "$stage" "$current"; then
  [ ! -e "$backup" ] || mv "$backup" "$current"
  echo 'Installation failed; previous version restored.' >&2; exit 1
fi
rm -rf "$backup"
printf 'Installed %s at %s\n' "$tag" "$current"
printf 'Register with Codex: codex mcp add epic --env MCP_MODULES=prompt-assistance -- "%s/Epic.Mcp.Host"\n' "$current"
