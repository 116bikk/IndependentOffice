param([string]$Document)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'dotnet-env.ps1')
$app = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts/resize-preview/IndependentOffice.Writer.exe'
if (!(Test-Path -LiteralPath $app)) { throw 'Run scripts/verify.ps1 -OutputDirectory artifacts/resize-preview first' }
if ($Document) { & $app (Resolve-Path -LiteralPath $Document).Path }
else { & $app }
