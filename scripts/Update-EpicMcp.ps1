#Requires -Version 7.0

<#
.SYNOPSIS
Publishes and selects an Epic build for the fixed epic-alpha stdio launcher.
.DESCRIPTION
A candidate must serve Workspace and Index over stdio using the registered database
before the launcher switches to it. Reconnect epic-alpha in Codex to load the build.
.PARAMETER Build
Selects an existing publish directory under artifacts. Pass the previous build
printed by an update to roll back.
#>
[CmdletBinding()]
param([string]$Build)

$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
$artifacts = Join-Path $repository 'artifacts'
$pointer = Join-Path $artifacts 'dev-tools/current.txt'

$registration = codex mcp get epic-alpha --json
if ($LASTEXITCODE) { throw 'Could not read the epic-alpha registration.' }
$profile = $registration | ConvertFrom-Json
$transport = $profile.transport
$launcher = Join-Path $PSScriptRoot 'Trace-WorkspaceMcp.mjs'
if (-not $profile.enabled -or $transport.type -ne 'stdio' -or
    $transport.args.Count -ne 3 -or $transport.args[0] -ne $launcher -or
    ($transport.args[2] -ne '--current' -and [IO.Path]::GetFileName($transport.args[2]) -ne 'Epic.Mcp.Host.dll')) {
    throw 'Expected epic-alpha to use the Epic stdio trace launcher.'
}
$database = $transport.env.EPIC_DATABASE
if (-not $database -or -not [IO.Path]::IsPathFullyQualified($database) -or
    -not (Test-Path -LiteralPath $database -PathType Leaf)) {
    throw 'Set EPIC_DATABASE in the epic-alpha registration to an existing database.'
}

$publish = -not $Build
if ($publish) { $Build = 'artifacts/dev-tools/' + [Guid]::NewGuid().ToString('N') }
$destination = [IO.Path]::GetFullPath($Build, $repository)
if (-not $destination.StartsWith($artifacts + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The Epic build must be under artifacts.'
}
$relative = [IO.Path]::GetRelativePath($repository, $destination).Replace('\', '/')
$hostDll = Join-Path $destination 'Epic.Mcp.Host.dll'

Push-Location $repository
try {
    if ($publish) { & (Join-Path $PSScriptRoot 'Publish-Epic.ps1') -Dotnet $transport.args[1] -Output $relative }
    if (-not (Test-Path -LiteralPath $hostDll -PathType Leaf)) { throw "Published host missing in $destination." }

    $registration | & $transport.command (Join-Path $PSScriptRoot 'Test-EpicMcp.mjs') $hostDll
    if ($LASTEXITCODE) { throw 'Epic stdio verification failed. The active build was kept.' }

    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($pointer))
    $pending = "$pointer.$([Guid]::NewGuid().ToString('N'))"
    $previous = "$pending.previous"
    try {
        [IO.File]::WriteAllText($pending, $relative + "`r`n")
        if ([IO.File]::Exists($pointer)) {
            [IO.File]::Replace($pending, $pointer, $previous)
            Write-Host "Previous build $([IO.File]::ReadAllText($previous).Trim())"
        }
        else { [IO.File]::Move($pending, $pointer) }
    }
    finally {
        [IO.File]::Delete($pending)
        [IO.File]::Delete($previous)
    }
    Write-Host "Active build $relative"
    Write-Host 'Reconnect epic-alpha in Codex to load this build.'
}
finally { Pop-Location }
