[CmdletBinding()]
param(
  [string]$Version,
  [switch]$Beta,
  [string]$Database = $env:EPIC_DATABASE,
  [ValidateSet('', 'codex', 'claude', 'junie', 'skip', IgnoreCase = $false)]
  [string]$Client
)
$ErrorActionPreference = 'Stop'
$repo = 'https://github.com/epic-software/epic-mcp'
$api = 'https://api.github.com/repos/epic-software/epic-mcp/releases'
# Switch both installers to required only after the first signed beta becomes stable.
$manifestPolicy = 'rollout'
$releaseKeys = @(
  # BEGIN EPIC RELEASE KEYS
  # END EPIC RELEASE KEYS
)
if (-not [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::Windows)) { throw 'Use scripts/install.sh on Linux.' }
$arch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
if ($arch -ne 'X64') { throw "Unsupported Windows architecture: $arch" }
$base = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'EpicMcp'))
$current = Join-Path $base 'current'
$lock = Join-Path $base '.install-lock'
$stage = Join-Path $base ('.install-' + [Guid]::NewGuid().ToString('N'))
$backup = Join-Path $base ('.previous-' + [Guid]::NewGuid().ToString('N'))
$databaseStage = $null

function Remove-InstallDirectory([string]$Path, [string]$Parent) {
  $resolved = [IO.Path]::GetFullPath($Path)
  $allowed = [IO.Path]::GetFullPath($Parent).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
  if (-not $resolved.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase)) { throw 'Installer cleanup escaped its directory.' }
  if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}

function Get-ReleaseManifestHash([string]$ReleaseUrl, [string]$Tag, [string]$Asset) {
  $manifestPath = Join-Path $stage 'epic-release.json'
  $signaturePath = "$manifestPath.sig"
  foreach ($file in $manifestPath, $signaturePath) {
    $name = [IO.Path]::GetFileName($file)
    try { Invoke-WebRequest "$ReleaseUrl/$name" -OutFile $file -UseBasicParsing }
    catch {
      if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 404) {
        throw "Release $Tag carries no signed manifest. Earlier releases install with the installer from their own commit."
      }
      throw
    }
  }
  $bytes = [IO.File]::ReadAllBytes($manifestPath)
  $signature = [IO.File]::ReadAllBytes($signaturePath)
  $verified = $false
  foreach ($key in $releaseKeys) {
    $rsa = [Security.Cryptography.RSACng]::new()
    try {
      $parameters = [Security.Cryptography.RSAParameters]::new()
      $parameters.Modulus = [Convert]::FromBase64String($key.Modulus)
      $parameters.Exponent = [Convert]::FromBase64String($key.Exponent)
      $rsa.ImportParameters($parameters)
      if ($rsa.VerifyData($bytes, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)) {
        $verified = $true
        break
      }
    }
    finally { $rsa.Dispose() }
  }
  if (-not $verified) {
    throw "Signature verification failed: the release manifest of $Tag is not signed by the Epic release key. Nothing from the download was run."
  }

  try { $manifest = ConvertFrom-Json -InputObject ([Text.UTF8Encoding]::new($false, $true).GetString($bytes)) }
  catch { throw 'Invalid signed release manifest.' }
  $schema = $manifest.schema
  if ($manifest -isnot [pscustomobject] -or ($schema -isnot [int] -and $schema -isnot [long]) -or $schema -ne 1) {
    throw 'Unsupported signed release manifest schema.'
  }
  $manifestVersion = $manifest.version
  if ($manifestVersion -isnot [string]) { throw 'Invalid signed release manifest version.' }
  if ($manifestVersion -cne $Tag -and ($Tag -cnotmatch "\A$stableTag\z" -or $manifestVersion -cnotmatch "\A$([regex]::Escape($Tag))-beta\.[1-9][0-9]*\z")) {
    throw "The signed manifest belongs to $manifestVersion, not $Tag. Nothing from the download was run."
  }
  $entry = if ($manifest.assets -is [pscustomobject]) {
    $manifest.assets.PSObject.Properties | Where-Object Name -CEQ $Asset
  }
  if ($entry.Value -isnot [string] -or $entry.Value -cnotmatch '\A[a-f0-9]{64}\z') {
    throw "The signed manifest has no valid SHA-256 for $Asset."
  }
  return $entry.Value
}

function Get-SharedRuntimeStatus([string]$Probe) {
  # An installed dotnet on PATH is not necessarily the runtime this executable will use.
  $previousPreference = $ErrorActionPreference
  $previousGuiErrors = $env:DOTNET_DISABLE_GUI_ERRORS
  try {
    $ErrorActionPreference = 'Continue'
    $env:DOTNET_DISABLE_GUI_ERRORS = '1'
    $diagnostic = & $Probe --check-runtime 2>&1
    return @{ ExitCode = $LASTEXITCODE; Diagnostic = ($diagnostic -join [Environment]::NewLine) }
  }
  finally {
    $ErrorActionPreference = $previousPreference
    $env:DOTNET_DISABLE_GUI_ERRORS = $previousGuiErrors
  }
}

function Confirm-SharedRuntime([string]$PackageDirectory) {
  $marker = Join-Path $PackageDirectory 'ASP.NET-CORE-RUNTIME'
  if (-not (Test-Path -LiteralPath $marker -PathType Leaf)) { return }
  $requiredRuntime = (Get-Content -LiteralPath $marker -Raw).Trim()
  if ($requiredRuntime -cne '11.0') { throw "Unsupported runtime requirement: $requiredRuntime." }

  $probe = Join-Path $PackageDirectory 'Epic.Database.Migrations.exe'
  $status = Get-SharedRuntimeStatus $probe
  if ($status.ExitCode -eq 0) { return }
  # The .NET apphost returns these codes for a missing host library or shared framework.
  if ($status.ExitCode -notin @(-2147450749, -2147450730)) {
    throw "Epic could not start: $($status.Diagnostic)"
  }

  $manual = 'Install both the x64 .NET Runtime 11 and x64 ASP.NET Core Runtime 11 and run this installer again: https://dotnet.microsoft.com/download/dotnet/11.0'
  if ($runtimeRoot) {
    throw "Update or clear $runtimeOverride=$runtimeRoot before retrying. It can override the system runtime. If the runtime is still missing: $manual"
  }
  $winget = Get-Command winget -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
  if (-not $interactive -or -not $winget) {
    throw $manual
  }

  try { $answer = Read-Host 'Epic needs .NET Runtime 11 and ASP.NET Core Runtime 11 (x64). Install both with WinGet? [y/N]' }
  catch [System.Management.Automation.PSInvalidOperationException] { throw $manual }
  if ($answer -notmatch '^(y|yes)$') { throw $manual }
  # WinGet can return a nonzero exit code for an up-to-date package. Let the apphost check the pair.
  $PSNativeCommandUseErrorActionPreference = $false
  foreach ($package in 'Microsoft.DotNet.Runtime.11', 'Microsoft.DotNet.AspNetCore.11') {
    & $winget.Source install --id $package --exact --architecture x64 --source winget
  }
  if ((Get-SharedRuntimeStatus $probe).ExitCode -ne 0) { throw $manual }
}

function Invoke-InstallStep([string]$Activity, [scriptblock]$Action) {
  $ProgressPreference = if ($showProgress) { 'Continue' } else { 'SilentlyContinue' }
  if ($showProgress) { Write-Progress -Activity $Activity }
  try { & $Action }
  finally {
    if ($showProgress) { Write-Progress -Activity $Activity -Completed }
  }
}

function Send-UserEnvironmentChanged {
  if (-not ('Epic.EnvironmentChange' -as [type])) {
    Add-Type -Namespace Epic -Name EnvironmentChange -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern System.IntPtr SendMessageTimeout(System.IntPtr window, uint message, System.IntPtr wParam,
    string setting, uint flags, uint timeout, out System.IntPtr result);
'@
  }
  $result = [IntPtr]::Zero
  [void][Epic.EnvironmentChange]::SendMessageTimeout([IntPtr]0xffff, 0x001a, [IntPtr]::Zero, 'Environment', 2, 1000, [ref]$result)
}

function Install-EpicCommand {
  $bin = Join-Path $base 'bin'
  $command = Join-Path $bin 'epic.cmd'
  $launcher = @'
@echo off
rem Epic MCP managed launcher
if "%~1"=="" (
  echo Usage: epic dashboard
  exit /b 0
)
if not exist "%~dp0..\current\dashboard-host.js" (
  echo This installed Epic release does not include the dashboard. 1>&2
  exit /b 1
)
"%~dp0..\current\Epic.Mcp.Host.exe" --epic-cli %*
'@
  $launcher = ($launcher -replace '\r?\n', "`r`n") + "`r`n"
  $marker = "rem Epic MCP managed launcher`r`n"
  $legacy = $launcher.Replace($marker, "")
  if ($serverEnv.DOTNET_ROOT_X64) {
    $root = $serverEnv.DOTNET_ROOT_X64.Replace('%', '%%')
    $launcher = $launcher.Replace($marker, "$($marker)setlocal DisableDelayedExpansion`r`nset `"DOTNET_ROOT_X64=$root`"`r`n")
  }
  if ($bin.Contains(';')) { throw "The Epic bin path contains the Windows PATH separator: $bin" }
  $binItem = Get-Item -LiteralPath $bin -Force -ErrorAction SilentlyContinue
  if ($binItem -and ($binItem.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Epic command directory is a link: $bin" }
  [void][IO.Directory]::CreateDirectory($bin)
  $existingCommand = Get-Item -LiteralPath $command -Force -ErrorAction SilentlyContinue
  if ($existingCommand) {
    if ($existingCommand.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "An existing command is already at $command." }
    $existing = [IO.File]::ReadAllText($command)
    if (-not $existing.StartsWith("@echo off`r`nrem Epic MCP managed launcher`r`n", [StringComparison]::Ordinal) -and
        $existing -cne $legacy -and $existing -cne $legacy.Replace(' --epic-cli', '')) {
      throw "An existing command is already at $command."
    }
    if ($existing -cne $launcher) {
      $replacement = Join-Path $bin ([IO.Path]::GetRandomFileName())
      try {
        [IO.File]::WriteAllText($replacement, $launcher, [Text.Encoding]::ASCII)
        [IO.File]::Replace($replacement, $command, [NullString]::Value)
      }
      finally { [IO.File]::Delete($replacement) }
    }
  }
  else {
    $stream = [IO.File]::Open($command, [IO.FileMode]::CreateNew)
    try {
      $bytes = [Text.Encoding]::ASCII.GetBytes($launcher)
      $stream.Write($bytes, 0, $bytes.Length)
    }
    finally { $stream.Dispose() }
  }

  $environmentKey = 'HKCU:\Environment'
  $registry = Get-Item -LiteralPath $environmentKey -ErrorAction SilentlyContinue
  if (-not $registry) { $registry = New-Item -Path $environmentKey }
  try {
    $userPath = $registry.GetValue('Path', '', [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
    if (-not ($userPath -split ';' | Where-Object { [Environment]::ExpandEnvironmentVariables($_).TrimEnd('\') -eq $bin })) {
      $kind = if ($userPath) { $registry.GetValueKind('Path') } else { 'ExpandString' }
      $updatedPath = if (-not $userPath) { $bin } elseif ($userPath.EndsWith(';')) { $userPath + $bin } else { $userPath + ';' + $bin }
      Set-ItemProperty -LiteralPath $environmentKey -Name Path -Value $updatedPath -Type $kind
      if ($registry -is [Microsoft.Win32.RegistryKey]) {
        Send-UserEnvironmentChanged
      }
    }
  }
  finally { if ($registry -is [Microsoft.Win32.RegistryKey]) { $registry.Dispose() } }

  $resolved = Get-Command epic -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
  if ($resolved -and $resolved.Source -ne $command) {
    $quotedCommand = $command -replace "['\u2018\u2019]", '$0$0'
    Write-Host "An existing epic command already takes precedence. Use & '$quotedCommand' dashboard."
  }
  else {
    Write-Host "Open a new terminal and run epic dashboard. Installed command: $command"
  }
}

function Read-ClientChoices($Codex, $Claude, $Junie) {
  $codexStatus = if ($Codex) { 'CLI detected, register Epic' } else { 'CLI unavailable, show command' }
  $claudeStatus = if ($Claude) { 'CLI detected, register Epic' } else { 'CLI unavailable, show command' }
  $junieStatus = if ($Junie) { 'CLI detected, set up user config and show IDE setup' } else { 'CLI unavailable, show IDE setup' }
  Write-Host "`nChoose Epic MCP clients"
  Write-Host "  1) Codex ($codexStatus)"
  Write-Host "  2) Claude Code ($claudeStatus)"
  Write-Host "  3) JetBrains Junie ($junieStatus)"
  Write-Host '  4) Skip client setup'
  while ($true) {
    $choice = (Read-Host 'Select numbers separated by commas (e.g. 1,3; Enter skips)') -replace '[ \t]', ''
    if (-not $choice -or $choice -eq '4') { return 'skip' }
    if ($choice -notmatch '^[1-3](?:,[1-3])*$') {
      Write-Host 'Enter 1, 2, or 3 separated by commas, or 4 to skip.'
      continue
    }
    $numbers = $choice.Split(',')
    # Use menu order and process each selected client once.
    if ($numbers -contains '1') { 'codex' }
    if ($numbers -contains '2') { 'claude' }
    if ($numbers -contains '3') { 'junie' }
    return
  }
}

function Invoke-McpCommand([string]$Cli, [string[]]$CliArguments) {
  $ErrorActionPreference = 'Continue'
  $PSNativeCommandUseErrorActionPreference = $false
  # Native commands update the global status. Preserve the caller's status.
  $previousExitCode = $global:LASTEXITCODE
  try {
    $global:LASTEXITCODE = 1
    $output = @('' | & $Cli @CliArguments 2>&1)
    return @{ ExitCode = $global:LASTEXITCODE; Output = $output }
  }
  finally { $global:LASTEXITCODE = $previousExitCode }
}

function Add-JunieUserServer([string]$Json) {
  if ($env:JUNIE_HOME -or $env:JUNIE_CONFIG_LOCATION -or $env:JUNIE_MCP_LOCATIONS -or $env:JUNIE_MCP_DEFAULT_LOCATIONS -eq 'false' -or
      -not [IO.Path]::IsPathRooted($env:USERPROFILE)) { throw 'Junie uses custom config locations or the user profile is unavailable.' }

  $junieHome = Join-Path $env:USERPROFILE '.junie'
  $settingsPath = Join-Path $junieHome 'config.json'
  $directory = Join-Path $junieHome 'mcp'
  $configPath = Join-Path $directory 'mcp.json'
  foreach ($path in $junieHome, $settingsPath, $directory, $configPath) {
    $item = Get-Item -LiteralPath $path -Force -ErrorAction SilentlyContinue
    if ($item -and ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Junie config paths cannot be links.' }
  }

  if (Test-Path -LiteralPath $settingsPath) {
    $settingsJson = [IO.File]::ReadAllText($settingsPath, [Text.UTF8Encoding]::new($false, $true))
    if (-not $settingsJson.TrimStart().StartsWith('{')) { throw 'Junie config.json must be a JSON object.' }
    $settings = ConvertFrom-Json -InputObject $settingsJson
    if ($settings.'mcp-default-locations' -eq $false -or $settings.'mcp-locations') {
      throw 'Junie config.json disables default MCP locations or lists custom folders.'
    }
  }

  $original = $null
  if ([IO.File]::Exists($configPath)) {
    $original = [IO.File]::ReadAllText($configPath, [Text.UTF8Encoding]::new($false, $true))
    if ($original -ceq $Json) {
      Write-Host "Junie already has an epic entry at $configPath. It was preserved."
      return
    }
    if ($PSVersionTable.PSVersion -lt [version]'7.2') { throw 'Merging an existing Junie configuration requires PowerShell 7.2 or later.' }
    $config = [Text.Json.Nodes.JsonNode]::Parse($original).AsObject()
    if ($config.ContainsKey('mcpServers')) {
      $servers = $config['mcpServers'].AsObject()
    }
    else {
      $servers = [Text.Json.Nodes.JsonObject]::new()
      $config.Add('mcpServers', $servers)
    }
    if ($servers.ContainsKey('epic')) {
      Write-Host "Junie already has an epic entry at $configPath. It was preserved."
      return
    }
    $newServers = [Text.Json.Nodes.JsonNode]::Parse($Json)['mcpServers']
    $entry = $newServers['epic']
    [void]$newServers.Remove('epic')
    $servers.Add('epic', $entry)
    $Json = $config.ToJsonString([Text.Json.JsonSerializerOptions]@{ WriteIndented = $true }) + "`n"
  }

  [void][IO.Directory]::CreateDirectory($directory)
  $staged = Join-Path $directory ('.epic-' + [Guid]::NewGuid().ToString('N') + '.tmp')
  try {
    [IO.File]::WriteAllText($staged, $Json)
    if ($null -eq $original) { [IO.File]::Move($staged, $configPath) }
    else {
      if ([IO.File]::ReadAllText($configPath) -cne $original) { throw 'Junie config changed while it was being read.' }
      [IO.File]::Replace($staged, $configPath, [NullString]::Value)
    }
  }
  finally { [IO.File]::Delete($staged) }
  Write-Host "Registered Epic with Junie CLI at $configPath. Check its status with /mcp."
}

$runtimeOverride = if ($env:DOTNET_ROOT_X64) { 'DOTNET_ROOT_X64' } else { 'DOTNET_ROOT' }
$runtimeRoot = [Environment]::GetEnvironmentVariable($runtimeOverride)
$interactive = -not $env:CI -and $Host.Name -eq 'ConsoleHost' -and -not [Console]::IsInputRedirected -and -not [Console]::IsOutputRedirected
$showProgress = $interactive -and -not [Console]::IsErrorRedirected

New-Item -ItemType Directory -Force -Path $base | Out-Null
try { New-Item -ItemType Directory -Path $lock -ErrorAction Stop | Out-Null }
catch { throw "Another installation is active. If it was interrupted, stop Epic and remove $lock before retrying." }
$oldMoved = $false
$databaseMoved = $false
$newDatabaseMoved = $false
try {
  $databaseFile = Join-Path $current 'DATABASE'
  $recordedDatabase = $null
  $hasInstallation = Test-Path -LiteralPath $current
  if ($hasInstallation) {
    try {
      $lines = [IO.File]::ReadAllLines($databaseFile, [Text.UTF8Encoding]::new($false, $true))
      if ($lines.Length -eq 1 -and -not $lines[0].Contains([char]0)) { $recordedDatabase = $lines[0] }
    }
    catch {
      if (-not $Database) { throw "Cannot read $databaseFile. Restore it or rerun with -Database C:\path\epic.db." }
    }
  }

  $reuseDatabase = $hasInstallation -and -not $Database
  if ($reuseDatabase) {
    if (-not $recordedDatabase) { throw "Invalid database record in $databaseFile. Restore it or rerun with -Database C:\path\epic.db." }
    $Database = $recordedDatabase
  }
  elseif (-not $Database) { $Database = Join-Path $env:LOCALAPPDATA 'Epic/epic.db' }

  if ($Database -notmatch '^(?:[A-Za-z]:[\\/]|\\\\[^\\/]+[\\/][^\\/]+[\\/])') { throw 'EPIC_DATABASE must be an absolute path. Rerun with -Database C:\path\epic.db.' }
  $Database = [IO.Path]::GetFullPath($Database)
  if ($Database.StartsWith($base + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or $Database -eq $base) {
    throw 'Keep EPIC_DATABASE outside the EpicMcp installation directory so updates can replace binaries safely.'
  }
  if ($reuseDatabase -and -not [IO.File]::Exists($Database)) {
    throw "Recorded database not found: $Database. Restore it or rerun with -Database C:\path\epic.db."
  }
  $databaseStage = Join-Path ([IO.Path]::GetDirectoryName($Database)) ('.epic-install-' + [Guid]::NewGuid().ToString('N'))
  $candidate = Join-Path $databaseStage 'epic.db'
  $databaseBackup = $Database + '.previous-' + [Guid]::NewGuid().ToString('N')

  $stableTag = 'v(?:0|[1-9][0-9]*)(?:\.(?:0|[1-9][0-9]*)){2}'
  if ($Version -and $Beta) { throw '-Beta and -Version are mutually exclusive.' }
  if ($Version -and $Version -cnotmatch "^(?:main-[0-9]+-[0-9]+|$stableTag(?:-beta\.[1-9][0-9]*)?)$") { throw 'Version must be a stable, beta, or legacy main release tag.' }
  if (-not $Version -and -not $Beta) {
    Write-Host '[1/4] Finding the latest stable release...'
    try { $release = Invoke-RestMethod "$api/latest" }
    catch {
      if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 404) { throw 'No stable release is available. Use -Beta to opt in to prereleases.' }
      throw
    }
    if ($release.draft -or $release.prerelease -or $release.tag_name -cnotmatch "^$stableTag$") { throw 'Latest release is not a stable Epic tag.' }
    $Version = $release.tag_name
  }
  elseif (-not $Version) {
    Write-Host '[1/4] Finding the latest beta release...'
    $tags = @()
    for ($page = 1; ; $page++) {
      $releases = Invoke-RestMethod "$api`?per_page=100&page=$page"
      $tags += $releases | Where-Object { -not $_.draft -and $_.prerelease -and $_.tag_name -cmatch "^$stableTag-beta\.[1-9][0-9]*$" } | Select-Object -ExpandProperty tag_name
      if ($releases.Count -lt 100) { break }
    }
    $Version = $tags | Sort-Object @{ Expression = { [version](($_ -split '-')[0].Substring(1)) }; Descending = $true }, @{ Expression = { [long](($_ -split '\.')[-1]) }; Descending = $true } | Select-Object -First 1
    if (-not $Version) { throw 'No beta release is available.' }
  }
  $versionFile = Join-Path $current 'VERSION'
  $upToDate = (Test-Path -LiteralPath $versionFile) -and (Get-Content -LiteralPath $versionFile -Raw).Trim() -eq $Version -and
    $recordedDatabase -eq $Database -and (Test-Path -LiteralPath $Database -PathType Leaf)
  if ($upToDate) {
    Confirm-SharedRuntime $current
    Write-Host "Already installed: $Version"
  }
  else {
    Write-Host "[2/4] Downloading and verifying $Version..."
    New-Item -ItemType Directory -Path $stage | Out-Null
    $asset = 'epic-win-x64.zip'
    $archive = Join-Path $stage $asset
    $releaseUrl = "$repo/releases/download/$Version"
    if ($manifestPolicy -ceq 'required') { $expected = Get-ReleaseManifestHash $releaseUrl $Version $asset }
    Invoke-InstallStep "Downloading Epic $Version..." {
      Invoke-WebRequest "$releaseUrl/$asset" -OutFile $archive -UseBasicParsing
    }
    $actual = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash
    if ($manifestPolicy -ceq 'required') {
      if ($actual -ne $expected) { throw "Checksum verification failed: $asset differs from the signed manifest of $Version." }
      Write-Host "Verified release manifest: $Version"
    }
    else {
      $checksum = Join-Path $stage 'checksum'
      Invoke-WebRequest "$releaseUrl/$asset.sha256" -OutFile $checksum -UseBasicParsing
      $expected = (Get-Content -LiteralPath $checksum -Raw).Trim().Split(' ')[0]
      if ($expected -notmatch '^[a-fA-F0-9]{64}$' -or $actual -ne $expected) { throw 'Checksum verification failed.' }
    }
    $contents = Join-Path $stage 'contents'
    Expand-Archive -LiteralPath $archive -DestinationPath $contents
    $required = @('Epic.Mcp.Host.exe', 'Epic.Database.Migrations.exe', 'Epic.Workspace.Contracts.dll', 'Epic.Reviews.Contracts.dll', 'e_sqlite3.dll')
    $required += @('Workspace', 'Index', 'WorkspaceCatalog', 'Reviews') | ForEach-Object { "Epic.Modules.$_.dll" }
    foreach ($file in $required) {
      if (-not (Test-Path -LiteralPath (Join-Path $contents $file) -PathType Leaf)) { throw "Invalid release bundle: missing $file." }
    }
    # The release pipeline signs every Epic binary (scripts/release/Get-EpicPackageFiles.ps1). Check them before one runs.
    # The signing job reads this publisher from here and refuses to release a bundle signed by another one.
    $publisher = 'CN=Dimaros B.V., O=Dimaros B.V., L=Utrecht, S=Utrecht, C=NL'
    foreach ($binary in Get-ChildItem -LiteralPath $contents -Recurse -File -Force | Where-Object { $_.Name -match '^Epic\..+\.(dll|exe)$' }) {
      $signature = Get-AuthenticodeSignature -LiteralPath $binary.FullName
      $problem = if ($signature.Status -ne 'Valid' -or -not $signature.SignerCertificate) { "has no valid Authenticode signature ($($signature.Status))" }
        elseif (-not $signature.TimeStamperCertificate) { 'has a signature without a timestamp' }
        elseif ($signature.SignerCertificate.Subject -cne $publisher) { "is signed by another publisher ($($signature.SignerCertificate.Subject))" }
      if ($problem) { throw "Signature verification failed: $($binary.Name) $problem. Nothing from the download was run." }
    }
    Write-Host "Signed by: $publisher"
    Confirm-SharedRuntime $contents
    [IO.File]::WriteAllText((Join-Path $contents 'VERSION'), $Version + "`r`n")
    [IO.File]::WriteAllText((Join-Path $contents 'DATABASE'), $Database + "`r`n")
    Write-Host '[3/4] Preparing a database copy. Stop all clients using Epic before updating.'
    New-Item -ItemType Directory -Force -Path $databaseStage | Out-Null
    $maintenance = Join-Path $contents 'Epic.Database.Migrations.exe'
    Invoke-InstallStep 'Preparing your database...' {
      if ($reuseDatabase -or (Test-Path -LiteralPath $Database -PathType Leaf)) {
        & $maintenance copy $Database $candidate
        if ($LASTEXITCODE) { throw 'Database copy failed. The active installation was kept.' }
      }
      & $maintenance prepare $candidate
      if ($LASTEXITCODE) { throw 'Database preparation failed. The active installation was kept.' }
    }
    if ((Test-Path -LiteralPath "$Database-wal") -or (Test-Path -LiteralPath "$Database-shm")) { throw 'Stop all Epic clients before updating. The active database still has SQLite sidecar files.' }
    Write-Host '[4/4] Activating the verified release...'
    try {
      # Move-Item can fall back to moving individual files when a running host locks the directory.
      # Keep DATABASE and the binaries together if the rename fails.
      if (Test-Path -LiteralPath $current) {
        [IO.Directory]::Move($current, $backup)
        $oldMoved = $true
      }
      if (Test-Path -LiteralPath $Database) { Move-Item -LiteralPath $Database -Destination $databaseBackup; $databaseMoved = $true }
      Move-Item -LiteralPath $candidate -Destination $Database
      $newDatabaseMoved = $true
      Move-Item -LiteralPath $contents -Destination $current
    }
    catch {
      $activationError = $_
      try {
        if ($newDatabaseMoved) { Remove-Item -LiteralPath $Database -Force }
        if ($databaseMoved) { Move-Item -LiteralPath $databaseBackup -Destination $Database }
        if ($oldMoved) { [IO.Directory]::Move($backup, $current) }
      }
      catch { Write-Warning "Restore failed. Recover the previous binaries from $backup and database from $databaseBackup. $($_.Exception.Message)" }
      throw "Activation failed. Stop Epic clients and retry. $($activationError.Exception.Message)"
    }
    try { Remove-InstallDirectory $backup $base }
    catch { Write-Warning "Installed successfully. Previous binaries remain at $backup" }
    Write-Host "Installed $Version at $current"
    if ($databaseMoved) { Write-Host "Previous database: $databaseBackup" }
  }
  Write-Host "Database: $Database"
  $serverEnv = [ordered]@{ EPIC_DATABASE = $Database; MCP_MODULES = 'reviews,index,workspace-catalog' }
  if ($runtimeRoot -and (Test-Path -LiteralPath (Join-Path $current 'ASP.NET-CORE-RUNTIME') -PathType Leaf)) {
    $serverEnv.DOTNET_ROOT_X64 = $runtimeRoot
    Write-Host "For existing Epic entries, set DOTNET_ROOT_X64=$runtimeRoot and restart the client."
  }
  if (Test-Path -LiteralPath (Join-Path $current 'dashboard-host.js') -PathType Leaf) {
    try { Install-EpicCommand }
    catch { Write-Warning "Epic is installed, but command setup failed. $($_.Exception.Message) Run the installed Epic.Mcp.Host.exe with dashboard directly." }
  }
  $hostPath = Join-Path $current 'Epic.Mcp.Host.exe'
  $codex = $null
  $claude = $null
  $junie = $null
  $clients = @($Client)
  if (-not $Client) {
    $clients = @('codex')
    if ($interactive) {
      $codex = Get-Command -Name codex -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
      $claude = Get-Command -Name claude -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
      $junie = Get-Command -Name junie -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
      try { $clients = @(Read-ClientChoices $codex $claude $junie) }
      catch [System.Management.Automation.PSInvalidOperationException] { $codex = $null }
    }
  }

  # PowerShell treats typographic apostrophes as string delimiters too.
  $registrationArgs = @()
  $printedEnv = foreach ($entry in $serverEnv.GetEnumerator()) {
    $setting = "$($entry.Key)=$($entry.Value)"
    $registrationArgs += '--env', $setting
    "--env '" + ($setting -replace "['\u2018\u2019]", '$0$0') + "'"
  }
  $registrationArgs += '--', $hostPath
  $hostArgument = $hostPath -replace "['\u2018\u2019]", '$0$0'
  # Batch shims interpret command-shell metacharacters in paths.
  $canUseBatch = ($registrationArgs -join '') -notmatch '[%&|<>^!()]'
  # A switch handles each element in order. Continue to the next client after a successful registration.
  switch ($clients) {
    'codex' {
      if ($codex -and ($canUseBatch -or $codex.Source -notmatch '\.(cmd|bat)$')) {
        $existing = Invoke-McpCommand $codex.Source @('mcp', 'get', 'epic', '--json')
        if ($existing.ExitCode -eq 0) {
          Write-Host 'Codex already has an epic entry. Review it with: codex mcp get epic --json'
          continue
        }
        # Codex add can replace an entry. Proceed only on the CLI's specific missing-server result.
        if (($existing.Output | ForEach-Object ToString) -ccontains "Error: No MCP server named 'epic' found.") {
          $registration = Invoke-McpCommand $codex.Source (@('mcp', 'add', 'epic') + $registrationArgs)
          if ($registration.ExitCode -eq 0) { Write-Host 'Registered Epic with Codex.'; continue }
        }
      }
      Write-Host 'Register with Codex. Check for an existing entry first with: codex mcp get epic --json'
      Write-Host "codex mcp add epic $($printedEnv -join ' ') -- '$hostArgument'"
    }
    'claude' {
      if ($claude -and ($canUseBatch -or $claude.Source -notmatch '\.(cmd|bat)$')) {
        # Claude Code rejects duplicate names in the requested scope.
        $registration = Invoke-McpCommand $claude.Source (@('mcp', 'add', '--scope', 'user', '--transport', 'stdio', 'epic') + $registrationArgs)
        if ($registration.ExitCode -eq 0) { Write-Host 'Registered Epic with Claude Code (user scope).'; continue }
      }
      Write-Host 'Register with Claude Code (user scope). If epic already exists, review it with: claude mcp get epic'
      Write-Host "claude mcp add --scope user --transport stdio epic $($printedEnv -join ' ') -- '$hostArgument'"
    }
    'junie' {
      $config = @{
        mcpServers = @{
          epic = [ordered]@{
            command = $hostPath
            args = @()
            env = $serverEnv
          }
        }
      }
      $json = ConvertTo-Json -InputObject $config -Depth 5
      if ($junie) {
        try { Add-JunieUserServer $json }
        catch { Write-Host "Automatic Junie CLI setup was unavailable ($($_.Exception.Message)). Use the manual setup below." }
      }
      Write-Host 'Manual Junie CLI setup: use ~/.junie/mcp/mcp.json (user), the mcp folder under JUNIE_HOME if set, or .junie/mcp/mcp.json at your project root.'
      Write-Host 'For custom MCP locations, use mcp.json in a folder configured in mcp-locations or JUNIE_MCP_LOCATIONS.'
      Write-Host 'Manual standalone IDE setup: open Settings > Tools > Junie > MCP Settings and use Add to open the config.'
      Write-Host 'Manual AI Assistant setup: add a STDIO server under Model Context Protocol (MCP) and enable Pass custom MCP servers under Agents.'
      Write-Host 'In an existing file, merge only the epic entry into mcpServers and review any existing epic entry first.'
      Write-Host $json
    }
    'skip' { Write-Host 'Client setup skipped.' }
  }
  Write-Host 'Run this installer again to update Epic or choose another client.'
}
finally {
  try {
    Remove-InstallDirectory $stage $base
    if ($databaseStage) { Remove-InstallDirectory $databaseStage ([IO.Path]::GetDirectoryName($Database)) }
  }
  finally { Remove-InstallDirectory $lock $base }
}
