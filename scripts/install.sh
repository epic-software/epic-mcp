#!/bin/sh
set -eu
# The database holds pull request content. Keep what this installer creates private to the user.
user_umask=$(umask)
umask 077
# Switch both installers to required only after the first signed beta becomes stable.
manifest_policy=rollout

verify_manifest_signature() {
  key=$stage/release-key.pem
  : > "$key"
  while IFS= read -r line; do
    case "$line" in '# '*) continue ;; esac
    printf '%s\n' "$line" >> "$key"
    if [ "$line" = '-----END PUBLIC KEY-----' ]; then
      if openssl dgst -sha256 -verify "$key" -signature "$2" "$1" >/dev/null 2>&1; then return 0; fi
      : > "$key"
    fi
  done <<'EPIC_RELEASE_KEYS'
# BEGIN EPIC RELEASE KEYS
# END EPIC RELEASE KEYS
EPIC_RELEASE_KEYS
  return 1
}

release_manifest_hash() {
  manifest=$stage/epic-release.json
  signature=$manifest.sig
  for file in "$manifest" "$signature"; do
    if status=$(curl -fsSL -w '%{http_code}' "$repo/releases/download/$version/${file##*/}" -o "$file"); then
      continue
    fi
    if [ "$status" = 404 ]; then
      printf 'Release %s carries no signed manifest. Earlier releases install with the installer from their own commit.\n' "$version" >&2
    else
      printf 'Could not download %s for %s.\n' "${file##*/}" "$version" >&2
    fi
    return 1
  done
  if ! verify_manifest_signature "$manifest" "$signature"; then
    printf 'Signature verification failed: the release manifest of %s is not signed by the Epic release key. Nothing from the download was run.\n' "$version" >&2
    return 1
  fi
  python3 - "$manifest" "$version" "$asset" <<'PYTHON'
import json
import re
import sys

path, tag, asset = sys.argv[1:]
try:
    with open(path, encoding="utf-8") as file:
        manifest = json.load(file)
except (UnicodeError, ValueError):
    sys.exit("Invalid signed release manifest.")
if not isinstance(manifest, dict) or type(manifest.get("schema")) is not int or manifest["schema"] != 1:
    sys.exit("Unsupported signed release manifest schema.")
version = manifest.get("version")
if not isinstance(version, str):
    sys.exit("Invalid signed release manifest version.")
stable = r"v(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}"
if version != tag and not (re.fullmatch(stable, tag) and re.fullmatch(re.escape(tag) + r"-beta\.[1-9][0-9]*", version)):
    sys.exit(f"The signed manifest belongs to {version}, not {tag}. Nothing from the download was run.")
assets = manifest.get("assets")
expected = assets.get(asset) if isinstance(assets, dict) else None
if not isinstance(expected, str) or not re.fullmatch(r"[a-f0-9]{64}", expected):
    sys.exit(f"The signed manifest has no valid SHA-256 for {asset}.")
print(expected)
PYTHON
}

runtime_root=
runtime_key=
ensure_shared_runtime() {
  package_dir=$1
  marker=$package_dir/ASP.NET-CORE-RUNTIME
  [ -f "$marker" ] || return 0
  required_runtime=$(cat "$marker")
  [ "$required_runtime" = 11.0 ] || { echo "Unsupported runtime requirement: $required_runtime." >&2; return 1; }

  case "$rid" in
    linux-x64) runtime_key=DOTNET_ROOT_X64; runtime_root=${DOTNET_ROOT_X64:-} ;;
    osx-arm64) runtime_key=DOTNET_ROOT_ARM64; runtime_root=${DOTNET_ROOT_ARM64:-} ;;
  esac
  override=$runtime_key
  if [ -z "$runtime_root" ]; then
    override=DOTNET_ROOT
    runtime_root=${DOTNET_ROOT:-}
  fi

  # Ask the apphost, not a dotnet executable on PATH: it may resolve a different runtime.
  probe=$package_dir/Epic.Database.Migrations
  if diagnostic=$("$probe" --check-runtime 2>&1); then return 0; else status=$?; fi
  # The .NET apphost uses 131 for a missing host library and 150 for a missing framework.
  case "$status" in
    131|150) ;;
    *) printf 'Epic could not start: %s\n' "$diagnostic" >&2; return 1 ;;
  esac

  package=aspnetcore-runtime-11.0
  manual="Install the ${rid#*-} ASP.NET Core Runtime 11 and run this installer again: https://dotnet.microsoft.com/download/dotnet/11.0"
  if [ -n "$runtime_root" ]; then
    printf 'Update or clear %s=%s before retrying. It can override the system runtime.\nIf the runtime is still missing: %s\n' "$override" "$runtime_root" "$manual" >&2
    return 1
  fi
  if [ "$rid" != linux-x64 ] || [ "$interactive" -ne 1 ] ||
     ! command -v apt-get >/dev/null 2>&1 ||
     ! command -v apt-cache >/dev/null 2>&1 || ! apt-cache show "$package" >/dev/null 2>&1; then
    printf '%s\n' "$manual" >&2
    return 1
  fi
  printf 'Epic needs ASP.NET Core Runtime 11. Install it with apt? [y/N] '
  IFS= read -r answer || answer=
  case "$answer" in
    y|Y|yes|YES) ;;
    *) printf '%s\n' "$manual" >&2; return 1 ;;
  esac
  if [ "$(id -u)" -eq 0 ]; then
    apt-get install "$package" || { printf '%s\n' "$manual" >&2; return 1; }
  elif command -v sudo >/dev/null 2>&1; then
    sudo apt-get install "$package" || { printf '%s\n' "$manual" >&2; return 1; }
  else
    printf '%s\n' "$manual" >&2
    return 1
  fi
  "$probe" --check-runtime || { printf '%s\n' "$manual" >&2; return 1; }
}

version=
beta=0
client=
database=${EPIC_DATABASE:-}
while [ "$#" -gt 0 ]; do
  case "$1" in
    --version) [ "$#" -ge 2 ] || { echo '--version needs a tag.' >&2; exit 2; }; version=$2; shift 2 ;;
    --beta) beta=1; shift ;;
    --database) [ "$#" -ge 2 ] && [ -n "$2" ] || { echo '--database needs an absolute path.' >&2; exit 2; }; database=$2; shift 2 ;;
    --client)
      case "${2:-}" in
        codex|claude|junie|skip) client=$2; shift 2 ;;
        *) echo '--client needs codex, claude, junie, or skip.' >&2; exit 2 ;;
      esac ;;
    *) echo 'Usage: install.sh [--beta | --version TAG] [--database /absolute/epic.db] [--client codex|claude|junie|skip]' >&2; exit 2 ;;
  esac
done
case "$(uname -s)-$(uname -m)" in
  Linux-x86_64) rid=linux-x64; native_library=libe_sqlite3.so ;;
  Darwin-arm64) rid=osx-arm64; native_library=libe_sqlite3.dylib ;;
  *) echo 'Supported release platforms: Linux x64 and macOS Apple Silicon. Windows uses install.ps1.' >&2; exit 1 ;;
esac
tools='curl tar python3'
if [ "$manifest_policy" = required ]; then tools="$tools openssl"; fi
for tool in $tools; do
  command -v "$tool" >/dev/null || { echo "$tool is required." >&2; exit 1; }
done
if [ -n "$version" ]; then
  [ "$beta" -eq 0 ] || { echo '--beta and --version are mutually exclusive.' >&2; exit 2; }
  python3 -c 'import re,sys; sys.exit(0 if re.fullmatch(r"(?:main-[0-9]+-[0-9]+|v(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}(?:-beta\.[1-9][0-9]*)?)", sys.argv[1]) else 1)' "$version" || { echo 'Version must be a stable, beta, or legacy main release tag.' >&2; exit 1; }
fi
repo=https://github.com/epic-software/epic-mcp
api=https://api.github.com/repos/epic-software/epic-mcp/releases
base=${XDG_DATA_HOME:-$HOME/.local/share}/epic-mcp
current=$base/current
lock=$base/.install-lock
mkdir -p "$base"
# An installation directory from an earlier installer may still be open to other users.
chmod go-rwx "$base"
mkdir "$lock" 2>/dev/null || { echo "Another installation is active. If interrupted, stop Epic and remove $lock before retrying." >&2; exit 1; }
stage=
interactive=0
if [ -z "${CI:-}" ] && [ -t 0 ] && [ -t 1 ]; then interactive=1; fi
show_progress=0
if [ "$interactive" -eq 1 ] && [ -t 2 ]; then show_progress=1; fi
activity_pid=
activity_width=0

stop_activity() {
  if [ -n "$activity_pid" ]; then
    kill "$activity_pid" 2>/dev/null || :
    wait "$activity_pid" 2>/dev/null || :
    activity_pid=
    printf '\r%*s\r' "$activity_width" '' >&2 || :
  fi
}

run_with_activity() {
  activity=$1
  shift
  if [ "$show_progress" -eq 0 ]; then
    "$@"
    return
  fi

  activity_width=$((${#activity} + 4))
  (
    while :; do
      for frame in '|' '/' '-' '\'; do
        printf '\r  %s %s' "$frame" "$activity" >&2
        sleep 0.15
      done
    done
  ) &
  activity_pid=$!
  # Replay diagnostics after the activity stops so the animation cannot overwrite them.
  activity_result=0
  "$@" > "$stage/activity.out" 2> "$stage/activity.err" || activity_result=$?
  stop_activity
  cat "$stage/activity.out"
  cat "$stage/activity.err" >&2
  return "$activity_result"
}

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
  stop_activity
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

reuse_database=0
if [ -z "$database" ] && [ -e "$current" ]; then
  reuse_database=1
  database=$(python3 - "$current/DATABASE" "$base" <<'PYTHON'
import re
import sys
from pathlib import Path

record, base = map(Path, sys.argv[1:])
recovery = f"Restore {record} or rerun with --database /absolute/epic.db."
if not record.is_file():
    sys.exit(f"Missing database record. {recovery}")
try:
    contents = record.read_text(encoding="utf-8")
except (OSError, UnicodeError):
    sys.exit(f"Cannot read the recorded database path. {recovery}")
match = re.fullmatch(r"(/[^\n\x00]*)\n?", contents)
if not match:
    sys.exit(f"Invalid recorded database path. {recovery}")
path = match[1]
if base.resolve() in Path(path).resolve().parents:
    sys.exit(f"Recorded database is inside the installation directory. {recovery}")
print(path)
PYTHON
)
  if [ ! -f "$database" ]; then
    echo "Recorded database not found: $database. Restore it or rerun with --database /absolute/epic.db." >&2
    exit 1
  fi
elif [ -z "$database" ]; then
  database=${XDG_DATA_HOME:-$HOME/.local/share}/Epic/epic.db
fi
case "$database" in /*) ;; *) echo 'EPIC_DATABASE must be an absolute path.' >&2; exit 1 ;; esac
case "$database" in "$base"|"$base"/*) echo 'Keep EPIC_DATABASE outside the epic-mcp installation directory so updates can replace binaries safely.' >&2; exit 1 ;; esac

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

same_database() {
  [ -f "$database" ] && [ -f "$current/DATABASE" ] || return 1
  [ "$reuse_database" -eq 1 ] || printf '%s\r\n' "$database" | cmp -s - "$current/DATABASE"
}

if [ -f "$current/VERSION" ] && [ "$(tr -d '\r\n' < "$current/VERSION")" = "$version" ] && same_database; then
  ensure_shared_runtime "$current"
  printf 'Already installed: %s\n' "$version"
else
  printf '[2/4] Downloading and verifying %s...\n' "$version"
  asset=epic-$rid.tar.gz
  if [ "$manifest_policy" = required ]; then
    expected=$(release_manifest_hash)
  fi
  if [ "$show_progress" -eq 1 ]; then
    curl -fL --progress-bar "$repo/releases/download/$version/$asset" -o "$stage/$asset"
  else
    curl -fsSL "$repo/releases/download/$version/$asset" -o "$stage/$asset"
  fi
  if [ "$manifest_policy" = required ]; then
    actual=$(openssl dgst -sha256 -r "$stage/$asset")
    if [ "${actual%% *}" != "$expected" ]; then
      printf 'Checksum verification failed: %s differs from the signed manifest of %s.\n' "$asset" "$version" >&2
      exit 1
    fi
    printf 'Verified release manifest: %s\n' "$version"
  else
    curl -fsSL "$repo/releases/download/$version/$asset.sha256" -o "$stage/checksum"
    python3 -c 'import hashlib,re,sys; expected=open(sys.argv[2]).read().strip().split()[0]; h=hashlib.sha256(); f=open(sys.argv[1], "rb"); [h.update(chunk) for chunk in iter(lambda: f.read(1048576), b"")]; actual=h.hexdigest(); sys.exit(0 if re.fullmatch(r"[a-fA-F0-9]{64}", expected) and actual == expected.lower() else "Checksum verification failed.")' "$stage/$asset" "$stage/checksum"
  fi
  contents=$stage/contents
  mkdir "$contents"
  tar -xzf "$stage/$asset" -C "$contents"
  # Run as root, tar gives the directory the mode stored in the archive and ignores the umask.
  chmod go-rwx "$contents"
  for file in Epic.Mcp.Host Epic.Database.Migrations Epic.Workspace.Contracts.dll Epic.Reviews.Contracts.dll "$native_library"; do
    [ -f "$contents/$file" ] || { echo "Invalid release bundle: missing $file." >&2; exit 1; }
  done
  for module in Workspace Index WorkspaceCatalog Reviews; do
    [ -f "$contents/Epic.Modules.$module.dll" ] || { echo "Invalid release bundle: missing $module module." >&2; exit 1; }
  done
  chmod u+x "$contents/Epic.Mcp.Host" "$contents/Epic.Database.Migrations"
  ensure_shared_runtime "$contents"
  printf '%s\r\n' "$version" > "$contents/VERSION"
  printf '%s\r\n' "$database" > "$contents/DATABASE"
  echo '[3/4] Preparing a database copy. Stop all clients using Epic before updating.'
  mkdir -p "$(dirname "$database")"
  database_stage=$(mktemp -d "$(dirname "$database")/.epic-install.XXXXXXXX")
  candidate=$database_stage/epic.db
  maintenance=$contents/Epic.Database.Migrations
  # If the recorded database disappears during download, let the copy fail.
  if [ "$reuse_database" -eq 1 ] || [ -f "$database" ]; then
    run_with_activity 'Copying your database...' "$maintenance" copy "$database" "$candidate"
  fi
  run_with_activity 'Preparing your database...' "$maintenance" prepare "$candidate"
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
# A database or backup written by an earlier installer keeps the mode it was created with. Close those too.
for file in "$database" "$database".previous-*; do
  [ ! -f "$file" ] || chmod go-rwx "$file" || printf 'Could not restrict access to %s\n' "$file" >&2
done
# Client tools run below with the caller's own umask.
umask "$user_umask"
if [ -f "$current/dashboard-host.js" ]; then
  if ! python3 - "$base/bin" "$runtime_key" "$runtime_root" <<'PYTHON'
import os
from pathlib import Path
import shlex
import shutil
import sys
import tempfile

home = Path.home()
bin_dir = Path(sys.argv[1])
command = bin_dir / "epic"
launcher = """#!/bin/sh
# Epic MCP managed launcher
if [ "$#" -eq 0 ]; then
  echo 'Usage: epic dashboard'
  exit 0
fi
current=$(dirname "$0")/../current
if [ ! -f "$current/dashboard-host.js" ]; then
  echo 'This installed Epic release does not include the dashboard.' >&2
  exit 1
fi
exec "$current/Epic.Mcp.Host" --epic-cli "$@"
"""
marker = "# Epic MCP managed launcher\n"
legacy = launcher.replace(marker, "").encode()
runtime_key, runtime_root = sys.argv[2:]
if runtime_root:
    launcher = launcher.replace(marker, f"{marker}export {runtime_key}={shlex.quote(runtime_root)}\n")
if bin_dir.is_symlink():
    sys.exit(f"Epic command directory is a symbolic link: {bin_dir}")
if ":" in str(bin_dir):
    sys.exit(f"The Epic bin path contains the PATH separator: {bin_dir}")
bin_dir.mkdir(exist_ok=True)
try:
    with command.open("x", encoding="utf-8") as file:
        file.write(launcher)
except FileExistsError:
    conflict = f"An existing command is already at {command}."
    if command.is_symlink() or not command.is_file():
        sys.exit(conflict)
    existing = command.read_bytes()
    if not existing.startswith(b"#!/bin/sh\n# Epic MCP managed launcher\n") and existing not in (legacy, legacy.replace(b" --epic-cli", b"")):
        sys.exit(conflict)
    if existing != launcher.encode():
        with tempfile.TemporaryDirectory(dir=bin_dir) as stage:
            replacement = Path(stage) / "epic"
            replacement.write_text(launcher, encoding="utf-8")
            replacement.chmod(0o700)
            replacement.replace(command)
command.chmod(0o700)

quoted_bin = shlex.quote(str(bin_dir))
path_block = f"""
# Epic MCP install bin
case ":$PATH:" in
  *:{quoted_bin}:*) ;;
  *) export PATH="$PATH":{quoted_bin} ;;
esac
"""
profiles = [home / ".profile"]
if shutil.which("bash"):
    profiles.append(home / ".bashrc")
    bash_login = next((home / name for name in (".bash_profile", ".bash_login") if (home / name).exists()), None)
    if bash_login is not None:
        profiles.append(bash_login)
if shutil.which("zsh"):
    profiles.append(Path(os.environ.get("ZDOTDIR") or home) / ".zshrc")
for profile in profiles:
    try:
        if not profile.is_symlink():
            if not profile.exists() or path_block not in profile.read_text(encoding="utf-8"):
                with profile.open("a", encoding="utf-8") as file:
                    file.write(path_block)
            continue
    except (OSError, UnicodeError):
        pass
    print(f"Add {bin_dir} to PATH in {profile} to use Epic from that shell.", file=sys.stderr)

existing = shutil.which("epic")
if existing and Path(existing).resolve() != command.resolve():
    print(f"An existing epic command already takes precedence. Use {shlex.quote(str(command))} dashboard.")
else:
    print(f"Open a new terminal and run epic dashboard. Installed command: {command}")
PYTHON
  then
    python3 -c 'import shlex, sys; print(f"Epic is installed. To open the dashboard, run {shlex.quote(sys.argv[1])} dashboard.")' "$current/Epic.Mcp.Host" >&2
  fi
fi

printf 'Database: %s\n' "$database"
if [ -n "$runtime_root" ]; then
  printf 'For existing Epic entries, set %s=%s and restart the client.\n' "$runtime_key" "$runtime_root"
fi
modules=reviews,index,workspace-catalog
host=$current/Epic.Mcp.Host
clients=$client
if [ -z "$clients" ]; then
  clients=codex
  if [ "$interactive" -eq 1 ]; then
    codex_cli=$(command -v codex || :)
    claude_cli=$(command -v claude || :)
    junie_cli=$(command -v junie || :)
    codex_status='CLI unavailable, show command'
    claude_status='CLI unavailable, show command'
    junie_status='CLI unavailable, show IDE setup'
    [ -z "$codex_cli" ] || codex_status='CLI detected, register Epic'
    [ -z "$claude_cli" ] || claude_status='CLI detected, register Epic'
    [ -z "$junie_cli" ] || junie_status='CLI detected, set up user config and show IDE setup'

    printf '\nChoose Epic MCP clients\n'
    printf '  1) Codex (%s)\n  2) Claude Code (%s)\n  3) JetBrains Junie (%s)\n  4) Skip client setup\n' \
      "$codex_status" "$claude_status" "$junie_status"
    while :; do
      printf 'Select numbers separated by commas (e.g. 1,3; Enter skips): '
      IFS= read -r choice || choice=
      choice=$(printf '%s' "$choice" | tr -d '[:blank:]')
      case "$choice" in
        4|'') clients=skip; break ;;
        *[!123,]*|*[123][123]*|,*|*,|*,,*) echo 'Enter 1, 2, or 3 separated by commas, or 4 to skip.' ;;
        *)
          clients=
          # Use menu order and process each selected client once.
          case ",$choice," in *,1,*) clients=codex ;; esac
          case ",$choice," in *,2,*) clients="$clients claude" ;; esac
          case ",$choice," in *,3,*) clients="$clients junie" ;; esac
          break
          ;;
      esac
    done
  fi
fi

print_command() {
  python3 -c 'import shlex,sys; print(" ".join(map(shlex.quote, sys.argv[1:])))' "$@"
}

for client in $clients; do
  set -- --env "EPIC_DATABASE=$database" --env "MCP_MODULES=$modules"
  if [ -n "$runtime_root" ]; then set -- "$@" --env "$runtime_key=$runtime_root"; fi
  case "$client" in
    codex)
      set -- mcp add epic "$@" -- "$host"
      show_command=1
      if [ -n "${codex_cli:-}" ]; then
        # Codex add can replace an entry. Proceed only on the CLI's specific missing-server result.
        if result=$("$codex_cli" mcp get epic --json </dev/null 2>&1); then
          echo 'Codex already has an epic entry. Review it with: codex mcp get epic --json'
          show_command=0
        elif printf '%s\n' "$result" | grep -Fxq "Error: No MCP server named 'epic' found."; then
          if "$codex_cli" "$@" </dev/null; then
            show_command=0
          fi
        fi
      fi
      if [ "$show_command" -eq 1 ]; then
        echo 'Register with Codex. Check for an existing entry first with: codex mcp get epic --json'
        print_command codex "$@"
      fi
      ;;
    claude)
      set -- mcp add --scope user --transport stdio epic "$@" -- "$host"
      # Claude Code rejects duplicate names in the requested scope.
      if [ -z "${claude_cli:-}" ] || ! "$claude_cli" "$@" </dev/null; then
        echo 'Register with Claude Code (user scope). If epic already exists, review it with: claude mcp get epic'
        print_command claude "$@"
      fi
      ;;
    junie)
      if [ -n "${junie_cli:-}" ]; then
        setup_junie=yes
      else
        setup_junie=no
      fi
      python3 - "$database" "$modules" "$host" "$setup_junie" "$runtime_key" "$runtime_root" <<'PYTHON'
import json
import os
from pathlib import Path
import stat
import sys
import tempfile

database, modules, host, setup, runtime_key, runtime_root = sys.argv[1:]
server = {"command": host, "args": [], "env": {"EPIC_DATABASE": database, "MCP_MODULES": modules}}

if runtime_root:
    server["env"][runtime_key] = runtime_root

def unique_keys(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ValueError(f"duplicate JSON key {key!r}")
        result[key] = value
    return result

def add_junie_server():
    home = Path.home().resolve()
    junie_home = home / ".junie"
    settings_path = junie_home / "config.json"
    path = junie_home / "mcp" / "mcp.json"
    custom_locations = any(os.environ.get(key) for key in ("JUNIE_HOME", "JUNIE_CONFIG_LOCATION", "JUNIE_MCP_LOCATIONS"))
    if custom_locations or os.environ.get("JUNIE_MCP_DEFAULT_LOCATIONS", "").lower() == "false":
        raise ValueError("Junie uses custom config locations")
    if path.resolve() != path or any(entry.is_symlink() for entry in (junie_home, settings_path, path.parent, path)):
        raise ValueError("Junie config paths must be inside the user profile and cannot be symbolic links")

    if settings_path.exists():
        settings = json.loads(settings_path.read_text(encoding="utf-8-sig"), object_pairs_hook=unique_keys)
        if not isinstance(settings, dict):
            raise ValueError("Junie config.json must be a JSON object")
        if settings.get("mcp-default-locations") is False or settings.get("mcp-locations"):
            raise ValueError("Junie config.json disables default MCP locations or lists custom folders")

    original = None
    if path.exists():
        if not path.is_file():
            raise ValueError("Junie config is not a regular file")
        original = path.read_bytes()
    config = {} if original is None else json.loads(original.decode("utf-8-sig"), object_pairs_hook=unique_keys)
    if not isinstance(config, dict) or not isinstance(config.setdefault("mcpServers", {}), dict):
        raise ValueError("Junie config and mcpServers must be JSON objects")
    servers = config["mcpServers"]
    if "epic" in servers:
        print(f"Junie already has an epic entry at {path}. It was preserved.")
        return

    servers["epic"] = server
    contents = json.dumps(config, ensure_ascii=False, allow_nan=False, indent=2) + "\n"
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as staged_file:
        staged = Path(staged_file.name)
        try:
            staged_file.write(contents.encode("utf-8"))
            staged_file.close()
            if original is None:
                os.link(staged, path)
            else:
                if path.is_symlink() or path.read_bytes() != original:
                    raise ValueError("Junie config changed while it was being read")
                staged.chmod(stat.S_IMODE(path.stat().st_mode))
                staged.replace(path)
        finally:
            if staged.exists():
                staged.unlink()
    print(f"Registered Epic with Junie CLI at {path}. Check its status with /mcp.")

if setup == "yes":
    try:
        add_junie_server()
    except (OSError, RuntimeError, ValueError) as error:
        print(f"Automatic Junie CLI setup was unavailable ({error}). Use the manual setup below.")

print("Manual Junie CLI setup: use ~/.junie/mcp/mcp.json (user), the mcp folder under JUNIE_HOME if set, or .junie/mcp/mcp.json at your project root.")
print("For custom MCP locations, use mcp.json in a folder configured in mcp-locations or JUNIE_MCP_LOCATIONS.")
print("Manual standalone IDE setup: open Settings > Tools > Junie > MCP Settings and use Add to open the config.")
print("Manual AI Assistant setup: add a STDIO server under Model Context Protocol (MCP) and enable Pass custom MCP servers under Agents.")
print("In an existing file, merge only the epic entry into mcpServers and review any existing epic entry first.")
print(json.dumps({"mcpServers": {"epic": server}}, indent=2))
PYTHON
      ;;
    skip) echo 'Client setup skipped.' ;;
  esac
done
echo 'Run this installer again to update Epic or choose another client.'
