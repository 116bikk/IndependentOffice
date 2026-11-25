# Build a redistributable Windows x64 zip under artifacts/packages.
# With no -PublishDirectory, this calls scripts/update-desktop.ps1. That script
# publishes into a new directory and points current.txt at it, so an EXE that
# is already running is left in place. This script only reads that directory
# and writes the zip elsewhere. It never copies the launcher back beside a
# running executable.
param(
    [string]$PublishDirectory,
    [string]$OutputDirectory
)
$ErrorActionPreference = 'Stop'
if (Get-Variable -Name PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$writerRoot = Split-Path -Parent $PSScriptRoot
$utf8 = [Text.UTF8Encoding]::new($false)
$utf8Bom = [Text.UTF8Encoding]::new($true)

function Get-DirectoryPrefix([string]$path) {
    $full = [IO.Path]::GetFullPath($path).TrimEnd('\', '/')
    return $full + [IO.Path]::DirectorySeparatorChar
}
function Test-UnderArtifacts([string]$path) {
    $full = [IO.Path]::GetFullPath($path).TrimEnd('\', '/')
    $artifacts = [IO.Path]::GetFullPath((Join-Path $writerRoot 'artifacts')).TrimEnd('\', '/')
    if ($full -eq $artifacts) { return $true }
    return $full.StartsWith($artifacts + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
}
function Initialize-PackZipType {
    if (-not ('System.IO.Compression.ZipFile' -as [type])) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction SilentlyContinue
    }
    if ('WriterPackZip' -as [type]) { return }
    $code = @'
using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

public static class WriterPackZip {
    public static void MarkUnicode(ZipArchiveEntry entry, string name) {
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = entry.GetType();
        var nameField = type.GetField("_storedEntryNameBytes", flags);
        var utf8 = new UTF8Encoding(false);
        if (nameField != null) nameField.SetValue(entry, utf8.GetBytes(name));
        var flagField = type.GetField("_generalPurposeBitFlag", flags);
        if (flagField == null) return;
        var current = flagField.GetValue(entry);
        ushort numeric = (ushort)(Convert.ToUInt16(current) | 0x800);
        if (flagField.FieldType.IsEnum) flagField.SetValue(entry, Enum.ToObject(flagField.FieldType, numeric));
        else flagField.SetValue(entry, numeric);
    }

    public static string VisibleAscii(byte[] bytes) {
        var builder = new StringBuilder(bytes.Length);
        for (int i = 0; i < bytes.Length; i++) {
            byte b = bytes[i];
            if (b >= 32 && b <= 126) builder.Append((char)b);
        }
        return builder.ToString();
    }

    public static void RequireUnicodeFlags(string zipPath, string[] names) {
        var utf8 = new UTF8Encoding(false);
        var type = typeof(ZipArchiveEntry);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var offsetField = type.GetField("_offsetOfLocalHeader", flags);
        var flagField = type.GetField("_generalPurposeBitFlag", flags);
        if (offsetField == null || flagField == null) {
            throw new InvalidOperationException("Zip entry fields needed to check UTF-8 flags are unavailable.");
        }
        var offsets = new long[names.Length];
        using (var stream = File.Open(zipPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, true)) {
            for (int i = 0; i < names.Length; i++) {
                var entry = archive.GetEntry(names[i]);
                if (entry == null) throw new InvalidOperationException("Package is missing " + names[i]);
                ushort central = Convert.ToUInt16(flagField.GetValue(entry));
                if ((central & 0x800) == 0) throw new InvalidOperationException("Zip central directory is missing the UTF-8 flag: " + names[i]);
                offsets[i] = Convert.ToInt64(offsetField.GetValue(entry));
            }
        }
        using (var stream = File.Open(zipPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)) {
            for (int i = 0; i < names.Length; i++) {
                stream.Position = offsets[i] + 6;
                int lo = stream.ReadByte();
                int hi = stream.ReadByte();
                if (lo < 0 || hi < 0) throw new InvalidOperationException("Zip local header is truncated: " + names[i]);
                if (((lo | (hi << 8)) & 0x800) == 0) throw new InvalidOperationException("Zip local header is missing the UTF-8 flag: " + names[i]);
                stream.Position = offsets[i] + 26;
                int nameLo = stream.ReadByte();
                int nameHi = stream.ReadByte();
                if (nameLo < 0 || nameHi < 0) throw new InvalidOperationException("Zip name length is truncated: " + names[i]);
                int nameLen = nameLo | (nameHi << 8);
                var expected = utf8.GetBytes(names[i]);
                if (nameLen != expected.Length) throw new InvalidOperationException("Zip entry name is not UTF-8: " + names[i]);
                stream.Position = offsets[i] + 30;
                var actual = new byte[nameLen];
                if (stream.Read(actual, 0, nameLen) != nameLen) throw new InvalidOperationException("Zip entry name is truncated: " + names[i]);
                for (int j = 0; j < nameLen; j++) if (actual[j] != expected[j]) throw new InvalidOperationException("Zip entry name is not UTF-8: " + names[i]);
            }
        }
    }
}
'@
    $loaded = $false
    $errors = New-Object System.Collections.Generic.List[string]
    foreach ($reference in @(
            $null,
            @('System.IO.Compression'),
            @('System.IO.Compression', 'System.IO.Compression.FileSystem'))) {
        try {
            if ($reference) { Add-Type -TypeDefinition $code -ReferencedAssemblies $reference -ErrorAction Stop }
            else { Add-Type -TypeDefinition $code -ErrorAction Stop }
            $loaded = $true
            break
        } catch {
            if ('WriterPackZip' -as [type]) { $loaded = $true; break }
            $errors.Add($_.Exception.Message)
        }
    }
    if (-not $loaded) { throw ('Could not load the package zip helper. ' + ($errors -join ' | ')) }
}
function Find-InnoCompiler {
    if ($env:INDEPENDENTOFFICE_ISCC) {
        if (Test-Path -LiteralPath $env:INDEPENDENTOFFICE_ISCC) { return ([IO.Path]::GetFullPath($env:INDEPENDENTOFFICE_ISCC)) }
        throw "INDEPENDENTOFFICE_ISCC does not exist: $($env:INDEPENDENTOFFICE_ISCC)"
    }
    foreach ($name in @('ISCC.exe', 'iscc.exe')) {
        $cmd = Get-Command $name -ErrorAction SilentlyContinue
        if ($cmd -and $cmd.Source) { return $cmd.Source }
    }
    $programFiles = @($env:ProgramFiles, ${env:ProgramFiles(x86)}) | Where-Object { $_ }
    foreach ($root in $programFiles) {
        $candidate = Join-Path $root 'Inno Setup 6\ISCC.exe'
        if (Test-Path -LiteralPath $candidate) { return $candidate }
    }
    return $null
}
function Update-PackagePointer([string]$directory, [string]$zipPath) {
    $pointer = Join-Path $directory 'current.txt'
    $temporary = Join-Path $directory ('current-' + [Guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [IO.File]::WriteAllText($temporary, $zipPath, $utf8)
        if (Test-Path -LiteralPath $pointer) {
            $previous = Join-Path $directory ('previous-' + [Guid]::NewGuid().ToString('N') + '.txt')
            [IO.File]::Replace($temporary, $pointer, $previous)
        } else {
            [IO.File]::Move($temporary, $pointer)
        }
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
}
function Add-ZipText($zip, [string]$name, [string]$text, [Text.Encoding]$encoding) {
    $entry = $zip.CreateEntry($name.Replace('\', '/'), [IO.Compression.CompressionLevel]::Optimal)
    [WriterPackZip]::MarkUnicode($entry, $name)
    $stream = $entry.Open()
    try {
        $bytes = $encoding.GetBytes($text)
        $stream.Write($bytes, 0, $bytes.Length)
    } finally { $stream.Dispose() }
}
function Get-SensitiveViolations([string]$publishRoot) {
    $prefix = Get-DirectoryPrefix $publishRoot
    $blockedDirectories = @('evidence', 'chat-history', 'recovery', 'artifacts')
    $blockedNames = @(
        'ai-settings.json', 'machine-inventory.json', 'machines.json', 'wps-registry.json',
        'wps-executable.json', 'commands.json', 'dotnet-info.txt', 'mcp-config-sections.json',
        '独立文字.cmd', '使用说明.txt')
    $blockedExtensions = @(
        '.pfx', '.p12', '.pem', '.key', '.session', '.chat', '.lock', '.tmp', '.user', '.suo',
        '.docx', '.doc', '.pdf', '.xlsx', '.xls', '.pptx', '.ppt', '.png', '.jpg', '.jpeg',
        '.gif', '.webp', '.bmp', '.ico', '.zip')
    $textExtensions = @('.txt', '.json', '.xml', '.config', '.cs', '.ps1', '.md', '.yml', '.yaml', '.ini', '.toml', '.cfg', '.log', '.cmd', '.iss')
    $patterns = @(
        'sk-[A-Za-z0-9]{8,}',
        'AKIA[0-9A-Z]{16}',
        '-----BEGIN [A-Z ]*PRIVATE KEY-----',
        'ghp_[A-Za-z0-9]{8,}',
        'github_pat_[A-Za-z0-9_]{8,}')
    $violations = New-Object System.Collections.Generic.List[string]
    $files = @(Get-ChildItem -LiteralPath $publishRoot -Recurse -File -Force)
    foreach ($file in $files) {
        $full = [IO.Path]::GetFullPath($file.FullName)
        if (-not $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
            throw "Refusing to pack a path outside the publish directory: $full"
        }
        $relative = $full.Substring($prefix.Length).Replace('\', '/')
        if ($relative -match '(^|/)\.\.(/|$)') { throw "Refusing to pack a parent-relative path: $relative" }
        if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            $violations.Add("$relative (reparse point)")
            continue
        }
        $parts = $relative -split '/'
        $name = $parts[-1]
        for ($i = 0; $i -lt ($parts.Length - 1); $i++) {
            foreach ($blocked in $blockedDirectories) {
                if ($parts[$i] -eq $blocked) { $violations.Add("$relative (blocked directory $blocked)") }
            }
        }
        if ($name.StartsWith('.')) { $violations.Add("$relative (hidden name)") }
        foreach ($blockedName in $blockedNames) {
            if ($name -eq $blockedName) { $violations.Add("$relative (blocked file name)") }
        }
        if ($name -like '*.session' -or $name -like '*.session.restored-*') { $violations.Add("$relative (recovery file)") }
        $extension = [IO.Path]::GetExtension($name)
        if ($extension -and ($blockedExtensions -contains $extension)) { $violations.Add("$relative (blocked extension $extension)") }
        $scan = ($textExtensions -contains $extension) -or $name.StartsWith('.')
        if (-not $scan) { continue }
        if ($file.Length -gt 8MB) { $violations.Add("$relative (text file too large to scan)"); continue }
        $visible = [WriterPackZip]::VisibleAscii([IO.File]::ReadAllBytes($full))
        foreach ($pattern in $patterns) {
            if ($visible -match $pattern) { $violations.Add("$relative (secret pattern)"); break }
        }
    }
    return $violations
}

if (-not $PublishDirectory) {
    & (Join-Path $PSScriptRoot 'update-desktop.ps1')
    $desktopRoot = Join-Path $writerRoot 'artifacts/desktop'
    $pointer = Join-Path $desktopRoot 'current.txt'
    if (-not (Test-Path -LiteralPath $pointer)) { throw 'Desktop publish did not record current.txt.' }
    $desktopExe = [IO.Path]::GetFullPath(([IO.File]::ReadAllText($pointer)).Trim())
    $allowedRoot = Get-DirectoryPrefix $desktopRoot
    if (-not $desktopExe.StartsWith($allowedRoot, [StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $desktopExe)) {
        throw '桌面版本记录无效，请运行 scripts/update-desktop.ps1 更新。'
    }
    if ([IO.Path]::GetFileName($desktopExe) -ne 'IndependentOffice.Writer.exe') { throw 'Desktop publish recorded an unexpected executable.' }
    $PublishDirectory = Split-Path -Parent $desktopExe
}

$publishFull = [IO.Path]::GetFullPath($PublishDirectory)
$rootTrim = [IO.Path]::GetFullPath($writerRoot).TrimEnd('\', '/')
$publishTrim = $publishFull.TrimEnd('\', '/')
if ($publishTrim -eq $rootTrim) { throw 'Refusing to pack the repository root.' }
$evidencePrefix = Get-DirectoryPrefix (Join-Path $writerRoot 'evidence')
$evidenceTrim = $evidencePrefix.TrimEnd('\', '/')
if ($publishTrim -eq $evidenceTrim -or $publishFull.StartsWith($evidencePrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Refusing to pack evidence/.'
}
$exePath = Join-Path $publishFull 'IndependentOffice.Writer.exe'
if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) { throw 'Desktop executable missing.' }

if (-not $OutputDirectory) { $OutputDirectory = Join-Path $writerRoot 'artifacts/packages' }
$outputFull = [IO.Path]::GetFullPath($OutputDirectory)
if (-not (Test-UnderArtifacts $outputFull)) { throw "Refusing to write package output outside artifacts/: $outputFull" }
$publishPrefix = Get-DirectoryPrefix $publishFull
if ($outputFull.TrimEnd('\', '/').StartsWith($publishPrefix, [StringComparison]::OrdinalIgnoreCase) -or $outputFull.TrimEnd('\', '/') -eq $publishTrim) {
    throw 'Refusing to write the package inside the publish directory.'
}

Initialize-PackZipType
$violations = @(Get-SensitiveViolations $publishFull)
if ($violations.Count -gt 0) { throw ('Refusing to pack sensitive or user files: ' + ($violations -join '; ')) }

$launcherName = '独立文字.cmd'
$readmeName = '使用说明.txt'
$launcher = @'
@echo off
cd /d "%~dp0"
start "" "%~dp0IndependentOffice.Writer.exe"
'@
$readme = @'
独立文字 · 开发预览包

这是未签名的开发预览，不是商店签名的公开发布版本。
仓库没有公开下载地址。请只运行交给你的这一份压缩包。

打开
1. 解压整个压缩包，让其中的文件留在同一个文件夹。
2. 双击 IndependentOffice.Writer.exe。
   也可以双击「独立文字.cmd」。它会启动同一个程序。
3. Windows 若提示未知发布者，这是未签名预览的正常现象。

不需要安装 Git，不需要安装 .NET，也不需要运行仓库里的开发脚本。
压缩包里已经带有运行所需的运行时。

数据
编辑过的文档、API Key、聊天记录和恢复副本不会打进这个压缩包。
程序写在本机的数据位于 %LOCALAPPDATA%\IndependentOffice，并按当前 Windows 用户加密。
这些加密数据不能直接拷到另一台电脑或另一个 Windows 用户下继续用。

范围
独立文字目前是文字编辑器的开发预览，文档里可以使用已经实现的表格、图片和基础公式。
它不是 Word，也不是 WPS，不保证版式一致，也不能打开所有复杂文档。
'@
$readme = $readme -replace '(?<!\r)\n', "`r`n"
$launcher = $launcher -replace '(?<!\r)\n', "`r`n"

$versionDirectory = $null
try {
    New-Item -ItemType Directory -Path $outputFull -Force | Out-Null
    $versionDirectory = Join-Path $outputFull ((Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 6))
    New-Item -ItemType Directory -Path $versionDirectory | Out-Null
    $zipPath = Join-Path $versionDirectory 'IndependentOffice-Writer-win-x64.zip'
    if (Test-Path -LiteralPath $zipPath) { throw "Refusing to overwrite existing package: $zipPath" }
    $zip = [IO.Compression.ZipFile]::Open($zipPath, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in @(Get-ChildItem -LiteralPath $publishFull -Recurse -File -Force)) {
            $full = [IO.Path]::GetFullPath($file.FullName)
            if (-not $full.StartsWith($publishPrefix, [StringComparison]::OrdinalIgnoreCase)) { throw "Refusing to pack a path outside the publish directory: $full" }
            if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "Refusing to pack reparse point: $full" }
            $relative = $full.Substring($publishPrefix.Length).Replace('\', '/')
            $entry = $zip.CreateEntry($relative, [IO.Compression.CompressionLevel]::Optimal)
            [WriterPackZip]::MarkUnicode($entry, $relative)
            $inputStream = [IO.File]::Open($full, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
            $outputStream = $entry.Open()
            try { $inputStream.CopyTo($outputStream) } finally { $outputStream.Dispose(); $inputStream.Dispose() }
        }
        Add-ZipText $zip $launcherName ($launcher.Trim() + "`r`n") $utf8
        Add-ZipText $zip $readmeName ($readme.Trim() + "`r`n") $utf8Bom
    } finally { $zip.Dispose() }
    [WriterPackZip]::RequireUnicodeFlags($zipPath, @($launcherName, $readmeName))
    Update-PackagePointer $outputFull $zipPath
} catch {
    if ($versionDirectory -and (Test-Path -LiteralPath $versionDirectory)) { Remove-Item -LiteralPath $versionDirectory -Recurse -Force }
    throw
}

$compiler = Find-InnoCompiler
if ($compiler) {
    $iss = Join-Path $PSScriptRoot 'desktop-setup.iss'
    if (-not (Test-Path -LiteralPath $iss)) { throw 'Installer source scripts/desktop-setup.iss is missing.' }
    & $compiler "/DPublishDir=$publishFull" "/DOutputDir=$versionDirectory" $iss
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compiler failed. The zip package was still written: $zipPath" }
    $setup = Join-Path $versionDirectory 'IndependentOffice-Writer-win-x64-setup.exe'
    if (-not (Test-Path -LiteralPath $setup)) { throw "Inno Setup did not write the installer. The zip package was still written: $zipPath" }
    Write-Host "Unsigned installer written: $setup"
} else {
    Write-Host 'Inno Setup compiler (ISCC.exe) was not found. Wrote the zip package only.'
}
Write-Output $zipPath
