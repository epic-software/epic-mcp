#Requires -Version 7.0
[CmdletBinding()]
param(
  [switch]$Setup,
  [switch]$Register,
  [ValidatePattern('^[a-zA-Z0-9][a-zA-Z0-9_-]*$')][string]$Name = 'epic',
  [string]$Database = $env:EPIC_DATABASE,
  [string]$Build
)
$ErrorActionPreference = 'Stop'
$repository = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$artifacts = Join-Path $repository 'artifacts'
$pointer = Join-Path $artifacts "dev-tools/$Name/current.txt"
$launcher = Join-Path $PSScriptRoot 'Trace-WorkspaceMcp.mjs'
$node = (Get-Command node -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$dotnet = (Get-Command dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
if ($Setup) {
  if (-not $Database) { $Database = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Epic/epic.db' }
  $profile = [pscustomobject]@{ enabled = $true; transport = [pscustomobject]@{
    type = 'stdio'; command = $node; args = @($launcher, $dotnet, "--current=$Name")
    env = @{ EPIC_DATABASE = $Database; MCP_MODULES = 'reviews,index,workspace-catalog,domain-driven-design' }
  } }
}
else {
  $registration = & codex mcp get $Name --json
  if ($LASTEXITCODE) { throw "Could not read the $Name registration. Run ./epic.ps1 setup -Name $Name first." }
  $profile = $registration | ConvertFrom-Json
  $transport = $profile.transport
  $launchArguments = @($transport.args)
  if ($launchArguments.Count -eq 4 -and $launchArguments[1] -eq $launcher) { $launchArguments = @($launchArguments | Select-Object -Skip 1) }
  if (-not $profile.enabled -or $transport.type -ne 'stdio' -or $launchArguments.Count -ne 3 -or
      $launchArguments[0] -ne $launcher -or $launchArguments[2] -ne "--current=$Name") {
    throw "Expected the Epic development launcher. Run ./epic.ps1 setup -Name $Name and use its registration command."
  }
  $transport.args = $launchArguments
  $dotnet = $launchArguments[1]
  $Database = $transport.env.EPIC_DATABASE
}
if (-not $Database -or -not [IO.Path]::IsPathFullyQualified($Database)) { throw 'EPIC_DATABASE must be an absolute path.' }
if (-not $Setup -and -not (Test-Path -LiteralPath $Database -PathType Leaf)) { throw "Registered database missing: $Database" }
if ($Register) { $codex = (Get-Command codex -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source }
$publish = -not $Build
if ($publish) { $Build = 'artifacts/dev-tools/' + [Guid]::NewGuid().ToString('N') }
$destination = [IO.Path]::GetFullPath($Build, $repository)
if (-not $destination.StartsWith($artifacts + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'The Epic build must be under artifacts.' }
$relative = [IO.Path]::GetRelativePath($repository, $destination).Replace('\', '/')
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($pointer))
try { $guard = [IO.File]::Open("$pointer.lock", 'OpenOrCreate', 'ReadWrite', 'None') }
catch { throw 'Another local setup or update is active. Retry when it finishes.' }
$databaseStage = Join-Path ([IO.Path]::GetDirectoryName($Database)) ('.epic-update-' + [Guid]::NewGuid().ToString('N'))
$candidate = Join-Path $databaseStage 'epic.db'
$databaseBackup = $Database + '.previous-' + [Guid]::NewGuid().ToString('N')
$pending = "$pointer.$([Guid]::NewGuid().ToString('N'))"
$previousPointer = "$pending.previous"
Push-Location $repository
try {
  if ($publish) { & (Join-Path $repository 'scripts/build/Publish-Epic.ps1') -Dotnet $dotnet -Output $relative }
  $hostDll = Join-Path $destination 'Epic.Mcp.Host.dll'
  $maintenance = Join-Path $destination 'Epic.Database.Migrations.dll'
  if (-not (Test-Path -LiteralPath $hostDll) -or -not (Test-Path -LiteralPath $maintenance)) { throw "Incomplete publish directory: $destination" }
  Write-Host 'Preparing and checking the candidate. Stop Epic clients before activation.'
  [void][IO.Directory]::CreateDirectory($databaseStage)
  if (Test-Path -LiteralPath $Database -PathType Leaf) {
    & $dotnet $maintenance copy $Database $candidate
    if ($LASTEXITCODE) { throw 'Database copy failed. The active build was kept.' }
  }
  & $dotnet $maintenance prepare $candidate
  if ($LASTEXITCODE) { throw 'Database preparation failed. The active build was kept.' }
  $profile.transport.env.EPIC_DATABASE = $candidate
  $verificationRegistration = $profile | ConvertTo-Json -Depth 100 -Compress
  $verificationRegistration | & $profile.transport.command (Join-Path $PSScriptRoot 'Test-EpicMcp.mjs') $hostDll
  if ($LASTEXITCODE) { throw 'Epic stdio verification failed. The active build and database were kept.' }
  # Close any WAL state left by the verification host before moving the main file.
  & $dotnet $maintenance prepare $candidate
  if ($LASTEXITCODE) { throw 'Candidate database finalization failed. The active build was kept.' }
  if ((Test-Path -LiteralPath "$Database-wal") -or (Test-Path -LiteralPath "$Database-shm")) { throw 'Stop Epic clients before updating. The active database still has SQLite sidecar files.' }
  $databaseMoved = $false
  $newDatabaseMoved = $false
  try {
    if (Test-Path -LiteralPath $Database) { Move-Item -LiteralPath $Database -Destination $databaseBackup; $databaseMoved = $true }
    Move-Item -LiteralPath $candidate -Destination $Database
    $newDatabaseMoved = $true
    [IO.File]::WriteAllText($pending, $relative + "`r`n")
    if ([IO.File]::Exists($pointer)) { [IO.File]::Replace($pending, $pointer, $previousPointer) }
    else { [IO.File]::Move($pending, $pointer) }
  }
  catch {
    $activationError = $_
    try {
      if ($newDatabaseMoved) { Remove-Item -LiteralPath $Database -Force }
      if ($databaseMoved) { Move-Item -LiteralPath $databaseBackup -Destination $Database }
    }
    catch { Write-Warning "Recover the previous database from $databaseBackup. $($_.Exception.Message)" }
    throw $activationError
  }
  if ([IO.File]::Exists($previousPointer)) { Write-Host "Previous build $([IO.File]::ReadAllText($previousPointer).Trim())" }
  if ($databaseMoved) { Write-Host "Previous database $databaseBackup" }
  Write-Host "Active build $relative"
  if ($Setup) {
    if ($Register) {
      & $codex mcp add $Name --env "EPIC_DATABASE=$Database" --env MCP_MODULES=reviews,index,workspace-catalog,domain-driven-design -- $node $launcher $dotnet "--current=$Name"
      if ($LASTEXITCODE) { throw 'Build is ready, but Codex registration failed. Retry setup with -Build and -Register.' }
    }
    else {
      Write-Host "Register with Codex: codex mcp add $Name --env `"EPIC_DATABASE=$Database`" --env MCP_MODULES=reviews,index,workspace-catalog,domain-driven-design -- `"$node`" `"$launcher`" `"$dotnet`" --current=$Name"
    }
  }
  Write-Host "Reconnect $Name in your MCP client to load this build."
}
finally {
  Pop-Location
  [IO.File]::Delete($pending)
  [IO.File]::Delete($previousPointer)
  $resolved = [IO.Path]::GetFullPath($databaseStage)
  $parent = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($Database)) + [IO.Path]::DirectorySeparatorChar
  try {
    if (-not $resolved.StartsWith($parent, [StringComparison]::OrdinalIgnoreCase)) { throw 'Database cleanup escaped its directory.' }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
  }
  finally { $guard.Dispose() }
}
