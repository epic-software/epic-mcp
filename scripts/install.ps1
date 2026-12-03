[CmdletBinding()]
param(
  [string]$Version,
  [switch]$Beta,
  [string]$Database = $env:EPIC_DATABASE,
  [ValidateSet('codex', 'claude', 'junie', IgnoreCase = $false)]
  [string]$Client = 'codex'
)
$ErrorActionPreference = 'Stop'
$repo = 'https://github.com/epic-software/epic-mcp'
$api = 'https://api.github.com/repos/epic-software/epic-mcp/releases'
if (-not [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::Windows)) { throw 'Use scripts/install.sh on Linux.' }
$arch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
if ($arch -ne 'X64') { throw "Unsupported Windows architecture: $arch" }
if (-not $Database) { $Database = Join-Path $env:LOCALAPPDATA 'Epic/epic.db' }
if ($Database -notmatch '^(?:[A-Za-z]:[\\/]|\\\\[^\\/]+[\\/][^\\/]+[\\/])') { throw 'EPIC_DATABASE must be an absolute path.' }
$Database = [IO.Path]::GetFullPath($Database)
$base = [IO.Path]::GetFullPath((Join-Path $env:LOCALAPPDATA 'EpicMcp'))
if ($Database.StartsWith($base + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or $Database -eq $base) {
  throw 'Keep EPIC_DATABASE outside the EpicMcp installation directory so updates can replace binaries safely.'
}
$current = Join-Path $base 'current'
$lock = Join-Path $base '.install-lock'
$stage = Join-Path $base ('.install-' + [Guid]::NewGuid().ToString('N'))
$backup = Join-Path $base ('.previous-' + [Guid]::NewGuid().ToString('N'))
$databaseStage = Join-Path ([IO.Path]::GetDirectoryName($Database)) ('.epic-install-' + [Guid]::NewGuid().ToString('N'))
$candidate = Join-Path $databaseStage 'epic.db'
$databaseBackup = $Database + '.previous-' + [Guid]::NewGuid().ToString('N')

function Remove-InstallDirectory([string]$Path, [string]$Parent) {
  $resolved = [IO.Path]::GetFullPath($Path)
  $allowed = [IO.Path]::GetFullPath($Parent).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
  if (-not $resolved.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase)) { throw 'Installer cleanup escaped its directory.' }
  if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}

New-Item -ItemType Directory -Force -Path $base | Out-Null
try { New-Item -ItemType Directory -Path $lock -ErrorAction Stop | Out-Null }
catch { throw "Another installation is active. If it was interrupted, stop Epic and remove $lock before retrying." }
$oldMoved = $false
$databaseMoved = $false
$newDatabaseMoved = $false
try {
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
  $databaseFile = Join-Path $current 'DATABASE'
  $upToDate = (Test-Path -LiteralPath $versionFile) -and (Get-Content -LiteralPath $versionFile -Raw).Trim() -eq $Version -and
    (Test-Path -LiteralPath $databaseFile) -and (Get-Content -LiteralPath $databaseFile -Raw).Trim() -eq $Database -and
    (Test-Path -LiteralPath $Database -PathType Leaf)
  if ($upToDate) { Write-Host "Already installed: $Version" }
  else {
    Write-Host "[2/4] Downloading and verifying $Version..."
    New-Item -ItemType Directory -Path $stage | Out-Null
    $asset = 'epic-win-x64.zip'
    $archive = Join-Path $stage $asset
    Invoke-WebRequest "$repo/releases/download/$Version/$asset" -OutFile $archive
    $checksum = Join-Path $stage 'checksum'
    Invoke-WebRequest "$repo/releases/download/$Version/$asset.sha256" -OutFile $checksum
    $expected = (Get-Content -LiteralPath $checksum -Raw).Trim().Split(' ')[0]
    if ($expected -notmatch '^[a-fA-F0-9]{64}$' -or (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) { throw 'Checksum verification failed.' }
    $contents = Join-Path $stage 'contents'
    Expand-Archive -LiteralPath $archive -DestinationPath $contents
    $required = @('Epic.Mcp.Host.exe', 'Epic.Database.Migrations.exe', 'Epic.Workspace.Contracts.dll', 'Epic.Reviews.Contracts.dll', 'e_sqlite3.dll')
    $required += @('Workspace', 'Index', 'WorkspaceCatalog', 'Reviews') | ForEach-Object { "Epic.Modules.$_.dll" }
    foreach ($file in $required) {
      if (-not (Test-Path -LiteralPath (Join-Path $contents $file) -PathType Leaf)) { throw "Invalid release bundle: missing $file." }
    }
    [IO.File]::WriteAllText((Join-Path $contents 'VERSION'), $Version + "`r`n")
    [IO.File]::WriteAllText((Join-Path $contents 'DATABASE'), $Database + "`r`n")
    Write-Host '[3/4] Preparing a database copy. Stop all clients using Epic before updating.'
    New-Item -ItemType Directory -Force -Path $databaseStage | Out-Null
    $maintenance = Join-Path $contents 'Epic.Database.Migrations.exe'
    if (Test-Path -LiteralPath $Database -PathType Leaf) {
      & $maintenance copy $Database $candidate
      if ($LASTEXITCODE) { throw 'Database copy failed. The active installation was kept.' }
    }
    & $maintenance prepare $candidate
    if ($LASTEXITCODE) { throw 'Database preparation failed. The active installation was kept.' }
    if ((Test-Path -LiteralPath "$Database-wal") -or (Test-Path -LiteralPath "$Database-shm")) { throw 'Stop all Epic clients before updating. The active database still has SQLite sidecar files.' }
    Write-Host '[4/4] Activating the verified release...'
    try {
      if (Test-Path -LiteralPath $current) { Move-Item -LiteralPath $current -Destination $backup; $oldMoved = $true }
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
        if ($oldMoved) { Move-Item -LiteralPath $backup -Destination $current }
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
  $modules = 'reviews,index,workspace-catalog'
  $hostPath = Join-Path $current 'Epic.Mcp.Host.exe'
  switch ($Client) {
    'codex' {
      Write-Host "Register with Codex: codex mcp add epic --env `"EPIC_DATABASE=$Database`" --env MCP_MODULES=$modules -- `"$hostPath`""
    }
    'claude' {
      Write-Host 'Register with Claude Code (user scope). If epic already exists, use claude mcp get epic to review it.'
      # PowerShell treats typographic apostrophes as string delimiters too.
      $databaseArgument = 'EPIC_DATABASE=' + ($Database -replace "['\u2018\u2019]", '$0$0')
      $hostArgument = $hostPath -replace "['\u2018\u2019]", '$0$0'
      Write-Host "claude mcp add --scope user --transport stdio epic --env '$databaseArgument' --env 'MCP_MODULES=$modules' -- '$hostArgument'"
    }
    'junie' {
      Write-Host 'For Junie CLI, use ~/.junie/mcp/mcp.json (user) or .junie/mcp/mcp.json at your project root.'
      Write-Host 'For the standalone IDE plugin, use Settings > Tools > Junie > MCP Settings.'
      Write-Host 'In AI Assistant, add a STDIO server in MCP settings and enable Pass custom MCP servers under Agents.'
      Write-Host 'In an existing file, merge only the epic entry into mcpServers and review any existing epic entry first.'
      $config = @{
        mcpServers = @{
          epic = [ordered]@{
            command = $hostPath
            args = @()
            env = [ordered]@{ EPIC_DATABASE = $Database; MCP_MODULES = $modules }
          }
        }
      }
      Write-Host (ConvertTo-Json -InputObject $config -Depth 5)
    }
  }
  Write-Host 'Reconnect your MCP client. Run this installer again to update.'
}
finally {
  try {
    Remove-InstallDirectory $stage $base
    Remove-InstallDirectory $databaseStage ([IO.Path]::GetDirectoryName($Database))
  }
  finally { Remove-InstallDirectory $lock $base }
}
