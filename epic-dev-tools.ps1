#Requires -Version 7.0

<#
.SYNOPSIS
Opens the local Epic development menu on Windows.
.DESCRIPTION
Uses the repository's Findings migrator and Vite development server. Registers the
published stdio host with Codex. Stores the optional MCP UI token encrypted for the
current Windows user. SQLite backups use the online backup API.
#>
[CmdletBinding()]
param(
    [switch]$StartMcp,
    [string]$McpHost
)

$ErrorActionPreference = 'Stop'
$repo = $PSScriptRoot
$web = Join-Path $repo 'src/web-app'
$tokenFile = Join-Path $repo '.tools/epic-dev/mcp-ui-token.local'
$defaultUiUrl = 'http://127.0.0.1:5078'

function Get-Tool([string]$Name) {
    $command = Get-Command $Name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $command) { throw "Install $Name and make it available on PATH." }
    $command.Source
}

function Get-EpicDatabasePath {
    if ($env:EPIC_DATABASE) {
        if (-not [IO.Path]::IsPathFullyQualified($env:EPIC_DATABASE)) {
            throw 'Set EPIC_DATABASE to an absolute path so the menu and MCP use the same file.'
        }
        return [IO.Path]::GetFullPath($env:EPIC_DATABASE)
    }
    Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Epic/epic.db'
}

function New-EpicDatabase {
    $database = Get-EpicDatabasePath
    Write-Host "Epic database: $database"
    $dotnet = Get-Tool dotnet
    $arguments = @('run', '--project', 'src/Epic.Findings.Db', '--', $database)
    & $dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "Database preparation failed with exit code $LASTEXITCODE." }
}

function Start-WebApplication {
    $npm = Get-Tool npm.cmd
    $node = Get-Tool node
    $major = & $node -p 'Number(process.versions.node.split(".")[0])'
    if ($LASTEXITCODE -ne 0 -or [int]$major -lt 24) { throw 'The web app requires Node.js 24 or later.' }

    if (-not (Test-Path -LiteralPath (Join-Path $web 'node_modules/.bin/vite.cmd') -PathType Leaf)) {
        Push-Location $web
        try {
            & $npm ci
            if ($LASTEXITCODE -ne 0) { throw "npm ci failed with exit code $LASTEXITCODE." }
        }
        finally { Pop-Location }
    }

    Write-Host 'Starting Vite in this terminal. Open the URL it prints. Press Ctrl+C to stop.'
    Push-Location $web
    try {
        & $npm run dev
        if ($LASTEXITCODE -ne 0) { throw "Vite exited with code $LASTEXITCODE." }
    }
    finally { Pop-Location }
}

function Register-EpicMcp {
    $codex = Get-Tool codex
    $dotnet = Get-Tool dotnet
    $shell = Get-Tool pwsh
    $database = Get-EpicDatabasePath
    $output = 'artifacts/dev-tools/' + [Guid]::NewGuid().ToString('N')
    & (Join-Path $repo 'scripts/Publish-Epic.ps1') -Dotnet $dotnet -Output $output
    $hostDll = Join-Path $repo "$output/Epic.Mcp.Host.dll"
    $arguments = @('mcp', 'add', 'epic-mcp', '--env', "EPIC_DATABASE=$database", '--',
        $shell, '-NoLogo', '-NoProfile', '-NonInteractive', '-File', $PSCommandPath, '-StartMcp', '-McpHost', $hostDll)
    & $codex @arguments
    if ($LASTEXITCODE -ne 0) { throw "Codex registration failed with exit code $LASTEXITCODE." }
    Write-Host 'Registered epic-mcp. Restart Codex or reconnect the server to load this registration.'
}

function Update-McpSecrets {
    if (-not $IsWindows) { throw 'Encrypted token storage in this script requires Windows.' }
    Write-Host "Set the bearer token for the optional MCP HTTP UI at $defaultUiUrl."
    $token = Read-Host 'Enter at least 32 characters, or press Enter to keep the current token' -AsSecureString
    try {
        if ($token.Length -eq 0) { return }
        if ($token.Length -lt 32) { throw 'The MCP UI token must have at least 32 characters.' }
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($tokenFile))
        $pending = "$tokenFile.$([Guid]::NewGuid().ToString('N')).local"
        try {
            $encrypted = ConvertFrom-SecureString -SecureString $token
            [IO.File]::WriteAllText($pending, $encrypted + "`r`n")
            [IO.File]::Move($pending, $tokenFile, $true)
        }
        finally {
            if ([IO.File]::Exists($pending)) { [IO.File]::Delete($pending) }
        }
    }
    finally { $token.Dispose() }
    Write-Host 'Saved the encrypted token. Reconnect MCP to apply it.'
}

function Backup-EpicDatabase {
    $source = Get-EpicDatabasePath
    if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { throw "Database file not found: $source" }
    $node = Get-Tool node
    $backupRoot = Join-Path $repo 'artifacts/backups'
    [void][IO.Directory]::CreateDirectory($backupRoot)
    $name = [IO.Path]::GetFileNameWithoutExtension($source)
    $extension = [IO.Path]::GetExtension($source)
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff')
    $id = [Guid]::NewGuid().ToString('N')
    $destination = Join-Path $backupRoot "$name-$stamp-$id$extension"
    $pending = "$destination.partial"

    $backupScript = @'
import { backup, DatabaseSync } from "node:sqlite";
const [source, destination] = process.argv.slice(1);
const database = new DatabaseSync(source, { readOnly: true });
try {
    await backup(database, destination);
} finally {
    database.close();
}
'@
    try {
        & $node --input-type=module -e $backupScript -- $source $pending
        if ($LASTEXITCODE -ne 0) { throw "SQLite backup failed with exit code $LASTEXITCODE." }
        [IO.File]::Move($pending, $destination)
    }
    finally {
        if ([IO.File]::Exists($pending)) { [IO.File]::Delete($pending) }
    }
    Write-Host "Backup saved: $destination"
}

if ($StartMcp) {
    try {
        if (-not $McpHost -or -not (Test-Path -LiteralPath $McpHost -PathType Leaf)) {
            throw 'Published host missing. Run option 3 to register Epic again.'
        }
        $env:MCP_MODULE_ROOT = Join-Path (Split-Path -Parent $McpHost) 'modules'
        $env:MCP_MODULES = 'analysis,findings,prompt-assistance'
        $env:EPIC_DATABASE = Get-EpicDatabasePath
        if (Test-Path -LiteralPath $tokenFile -PathType Leaf) {
            $encrypted = [IO.File]::ReadAllText($tokenFile).Trim()
            $token = ConvertTo-SecureString -String $encrypted
            try { $env:MCP_UI_TOKEN = [Net.NetworkCredential]::new('', $token).Password }
            finally { $token.Dispose() }
            if (-not $env:MCP_UI_URL) { $env:MCP_UI_URL = $defaultUiUrl }
        }
        & (Get-Tool dotnet) $McpHost
        exit $LASTEXITCODE
    }
    catch {
        [Console]::Error.WriteLine($_.Exception.Message)
        exit 1
    }
}

Push-Location $repo
try {
    while ($true) {
        Write-Host ''
        Write-Host 'Epic development tools'
        Write-Host '  1) Generate database'
        Write-Host '  2) Start web application outside MCP'
        Write-Host '  3) Register MCP with Codex'
        Write-Host '  4) Update secrets'
        Write-Host '  5) Backup SQLite database'
        Write-Host '  0) Exit'
        $choice = (Read-Host 'Select an option').Trim()
        if ($choice -eq '0') { break }
        try {
            switch ($choice) {
                '1' { New-EpicDatabase }
                '2' { Start-WebApplication }
                '3' { Register-EpicMcp }
                '4' { Update-McpSecrets }
                '5' { Backup-EpicDatabase }
                default { Write-Host 'Enter a number from 0 to 5.' }
            }
        }
        catch { Write-Host $_.Exception.Message -ForegroundColor Red }
    }
}
finally { Pop-Location }
