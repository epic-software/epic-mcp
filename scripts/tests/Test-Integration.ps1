#Requires -Version 7.0
<#
.SYNOPSIS
Builds the published packages once, then verifies them through isolated host processes.
#>
[CmdletBinding()]
param([ValidateSet('Debug', 'Release')][string]$Configuration = 'Debug')
$ErrorActionPreference = 'Stop'
$repository = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$runRoot = Join-Path $repository ('artifacts/integration/' + [Guid]::NewGuid().ToString('N'))
$packageRoot = Join-Path $runRoot 'packages'
$logRoot = Join-Path $runRoot 'logs'
$resultRoot = Join-Path $runRoot 'results'
foreach ($directory in $packageRoot, $logRoot, $resultRoot, (Join-Path $runRoot 'work')) {
  [void][IO.Directory]::CreateDirectory($directory)
}
$previousArtifacts = $env:ArtifactsPath
$previousPackages = $env:EPIC_TEST_PACKAGE_ROOT
$preparation = [Diagnostics.Stopwatch]::StartNew()
$execution = [Diagnostics.Stopwatch]::new()
$phase = 'preparation'
$status = 'failed'
$failure = $null
function Invoke-Logged([string]$Label, [string]$File, [string[]]$Arguments) {
  $log = Join-Path $logRoot "$Label.log"
  Write-Host "Integration $Label. Log: $log"
  $global:LASTEXITCODE = 0
  try {
    & $File @Arguments *>&1 | Tee-Object -FilePath $log
    if ($LASTEXITCODE) { throw "$Label failed with exit code $LASTEXITCODE. See $log" }
  }
  finally {
    if (Test-Path -LiteralPath $log) {
      [IO.File]::WriteAllText($log, ([IO.File]::ReadAllText($log) -replace '\r\n|\r|\n', "`r`n"))
    }
  }
}
Push-Location $repository
try {
  Write-Host "Integration run: $runRoot"
  $env:ArtifactsPath = Join-Path $runRoot 'build'
  $env:EPIC_TEST_PACKAGE_ROOT = $packageRoot
  $project = 'tests/Epic.Process.Tests/Epic.Process.Tests.csproj'
  Invoke-Logged 'build' 'dotnet' @('build', $project, '-c', $Configuration,
    '--disable-build-servers', '-m:1', '-p:UseSharedCompilation=false')
  Invoke-Logged 'production-package' 'pwsh' @('-NoLogo', '-NoProfile', '-NonInteractive', '-File', (Join-Path $repository 'scripts/build/Publish-Epic.ps1'),
    '-Output', ([IO.Path]::GetRelativePath($repository, (Join-Path $packageRoot 'epic'))), '-Configuration', $Configuration)
  Invoke-Logged 'fixture-package' 'dotnet' @('publish', 'tests/Fixtures/Epic.CompositionHost/Epic.CompositionHost.csproj',
    '-c', $Configuration, '-o', (Join-Path $packageRoot 'fixtures'), '--self-contained', 'false',
    '--disable-build-servers', '-m:1', '-p:UseSharedCompilation=false',
    '-p:PublishTrimmed=false', '-p:PublishSingleFile=false', '-p:PublishAot=false')
  $platform = if ($IsWindows) { 'windows' } elseif ($IsLinux) { 'linux' } else { 'macos' }
  $metadata = @{ configuration = $Configuration; platform = $platform } | ConvertTo-Json
  [IO.File]::WriteAllText((Join-Path $packageRoot 'preparation.json'), ($metadata -replace '\r\n|\r|\n', "`r`n") + "`r`n")
  $preparation.Stop()
  Write-Host ('Integration preparation completed in {0:N2}s.' -f $preparation.Elapsed.TotalSeconds)
  $phase = 'execution'
  $execution.Start()
  Invoke-Logged 'execution' 'dotnet' @('test', '--project', $project, '-c', $Configuration, '--no-build',
    '--report-trx', '--results-directory', $resultRoot, '--results-directory-layout', 'per-module')
  $status = 'passed'
}
catch {
  $failure = $_.Exception.Message
  throw
}
finally {
  $preparation.Stop()
  $execution.Stop()
  $timings = [ordered]@{
    status = $status
    configuration = $Configuration
    preparationSeconds = [math]::Round($preparation.Elapsed.TotalSeconds, 3)
    executionSeconds = [math]::Round($execution.Elapsed.TotalSeconds, 3)
    failurePhase = $(if ($status -eq 'failed') { $phase } else { $null })
    failure = $failure
  } | ConvertTo-Json
  [IO.File]::WriteAllText((Join-Path $runRoot 'timings.json'), ($timings -replace '\r\n|\r|\n', "`r`n") + "`r`n")
  Write-Host ('Integration {0}. Preparation {1:N2}s; execution {2:N2}s. Evidence: {3}' -f $status,
    $preparation.Elapsed.TotalSeconds, $execution.Elapsed.TotalSeconds, $runRoot)
  $env:ArtifactsPath = $previousArtifacts
  $env:EPIC_TEST_PACKAGE_ROOT = $previousPackages
  Pop-Location
}
