#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$PackageRoot)
$ErrorActionPreference = 'Stop'
$repository = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$allowed = Join-Path $repository 'artifacts/scripts-tests'
$root = Join-Path $allowed ([Guid]::NewGuid().ToString('N'))
$name = 'test-' + [Guid]::NewGuid().ToString('N')
$pointerDirectory = Join-Path $repository "artifacts/dev-tools/$name"
$pointer = Join-Path $pointerDirectory 'current.txt'
$database = Join-Path $root 'epic.db'
$entry = Join-Path $repository 'epic.ps1'
$build = (Resolve-Path -LiteralPath $PackageRoot).Path
$profile = @{ enabled = $true; transport = @{
  type = 'stdio'; command = (Get-Command node -CommandType Application | Select-Object -First 1).Source
  args = @((Join-Path $repository 'scripts/dev/Trace-WorkspaceMcp.mjs'), (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source, "--current=$name")
  env = @{ EPIC_DATABASE = $database; MCP_MODULES = 'reviews,index,workspace-catalog' }
} }
function codex {
  if ($args[0] -ne 'mcp' -or $args[1] -ne 'get' -or $args[2] -ne $name) { throw 'Unexpected registration mutation in a development test.' }
  $global:LASTEXITCODE = 0
  $profile | ConvertTo-Json -Depth 100 -Compress
}
function Assert-Failure([string]$Expected, [scriptblock]$Action) {
  $caught = $false
  try { & $Action }
  catch {
    $caught = $true
    if ($_.Exception.Message -notmatch $Expected) { throw }
  }
  if (-not $caught) { throw "Expected failure: $Expected" }
}
try {
  & node --test (Join-Path $PSScriptRoot 'epic-mcp-verification.test.mjs')
  if ($LASTEXITCODE) { throw 'Epic MCP verifier tests failed.' }
  Push-Location ([IO.Path]::GetTempPath())
  try {
    & $entry help
    & $entry doctor
    & $entry setup -Name $name -Database $database -Build $build
  }
  finally { Pop-Location }
  if (-not (Test-Path -LiteralPath $database) -or -not (Test-Path -LiteralPath $pointer)) { throw 'Setup did not prepare both database and pointer.' }
  $before = (Get-FileHash -LiteralPath $database -Algorithm SHA256).Hash
  $selection = Get-Content -LiteralPath $pointer -Raw
  $profile.transport.env.MCP_MODULES = ''
  Assert-Failure 'stdio verification failed' { & $entry update -Name $name -Build $build }
  if ((Get-FileHash -LiteralPath $database -Algorithm SHA256).Hash -ne $before -or (Get-Content -LiteralPath $pointer -Raw) -ne $selection) { throw 'Failed verification changed the selected build or database.' }
  $profile.transport.env.MCP_MODULES = 'reviews,index,workspace-catalog,designer'
  if ($IsWindows) {
    $held = [IO.File]::Open($pointer, 'Open', 'Read', 'Read')
    try { Assert-Failure 'used by another process|access|permission' { & $entry update -Name $name -Build $build } }
    finally { $held.Dispose() }
    if ((Get-FileHash -LiteralPath $database -Algorithm SHA256).Hash -ne $before) { throw 'Failed pointer activation did not restore the database.' }
  }
  & $entry update -Name $name -Build $build
  $backups = @(Get-ChildItem -LiteralPath $root -Filter 'epic.db.previous-*')
  if ($backups.Count -ne 1 -or (Get-FileHash -LiteralPath $backups[0].FullName -Algorithm SHA256).Hash -ne $before) { throw 'Source update did not keep the previous database.' }
  $profile.transport.env.MCP_MODULES = 'designer'
  & $entry update -Name $name -Build $build
  & $entry backup -Build $build -Database $database -Output (Join-Path $root 'online-backup.db')
  if (-not (Test-Path -LiteralPath (Join-Path $root 'online-backup.db'))) { throw 'Backup command did not write its output.' }
  Write-Host 'Passed source setup, named selection, failed stdio preservation, activation recovery, update and online backup.'
}
finally {
  foreach ($target in @($root, $pointerDirectory)) {
    $resolved = [IO.Path]::GetFullPath($target)
    $artifacts = [IO.Path]::GetFullPath((Join-Path $repository 'artifacts')) + [IO.Path]::DirectorySeparatorChar
    if (-not $resolved.StartsWith($artifacts, [StringComparison]::OrdinalIgnoreCase)) { throw 'Development test cleanup escaped artifacts.' }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
  }
}
