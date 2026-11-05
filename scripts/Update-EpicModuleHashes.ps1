[CmdletBinding()]
param([Parameter(Mandatory)][string]$PackageRoot)
$ErrorActionPreference = 'Stop'
foreach ($id in @('analysis', 'findings', 'prompt-assistance')) {
  $directory = Join-Path $PackageRoot "modules/$id"
  $manifestPath = Join-Path $directory 'module.json'
  $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json -AsHashtable
  $manifest.files = [ordered]@{}
  Get-ChildItem -LiteralPath $directory -Recurse -File | Where-Object FullName -ne (Resolve-Path -LiteralPath $manifestPath).Path | Sort-Object FullName | ForEach-Object {
    $relative = [IO.Path]::GetRelativePath((Resolve-Path -LiteralPath $directory).Path, $_.FullName).Replace('\', '/')
    $manifest.files[$relative] = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash
  }
  $json = ($manifest | ConvertTo-Json -Depth 10) -replace "\r?\n", "`r`n"
  [IO.File]::WriteAllText((Resolve-Path -LiteralPath $manifestPath).Path, $json + "`r`n", [Text.UTF8Encoding]::new($false))
}
