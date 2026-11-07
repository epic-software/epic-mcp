[CmdletBinding()]
param([string]$Dotnet = 'dotnet')
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$executable = (Get-Command $Dotnet -ErrorAction Stop).Source
$run = 'artifacts/verification/' + [Guid]::NewGuid().ToString('N')
$runRoot = Join-Path $repository $run
$webApps = @((Join-Path $repository 'src/web-app'), (Join-Path $repository 'src/index-web'))
New-Item -ItemType Directory -Force -Path $runRoot | Out-Null

function Get-EpicSourceManifest {
  $sourceRoots = @(Get-ChildItem (Join-Path $repository 'src') -Directory -Filter 'Epic.*' | Select-Object -ExpandProperty FullName) + @(
    (Join-Path $repository 'tests'), (Join-Path $repository 'scripts'), (Join-Path $repository 'src/web-ui'))
  $sourceRoots += @($webApps | ForEach-Object { (Join-Path $_ 'src'), (Join-Path $_ 'tests') })
  $files = @(Get-ChildItem $sourceRoots -Recurse -File | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }) + @(
    Get-Item (Join-Path $repository 'global.json'), (Join-Path $repository 'Directory.Build.props'),
      (Join-Path $repository 'Directory.Packages.props'), (Join-Path $repository '.config/dotnet-tools.json'),
      (Join-Path $repository 'src/Directory.Build.props'), (Join-Path $repository 'Epic.slnx'))
  $files += @(Get-ChildItem -LiteralPath $webApps -Force -File)
  $files | Sort-Object FullName | ForEach-Object {
    [ordered]@{ Path = [IO.Path]::GetRelativePath($repository, $_.FullName).Replace('\','/'); Sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
  }
}
function Write-EpicJson([string]$Path, $Value) {
  $json = ($Value | ConvertTo-Json -Depth 8) -replace '\r?\n', [Environment]::NewLine
  [IO.File]::WriteAllText($Path, $json + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
}
$sourceManifest = @(Get-EpicSourceManifest)
Write-EpicJson (Join-Path $runRoot 'source-manifest.json') $sourceManifest

& (Join-Path $PSScriptRoot 'Publish-Epic.ps1') -Dotnet $executable -Output ($run + '/epic')
& (Join-Path $PSScriptRoot 'Publish-Epic.ps1') -Dotnet $executable -Output ($run + '/fixtures') -FixtureModules
foreach ($webApp in $webApps) {
  Push-Location $webApp
  try {
    & npm test
    if ($LASTEXITCODE) { throw "Frontend verification failed in $webApp." }
  }
  finally { Pop-Location }
}
$previous = @{}
foreach ($name in @('EPIC_TEST_DOTNET', 'EPIC_TEST_PUBLISH_ROOT', 'EPIC_TEST_FIXTURE_ROOT')) {
  $previous[$name] = [Environment]::GetEnvironmentVariable($name)
}
try {
  $env:EPIC_TEST_DOTNET = $executable
  $env:EPIC_TEST_PUBLISH_ROOT = Join-Path $repository ($run + '/epic')
  $env:EPIC_TEST_FIXTURE_ROOT = Join-Path $repository ($run + '/fixtures')
  & $executable test (Join-Path $repository 'Epic.slnx') -c Release --disable-build-servers -m:1 -p:UseSharedCompilation=false --logger trx --results-directory (Join-Path $repository ($run + '/results'))
  $testExit = $LASTEXITCODE
  $after = @(Get-EpicSourceManifest)
  if (($sourceManifest | ConvertTo-Json -Compress -Depth 4) -ne ($after | ConvertTo-Json -Compress -Depth 4)) {
    throw 'Source changed during verification. Keep this run as historical evidence and rerun the changed scope.'
  }
  $zone = [TimeZoneInfo]::FindSystemTimeZoneById('Europe/Berlin')
  Write-EpicJson (Join-Path $runRoot 'verification-context.json') ([ordered]@{
    RecordedAt = [TimeZoneInfo]::ConvertTime([DateTimeOffset]::UtcNow, $zone).ToString('yyyy-MM-dd HH:mm:ss zzz')
    TimeZone = 'Europe/Berlin'; Configuration = 'Release'; Filter = $null
    Dotnet = $executable; Sdk = (& $executable --version)
    ExitCode = $testExit; Repository = $repository; GitRevision = $null
    SourceManifest = 'source-manifest.json'; RawResults = 'results'
  })
  if ($testExit) { throw 'Epic verification failed.' }
}
finally {
  foreach ($name in $previous.Keys) { [Environment]::SetEnvironmentVariable($name, $previous[$name]) }
}
