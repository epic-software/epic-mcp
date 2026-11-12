$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
  dotnet test Epic.slnx --logger trx
  if ($LASTEXITCODE) { exit $LASTEXITCODE }

  foreach ($app in 'web-app', 'index-app') {
    npm --prefix "src/$app" test
    if ($LASTEXITCODE) { exit $LASTEXITCODE }
  }
}
finally {
  Pop-Location
}
