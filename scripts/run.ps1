param([string]$Document)
$ErrorActionPreference = 'Stop'
if ($Document) { $Document = (Resolve-Path -LiteralPath $Document).Path }
. (Join-Path $PSScriptRoot 'dotnet-env.ps1')
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if ($Document) { dotnet run --project src/IndependentOffice.Writer -c Release -- $Document }
    else { dotnet run --project src/IndependentOffice.Writer -c Release }
    if ($LASTEXITCODE -ne 0) { throw 'Writer exited with an error' }
} finally { Pop-Location }
