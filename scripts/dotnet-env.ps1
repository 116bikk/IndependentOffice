$ErrorActionPreference = 'Stop'
# The validated .NET 10 SDK is installed side-by-side outside the system-wide
# .NET 6 host. Prefer it for every project script; allow an override for a
# different machine without editing the scripts.
# Dot-sourcing runs in the caller's scope, so avoid generic names such as
# $root: they would overwrite a caller parameter of the same name.
$sdkRoots = @($env:INDEPENDENTOFFICE_DOTNET_ROOT, 'D:\Tools\dotnet10') | Where-Object { $_ }
foreach ($sdkRoot in $sdkRoots) {
    # Windows drive paths are not valid on other hosts. Skip them instead of
    # failing the "no SDK" error the scripts already report.
    $sdkHost = $null
    try { $sdkHost = Join-Path $sdkRoot 'dotnet.exe' } catch { continue }
    if (-not $sdkHost) { continue }
    $hostExists = $false
    try { $hostExists = Test-Path -LiteralPath $sdkHost } catch { $hostExists = $false }
    if (-not $hostExists) { continue }
    $sdkVersion = & $sdkHost --version
    if ($LASTEXITCODE -ne 0 -or $sdkVersion -notlike '10.*') {
        throw "The side-by-side SDK at $sdkRoot reported '$sdkVersion', expected a .NET 10 SDK."
    }
    $env:DOTNET_ROOT = $sdkRoot
    $env:PATH = (@($sdkRoot) + @($env:PATH -split ';' | Where-Object { $_ -and $_ -ne $sdkRoot })) -join ';'
    return
}
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'No .NET SDK was found. Install .NET 10 locally (see HANDOFF.md) or set INDEPENDENTOFFICE_DOTNET_ROOT.'
}
