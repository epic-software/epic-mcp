$ErrorActionPreference = 'Stop'
$repo = 'https://github.com/epic-software/epic-mcp'
$api = 'https://api.github.com/repos/epic-software/epic-mcp/releases'
$arch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
$rid = switch ($arch) { 'X64' { 'win-x64' } default { throw "Unsupported Windows architecture: $arch" } }
$tags = @()
for ($page = 1; ; $page++) {
  $releases = @(Invoke-RestMethod "$api`?per_page=100&page=$page")
  $tags += $releases | Where-Object { -not $_.draft -and $_.prerelease -and $_.tag_name -match '^main-\d+-\d+$' } | Select-Object -ExpandProperty tag_name
  if ($releases.Count -lt 100) { break }
}
$tag = $tags | Sort-Object @{ Expression = { [long]($_ -split '-')[1] }; Descending = $true }, @{ Expression = { [long]($_ -split '-')[2] }; Descending = $true } | Select-Object -First 1
if (-not $tag) { throw 'No successful main release found.' }
$base = Join-Path $env:LOCALAPPDATA 'EpicMcp'
New-Item -ItemType Directory -Force -Path $base | Out-Null
$stage = Join-Path $base ('.install-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage | Out-Null
try {
  $asset = "epic-$rid.zip"
  $archive = Join-Path $stage $asset
  Invoke-WebRequest "$repo/releases/download/$tag/$asset" -OutFile $archive
  $checksum = Join-Path $stage 'checksum'
  Invoke-WebRequest "$repo/releases/download/$tag/$asset.sha256" -OutFile $checksum
  $expected = (Get-Content -LiteralPath $checksum -Raw).Trim().Split(' ')[0]
  if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $expected) { throw 'Checksum verification failed.' }
  $contents = Join-Path $stage 'contents'
  Expand-Archive -LiteralPath $archive -DestinationPath $contents
  if (-not (Test-Path (Join-Path $contents 'Epic.Mcp.Host.exe')) -or -not (Test-Path (Join-Path $contents 'modules'))) { throw 'Invalid release bundle.' }
  Set-Content -LiteralPath (Join-Path $contents 'VERSION') -Value $tag
  $current = Join-Path $base 'current'
  $backup = Join-Path $base ('.previous-' + [Guid]::NewGuid().ToString('N'))
  if (Test-Path $current) { Move-Item -LiteralPath $current -Destination $backup }
  try { Move-Item -LiteralPath $contents -Destination $current }
  catch {
    if (Test-Path $backup) {
      try { Move-Item -LiteralPath $backup -Destination $current }
      catch { Write-Warning "Restore failed. Your previous installation remains at $backup" }
    }
    throw
  }
  if (Test-Path $backup) { Remove-Item -LiteralPath $backup -Recurse -Force }
  Write-Host "Installed $tag at $current"
  Write-Host "Register with Codex: codex mcp add epic --env MCP_MODULES=reviews,index,workspace-catalog,domain-driven-design -- `"$current\Epic.Mcp.Host.exe`""
} finally { Remove-Item -LiteralPath $stage -Recurse -Force }
