[CmdletBinding()]
param([string]$BonsaiExe)

$ErrorActionPreference = "Stop"
if ($BonsaiExe) { $BonsaiExe = (Resolve-Path -LiteralPath $BonsaiExe).Path }
Push-Location $PSScriptRoot
try {
    dotnet publish BonsaiMcpServer.csproj -c Release -o bin/publish
    if ($LASTEXITCODE) { exit $LASTEXITCODE }

    python -m unittest discover -s tests -v
    if ($LASTEXITCODE) { exit $LASTEXITCODE }

    if ($BonsaiExe) {
        dotnet run --project tests/BonsaiSmoke -c Release -- bin/publish/BonsaiMcpServer.dll $BonsaiExe
        if ($LASTEXITCODE) { exit $LASTEXITCODE }
    }
}
finally {
    Pop-Location
}
