[CmdletBinding()]
param([Parameter(Mandatory)][string]$PackageRoot)
$ErrorActionPreference = 'Stop'
$files = & (Join-Path $PSScriptRoot 'Get-EpicPackageFiles.ps1') -PackageRoot $PackageRoot
$modules = @(Get-ChildItem -LiteralPath (Join-Path $PackageRoot 'modules') -Directory -Force)
if (!$modules.Count) { throw 'The package contains no modules.' }
foreach ($module in $modules) {
  $manifestPath = Join-Path $module.FullName 'module.json'
  $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json -AsHashtable
  $manifest.files = [ordered]@{}
  $prefix = "modules/$($module.Name)/"
  foreach ($file in $files) {
    if ($file.RelativePath.StartsWith($prefix, [StringComparison]::Ordinal) -and $file.FullName -ne $manifestPath) {
      $manifest.files[$file.RelativePath.Substring($prefix.Length)] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
    }
  }
  $json = ($manifest | ConvertTo-Json -Depth 10) -replace "\r?\n", "`r`n"
  [IO.File]::WriteAllText($manifestPath, $json + "`r`n", [Text.UTF8Encoding]::new($false))
}
