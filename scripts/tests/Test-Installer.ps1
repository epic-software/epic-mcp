#Requires -Version 7.0
[CmdletBinding()]
param([string]$PackageRoot)
$ErrorActionPreference = 'Stop'
$repository = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$allowedRoot = Join-Path $repository 'artifacts/scripts-tests'
$root = Join-Path $allowedRoot ([Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($root)
$originalLocalAppData = $env:LOCALAPPDATA
$originalDatabase = $env:EPIC_DATABASE
try {
  if (-not $PackageRoot) {
    $PackageRoot = Join-Path $root 'package'
    $runtime = if ($IsWindows) { 'win-x64' } else { 'linux-x64' }
    & (Join-Path $repository 'scripts/build/Publish-Epic.ps1') -Output ([IO.Path]::GetRelativePath($repository, $PackageRoot)) -Runtime $runtime -SelfContained
  }
  $PackageRoot = (Resolve-Path -LiteralPath $PackageRoot).Path
  if (-not $IsWindows) {
    & node (Join-Path $PSScriptRoot 'install-posix.test.mjs') $PackageRoot
    if ($LASTEXITCODE) { throw 'POSIX installer tests failed.' }
    & (Join-Path $PSScriptRoot 'Test-Development.ps1') -PackageRoot $PackageRoot
    return
  }
  $bundle = Join-Path $root 'bundle.zip'
  Compress-Archive -Path (Join-Path $PackageRoot '*') -DestinationPath $bundle
  $fixtureState = @{ Bundle = $bundle; Hash = ''; Version = ''; Downloads = 0; FailActivation = $false }
  $fixtureState.Hash = (Get-FileHash -LiteralPath $bundle -Algorithm SHA256).Hash
  $fixtureState.Version = 'v0.0.1'
  $fixtureState.Downloads = 0
  $fixtureState.FailActivation = $false
  $env:LOCALAPPDATA = Join-Path $root 'local data'
  $env:EPIC_DATABASE = Join-Path $root 'database/epic.db'
  $installed = Join-Path $env:LOCALAPPDATA 'EpicMcp/current'
  $installer = Join-Path $repository 'scripts/install.ps1'
  function Invoke-RestMethod {
    param($Uri)
    if ($Uri.EndsWith('/latest')) { return [pscustomobject]@{ draft = $false; prerelease = $false; tag_name = $fixtureState.Version } }
    if ($Uri.EndsWith('page=1')) {
      return ,@(1..100 | ForEach-Object { [pscustomobject]@{ draft = $false; prerelease = $true; tag_name = "v0.0.3-beta.$_" } })
    }
    return ,@(
      [pscustomobject]@{ draft = $false; prerelease = $true; tag_name = 'v0.0.3-beta.101' },
      [pscustomobject]@{ draft = $false; prerelease = $true; tag_name = 'main-101-1' },
      [pscustomobject]@{ draft = $true; prerelease = $true; tag_name = 'v0.0.9-beta.100' },
      [pscustomobject]@{ draft = $false; prerelease = $false; tag_name = 'v0.0.8-beta.100' }
    )
  }
  function Invoke-WebRequest {
    param($Uri, $OutFile)
    $fixtureState.Downloads++
    if ($Uri.EndsWith('.sha256')) { Set-Content -LiteralPath $OutFile -Value $fixtureState.Hash }
    else { Copy-Item -LiteralPath $fixtureState.Bundle -Destination $OutFile }
  }
  function Move-Item {
    param($LiteralPath, $Destination)
    if ($fixtureState.FailActivation -and $LiteralPath.EndsWith('contents') -and $Destination -eq $installed) { throw 'Injected activation failure' }
    Microsoft.PowerShell.Management\Move-Item -LiteralPath $LiteralPath -Destination $Destination
  }
  function Assert-Preserved([string]$Hash) {
    if ((Get-FileHash -LiteralPath $env:EPIC_DATABASE -Algorithm SHA256).Hash -ne $Hash) { throw 'The active database changed after a failed update.' }
    if ((Get-Content -LiteralPath (Join-Path $installed 'marker') -Raw).Trim() -ne 'previous') { throw 'The previous binaries were lost.' }
    if (Test-Path -LiteralPath (Join-Path $env:LOCALAPPDATA 'EpicMcp/.install-lock')) { throw 'Installer leaked its lock.' }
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
  Assert-Failure 'outside the EpicMcp installation directory' { & $installer -Database (Join-Path $installed 'epic.db') }
  & $installer
  if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne $fixtureState.Version) { throw 'Selected the wrong release.' }
  if (-not (Test-Path -LiteralPath $env:EPIC_DATABASE -PathType Leaf)) { throw 'Fresh install did not prepare its database.' }
  $beforeNoOp = $fixtureState.Downloads
  & $installer
  if ($fixtureState.Downloads -ne $beforeNoOp) { throw 'An unchanged version was downloaded again.' }
  $alternate = Join-Path $root 'alternate.db'
  Set-Content -LiteralPath $alternate -Value 'not a database'
  Assert-Failure 'Database copy failed' { & $installer -Database $alternate }
  Set-Content -LiteralPath (Join-Path $installed 'marker') -Value 'previous'
  $databaseHash = (Get-FileHash -LiteralPath $env:EPIC_DATABASE -Algorithm SHA256).Hash
  $fixtureState.Version = 'v0.0.2'
  $validHash = $fixtureState.Hash
  $fixtureState.Hash = 'incorrect'
  Assert-Failure 'Checksum verification failed' { & $installer }
  Assert-Preserved $databaseHash
  $fixtureState.Hash = $validHash
  $incomplete = Join-Path $root 'incomplete'
  [void][IO.Directory]::CreateDirectory($incomplete)
  Copy-Item -Path (Join-Path $PackageRoot '*') -Destination $incomplete -Recurse
  Remove-Item -LiteralPath (Join-Path $incomplete 'Epic.Modules.Reviews.dll')
  $fixtureState.Bundle = Join-Path $root 'incomplete.zip'
  Compress-Archive -Path (Join-Path $incomplete '*') -DestinationPath $fixtureState.Bundle
  $fixtureState.Hash = (Get-FileHash -LiteralPath $fixtureState.Bundle -Algorithm SHA256).Hash
  Assert-Failure 'Invalid release bundle' { & $installer }
  Assert-Preserved $databaseHash
  $fixtureState.Bundle = $bundle
  $fixtureState.Hash = $validHash
  $fixtureState.FailActivation = $true
  Assert-Failure 'Activation failed' { & $installer }
  Assert-Preserved $databaseHash
  $fixtureState.FailActivation = $false
  $held = [IO.File]::Open((Join-Path $installed 'Epic.Mcp.Host.exe'), 'Open', 'Read', 'Read')
  try { Assert-Failure 'Activation failed' { & $installer } }
  finally { $held.Dispose() }
  Assert-Preserved $databaseHash
  $lock = Join-Path $env:LOCALAPPDATA 'EpicMcp/.install-lock'
  [void][IO.Directory]::CreateDirectory($lock)
  Assert-Failure 'Another installation is active' { & $installer }
  Remove-Item -LiteralPath $lock
  $corrupt = Join-Path $root 'corrupt.db'
  Set-Content -LiteralPath $corrupt -Value 'not a database'
  Assert-Failure 'Database copy failed' { & $installer -Database $corrupt }
  Assert-Preserved $databaseHash
  $future = Join-Path $root 'future.db'
  & (Join-Path $PackageRoot 'Epic.Database.Migrations.exe') copy $env:EPIC_DATABASE $future
  if ($LASTEXITCODE) { throw 'Could not prepare the unsupported-history fixture.' }
  & node -e 'const {DatabaseSync}=require("node:sqlite"); const db=new DatabaseSync(process.argv[1]); db.exec("INSERT INTO __EFMigrationsHistory VALUES (''99999999999999_Future'', ''11.0.0'')"); db.close();' $future
  if ($LASTEXITCODE) { throw 'Could not write the unsupported-history fixture.' }
  $futureHash = (Get-FileHash -LiteralPath $future -Algorithm SHA256).Hash
  Assert-Failure 'Database preparation failed' { & $installer -Database $future }
  if ((Get-FileHash -LiteralPath $future -Algorithm SHA256).Hash -ne $futureHash) { throw 'Failed migration changed the original database.' }
  Assert-Preserved $databaseHash
  & $installer
  if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne 'v0.0.2') { throw 'Update did not activate.' }
  $backups = @(Get-ChildItem -LiteralPath (Split-Path $env:EPIC_DATABASE -Parent) -Filter 'epic.db.previous-*')
  if ($backups.Count -ne 1 -or (Get-FileHash -LiteralPath $backups[0].FullName -Algorithm SHA256).Hash -ne $databaseHash) { throw 'Update did not retain the previous database.' }
  Assert-Failure 'mutually exclusive' { & $installer -Beta -Version 'v0.0.1' }
  & $installer -Beta
  if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne 'v0.0.3-beta.101') { throw 'Beta did not select the highest published beta across pages.' }
  & $installer -Version 'main-45-1'
  if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne 'main-45-1') { throw 'An exact legacy tag could not be installed.' }
  & (Join-Path $PSScriptRoot 'Test-Development.ps1') -PackageRoot $PackageRoot
  Write-Host 'Passed: pagination, fresh setup, no-op, checksum, incomplete package, activation rollback, locked binaries, install lock, corrupt database, update and retained backup.'
}
finally {
  $env:LOCALAPPDATA = $originalLocalAppData
  $env:EPIC_DATABASE = $originalDatabase
  $resolved = [IO.Path]::GetFullPath($root)
  if (-not $resolved.StartsWith([IO.Path]::GetFullPath($allowedRoot) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Installer test cleanup escaped its root.' }
  Remove-Item -LiteralPath $resolved -Recurse -Force
}
