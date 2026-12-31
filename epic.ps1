#Requires -Version 7.0
<#
.SYNOPSIS
Provides one command surface for source builds, setup, updates and checks.
#>
[CmdletBinding()]
param(
  [Parameter(Position = 0)][ValidateSet('help', 'doctor', 'setup', 'update', 'publish', 'test', 'database', 'backup', 'workspace', 'index', 'designer')][string]$Command = 'help',
  [string]$Database = $env:EPIC_DATABASE,
  [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9_-]*$')][string]$Name = 'epic',
  [string]$Build,
  [string]$Output = 'artifacts/epic',
  [string]$Runtime,
  [switch]$SelfContained,
  [switch]$Register,
  [ValidateSet('all', 'scripts', 'dotnet', 'integration', 'web', 'browser')][string]$Suite = 'dotnet',
  [ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug'
)
$ErrorActionPreference = 'Stop'
$repository = $PSScriptRoot
function Invoke-Checked([string]$File, [string[]]$Arguments) {
  & $File @Arguments
  if ($LASTEXITCODE) { throw "$File failed with exit code $LASTEXITCODE." }
}
function Resolve-Database {
  if (-not $Database) { $Database = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Epic/epic.db' }
  if (-not [IO.Path]::IsPathFullyQualified($Database)) { throw 'Database must be an absolute path.' }
  [IO.Path]::GetFullPath($Database)
}
function Resolve-Host {
  if ($Build) { $directory = [IO.Path]::GetFullPath($Build, $repository) }
  else {
    $pointer = Join-Path $repository "artifacts/dev-tools/$Name/current.txt"
    if (-not (Test-Path -LiteralPath $pointer)) { throw 'Run ./epic.ps1 setup first, or pass -Build <publish-directory>.' }
    $directory = [IO.Path]::GetFullPath((Get-Content -LiteralPath $pointer -Raw).Trim(), $repository)
  }
  $hostDll = Join-Path $directory 'Epic.Mcp.Host.dll'
  if (-not (Test-Path -LiteralPath $hostDll -PathType Leaf)) { throw "Published host missing: $hostDll" }
  $hostDll
}
Push-Location $repository
try {
  switch ($Command) {
    'help' {
      Write-Host @'
Epic commands, run with pwsh /path/to/epic.ps1 <command> from any working directory:

  setup       Publish, prepare a database copy and verify stdio. Print client registration.
              Add -Register to register with Codex. Use -Database <absolute-path>.
  update      Verify and activate a source build for the Codex registration -Name epic.
              Stop Epic clients first. Use -Build <previous-directory> to select a build.
  publish     Publish to an empty -Output directory. Use -Runtime <RID> for a shared-runtime release package.
  test        Run the default .NET suite. Use -Suite integration for published-host checks.
              Select -Suite all|scripts|dotnet|integration|web|browser; tests accept -Configuration.
  database    Prepare -Database using the selected build. Stop clients and back up first.
  backup      Make an online SQLite backup of -Database. Use -Output <new-file>.
  workspace   Open Workspace in a browser using the selected build and -Database.
  index       Open Index in a browser using the selected build and -Database.
  designer    Open Designer in a browser using the selected build and -Database.
  doctor      Check source prerequisites against global.json and Node 24.

setup, database, backup, workspace, index and designer accept -Build <publish-directory>.
Release users run scripts/install.ps1 or scripts/install.sh again to update.
See scripts/README.md for workflow guarantees, prerequisites and recovery.
'@
    }
    'doctor' {
      $required = (Get-Content (Join-Path $repository 'global.json') -Raw | ConvertFrom-Json).sdk.version
      $installed = & dotnet --version
      if ($LASTEXITCODE) { throw "Install .NET SDK $required or a later feature band in the same major.minor version. 'dotnet --version' failed with exit code $LASTEXITCODE." }
      $requiredParts = $required.Split('.')
      $installedParts = $installed.Trim().Split('.')
      $sameMinor = $requiredParts.Length -ge 2 -and $installedParts.Length -ge 2 -and
        $installedParts[0] -eq $requiredParts[0] -and $installedParts[1] -eq $requiredParts[1] -and
        $installedParts.Length -ge 3 -and $requiredParts.Length -ge 3 -and
        [int]$installedParts[2] -ge [int]$requiredParts[2]
      if ($LASTEXITCODE -or -not $sameMinor) { throw "Install .NET SDK $required or a later feature band in the same major.minor version. Found: $installed" }
      $nodeVersion = & node --version
      if ($LASTEXITCODE -or [int]($nodeVersion.TrimStart('v').Split('.')[0]) -lt 24) { throw 'Install Node.js 24 or later.' }
      foreach ($tool in 'npm', 'git') { Get-Command $tool -ErrorAction Stop | Out-Null }
      Write-Host "Ready: .NET $installed, Node $nodeVersion, PowerShell $($PSVersionTable.PSVersion)."
    }
    'publish' {
      $options = @{ Output = $Output; SelfContained = $SelfContained }
      if ($Runtime) { $options.Runtime = $Runtime }
      if ($PSBoundParameters.ContainsKey('Configuration')) { $options.Configuration = $Configuration }
      & (Join-Path $repository 'scripts/build/Publish-Epic.ps1') @options
    }
    { $_ -in 'setup', 'update' } {
      if ($Register -and $Command -ne 'setup') { throw '-Register applies to setup.' }
      & (Join-Path $repository 'scripts/dev/Update-EpicMcp.ps1') -Setup:($Command -eq 'setup') -Register:$Register -Name $Name -Database $Database -Build $Build
    }
    { $_ -in 'database', 'backup' } {
      $maintenance = Join-Path (Split-Path (Resolve-Host) -Parent) 'Epic.Database.Migrations.dll'
      $path = Resolve-Database
      if ($Command -eq 'database') { Invoke-Checked dotnet @($maintenance, 'prepare', $path) }
      else {
        if (-not $PSBoundParameters.ContainsKey('Output')) { throw 'Pass -Output <new-backup-file>.' }
        Invoke-Checked dotnet @($maintenance, 'copy', $path, [IO.Path]::GetFullPath($Output, $repository))
      }
    }
    { $_ -in 'workspace', 'index', 'designer' } {
      $hostDll = Resolve-Host
      $oldDatabase = $env:EPIC_DATABASE
      try {
        $env:EPIC_DATABASE = Resolve-Database
        & (Join-Path $repository 'scripts/build/Restore-WebDependencies.ps1')
        $launch = @("src/web-app/start-workspace.mjs", $hostDll, $Command.ToLowerInvariant())
        Invoke-Checked node $launch
      }
      finally { $env:EPIC_DATABASE = $oldDatabase }
    }
    'test' {
      if ($Suite -in 'all', 'dotnet') {
        $inventory = Get-Content -LiteralPath 'scripts/tests/test-inventory.json' -Raw | ConvertFrom-Json -AsHashtable
        $resultRoot = Join-Path $repository ('artifacts/test-results/' + [Guid]::NewGuid().ToString('N'))
        $minimum = ($inventory.dotnet.Values | Measure-Object -Sum).Sum
        Invoke-Checked dotnet @('test', '--solution', 'Epic.slnx', '-c', $Configuration, '--minimum-expected-tests', [string]$minimum,
          '--report-trx', '--results-directory', $resultRoot, '--results-directory-layout', 'per-module')
        & (Join-Path $repository 'scripts/tests/Assert-TestInventory.ps1') -ResultsDirectory $resultRoot -ModuleMinimums $inventory.dotnet -ProviderMinimums $inventory.providerCases
      }
      if ($Suite -in 'all', 'integration') {
        & (Join-Path $repository 'scripts/tests/Test-Integration.ps1') -Configuration $Configuration
      }
      if ($Suite -in 'all', 'web', 'browser') {
        & (Join-Path $repository 'scripts/build/Restore-WebDependencies.ps1')
        if ($Suite -eq 'browser') { Invoke-Checked npm @('run', 'build', '--workspaces', '--if-present') }
        else { Invoke-Checked npm @('run', 'check:web') }
      }
      if ($Suite -in 'all', 'browser') {
        Invoke-Checked npm @('exec', '--workspace', 'epic-app', '--', 'playwright', 'install', 'chromium')
        Invoke-Checked npm @('run', 'test:browser', '--workspace', 'epic-app')
      }
      if ($Suite -in 'all', 'scripts') { & (Join-Path $repository 'scripts/tests/Test-Installer.ps1') }
    }
  }
}
finally { Pop-Location }
