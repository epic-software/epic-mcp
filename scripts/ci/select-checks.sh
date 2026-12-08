#!/usr/bin/env bash
# Read NUL-delimited paths from git diff --no-renames (both sides of moves).
set -euo pipefail

all_suites=(dotnet integration web smoke linux_installer windows_installer signing policy)
declare -A enabled

enable() {
  local check
  for check in "$@"; do
    enabled[$check]=true
  done
}

select_path() {
  local path=$1
  # Installers exercise a published host. Invalidate an existing installer
  # pass when its package changes, even on a PR that also edits the host.
  case "$path" in
    src/web-app/tests/*|src/web-app/playwright*) ;;
    src/*|\
    Directory.*.props|\
    global.json|\
    .editorconfig|\
    scripts/build/*|\
    package*.json) enable installer_package ;;
  esac

  case "$path" in
    scripts/install.ps1) enable windows_installer signing ;;
    scripts/install.sh) enable linux_installer signing ;;
    scripts/tests/install-posix.test.mjs) enable linux_installer ;;
    scripts/tests/Test-Installer.ps1|\
    scripts/tests/Test-Development.ps1|\
    scripts/dev/*|\
    scripts/tests/epic-mcp-verification.test.mjs)
      enable linux_installer windows_installer ;;

    scripts/release/Get-EpicPackageFiles.ps1) enable windows_installer ;;
    docs/macos-package.md|\
    scripts/tests/release-keys.test.mjs|\
    scripts/tests/check-sandbox-signer.test.mjs|\
    scripts/release/*sign*.sh|\
    scripts/release/release-manifest.sh|\
    .github/workflows/release-signing-preflight.yml)
      enable signing ;;
    scripts/release/*|.github/workflows/*-release.yml|.github/workflows/conventional-commits.yml)
      enable policy ;;

    docs/*|scripts/README.md|tests/README.md|\
    README.md|CONTRIBUTING.md|COMMONS_CLAUSE.md|ONBOARDING.md|SECURITY.md|LICENSE|\
    .github/ISSUE_TEMPLATE/*|.github/pull_request_template.md|.github/workflows/macos-package.yml)
      ;; # No checks in this workflow consume these files.

    tests/Fixtures/Epic.CompositionHost/Epic.CompositionHost.csproj) enable dotnet integration ;;
    scripts/tests/Test-Integration.ps1|\
    tests/Epic.Process.Tests/*|\
    tests/Fixtures/Epic.CompositionHost/*)
      enable integration ;;
    tests/Payloads/*|tests/Epic.ContractTests/Requirements/*) enable web dotnet integration ;;
    tests/Epic.ContractTests/*|\
    tests/Epic.UnitTests/*|\
    tests/Fixtures/*|\
    tests/TestProject.props) enable dotnet integration ;;
    tests/*) enable dotnet ;;

    src/web-app/tests/browser/published-index.smoke.ts|\
    src/web-app/playwright.published.config.ts) enable web smoke ;;
    scripts/browser/*) enable web integration smoke ;;
    src/web-app/tests/*|\
    src/web-app/playwright*|\
    scripts/tests/web-*|\
    biome.json|\
    .oxlintrc.json|\
    knip.json)
      enable web ;;

    scripts/build/Publish-Epic.ps1) enable integration smoke linux_installer windows_installer ;;
    src/web-*/*|package*.json|scripts/build/*)
      # Published hosts embed the frontend. The solution also builds the host.
      enable web dotnet integration smoke ;;
    # Both installers publish a self-contained host and exercise database migration.
    src/Epic.Mcp.Host/Epic.Mcp.Host.csproj|\
    src/Epic.Infra.Sqlite/EpicDatabase.cs|\
    src/Epic.Database.Migrations/*) enable dotnet integration smoke linux_installer windows_installer ;;
    src/*|Directory.*.props|global.json|.editorconfig) enable dotnet integration smoke ;;
    Epic.slnx) enable dotnet integration ;;
    *) enable "${all_suites[@]}" ;; # CI itself and unclassified inputs get full coverage.
  esac
}

if [[ ${1:-} == --release ]]; then
  enable "${all_suites[@]}"
  # Release packaging runs Test-Installer against each actual release package.
  unset 'enabled[linux_installer]' 'enabled[windows_installer]'
else
  while IFS= read -r -d '' path; do
    select_path "$path"
  done
fi

for check in "${all_suites[@]}" installer_package; do
  echo "$check=${enabled[$check]:-false}"
done
