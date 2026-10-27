$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'dotnet-env.ps1')
$destination = Join-Path (Split-Path -Parent $PSScriptRoot) 'evidence/environment'
New-Item -ItemType Directory -Path $destination -Force | Out-Null
dotnet --info | Out-File -Encoding utf8 (Join-Path $destination 'dotnet-info.txt')
$apps = @(Get-ItemProperty 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/*','HKLM:/SOFTWARE/Microsoft/Windows/CurrentVersion/Uninstall/*','HKLM:/SOFTWARE/WOW6432Node/Microsoft/Windows/CurrentVersion/Uninstall/*' -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -match '^WPS' } | Select-Object DisplayName,DisplayVersion,InstallLocation,DisplayIcon,UninstallString)
$apps | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $destination 'wps-registry.json')
# Only inspect the exact executable derived from the observed uninstall record.
$uninstaller = ($apps | Select-Object -First 1).UninstallString
if ($uninstaller -and (Test-Path -LiteralPath $uninstaller)) {
    $versionRoot = Split-Path -Parent (Split-Path -Parent $uninstaller)
    $writerPath = Join-Path $versionRoot 'office6/wps.exe'
    if (Test-Path -LiteralPath $writerPath) {
        $file = Get-Item -LiteralPath $writerPath
        [pscustomobject]@{ Path=$file.FullName; Length=$file.Length; FileVersion=$file.VersionInfo.FileVersion; SHA256=(Get-FileHash -LiteralPath $writerPath -Algorithm SHA256).Hash } |
          ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $destination 'wps-executable.json')
    }
}
Get-Command dotnet,rg,git,node -ErrorAction SilentlyContinue | Select-Object Name,Source | ConvertTo-Json |
  Set-Content -Encoding utf8 (Join-Path $destination 'commands.json')
$config = Join-Path $env:USERPROFILE '.codex/config.toml'
if (Test-Path -LiteralPath $config) {
    # Save server section names only; never copy credentials or environment variables.
    @(Select-String -LiteralPath $config -Pattern '^\[mcp_servers\.[^\]]+\]$' | ForEach-Object { $_.Line }) |
      ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $destination 'mcp-config-sections.json')
}
