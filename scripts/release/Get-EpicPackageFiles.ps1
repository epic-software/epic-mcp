[CmdletBinding()]
param([Parameter(Mandatory)][string]$PackageRoot)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $PackageRoot).Path
Get-ChildItem -LiteralPath $root -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
  [pscustomobject]@{
    FullName = $_.FullName
    RelativePath = [IO.Path]::GetRelativePath($root, $_.FullName).Replace('\', '/')
    IsSigningTarget = $_.Name -match '^Epic\..+\.(dll|exe)$'
  }
}
