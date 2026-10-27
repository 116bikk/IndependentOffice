param([string]$Document)
$ErrorActionPreference = 'Stop'
try {
    $writerRoot = Split-Path -Parent $PSScriptRoot
    $writerExe = Join-Path $writerRoot 'src/IndependentOffice.Writer/bin/Release/net10.0-windows/IndependentOffice.Writer.exe'
    # A versioned desktop build can be updated while an older document window
    # still holds its binaries open and has unsaved edits.
    $desktopRoot = Join-Path $writerRoot 'artifacts/desktop'
    $desktopPointer = Join-Path $desktopRoot 'current.txt'
    if (Test-Path -LiteralPath $desktopPointer) {
        $desktopExe = [IO.Path]::GetFullPath([IO.File]::ReadAllText($desktopPointer).Trim())
        $allowedRoot = [IO.Path]::GetFullPath($desktopRoot) + [IO.Path]::DirectorySeparatorChar
        if (-not $desktopExe.StartsWith($allowedRoot,[StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $desktopExe)) {
            throw '桌面版本记录无效，请运行 scripts/update-desktop.ps1 更新。'
        }
        $writerExe = $desktopExe
    }
    if (-not (Test-Path -LiteralPath $writerExe)) { throw '找不到程序，请先运行 scripts/run.ps1 完成构建。' }
    # Published desktop builds carry their own runtime. Only legacy developer
    # builds need the side-by-side SDK environment.
    if (-not (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $writerExe) 'coreclr.dll'))) {
        . (Join-Path $PSScriptRoot 'dotnet-env.ps1')
    }
    if ($Document) {
        $documentPath = (Resolve-Path -LiteralPath $Document).Path
        Start-Process -FilePath $writerExe -WorkingDirectory $writerRoot -ArgumentList ('"' + $documentPath + '"')
    } else {
        Start-Process -FilePath $writerExe -WorkingDirectory $writerRoot
    }
} catch {
    Add-Type -AssemblyName PresentationFramework
    [System.Windows.MessageBox]::Show($_.Exception.Message, '独立文字启动失败', 'OK', 'Error') | Out-Null
    exit 1
}
