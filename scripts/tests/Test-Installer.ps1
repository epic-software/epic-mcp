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
$originalCodexHome = $env:CODEX_HOME
$originalClaudeConfig = $env:CLAUDE_CONFIG_DIR
$originalJunieHome = $env:JUNIE_HOME
$originalCI = $env:CI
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
  $env:CI = 'true'
  $bundle = Join-Path $root 'bundle.zip'
  Compress-Archive -Path (Join-Path $PackageRoot '*') -DestinationPath $bundle
  $fixtureState = @{ Bundle = $bundle; Hash = ''; Version = ''; Downloads = 0; FailActivation = $false
    Unsigned = ''; Untimestamped = ''; OtherPublisher = ''; Verified = [Collections.Generic.List[string]]::new()
    VerifyProvenance = $false; FailProvenance = $false; InvalidTagCommit = $false }
  $fixtureState.Hash = (Get-FileHash -LiteralPath $bundle -Algorithm SHA256).Hash
  $fixtureState.Version = 'v0.0.1'
  $fixtureState.Downloads = 0
  $fixtureState.FailActivation = $false
  $env:LOCALAPPDATA = Join-Path $root 'local data''s $directory'
  $env:EPIC_DATABASE = Join-Path $root 'database''s $directory/epic.db'
  $env:CODEX_HOME = Join-Path $root '.codex'
  $env:CLAUDE_CONFIG_DIR = $root
  $env:JUNIE_HOME = Join-Path $root '.junie'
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
    if ($Uri.EndsWith('.sha256')) {
      # Releases now hold the sha256sum line (#101); older ones, like the main-* tags, hold a bare hash.
      $hash = $fixtureState.Hash.ToLowerInvariant()
      $line = if ($Uri -match '/download/main-') { $hash } else { "$hash  $([IO.Path]::GetFileNameWithoutExtension($Uri))`n" }
      [IO.File]::WriteAllText($OutFile, $line)
    }
    else { Copy-Item -LiteralPath $fixtureState.Bundle -Destination $OutFile }
  }
  # Fixture packages are built here and are not signed. This stands in for the Windows signature check, like the
  # download stand-ins above. Only a caller that defines the function before the installer starts can do that.
  # It signs as the publisher the installer names, read from the installer the way the signing job reads it.
  $expectedPublisher = [regex]::Match((Get-Content -LiteralPath $installer -Raw), "\`$publisher = '([^']+)'").Groups[1].Value
  if (-not $expectedPublisher) { throw 'The installer names no publisher.' }
  function Get-AuthenticodeSignature {
    param($LiteralPath)
    $path = ($LiteralPath -split '[\\/]\.install-[0-9a-f]{32}[\\/]contents[\\/]', 2)[1].Replace('\', '/')
    $fixtureState.Verified.Add($path)
    $name = Split-Path $path -Leaf
    $signed = $name -ne $fixtureState.Unsigned
    $subject = if ($name -eq $fixtureState.OtherPublisher) { 'CN=Another Publisher' } else { $expectedPublisher }
    [pscustomobject]@{
      Status = if ($signed) { 'Valid' } else { 'NotSigned' }
      SignerCertificate = if ($signed) { [pscustomobject]@{ Subject = $subject } }
      TimeStamperCertificate = if ($signed -and $name -ne $fixtureState.Untimestamped) { [pscustomobject]@{ Subject = 'CN=Fixture Timestamp' } }
    }
  }
  function gh {
    $origin = 'epic-software/epic-mcp'
    $sourceCommit = 'a' * 40
    if (-not $fixtureState.VerifyProvenance) { throw 'An ordinary install must not call gh.' }
    $global:LASTEXITCODE = 0
    if ($args[0] -eq 'api') {
      $expected = @('api', '--hostname', 'github.com', "repos/$origin/commits/tags/$($fixtureState.Version)", '--jq', '.sha')
      if (($args -join '|') -cne ($expected -join '|')) { throw 'The installer did not resolve the selected release tag.' }
      if ($fixtureState.InvalidTagCommit) { return 'not-a-commit' }
      return $sourceCommit
    }
    $expected = @('attestation', 'verify', $args[2], '--repo', $origin,
      '--signer-workflow', "$origin/.github/workflows/beta-release.yml",
      '--source-ref', 'refs/heads/main', '--source-digest', $sourceCommit, '--deny-self-hosted-runners')
    if (($args -join '|') -cne ($expected -join '|') -or $env:GH_HOST -cne 'github.com') { throw 'Unexpected provenance policy.' }
    if ((Get-FileHash -LiteralPath $args[2] -Algorithm SHA256).Hash -ne $fixtureState.Hash) { throw 'The installer did not verify the downloaded archive.' }
    if ($fixtureState.FailProvenance) { $global:LASTEXITCODE = 1 }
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
  function Assert-ClientSetup {
    function codex { throw 'Unexpected Codex invocation' }
    function claude { throw 'Unexpected Claude Code invocation' }
    function junie { throw 'Unexpected Junie invocation' }
    $existingServers = '{"mcpServers":{"epic":{"command":"old-epic"},"other":{"command":"keep-me"}}}'
    $configs = @{
      (Join-Path $env:CLAUDE_CONFIG_DIR '.claude.json') = $existingServers
      (Join-Path $env:JUNIE_HOME 'mcp/mcp.json') = $existingServers
      (Join-Path $env:CODEX_HOME 'config.toml') = "[mcp_servers.other]`ncommand = 'keep-me'"
    }
    foreach ($config in $configs.Keys) {
      [void][IO.Directory]::CreateDirectory((Split-Path $config -Parent))
      [IO.File]::WriteAllText($config, $configs[$config])
    }

    $hostPath = Join-Path $installed 'Epic.Mcp.Host.exe'
    $modules = 'reviews,index,workspace-catalog'
    $codex = (& $installer 6>&1 | ForEach-Object ToString) -join "`n"
    $databaseArgument = $env:EPIC_DATABASE.Replace("'", "''")
    $hostArgument = $hostPath.Replace("'", "''")
    $expected = "codex mcp add epic --env 'EPIC_DATABASE=$databaseArgument' --env 'MCP_MODULES=$modules' -- '$hostArgument'"
    if (-not $codex.Contains($expected)) { throw 'The default Codex command changed.' }
    $explicitCodex = (& $installer -Client codex 6>&1 | ForEach-Object ToString) -join "`n"
    if ($codex -cne $explicitCodex) { throw 'Explicit Codex selection differed from the default.' }
    Assert-Failure 'ValidateSet|does not belong' { & $installer -Client unknown }
    $downloaded = (& { Invoke-Expression ([IO.File]::ReadAllText($installer)) } 6>&1 | ForEach-Object ToString) -join "`n"
    if ($downloaded -notmatch 'codex mcp add epic') { throw 'Downloaded script did not reach the noninteractive client setup.' }
    $skipped = (& $installer -Client skip 6>&1 | ForEach-Object ToString) -join "`n"
    if ($skipped -notmatch 'Client setup skipped' -or $skipped -match 'mcp add') { throw 'Skip printed client registration.' }

    $claude = (& $installer -Client claude 6>&1 | ForEach-Object ToString) -join "`n"
    $repeatedClaude = (& $installer -Client claude 6>&1 | ForEach-Object ToString) -join "`n"
    if ($claude -cne $repeatedClaude -or $claude -notmatch 'Already installed' -or $claude -match 'Register with Codex') { throw 'Claude Code selection did not print stable setup on an unchanged install.' }
    $command = ($claude -split "`n") -cmatch '^claude mcp add '
    if ($command.Count -ne 1) { throw 'Expected one copy-ready Claude Code command.' }
    $captureArguments = $command -replace '^claude ', 'node -p ''JSON.stringify(process.argv.slice(1))'' -- '
    $registration = & ([scriptblock]::Create($captureArguments)) | ConvertFrom-Json
    $expectedArguments = @('mcp', 'add', '--scope', 'user', '--transport', 'stdio', 'epic', '--env', "EPIC_DATABASE=$env:EPIC_DATABASE", '--env', "MCP_MODULES=$modules", '--', $hostPath)
    if (($registration -join "`n") -cne ($expectedArguments -join "`n")) { throw 'Claude Code registration arguments changed.' }

    $junie = (& $installer -Client junie 6>&1 | ForEach-Object ToString) -join "`n"
    $repeatedJunie = (& $installer -Client junie 6>&1 | ForEach-Object ToString) -join "`n"
    if ($junie -cne $repeatedJunie -or $junie -notmatch 'Already installed' -or $junie -match 'Register with Codex') { throw 'Junie selection did not print stable setup on an unchanged install.' }
    $jsonStart = $junie.IndexOf('{')
    if ($jsonStart -lt 0) { throw 'Expected Junie JSON.' }
    $config = $junie.Substring($jsonStart, $junie.LastIndexOf('}') - $jsonStart + 1) | ConvertFrom-Json
    $epic = $config.mcpServers.epic
    if ($epic.command -cne $hostPath -or $null -eq $epic.args -or $epic.args.Count -ne 0 -or
        $epic.env.EPIC_DATABASE -cne $env:EPIC_DATABASE -or $epic.env.MCP_MODULES -cne $modules) { throw 'Junie JSON does not match the installed host.' }
    foreach ($config in $configs.Keys) {
      if ([IO.File]::ReadAllText($config) -cne $configs[$config]) { throw "Installer edited client config: $config" }
    }
  }
  function Assert-ClientPathPrecedence {
    if (-not $IsWindows -or $Host.Name -ne 'ConsoleHost' -or [Console]::IsInputRedirected -or [Console]::IsOutputRedirected) { return }

    $first = Join-Path $root 'first client bin'
    $second = Join-Path $root 'second client bin'
    [void][IO.Directory]::CreateDirectory($first)
    [void][IO.Directory]::CreateDirectory($second)
    foreach ($cli in 'codex.cmd', 'claude.cmd') {
      Set-Content -LiteralPath (Join-Path $first $cli) -Value '@exit /b 0' -Encoding ascii
      Set-Content -LiteralPath (Join-Path $second $cli) -Value '@exit /b 87' -Encoding ascii
    }

    function Read-Host { $choice }
    $previousPath = $env:PATH
    $previousCI = $env:CI
    try {
      $env:PATH = "$first;$second;$previousPath"
      $env:CI = $null
      $choice = '1'
      $codex = (& $installer 6>&1 | ForEach-Object ToString) -join "`n"
      if ($codex -notmatch 'Codex already has an epic entry') { throw 'Codex did not use the first application on PATH.' }
      $choice = '2'
      $claude = (& $installer 6>&1 | ForEach-Object ToString) -join "`n"
      if ($claude -notmatch 'Registered Epic with Claude Code') { throw 'Claude Code did not use the first application on PATH.' }
      Set-Content -LiteralPath (Join-Path $first 'claude.cmd') -Value '@exit /b 87' -Encoding ascii
      $fallback = (& $installer 6>&1 | ForEach-Object ToString) -join "`n"
      if ($fallback -notmatch '(?m)^claude mcp add ') { throw 'Claude Code did not print manual setup after the first application failed.' }
    }
    finally {
      $env:PATH = $previousPath
      $env:CI = $previousCI
    }
  }
  Assert-Failure 'outside the EpicMcp installation directory' { & $installer -Database (Join-Path $installed 'epic.db') }
  & $installer
  if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne $fixtureState.Version) { throw 'Selected the wrong release.' }
  if (-not (Test-Path -LiteralPath $env:EPIC_DATABASE -PathType Leaf)) { throw 'Fresh install did not prepare its database.' }
  $signingTargets = @(& (Join-Path $repository 'scripts/release/Get-EpicPackageFiles.ps1') -PackageRoot $PackageRoot |
    Where-Object IsSigningTarget | Select-Object -ExpandProperty RelativePath)
  if (-not $signingTargets.Count -or (($fixtureState.Verified | Sort-Object) -join "`n") -cne (($signingTargets | Sort-Object) -join "`n")) {
    throw 'The installer did not check the signature of exactly the files the release pipeline signs.'
  }
  $beforeNoOp = $fixtureState.Downloads
  Assert-ClientSetup
  Assert-ClientPathPrecedence
  if ($fixtureState.Downloads -ne $beforeNoOp) { throw 'An unchanged version was downloaded again.' }
  $alternate = Join-Path $root 'alternate.db'
  Set-Content -LiteralPath $alternate -Value 'not a database'
  Assert-Failure 'Database copy failed' { & $installer -Database $alternate }
  Set-Content -LiteralPath (Join-Path $installed 'marker') -Value 'previous'
  $databaseHash = (Get-FileHash -LiteralPath $env:EPIC_DATABASE -Algorithm SHA256).Hash
  $fixtureState.Version = 'v0.0.2'
  $fixtureState.VerifyProvenance = $true
  $fixtureState.InvalidTagCommit = $true
  Assert-Failure 'Could not resolve' { & $installer -VerifyAttestation -Client skip }
  Assert-Preserved $databaseHash
  $fixtureState.InvalidTagCommit = $false
  $fixtureState.FailProvenance = $true
  Assert-Failure 'Build provenance verification failed' { & $installer -VerifyAttestation -Client skip }
  Assert-Preserved $databaseHash
  $fixtureState.FailProvenance = $false
  $fixtureState.VerifyProvenance = $false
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
  # The alternate database makes the packaged database tool fail, so a signature failure here shows the check ran first.
  $fixtureState.Unsigned = 'Epic.Database.Migrations.exe'
  Assert-Failure 'Signature verification failed: Epic\.Database\.Migrations\.exe .*NotSigned' { & $installer -Database $alternate }
  Assert-Failure 'Signature verification failed' { & $installer }
  Assert-Preserved $databaseHash
  $fixtureState.Unsigned = ''
  $fixtureState.Untimestamped = 'Epic.Mcp.Host.exe'
  Assert-Failure 'Signature verification failed: Epic\.Mcp\.Host\.exe has a signature without a timestamp' { & $installer }
  Assert-Preserved $databaseHash
  $fixtureState.Untimestamped = ''
  $fixtureState.OtherPublisher = 'Epic.Modules.Reviews.dll'
  Assert-Failure 'Signature verification failed: Epic\.Modules\.Reviews\.dll is signed by another publisher \(CN=Another Publisher\)' { & $installer }
  Assert-Preserved $databaseHash
  $fixtureState.OtherPublisher = ''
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
  $fixtureState.VerifyProvenance = $true
  & $installer -VerifyAttestation -Client skip
  $updatedHash = (Get-FileHash -LiteralPath $env:EPIC_DATABASE -Algorithm SHA256).Hash
  & $installer -VerifyAttestation -Client skip
  $fixtureState.FailProvenance = $true
  Assert-Failure 'Build provenance verification failed' { & $installer -VerifyAttestation -Client skip }
  if ((Get-FileHash -LiteralPath $env:EPIC_DATABASE -Algorithm SHA256).Hash -ne $updatedHash) { throw 'A repeat verification changed the installed database.' }
  $fixtureState.FailProvenance = $false
  $fixtureState.VerifyProvenance = $false
  if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne 'v0.0.2') { throw 'Update did not activate.' }
  $backups = @(Get-ChildItem -LiteralPath (Split-Path $env:EPIC_DATABASE -Parent) -Filter 'epic.db.previous-*')
  if ($backups.Count -ne 1 -or (Get-FileHash -LiteralPath $backups[0].FullName -Algorithm SHA256).Hash -ne $databaseHash) { throw 'Update did not retain the previous database.' }
  Assert-Failure 'mutually exclusive' { & $installer -Beta -Version 'v0.0.1' }
  & $installer -Beta
  if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne 'v0.0.3-beta.101') { throw 'Beta did not select the highest published beta across pages.' }
  & $installer -Version 'main-45-1'
  if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne 'main-45-1') { throw 'An exact legacy tag could not be installed.' }
  & (Join-Path $PSScriptRoot 'Test-Development.ps1') -PackageRoot $PackageRoot
  Write-Host 'Passed PowerShell installer: release selection, setup, client registration output and config preservation, no-op, checksum, incomplete package, signature check, activation rollback, locked binaries, install lock, corrupt database, update and retained backup.'
}
finally {
  $env:CI = $originalCI
  $env:LOCALAPPDATA = $originalLocalAppData
  $env:EPIC_DATABASE = $originalDatabase
  $env:CODEX_HOME = $originalCodexHome
  $env:CLAUDE_CONFIG_DIR = $originalClaudeConfig
  $env:JUNIE_HOME = $originalJunieHome
  $resolved = [IO.Path]::GetFullPath($root)
  if (-not $resolved.StartsWith([IO.Path]::GetFullPath($allowedRoot) + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Installer test cleanup escaped its root.' }
  Remove-Item -LiteralPath $resolved -Recurse -Force
}
