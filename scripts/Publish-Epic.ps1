[CmdletBinding()]
param(
  [string]$Dotnet = 'dotnet',
  [string]$Output = 'artifacts/epic',
  [string]$Configuration = 'Release',
  [string]$Runtime,
  [switch]$SelfContained,
  [switch]$FixtureModules
)
$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$destination = [IO.Path]::GetFullPath((Join-Path $repository $Output))
if (-not $destination.StartsWith($repository + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
  throw 'Publish destination must stay inside the active repository.'
}
if ((Test-Path $destination) -and (Get-ChildItem $destination -Force | Select-Object -First 1)) {
  throw 'Publish destination must be empty so stale module files cannot survive.'
}
New-Item -ItemType Directory -Force -Path $destination | Out-Null
$common = @('-c', $Configuration, '--self-contained', $SelfContained.IsPresent.ToString().ToLowerInvariant(),
  '--disable-build-servers', '-m:1', '-p:UseSharedCompilation=false', '-p:PublishTrimmed=false', '-p:PublishSingleFile=false', '-p:PublishAot=false')
if ($Runtime) { $common += @('-r', $Runtime) }
if ($SelfContained -and -not $Runtime) { throw 'Self-contained publish requires -Runtime.' }
& $Dotnet publish (Join-Path $repository 'src/Epic.Mcp.Host/Epic.Mcp.Host.csproj') @common -o $destination
if ($LASTEXITCODE) { throw 'Host publish failed.' }
if (-not $FixtureModules) {
  & $Dotnet publish (Join-Path $repository 'src/Epic.Findings.Db/Epic.Findings.Db.csproj') @common -o (Join-Path $destination 'tools/findings-db')
  if ($LASTEXITCODE) { throw 'Findings database tool publish failed.' }
}
$moduleCommon = @($common)
$moduleCommon[3] = 'false'
$packages = @(
  @{ Id = 'analysis'; Project = 'Epic.Analysis' },
  @{ Id = 'findings'; Project = 'Epic.Labs.Findings' },
  @{ Id = 'prompt-assistance'; Project = 'Epic.PromptAssistance' }
)
if (-not $FixtureModules) {
  $packages += @{ Id = 'workspace'; Project = 'Epic.Workspace.Package' }, @{ Id = 'index'; Project = 'Epic.Labs.Index' }
}
foreach ($package in $packages) {
  $moduleDirectory = Join-Path $destination ('modules/' + $package.Id)
  $projectRoot = if ($FixtureModules -and $package.Id -ne 'prompt-assistance') { 'tests/Fixtures' } else { 'src' }
  # Modules share the host's runtime. Bundling another runtime in each module
  # creates duplicate framework assembly identities in the module load context.
  & $Dotnet publish (Join-Path $repository ($projectRoot + '/' + $package.Project + '/' + $package.Project + '.csproj')) @moduleCommon -o $moduleDirectory
  if ($LASTEXITCODE) { throw ('Module publish failed: ' + $package.Id) }
  # Only boundary assemblies are unified by the loader.
  foreach ($shared in @('Epic.Mcp', 'ModelContextProtocol', 'ModelContextProtocol.Core', 'ModelContextProtocol.Extensions.Apps',
      'Microsoft.Extensions.DependencyInjection.Abstractions', 'Microsoft.Extensions.Options', 'Microsoft.Extensions.Logging.Abstractions')) {
    foreach ($extension in @('.dll', '.pdb', '.xml')) {
      $sharedPath = Join-Path $moduleDirectory ($shared + $extension)
      if (Test-Path -LiteralPath $sharedPath) { Remove-Item -LiteralPath $sharedPath }
    }
  }
  $manifestPath = Join-Path $moduleDirectory 'module.json'
  $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json -AsHashtable
  $manifest.files = [ordered]@{}
  Get-ChildItem $moduleDirectory -Recurse -File | Where-Object FullName -ne $manifestPath | Sort-Object FullName | ForEach-Object {
    $relative = [IO.Path]::GetRelativePath($moduleDirectory, $_.FullName).Replace('\', '/')
    $manifest.files[$relative] = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
  }
  $json = ($manifest | ConvertTo-Json -Depth 10) -replace "\r?\n", "`r`n"
  [IO.File]::WriteAllText($manifestPath, $json + "`r`n", [Text.UTF8Encoding]::new($false))
}
Write-Output ('Published Epic to ' + $destination)
