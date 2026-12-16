[CmdletBinding()]
param(
  [string]$Dotnet = 'dotnet',
  [string]$Output = 'artifacts/epic',
  [string]$Configuration = 'Release',
  [string]$Runtime,
  [switch]$NoBuild,
  [switch]$SelfContained
)
$ErrorActionPreference = 'Stop'
$repository = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$destination = [IO.Path]::GetFullPath((Join-Path $repository $Output))
if (-not $destination.StartsWith($repository + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
  throw 'Publish destination must stay inside the active repository.'
}
if ((Test-Path $destination) -and (Get-ChildItem $destination -Force | Select-Object -First 1)) {
  throw 'Publish destination must be empty so stale module files cannot survive.'
}
if ($SelfContained -and -not $Runtime) { throw 'Self-contained publish requires -Runtime.' }
New-Item -ItemType Directory -Force -Path $destination | Out-Null
$common = @('-c', $Configuration, '--self-contained', $SelfContained.IsPresent.ToString().ToLowerInvariant(),
  '--disable-build-servers', '-m:1', '-p:UseSharedCompilation=false', '-p:PublishTrimmed=false', '-p:PublishSingleFile=false', '-p:PublishAot=false')
if ($NoBuild) { $common += '--no-build' }
if ($Runtime) { $common += @('-r', $Runtime) }
foreach ($project in 'Epic.Mcp.Host', 'Epic.Database.Migrations') {
  & $Dotnet publish (Join-Path $repository "src/$project/$project.csproj") @common -o $destination
  if ($LASTEXITCODE) { throw "$project publish failed." }
}
if ($Runtime -and -not $SelfContained) {
  # Only RID-specific shared-runtime packages are installed by the public bootstrap.
  $config = Get-Content -LiteralPath (Join-Path $destination 'Epic.Mcp.Host.runtimeconfig.json') -Raw | ConvertFrom-Json
  $framework = $config.runtimeOptions.frameworks | Where-Object name -eq 'Microsoft.AspNetCore.App'
  if (-not $framework -or $framework.version -notmatch '^([0-9]+[.][0-9]+)[.][0-9]+$') {
    throw 'The packaged host must declare an ASP.NET Core runtime version.'
  }
  if ($Matches[1] -ne '11.0') {
    throw "Unsupported runtime requirement: $($Matches[1])."
  }
  [IO.File]::WriteAllText((Join-Path $destination 'ASP.NET-CORE-RUNTIME'), $Matches[1] + "`n")
}
Write-Output ('Published Epic to ' + $destination)
