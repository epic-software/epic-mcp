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
$releaseRsa = $null
$foreignRsa = $null
try {
  function Assert-Failure([string]$Expected, [scriptblock]$Action) {
    $caught = $false
    try { & $Action }
    catch {
      $caught = $true
      if ($_.Exception.Message -notmatch $Expected) { throw }
    }
    if (-not $caught) { throw "Expected failure: $Expected" }
  }

  function Assert-WindowsRuntimeOffer {
    # Exercise the standalone Windows installer function without launching a real package manager.
    $path = Join-Path $repository 'scripts/install.ps1'
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$null, [ref]$null)
    $offer = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Confirm-SharedRuntime' }, $true)
    . ([scriptblock]::Create($offer.Extent.Text))

    Set-Content (Join-Path $root 'ASP.NET-CORE-RUNTIME') '11.0'
    $interactive = $true
    $runtimeRoot = $null
    $calls = [Collections.Generic.List[string]]::new()
    function Get-Command {
      param($Name, $CommandType, $ErrorAction)
      if ($Name -ne 'winget') { throw "Unexpected command: $Name" }
      @{ Source = { $calls.Add($args -join ' ') } }
    }
    function Read-Host {
      if ($reply -eq 'blocked') { throw [System.Management.Automation.PSInvalidOperationException]::new() }
      return $reply
    }
    function Get-SharedRuntimeStatus {
      $calls.Add('probe')
      if ($ready -and $calls.Count -gt 1) { return @{ ExitCode = 0 } }
      return @{ ExitCode = -2147450730 }
    }

    $manual = 'x64 [.]NET Runtime 11 and x64 ASP[.]NET Core Runtime 11'
    foreach ($reply in 'n', 'blocked') {
      $calls.Clear()
      Assert-Failure $manual { Confirm-SharedRuntime $root }
      if (($calls -join ',') -ne 'probe') { throw 'WinGet ran without consent.' }
    }
    $reply = 'y'
    $expected = @('probe',
      'install --id Microsoft.DotNet.Runtime.11 --exact --architecture x64 --source winget',
      'install --id Microsoft.DotNet.AspNetCore.11 --exact --architecture x64 --source winget',
      'probe')
    foreach ($ready in $false, $true) {
      $calls.Clear()
      if ($ready) { Confirm-SharedRuntime $root }
      else { Assert-Failure $manual { Confirm-SharedRuntime $root } }
      if (($calls -join ',') -cne ($expected -join ',')) { throw "Unexpected WinGet sequence: $calls" }
    }
  }
  Assert-WindowsRuntimeOffer

  function Publish-UnsupportedHost {
    $destination = $args[$args.IndexOf('-o') + 1]
    $config = '{"runtimeOptions":{"frameworks":[{"name":"Microsoft.AspNetCore.App","version":"12.0.0"}]}}'
    Set-Content -LiteralPath (Join-Path $destination 'Epic.Mcp.Host.runtimeconfig.json') -Value $config
    Set-Variable -Name LASTEXITCODE -Scope 1 -Value 0
  }
  $publisher = Join-Path $repository 'scripts/build/Publish-Epic.ps1'
  $unsupported = Join-Path $root 'unsupported'
  Assert-Failure 'Unsupported runtime requirement: 12[.]0' {
    & $publisher -Dotnet Publish-UnsupportedHost -Runtime linux-x64 -Output ([IO.Path]::GetRelativePath($repository, $unsupported))
  }
  if (Test-Path -LiteralPath (Join-Path $unsupported 'ASP.NET-CORE-RUNTIME')) { throw 'Publish wrote an unsupported runtime marker.' }

  if (-not $PackageRoot) {
    $PackageRoot = Join-Path $root 'package'
    $runtime = if ($IsWindows) { 'win-x64' } elseif ($IsLinux) { 'linux-x64' } else { 'osx-arm64' }
    & $publisher -Output ([IO.Path]::GetRelativePath($repository, $PackageRoot)) -Runtime $runtime
    $marker = Get-Content -LiteralPath (Join-Path $PackageRoot 'ASP.NET-CORE-RUNTIME') -Raw
    if ($marker.Trim() -cne '11.0') { throw 'Expected a shared ASP.NET Core Runtime 11.0 package.' }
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
    ManifestVersion = ''; ManifestSchema = 1; ManifestHash = ''; MissingAsset = ''; ForeignSignature = $false
    TruncateSignature = $false; ManifestBytes = $null; AssetRequests = [Collections.Generic.List[string]]::new() }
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
  $fixtureState.UserPath = '%USERPROFILE%\other'
  $fixtureRegistry = [pscustomobject]@{ State = $fixtureState }
  $fixtureRegistry | Add-Member ScriptMethod GetValue { $this.State.UserPath }
  $fixtureRegistry | Add-Member ScriptMethod GetValueKind { 'ExpandString' }
  function Get-Item {
    [CmdletBinding()]
    param($LiteralPath, [switch]$Force)
    if ($LiteralPath -eq 'HKCU:\Environment') { return $fixtureRegistry }
    Microsoft.PowerShell.Management\Get-Item @PSBoundParameters
  }
  function Set-ItemProperty {
    param($LiteralPath, $Name, $Value, $Type)
    if ($LiteralPath -ne 'HKCU:\Environment' -or $Name -ne 'Path' -or $Type -ne 'ExpandString') { throw 'Unexpected registry write.' }
    $fixtureState.UserPath = $Value
  }
  $releaseRsa = [Security.Cryptography.RSA]::Create(3072)
  $foreignRsa = [Security.Cryptography.RSA]::Create(3072)
  $oldRsa = [Security.Cryptography.RSA]::Create(3072)
  try {
    $pins = foreach ($rsa in $oldRsa, $releaseRsa) {
      $key = $rsa.ExportParameters($false)
      "  @{ Modulus = '$([Convert]::ToBase64String($key.Modulus))'; Exponent = '$([Convert]::ToBase64String($key.Exponent))' }"
    }
  }
  finally { $oldRsa.Dispose() }
  $rolloutInstaller = Join-Path $repository 'scripts/install.ps1'
  $installer = Join-Path $root 'install.ps1'
  $source = [IO.File]::ReadAllText($rolloutInstaller)
  $source = $source -creplace '(?m)^\$manifestPolicy = ''(?:rollout|required)''', '$manifestPolicy = ''required'''
  $source = $source -creplace '(?ms)(^  # BEGIN EPIC RELEASE KEYS\r?\n).*?(^  # END EPIC RELEASE KEYS)', ('$1' + ($pins -join "`r`n") + "`r`n" + '$2')
  [IO.File]::WriteAllText($installer, $source)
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
    param($Uri, $OutFile, [switch]$UseBasicParsing)
    $fixtureState.Downloads++
    $name = $Uri.Split('/')[-1]
    $tag = $Uri.Split('/')[-2]
    $fixtureState.AssetRequests.Add($name)
    if ($name -eq $fixtureState.MissingAsset) {
      $response = [Net.Http.HttpResponseMessage]::new([Net.HttpStatusCode]::NotFound)
      throw [Microsoft.PowerShell.Commands.HttpResponseException]::new('Fixture asset is missing.', $response)
    }
    if ($name -eq 'epic-release.json') {
      $manifestTag = if ($fixtureState.ManifestVersion) { $fixtureState.ManifestVersion } else { $tag }
      $digest = if ($fixtureState.ManifestHash) { $fixtureState.ManifestHash } else { $fixtureState.Hash.ToLowerInvariant() }
      $json = @{ schema = $fixtureState.ManifestSchema; version = $manifestTag; commit = ('a' * 40)
        assets = @{ 'epic-win-x64.zip' = $digest } } | ConvertTo-Json -Compress
      $fixtureState.ManifestBytes = [Text.Encoding]::UTF8.GetBytes($json)
      [IO.File]::WriteAllBytes($OutFile, $fixtureState.ManifestBytes)
    }
    elseif ($name -eq 'epic-release.json.sig') {
      $rsa = if ($fixtureState.ForeignSignature) { $foreignRsa } else { $releaseRsa }
      $signature = $rsa.SignData([byte[]]$fixtureState.ManifestBytes, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
      if ($fixtureState.TruncateSignature) { $signature = $signature[0..99] }
      [IO.File]::WriteAllBytes($OutFile, $signature)
    }
    elseif ($Uri.EndsWith('.sha256')) {
      # The rollout installer still reads the checksums of immutable historical releases.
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
  function Move-Item {
    param($LiteralPath, $Destination)
    if ($fixtureState.FailActivation -and $LiteralPath.EndsWith('contents') -and $Destination -eq $installed) { throw 'Injected activation failure' }
    Microsoft.PowerShell.Management\Move-Item -LiteralPath $LiteralPath -Destination $Destination
  }
  function Assert-Preserved([string]$Hash, [string]$ExpectedRecord = $originalRecord) {
    if (-not [IO.File]::Exists($record) -or [IO.File]::ReadAllText($record) -cne $ExpectedRecord) {
      throw 'The installed database path was lost or changed after a failed update.'
    }
    if ((Get-FileHash -LiteralPath $env:EPIC_DATABASE -Algorithm SHA256).Hash -ne $Hash) { throw 'The active database changed after a failed update.' }
    if ((Get-Content -LiteralPath (Join-Path $installed 'marker') -Raw).Trim() -ne 'previous') { throw 'The previous binaries were lost.' }
    if (Test-Path -LiteralPath (Join-Path $env:LOCALAPPDATA 'EpicMcp/.install-lock')) { throw 'Installer leaked its lock.' }
  }
  function Assert-ManifestRefusal([string]$Expected, [string]$Hash, [string]$Tag, [string[]]$Requests) {
    $fixtureState.AssetRequests.Clear()
    $before = $fixtureState.Verified.Count
    Assert-Failure $Expected { & $installer -Version $Tag }
    Assert-Preserved $Hash
    if (($fixtureState.AssetRequests -join ',') -cne ($Requests -join ',') -or $fixtureState.Verified.Count -ne $before) {
      throw 'Manifest refusal reached an unverified asset or Authenticode inspection.'
    }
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
    $runtimeRoot = if (Test-Path (Join-Path $installed 'ASP.NET-CORE-RUNTIME')) {
      if ($env:DOTNET_ROOT_X64) { $env:DOTNET_ROOT_X64 } else { $env:DOTNET_ROOT }
    }
    $runtimeOption = if ($runtimeRoot) { " --env 'DOTNET_ROOT_X64=$($runtimeRoot.Replace("'", "''"))'" }
    $expected = "codex mcp add epic --env 'EPIC_DATABASE=$databaseArgument' --env 'MCP_MODULES=$modules'$runtimeOption -- '$hostArgument'"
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
    $expectedArguments = @('mcp', 'add', '--scope', 'user', '--transport', 'stdio', 'epic', '--env', "EPIC_DATABASE=$env:EPIC_DATABASE", '--env', "MCP_MODULES=$modules")
    if ($runtimeRoot) { $expectedArguments += '--env', "DOTNET_ROOT_X64=$runtimeRoot" }
    $expectedArguments += '--', $hostPath
    if (($registration -join "`n") -cne ($expectedArguments -join "`n")) { throw 'Claude Code registration arguments changed.' }

    $junie = (& $installer -Client junie 6>&1 | ForEach-Object ToString) -join "`n"
    $repeatedJunie = (& $installer -Client junie 6>&1 | ForEach-Object ToString) -join "`n"
    if ($junie -cne $repeatedJunie -or $junie -notmatch 'Already installed' -or $junie -match 'Register with Codex') { throw 'Junie selection did not print stable setup on an unchanged install.' }
    $jsonStart = $junie.IndexOf('{')
    if ($jsonStart -lt 0) { throw 'Expected Junie JSON.' }
    $config = $junie.Substring($jsonStart, $junie.LastIndexOf('}') - $jsonStart + 1) | ConvertFrom-Json
    $epic = $config.mcpServers.epic
    if ($epic.env.DOTNET_ROOT_X64 -cne $runtimeRoot) { throw 'Junie runtime does not match the installer.' }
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
      $choice = '2, 1,1,3'
      $multiple = (& $installer 6>&1 | ForEach-Object ToString) -join "`n"
      if ([regex]::Matches($multiple, 'Codex already has an epic entry').Count -ne 1 -or
          [regex]::Matches($multiple, 'Registered Epic with Claude Code').Count -ne 1 -or
          $multiple -notmatch 'Manual standalone IDE setup') {
        throw 'Multiple client setup did not continue after a client succeeded, or repeated a selection.'
      }
      $choice = '2'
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
  $fixtureState.ManifestVersion = 'v0.0.1-beta.3'
  $firstInstall = (& $installer 6>&1 | ForEach-Object ToString) -join "`n"
  if ($firstInstall -notmatch 'Verified release manifest: v0\.0\.1') { throw 'Stable install did not verify its promoted manifest.' }
  $fixtureState.ManifestVersion = ''
  if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne $fixtureState.Version) { throw 'Selected the wrong release.' }
  if (-not (Test-Path -LiteralPath $env:EPIC_DATABASE -PathType Leaf)) { throw 'Fresh install did not prepare its database.' }
  $bin = Join-Path $env:LOCALAPPDATA 'EpicMcp/bin'
  $expectedPath = '%USERPROFILE%\other;' + $bin
  if ($fixtureState.UserPath -cne $expectedPath -or -not (Test-Path -LiteralPath (Join-Path $bin 'epic.cmd') -PathType Leaf)) {
    throw 'Fresh install did not expose the Epic command through its user PATH.'
  }
  $record = Join-Path $installed 'DATABASE'
  $originalRecord = [IO.File]::ReadAllText($record)
  $signingTargets = @(& (Join-Path $repository 'scripts/release/Get-EpicPackageFiles.ps1') -PackageRoot $PackageRoot |
    Where-Object IsSigningTarget | Select-Object -ExpandProperty RelativePath)
  if (-not $signingTargets.Count -or (($fixtureState.Verified | Sort-Object) -join "`n") -cne (($signingTargets | Sort-Object) -join "`n")) {
    throw 'The installer did not check the signature of exactly the files the release pipeline signs.'
  }
  $previousPath = $env:PATH
  try {
    Set-Content -LiteralPath (Join-Path $root 'epic.cmd') -Value '@exit /b 1' -Encoding ascii
    $env:PATH = "$root;$previousPath"
    $command = Join-Path $bin 'epic.cmd'
    $launcher = [IO.File]::ReadAllText($command)
    [IO.File]::WriteAllText($command, "@echo off`r`nrem Epic MCP managed launcher`r`nexit /b 1`r`n")
    & $installer -Client skip
    if ([IO.File]::ReadAllText($command) -cne $launcher) { throw 'The managed Epic launcher was not refreshed.' }
    $previous = $launcher -replace 'setlocal DisableDelayedExpansion\r\nset "DOTNET_ROOT_X64=.*"\r\n', ''
    $legacy = $previous.Replace("rem Epic MCP managed launcher`r`n", "").Replace(' --epic-cli', '')
    [IO.File]::WriteAllText($command, $legacy)
    $message = (& $installer -Client skip 6>&1 | ForEach-Object ToString) -join "`n"
    if ([IO.File]::ReadAllText($command) -cne $launcher) { throw 'The previous Epic launcher was not updated.' }
    $escaped = (Join-Path $bin 'epic.cmd').Replace("'", "''")
    if (-not $message.Contains("Use & '$escaped' dashboard.")) { throw 'The fallback command did not escape the launcher path.' }
  }
  finally { $env:PATH = $previousPath }
  $beforeNoOp = $fixtureState.Downloads
  $previousRuntime = $env:DOTNET_ROOT_X64
  try {
    if (Test-Path -LiteralPath (Join-Path $installed 'ASP.NET-CORE-RUNTIME')) {
      $env:DOTNET_ROOT_X64 = Split-Path (Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
    }
    Assert-ClientSetup
    if ($env:DOTNET_ROOT_X64 -and (Test-Path -LiteralPath (Join-Path $installed 'ASP.NET-CORE-RUNTIME'))) {
      $setting = 'set "DOTNET_ROOT_X64=' + $env:DOTNET_ROOT_X64.Replace('%', '%%') + '"'
      if (-not [IO.File]::ReadAllText($command).Contains($setting)) { throw 'Launcher missed the selected runtime.' }
    }
  }
  finally { $env:DOTNET_ROOT_X64 = $previousRuntime }
  if ($fixtureState.UserPath -cne $expectedPath) { throw 'Repeat installation changed the user PATH.' }
  Assert-ClientPathPrecedence
  if ($fixtureState.Downloads -ne $beforeNoOp) { throw 'An unchanged version was downloaded again.' }
  $alternate = Join-Path $root 'alternate.db'
  Set-Content -LiteralPath $alternate -Value 'not a database'
  Assert-Failure 'Database copy failed' { & $installer -Database $alternate }
  Set-Content -LiteralPath (Join-Path $installed 'marker') -Value 'previous'
  $dashboard = Join-Path $PSScriptRoot 'installed-dashboard.mjs'
  & node $dashboard seed $env:EPIC_DATABASE
  if ($LASTEXITCODE) { throw 'Could not seed the installed workspace selection.' }
  $databaseHash = (Get-FileHash -LiteralPath $env:EPIC_DATABASE -Algorithm SHA256).Hash
  $fixtureState.Version = 'v0.0.2'
  if (Test-Path -LiteralPath (Join-Path $PackageRoot 'ASP.NET-CORE-RUNTIME')) {
    $originalRuntime = $env:DOTNET_ROOT_X64
    $unavailableRuntime = New-Item -ItemType Directory -Path (Join-Path $root 'unavailable-runtime')
    $databaseLock = [IO.File]::Open($env:EPIC_DATABASE, 'Open', 'Read', 'None')
    try {
      $env:DOTNET_ROOT_X64 = $unavailableRuntime.FullName
      Assert-Failure 'Update or clear DOTNET_ROOT_X64=.*Install both the x64 [.]NET Runtime 11 and x64 ASP[.]NET Core Runtime 11' { & $installer }
    }
    finally {
      $env:DOTNET_ROOT_X64 = $originalRuntime
      $databaseLock.Dispose()
    }
    Assert-Preserved $databaseHash
  }
  if ([IO.File]::ReadAllText($rolloutInstaller) -cmatch '(?m)^\$manifestPolicy = ''rollout''') {
    $validHash = $fixtureState.Hash
    $fixtureState.Hash = '0' * 64
    Assert-Failure 'Checksum verification failed' { & $rolloutInstaller }
    Assert-Preserved $databaseHash
    $fixtureState.Hash = $validHash
  }
  $pair = @('epic-release.json', 'epic-release.json.sig')
  $fixtureState.ForeignSignature = $true
  Assert-ManifestRefusal 'not signed by the Epic release key' $databaseHash 'v0.0.2' $pair
  $fixtureState.ForeignSignature = $false
  $fixtureState.TruncateSignature = $true
  Assert-ManifestRefusal 'not signed by the Epic release key' $databaseHash 'v0.0.2' $pair
  $fixtureState.TruncateSignature = $false
  $fixtureState.ManifestVersion = 'v1.0.0-beta.3'
  Assert-ManifestRefusal 'belongs to v1\.0\.0-beta\.3, not v9\.0\.0-beta\.1' $databaseHash 'v9.0.0-beta.1' $pair
  Assert-ManifestRefusal 'belongs to v1\.0\.0-beta\.3, not v0\.0\.2' $databaseHash 'v0.0.2' $pair
  $fixtureState.ManifestVersion = ''
  $fixtureState.ManifestSchema = 2
  Assert-ManifestRefusal 'Unsupported signed release manifest schema' $databaseHash 'v0.0.2' $pair
  $fixtureState.ManifestSchema = 1
  $fixtureState.ManifestHash = 'incorrect'
  Assert-ManifestRefusal 'no valid SHA-256' $databaseHash 'v0.0.2' $pair
  $fixtureState.MissingAsset = 'epic-release.json'
  Assert-ManifestRefusal 'carries no signed manifest' $databaseHash 'main-45-1' @('epic-release.json')
  $fixtureState.MissingAsset = 'epic-release.json.sig'
  Assert-ManifestRefusal 'carries no signed manifest' $databaseHash 'v0.0.2' $pair
  $fixtureState.MissingAsset = ''
  $validHash = $fixtureState.Hash
  $fixtureState.ManifestHash = $validHash.ToLowerInvariant()
  $fixtureState.Bundle = Join-Path $root 'modified.zip'
  Copy-Item -LiteralPath $bundle -Destination $fixtureState.Bundle
  $stream = [IO.File]::Open($fixtureState.Bundle, 'Append')
  try { $stream.WriteByte(0) }
  finally { $stream.Dispose() }
  $fixtureState.Hash = (Get-FileHash -LiteralPath $fixtureState.Bundle -Algorithm SHA256).Hash
  Assert-ManifestRefusal 'differs from the signed manifest' $databaseHash 'v0.0.2' ($pair + 'epic-win-x64.zip')
  $fixtureState.ManifestHash = ''
  $fixtureState.Bundle = $bundle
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

  $customDatabase = $env:EPIC_DATABASE
  $env:EPIC_DATABASE = $null
  Remove-Item -LiteralPath $record
  Assert-Failure '-Database' { & $installer }
  $missing = Join-Path $root 'missing.db'
  foreach ($invalid in '', 'relative.db', "$customDatabase`nextra", $missing) {
    [IO.File]::WriteAllText($record, $invalid)
    Assert-Failure '-Database' { & $installer }
  }
  if (Test-Path -LiteralPath $missing) { throw 'Update recreated the missing database.' }
  $env:EPIC_DATABASE = $customDatabase
  Assert-Preserved $databaseHash -ExpectedRecord $missing
  [IO.File]::WriteAllText($record, $originalRecord)

  $env:EPIC_DATABASE = $null
  $updated = (& $installer 6>&1 | ForEach-Object ToString) -join "`n"
  if (-not $updated.Contains("EPIC_DATABASE=" + $customDatabase.Replace("'", "''"))) { throw 'Update changed the registration command.' }
  if ([IO.File]::ReadAllText($record).Trim() -cne $customDatabase) { throw 'Update changed the recorded database.' }
  if (Test-Path -LiteralPath (Join-Path $env:LOCALAPPDATA 'Epic/epic.db')) { throw 'Update created the default database.' }
  & node $dashboard launch $customDatabase $bin
  if ($LASTEXITCODE) { throw 'Installed dashboard failed.' }
  $env:EPIC_DATABASE = $customDatabase
  if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne 'v0.0.2') { throw 'Update did not activate.' }
  $backups = @(Get-ChildItem -LiteralPath (Split-Path $env:EPIC_DATABASE -Parent) -Filter 'epic.db.previous-*')
  if ($backups.Count -ne 1 -or (Get-FileHash -LiteralPath $backups[0].FullName -Algorithm SHA256).Hash -ne $databaseHash) { throw 'Update did not retain the previous database.' }
  Assert-Failure 'mutually exclusive' { & $installer -Beta -Version 'v0.0.1' }

  $localData = $env:LOCALAPPDATA
  $env:LOCALAPPDATA = Join-Path $root 'fresh'
  $env:EPIC_DATABASE = $null
  & $installer
  if (-not (Test-Path -LiteralPath (Join-Path $env:LOCALAPPDATA 'Epic/epic.db') -PathType Leaf)) { throw 'Fresh install missed the default database.' }
  $env:LOCALAPPDATA = $localData
  $env:EPIC_DATABASE = $customDatabase
  $override = Join-Path $root 'override.db'
  [IO.File]::WriteAllText($record, '')
  & $installer -Database $override
  if ([IO.File]::ReadAllText($record).Trim() -cne $override) { throw 'The database argument did not override the environment.' }
  & $installer -Beta
  if ([IO.File]::ReadAllText($record).Trim() -cne $customDatabase) { throw 'EPIC_DATABASE did not override the recorded path.' }
  if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne 'v0.0.3-beta.101') { throw 'Beta did not select the highest published beta across pages.' }
  if ($source -cnotmatch '(?m)^\$manifestPolicy = ''required''') { throw 'The verification fixture did not enable enforcement.' }
  if ([IO.File]::ReadAllText($rolloutInstaller) -cmatch '(?m)^\$manifestPolicy = ''rollout''') {
    & $rolloutInstaller -Version 'main-45-1'
    if ((Get-Content -LiteralPath (Join-Path $installed 'VERSION') -Raw).Trim() -ne 'main-45-1') { throw 'The rollout installer rejected a historical tag.' }
  }
  & (Join-Path $PSScriptRoot 'Test-Development.ps1') -PackageRoot $PackageRoot
  Write-Host 'Passed PowerShell installer: signed manifests, release selection, client setup, Authenticode, bundle and database validation, rollback, update and retained backup.'
}
finally {
  if ($releaseRsa) { $releaseRsa.Dispose() }
  if ($foreignRsa) { $foreignRsa.Dispose() }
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
