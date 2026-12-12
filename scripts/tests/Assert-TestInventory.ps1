#Requires -Version 7.0
<#
.SYNOPSIS
Checks that unfiltered test runs still contain their expected modules and provider cases.
#>
[CmdletBinding()]
param(
  [Parameter(Mandatory)][string]$ResultsDirectory,
  [Parameter(Mandatory)][System.Collections.IDictionary]$ModuleMinimums,
  [System.Collections.IDictionary]$ProviderMinimums = @{}
)
$ErrorActionPreference = 'Stop'
$issues = [Collections.Generic.List[string]]::new()
$providerCases = @{}
$inventory = [ordered]@{}
foreach ($module in $ModuleMinimums.Keys) {
  $directory = Join-Path $ResultsDirectory $module
  $reports = @(if (Test-Path -LiteralPath $directory -PathType Container) {
    Get-ChildItem -LiteralPath $directory -Recurse -Filter '*.trx' -File
  })
  if ($reports.Count -ne 1) {
    $issues.Add("$module produced $($reports.Count) TRX reports. Expected one report for the current run.")
    continue
  }

  [xml]$report = Get-Content -LiteralPath $reports[0].FullName -Raw
  $counters = $report.TestRun.ResultSummary.Counters
  $total = [int]$counters.total
  $minimum = [int]$ModuleMinimums[$module]
  if ($total -lt $minimum) {
    $issues.Add("$module reported $total cases. Expected at least $minimum.")
  }

  $cases = @($report.TestRun.TestDefinitions.UnitTest | ForEach-Object {
    [ordered]@{
      class = [string]$_.TestMethod.className
      name = [string]$_.name
      requirements = @($_.Properties.Property | Where-Object Key -CEQ 'Requirement' | ForEach-Object Value | Sort-Object -CaseSensitive)
    }
  } | Sort-Object { $_.class }, { $_.name } -CaseSensitive)
  $inventory[$module] = [ordered]@{
    total = $total
    executed = [int]$counters.executed
    cases = $cases
  }
  Write-Host "$module reported $total cases ($($counters.executed) executed)."

  foreach ($provider in $ProviderMinimums.Keys) {
    $names = @($cases | Where-Object { $_.class -ceq $provider } | ForEach-Object { $_.name })
    if ($names.Count -gt 0) { $providerCases[$provider] = $names }
  }
}

foreach ($provider in $ProviderMinimums.Keys) {
  $count = @($providerCases[$provider] | Where-Object { $null -ne $_ }).Count
  $minimum = [int]$ProviderMinimums[$provider]
  if ($count -lt $minimum) { $issues.Add("$provider reported $count cases. Expected at least $minimum.") }
}

# Compare row names as a multiset so an equal number of different cases cannot conceal a missing provider case.
$providers = @($ProviderMinimums.Keys | Where-Object { $providerCases.ContainsKey($_) })
if ($providers.Count -gt 1) {
  foreach ($provider in $providers | Select-Object -Skip 1) {
    $difference = @(Compare-Object $providerCases[$providers[0]] $providerCases[$provider] -CaseSensitive)
    if ($difference.Count) {
      $items = ($difference | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" }) -join '; '
      $issues.Add("Provider contract rows differ between $($providers[0]) and ${provider}. $items")
    }
  }
}

$json = $inventory | ConvertTo-Json -Depth 6
$file = Join-Path $ResultsDirectory 'test-inventory.json'
[IO.File]::WriteAllText($file, ($json -replace '\r?\n', "`r`n") + "`r`n")
if ($issues.Count) { throw ($issues -join [Environment]::NewLine) }
