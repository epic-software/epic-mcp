$ErrorActionPreference = 'Stop'
$root = Join-Path $env:RUNNER_TEMP ('epic-install-test-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force (Join-Path $root 'fixture/modules') | Out-Null
Set-Content (Join-Path $root 'fixture/Epic.Mcp.Host.exe') 'test executable'
Set-Content (Join-Path $root 'fixture/modules/module.json') '{}'
Compress-Archive -Path (Join-Path $root 'fixture/*') -DestinationPath (Join-Path $root 'bundle.zip')
$env:EPIC_TEST_BUNDLE = Join-Path $root 'bundle.zip'
$env:EPIC_TEST_HASH = (Get-FileHash $env:EPIC_TEST_BUNDLE -Algorithm SHA256).Hash
$previousLocalAppData = $env:LOCALAPPDATA
$env:LOCALAPPDATA = Join-Path $root 'local'
function Invoke-RestMethod { param($Uri) @([pscustomobject]@{draft=$false;prerelease=$true;tag_name='main-9-1'}, [pscustomobject]@{draft=$false;prerelease=$true;tag_name='main-10-1'}) }
function Invoke-WebRequest { param($Uri, $OutFile) if ($Uri.EndsWith('.sha256')) { Set-Content $OutFile $env:EPIC_TEST_HASH } else { Copy-Item $env:EPIC_TEST_BUNDLE $OutFile } }
try {
  & "$PSScriptRoot/install.ps1"
  $installed = Join-Path $env:LOCALAPPDATA 'EpicMcp/current'
  if ((Get-Content (Join-Path $installed 'VERSION')) -ne 'main-10-1') { throw 'Selected wrong release' }
  Set-Content (Join-Path $installed 'marker') 'previous'
  $env:EPIC_TEST_HASH = 'incorrect'
  try { & "$PSScriptRoot/install.ps1"; throw 'Expected checksum failure' }
  catch { if ($_.Exception.Message -notmatch 'Checksum verification failed') { throw } }
  if ((Get-Content (Join-Path $installed 'marker')) -ne 'previous') { throw 'Previous install lost' }
  Write-Host 'Installer selection and failed-update preservation passed.'
} finally {
  $env:LOCALAPPDATA = $previousLocalAppData
  Remove-Item Env:EPIC_TEST_BUNDLE, Env:EPIC_TEST_HASH
  Remove-Item -LiteralPath $root -Recurse -Force
}
