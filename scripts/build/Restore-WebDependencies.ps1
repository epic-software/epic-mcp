#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$repository = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$lockPath = Join-Path $repository 'artifacts/web-dependencies.lock'
$stampPath = Join-Path $repository 'node_modules/.epic-workspaces'
$installInputs = @(
  'package.json',
  'package-lock.json',
  'src/web-app/package.json',
  'src/web-tokens/package.json',
  'src/web-ui/package.json',
  'src/web-features/package.json',
  'scripts/build/Verify-WebWorkspaceLinks.mjs'
)
$installOutputs = @(
  'node_modules/.package-lock.json',
  'node_modules/@epic/web-tokens/package.json',
  'node_modules/@epic/web-ui/package.json',
  'node_modules/@epic/web-features/package.json',
  'node_modules/mermaid/dist/mermaid.core.mjs',
  'node_modules/rolldown/bin/cli.mjs',
  'node_modules/typescript/bin/tsc',
  'node_modules/vite/bin/vite.js'
)

New-Item -ItemType Directory -Force -Path (Split-Path $lockPath -Parent) | Out-Null
$deadline = [Diagnostics.Stopwatch]::StartNew()
$lease = $null
# Keep the lease outside node_modules because npm ci replaces that directory.
while (-not $lease) {
  try {
    $lease = [IO.File]::Open($lockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::Write, [IO.FileShare]::None)
  }
  catch [IO.IOException] {
    if ($deadline.Elapsed -ge [TimeSpan]::FromMinutes(5)) { throw }
    Start-Sleep -Milliseconds 250
  }
}

Push-Location $repository
try {
  $fingerprint = ($installInputs | ForEach-Object { (Get-FileHash -LiteralPath $_).Hash }) -join ' '
  $missing = $installOutputs.Where({ -not (Test-Path -LiteralPath $_ -PathType Leaf) }, 'First')
  if (-not $missing -and (Test-Path -LiteralPath $stampPath) -and
      (Get-Content -Raw -LiteralPath $stampPath).Trim() -eq $fingerprint) {
    node --conditions=epic-source scripts/build/Verify-WebWorkspaceLinks.mjs 2>$null
    if ($LASTEXITCODE -eq 0) { return }
  }

  # Build and test need no package install script. The only locked one is the optional macOS file watcher.
  npm ci --include=dev --ignore-scripts --no-audit --no-fund
  if ($LASTEXITCODE) { throw "npm ci failed with exit code $LASTEXITCODE." }
  $missing = $installOutputs.Where({ -not (Test-Path -LiteralPath $_ -PathType Leaf) }, 'First')
  if ($missing) { throw "npm ci did not install $missing." }
  node --conditions=epic-source scripts/build/Verify-WebWorkspaceLinks.mjs
  if ($LASTEXITCODE) { throw 'Frontend packages must resolve to this checkout before the install can be reused.' }
  [IO.File]::WriteAllText($stampPath, $fingerprint + "`r`n")
}
finally {
  Pop-Location
  $lease.Dispose()
}
