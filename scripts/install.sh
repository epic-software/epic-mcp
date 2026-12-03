#!/bin/sh
set -eu

version=
beta=0
client=codex
database=${EPIC_DATABASE:-${XDG_DATA_HOME:-$HOME/.local/share}/Epic/epic.db}
while [ "$#" -gt 0 ]; do
  case "$1" in
    --version) [ "$#" -ge 2 ] || { echo '--version needs a tag.' >&2; exit 2; }; version=$2; shift 2 ;;
    --beta) beta=1; shift ;;
    --database) [ "$#" -ge 2 ] || { echo '--database needs an absolute path.' >&2; exit 2; }; database=$2; shift 2 ;;
    --client) [ "$#" -ge 2 ] || { echo '--client needs codex, claude, or junie.' >&2; exit 2; }; client=$2; shift 2 ;;
    *) echo 'Usage: install.sh [--beta | --version TAG] [--database /absolute/epic.db] [--client codex|claude|junie]' >&2; exit 2 ;;
  esac
done
case "$client" in codex|claude|junie) ;; *) echo '--client needs codex, claude, or junie.' >&2; exit 2 ;; esac
case "$database" in /*) ;; *) echo 'EPIC_DATABASE must be an absolute path.' >&2; exit 1 ;; esac
case "$(uname -s)-$(uname -m)" in
  Linux-x86_64) rid=linux-x64 ;;
  *) echo 'Supported release platform: Linux x64. Windows uses install.ps1.' >&2; exit 1 ;;
esac
for tool in curl tar python3; do
  command -v "$tool" >/dev/null || { echo "$tool is required." >&2; exit 1; }
done
if [ -n "$version" ]; then
  [ "$beta" -eq 0 ] || { echo '--beta and --version are mutually exclusive.' >&2; exit 2; }
  python3 -c 'import re,sys; sys.exit(0 if re.fullmatch(r"(?:main-[0-9]+-[0-9]+|v(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}(?:-beta\.[1-9][0-9]*)?)", sys.argv[1]) else 1)' "$version" || { echo 'Version must be a stable, beta, or legacy main release tag.' >&2; exit 1; }
fi
repo=https://github.com/epic-software/epic-mcp
api=https://api.github.com/repos/epic-software/epic-mcp/releases
base=${XDG_DATA_HOME:-$HOME/.local/share}/epic-mcp
case "$database" in "$base"|"$base"/*) echo 'Keep EPIC_DATABASE outside the epic-mcp installation directory so updates can replace binaries safely.' >&2; exit 1 ;; esac
current=$base/current
lock=$base/.install-lock
mkdir -p "$base"
mkdir "$lock" 2>/dev/null || { echo "Another installation is active. If interrupted, stop Epic and remove $lock before retrying." >&2; exit 1; }
stage=
database_stage=
backup=
database_backup=
old_moved=0
database_moved=0
new_database_moved=0
activated=0
cleanup() {
  result=$?
  trap - EXIT
  if [ "$activated" -eq 0 ]; then
    if [ "$new_database_moved" -eq 1 ]; then rm -f "$database" || result=1; fi
    if [ "$database_moved" -eq 1 ]; then mv "$database_backup" "$database" || { echo "Restore database from $database_backup" >&2; result=1; }; fi
    if [ "$old_moved" -eq 1 ]; then mv "$backup" "$current" || { echo "Restore binaries from $backup" >&2; result=1; }; fi
  fi
  [ -z "$stage" ] || rm -rf "$stage"
  [ -z "$database_stage" ] || rm -rf "$database_stage"
  rmdir "$lock"
  exit "$result"
}
trap cleanup EXIT
trap 'exit 1' HUP INT TERM
stage=$(mktemp -d "$base/.install.XXXXXXXX")
if [ -z "$version" ] && [ "$beta" -eq 0 ]; then
  echo '[1/4] Finding the latest stable release...'
  status=$(curl -sSL -w '%{http_code}' "$api/latest" -o "$stage/releases.json") || { echo 'Could not reach GitHub to check the latest stable release.' >&2; exit 1; }
  case "$status" in
    200) ;;
    404) echo 'No stable release is available. Use --beta to opt in to prereleases.' >&2; exit 1 ;;
    *) printf 'Could not check the latest stable release (GitHub HTTP %s).\n' "$status" >&2; exit 1 ;;
  esac
  version=$(python3 -c 'import json,re,sys; r=json.load(open(sys.argv[1])); t=r["tag_name"]; sys.exit("Latest release is not a stable Epic tag.") if r["draft"] or r["prerelease"] or not re.fullmatch(r"v(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}", t) else print(t)' "$stage/releases.json")
elif [ -z "$version" ]; then
  echo '[1/4] Finding the latest beta release...'
  page=1
  : > "$stage/tags"
  while :; do
    curl -fsSL "$api?per_page=100&page=$page" -o "$stage/releases.json"
    count=$(python3 -c 'import json,re,sys; data=json.load(open(sys.argv[1])); print(len(data)); f=open(sys.argv[2], "a"); [print(x["tag_name"], file=f) for x in data if not x["draft"] and x["prerelease"] and re.fullmatch(r"v(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}-beta\.[1-9][0-9]*", x["tag_name"])]' "$stage/releases.json" "$stage/tags")
    [ "$count" -eq 100 ] || break
    page=$((page + 1))
  done
  version=$(python3 -c 'import re,sys; tags=open(sys.argv[1]).read().splitlines(); print(max(tags,key=lambda t: tuple(map(int,re.findall(r"\d+",t))),default=""))' "$stage/tags")
  [ -n "$version" ] || { echo 'No beta release is available.' >&2; exit 1; }
fi
if [ -f "$current/VERSION" ] && [ "$(tr -d '\r\n' < "$current/VERSION")" = "$version" ] &&
   [ -f "$current/DATABASE" ] && [ "$(tr -d '\r\n' < "$current/DATABASE")" = "$database" ] && [ -f "$database" ]; then
  printf 'Already installed: %s\n' "$version"
else
  printf '[2/4] Downloading and verifying %s...\n' "$version"
  asset=epic-$rid.tar.gz
  curl -fsSL "$repo/releases/download/$version/$asset" -o "$stage/$asset"
  curl -fsSL "$repo/releases/download/$version/$asset.sha256" -o "$stage/checksum"
  python3 -c 'import hashlib,re,sys; expected=open(sys.argv[2]).read().strip().split()[0]; h=hashlib.sha256(); f=open(sys.argv[1], "rb"); [h.update(chunk) for chunk in iter(lambda: f.read(1048576), b"")]; actual=h.hexdigest(); sys.exit(0 if re.fullmatch(r"[a-fA-F0-9]{64}", expected) and actual == expected.lower() else "Checksum verification failed.")' "$stage/$asset" "$stage/checksum"
  contents=$stage/contents
  mkdir "$contents"
  tar -xzf "$stage/$asset" -C "$contents"
  for file in Epic.Mcp.Host Epic.Database.Migrations Epic.Workspace.Contracts.dll Epic.Reviews.Contracts.dll libe_sqlite3.so; do
    [ -f "$contents/$file" ] || { echo "Invalid release bundle: missing $file." >&2; exit 1; }
  done
  for module in Workspace Index WorkspaceCatalog Reviews; do
    [ -f "$contents/Epic.Modules.$module.dll" ] || { echo "Invalid release bundle: missing $module module." >&2; exit 1; }
  done
  chmod +x "$contents/Epic.Mcp.Host" "$contents/Epic.Database.Migrations"
  printf '%s\r\n' "$version" > "$contents/VERSION"
  printf '%s\r\n' "$database" > "$contents/DATABASE"
  echo '[3/4] Preparing a database copy. Stop all clients using Epic before updating.'
  mkdir -p "$(dirname "$database")"
  database_stage=$(mktemp -d "$(dirname "$database")/.epic-install.XXXXXXXX")
  candidate=$database_stage/epic.db
  maintenance=$contents/Epic.Database.Migrations
  if [ -f "$database" ]; then "$maintenance" copy "$database" "$candidate"; fi
  "$maintenance" prepare "$candidate"
  if [ -e "$database-wal" ] || [ -e "$database-shm" ]; then
    echo 'Stop all Epic clients before updating. The active database still has SQLite sidecar files.' >&2; exit 1
  fi
  echo '[4/4] Activating the verified release...'
  backup=$base/.previous-$(basename "$stage")
  database_backup=$database.previous-$(basename "$stage")
  if [ -e "$current" ]; then mv "$current" "$backup"; old_moved=1; fi
  if [ -e "$database" ]; then mv "$database" "$database_backup"; database_moved=1; fi
  mv "$candidate" "$database"
  new_database_moved=1
  mv "$contents" "$current"
  activated=1
  rm -rf "$backup" || echo "Installed successfully. Previous binaries remain at $backup" >&2
  printf 'Installed %s at %s\n' "$version" "$current"
  [ "$database_moved" -eq 0 ] || printf 'Previous database: %s\n' "$database_backup"
fi
printf 'Database: %s\n' "$database"
modules=reviews,index,workspace-catalog
host=$current/Epic.Mcp.Host
case "$client" in
  codex)
    printf 'Register with Codex: codex mcp add epic --env "EPIC_DATABASE=%s" --env MCP_MODULES=%s -- "%s"\n' "$database" "$modules" "$host"
    ;;
  claude)
    echo 'Register with Claude Code (user scope). If epic already exists, use claude mcp get epic to review it.'
    python3 - "$database" "$modules" "$host" <<'PY'
import shlex
import sys

database, modules, host = sys.argv[1:]
print(f"claude mcp add --scope user --transport stdio epic --env {shlex.quote('EPIC_DATABASE=' + database)} "
      f"--env MCP_MODULES={modules} -- {shlex.quote(host)}")
PY
    ;;
  junie)
    echo 'For Junie CLI, use ~/.junie/mcp/mcp.json (user) or .junie/mcp/mcp.json at your project root.'
    echo 'For the standalone IDE plugin, use Settings > Tools > Junie > MCP Settings.'
    echo 'In AI Assistant, add a STDIO server in MCP settings and enable Pass custom MCP servers under Agents.'
    echo 'In an existing file, merge only the epic entry into mcpServers and review any existing epic entry first.'
    python3 - "$database" "$modules" "$host" <<'PY'
import json
import sys

database, modules, host = sys.argv[1:]
server = {"command": host, "args": [], "env": {"EPIC_DATABASE": database, "MCP_MODULES": modules}}
print(json.dumps({"mcpServers": {"epic": server}}, indent=2))
PY
    ;;
esac
echo 'Reconnect your MCP client. Run this installer again to update.'
