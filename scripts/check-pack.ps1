# Checks the Windows package layout with files this script generates.
# A live self-contained publish is skipped when the .NET SDK is missing, and is
# not run when the SDK is present either: that publish is scripts/pack-desktop.ps1
# and must not replace an EXE that is already running.
$ErrorActionPreference = 'Stop'
if (Get-Variable -Name PSNativeCommandUseErrorActionPreference -ErrorAction SilentlyContinue) {
    $PSNativeCommandUseErrorActionPreference = $false
}

$writerRoot = Split-Path -Parent $PSScriptRoot
$packScript = Join-Path $PSScriptRoot 'pack-desktop.ps1'
$work = $null
$evidencePublish = $null

function U([int[]]$codes) { -join ($codes | ForEach-Object { [char]$_ }) }
function Assert-Source([string]$text, [string]$needle, [string]$label) {
    if ($text.IndexOf($needle, [StringComparison]::Ordinal) -lt 0) { throw "$label is missing '$needle'" }
}
function Assert-SourceAbsent([string]$text, [string]$needle, [string]$label) {
    if ($text.IndexOf($needle, [StringComparison]::Ordinal) -ge 0) { throw "$label still contains '$needle'" }
}
function Assert-ScriptParses([string]$path) {
    $tokens = $null
    $errors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$errors)
    if ($errors -and @($errors).Count -gt 0) { throw "$path did not parse: $($errors[0].Message)" }
}
function Assert-Fails([scriptblock]$action, [string]$expect) {
    $failed = $false
    $message = ''
    try { & $action } catch { $failed = $true; $message = $_.Exception.Message }
    if (-not $failed) { throw "Expected failure mentioning '$expect'" }
    if ($message -notlike "*$expect*") { throw "Failure message did not mention '$expect'. Message: $message" }
    return $message
}
function Get-TreeSignature([string]$root) {
    $prefix = [IO.Path]::GetFullPath($root)
    if (-not $prefix.EndsWith([IO.Path]::DirectorySeparatorChar)) { $prefix += [IO.Path]::DirectorySeparatorChar }
    $lines = New-Object System.Collections.Generic.List[string]
    foreach ($file in @(Get-ChildItem -LiteralPath $root -Recurse -File -Force | Sort-Object FullName)) {
        $full = [IO.Path]::GetFullPath($file.FullName)
        $relative = $full.Substring($prefix.Length).Replace('\', '/')
        $hash = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash
        $lines.Add("$relative|$($file.Length)|$hash")
    }
    return ($lines -join "`n")
}
function Get-ZipNames([string]$zipPath) {
    $archive = [IO.Compression.ZipFile]::OpenRead($zipPath)
    try { return @($archive.Entries | ForEach-Object { $_.FullName.Replace('\', '/') } | Sort-Object) }
    finally { $archive.Dispose() }
}
function Read-EntryBytes([string]$zipPath, [string]$name) {
    $archive = [IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $entry = $null
        foreach ($candidate in $archive.Entries) {
            if ($candidate.FullName.Replace('\', '/') -eq $name) { $entry = $candidate; break }
        }
        if (-not $entry) { throw "Package is missing $name" }
        $stream = $entry.Open()
        try {
            $memory = New-Object IO.MemoryStream
            $stream.CopyTo($memory)
            return $memory.ToArray()
        } finally { $stream.Dispose() }
    } finally { $archive.Dispose() }
}
function Read-EntryText([string]$zipPath, [string]$name) {
    $bytes = Read-EntryBytes $zipPath $name
    $stream = New-Object IO.MemoryStream(,$bytes)
    try {
        $reader = New-Object IO.StreamReader($stream, [Text.Encoding]::UTF8, $true)
        try { return $reader.ReadToEnd() } finally { $reader.Dispose() }
    } finally { $stream.Dispose() }
}
function Test-SameBytes([byte[]]$left, [byte[]]$right) {
    if ($left.Length -ne $right.Length) { return $false }
    for ($i = 0; $i -lt $left.Length; $i++) { if ($left[$i] -ne $right[$i]) { return $false } }
    return $true
}
function Write-Sample([string]$path, [string]$content) {
    $parent = Split-Path -Parent $path
    if ($parent) { New-Item -ItemType Directory -Path $parent -Force | Out-Null }
    [IO.File]::WriteAllText($path, $content, [Text.UTF8Encoding]::new($false))
}
function Find-WriterSdkHost {
    foreach ($root in @($env:INDEPENDENTOFFICE_DOTNET_ROOT, 'D:\Tools\dotnet10')) {
        if (-not $root) { continue }
        foreach ($file in @('dotnet.exe', 'dotnet')) {
            $candidate = $null
            try { $candidate = Join-Path $root $file } catch { continue }
            if (-not $candidate) { continue }
            $exists = $false
            try { $exists = Test-Path -LiteralPath $candidate } catch { $exists = $false }
            if ($exists) { return ([IO.Path]::GetFullPath($candidate)) }
        }
    }
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source) { return $cmd.Source }
    return $null
}
function Test-InnoPresent {
    if ($env:INDEPENDENTOFFICE_ISCC -and (Test-Path -LiteralPath $env:INDEPENDENTOFFICE_ISCC)) { return $true }
    foreach ($name in @('ISCC.exe', 'iscc.exe')) {
        if (Get-Command $name -ErrorAction SilentlyContinue) { return $true }
    }
    foreach ($root in @($env:ProgramFiles, ${env:ProgramFiles(x86)})) {
        if ($root -and (Test-Path -LiteralPath (Join-Path $root 'Inno Setup 6\ISCC.exe'))) { return $true }
    }
    return $false
}
function Get-ListedFiles([string]$root) {
    if (-not (Test-Path -LiteralPath $root)) { return @() }
    return @(Get-ChildItem -LiteralPath $root -Recurse -File -Force | ForEach-Object { $_.FullName } | Sort-Object)
}

try {
    $launcherName = (U 0x72EC,0x7ACB,0x6587,0x5B57) + '.cmd'
    $readmeName = (U 0x4F7F,0x7528,0x8BF4,0x660E) + '.txt'
    $preview = U 0x5F00,0x53D1,0x9884,0x89C8
    $unsigned = U 0x672A,0x7B7E,0x540D
    $sampleKey = 'sk-packcheck0123456789'

    $ignoreLines = @(Get-Content -LiteralPath (Join-Path $writerRoot '.gitignore'))
    $artifactsIgnored = $false
    foreach ($line in $ignoreLines) { if ($line.Trim() -eq 'artifacts/') { $artifactsIgnored = $true } }
    if (-not $artifactsIgnored) { throw '.gitignore does not ignore artifacts/' }
    $probe = Join-Path $writerRoot 'artifacts/packages/pack-check-probe.zip'
    New-Item -ItemType Directory -Path (Split-Path -Parent $probe) -Force | Out-Null
    [IO.File]::WriteAllText($probe, 'probe')
    & git -C $writerRoot check-ignore -q -- $probe
    if ($LASTEXITCODE -ne 0) { throw 'git does not ignore artifacts/packages output' }
    Remove-Item -LiteralPath $probe -Force
    Write-Output 'PASS: artifacts/ stays gitignored, including artifacts/packages output'

    foreach ($relative in @('scripts/update-desktop.ps1', 'scripts/launch.ps1', 'scripts/pack-desktop.ps1', 'scripts/check-pack.ps1', 'scripts/dotnet-env.ps1')) {
        Assert-ScriptParses (Join-Path $writerRoot $relative)
    }
    $update = Get-Content -LiteralPath (Join-Path $writerRoot 'scripts/update-desktop.ps1') -Raw
    $launch = Get-Content -LiteralPath (Join-Path $writerRoot 'scripts/launch.ps1') -Raw
    $pack = Get-Content -LiteralPath $packScript -Raw
    $issPath = Join-Path $PSScriptRoot 'desktop-setup.iss'
    if (-not (Test-Path -LiteralPath $issPath)) { throw 'scripts/desktop-setup.iss is missing' }
    $iss = Get-Content -LiteralPath $issPath -Raw
    Assert-Source $update 'dotnet publish' 'update-desktop.ps1'
    Assert-Source $update '-r win-x64' 'update-desktop.ps1'
    Assert-Source $update '--self-contained true' 'update-desktop.ps1'
    Assert-Source $update 'yyyyMMdd-HHmmss' 'update-desktop.ps1'
    Assert-Source $update 'NewGuid' 'update-desktop.ps1'
    Assert-Source $update 'IndependentOffice.Writer.exe' 'update-desktop.ps1'
    Assert-Source $update '[IO.File]::Replace' 'update-desktop.ps1'
    Assert-Source $update 'current.txt' 'update-desktop.ps1'
    Assert-Source $update 'artifacts/desktop' 'update-desktop.ps1'
    Assert-SourceAbsent $update 'evidence/' 'update-desktop.ps1'
    Assert-Source $launch 'current.txt' 'launch.ps1'
    Assert-Source $launch 'artifacts/desktop' 'launch.ps1'
    Assert-Source $launch 'coreclr.dll' 'launch.ps1'
    Assert-Source $launch 'Start-Process' 'launch.ps1'
    Assert-Source $launch 'GetFullPath' 'launch.ps1'
    Assert-Source $launch 'StartsWith' 'launch.ps1'
    Assert-Source $pack 'update-desktop.ps1' 'pack-desktop.ps1'
    Assert-Source $pack 'IndependentOffice.Writer.exe' 'pack-desktop.ps1'
    Assert-Source $pack 'artifacts/packages' 'pack-desktop.ps1'
    Assert-Source $pack 'artifacts/desktop' 'pack-desktop.ps1'
    Assert-Source $pack 'ai-settings.json' 'pack-desktop.ps1'
    Assert-Source $pack 'Refusing to overwrite existing package' 'pack-desktop.ps1'
    Assert-Source $pack 'FileShare]::ReadWrite' 'pack-desktop.ps1'
    Assert-Source $pack 'ISCC.exe' 'pack-desktop.ps1'
    Assert-SourceAbsent $pack 'dotnet publish' 'pack-desktop.ps1'
    Assert-SourceAbsent $pack 'https://' 'pack-desktop.ps1'
    Assert-SourceAbsent $pack 'http://' 'pack-desktop.ps1'
    foreach ($needle in @('PublishDir', 'OutputDir', 'IndependentOffice.Writer.exe', 'PrivilegesRequired=lowest', 'CloseApplications=no')) {
        Assert-Source $iss $needle 'desktop-setup.iss'
    }
    Assert-SourceAbsent $iss 'https://' 'desktop-setup.iss'
    Assert-SourceAbsent $iss 'http://' 'desktop-setup.iss'
    Assert-SourceAbsent $iss 'SignTool' 'desktop-setup.iss'
    Assert-SourceAbsent $iss 'Password=' 'desktop-setup.iss'
    Write-Output 'PASS: update-desktop.ps1, launch.ps1, pack-desktop.ps1 and desktop-setup.iss still describe a versioned self-contained publish and an unsigned optional installer'

    $work = Join-Path $writerRoot ('artifacts/package-checks/' + [Guid]::NewGuid().ToString('N'))
    $publish = Join-Path $work 'publish'
    $out = Join-Path $work 'out'
    New-Item -ItemType Directory -Path (Join-Path $publish 'runtimes/win-x64/native') -Force | Out-Null
    $exe = Join-Path $publish 'IndependentOffice.Writer.exe'
    $exeBytes = [Text.Encoding]::ASCII.GetBytes('MZ-PACKCHECK-EXE-' + [Guid]::NewGuid().ToString('N'))
    [IO.File]::WriteAllBytes($exe, $exeBytes)
    [IO.File]::WriteAllBytes((Join-Path $publish 'coreclr.dll'), [Text.Encoding]::ASCII.GetBytes('PACKCHECK-RUNTIME'))
    Write-Sample (Join-Path $publish 'IndependentOffice.Writer.deps.json') '{"name":"IndependentOffice.Writer"}'
    Write-Sample (Join-Path $publish 'IndependentOffice.Writer.runtimeconfig.json') '{"runtimeOptions":{}}'
    [IO.File]::WriteAllBytes((Join-Path $publish 'runtimes/win-x64/native/marker.bin'), [Text.Encoding]::ASCII.GetBytes('PACKCHECK-NESTED'))
    $decoy = 'OUTSIDE-DECOY-MARKER'
    Write-Sample (Join-Path $work 'ai-settings.json') $decoy
    Write-Sample (Join-Path $work '.env') $decoy
    Write-Sample (Join-Path $work 'machine-inventory.json') $decoy
    Write-Sample (Join-Path $work 'commands.json') $decoy
    Write-Sample (Join-Path $work 'user-notes.docx') $decoy
    Write-Sample (Join-Path $work 'chat-history/session.chat') $decoy
    Write-Sample (Join-Path $work 'recovery/backup.session') $decoy
    Write-Sample (Join-Path $work 'evidence/wps-registry.json') $decoy
    Write-Sample (Join-Path $work 'photo.jpg') $decoy
    $beforeTree = Get-TreeSignature $publish
    $zip = @(& $packScript -PublishDirectory $publish -OutputDirectory $out)
    if ($zip.Count -ne 1) { throw "Expected one package path, got $($zip.Count)" }
    $zipPath = [string]$zip[0]
    if (-not (Test-Path -LiteralPath $zipPath)) { throw "Package path was not written: $zipPath" }
    if ([IO.Path]::GetFileName($zipPath) -ne 'IndependentOffice-Writer-win-x64.zip') { throw "Unexpected package name: $zipPath" }
    $expected = @(
        'IndependentOffice.Writer.exe',
        'coreclr.dll',
        'IndependentOffice.Writer.deps.json',
        'IndependentOffice.Writer.runtimeconfig.json',
        'runtimes/win-x64/native/marker.bin',
        $launcherName,
        $readmeName) | Sort-Object
    $names = @(Get-ZipNames $zipPath)
    if (($names -join '|') -ne ($expected -join '|')) { throw "Package entries differ: $($names -join ', ')" }
    if (-not (Test-SameBytes (Read-EntryBytes $zipPath 'IndependentOffice.Writer.exe') $exeBytes)) { throw 'Packaged EXE bytes differ from the generated publish file' }
    $runtime = [Text.Encoding]::ASCII.GetString((Read-EntryBytes $zipPath 'coreclr.dll'))
    if ($runtime -ne 'PACKCHECK-RUNTIME') { throw 'Packaged coreclr.dll is not the generated runtime marker' }
    $nested = [Text.Encoding]::ASCII.GetString((Read-EntryBytes $zipPath 'runtimes/win-x64/native/marker.bin'))
    if ($nested -ne 'PACKCHECK-NESTED') { throw 'Nested publish file was not stored at its relative path' }
    $cmd = Read-EntryText $zipPath $launcherName
    if ($cmd -notlike '*%~dp0IndependentOffice.Writer.exe*') { throw '独立文字 launcher does not start the EXE beside itself' }
    if ($cmd -match '[A-Za-z]:\\') { throw '独立文字 launcher contains a machine-specific drive path' }
    $readme = Read-EntryText $zipPath $readmeName
    foreach ($phrase in @($preview, $unsigned, 'IndependentOffice.Writer.exe', $launcherName, 'LOCALAPPDATA', 'WPS')) {
        if ($readme.IndexOf($phrase, [StringComparison]::Ordinal) -lt 0) { throw "Package readme is missing '$phrase'" }
    }
    if ($readme -match 'https?://') { throw 'Package readme contains a URL' }
    $raw = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($zipPath))
    if ($raw.Contains($decoy)) { throw 'Package contains a generated file from outside the publish directory' }
    if ($raw.Contains($sampleKey)) { throw 'Package contains the generated sample key' }
    $pointer = [IO.File]::ReadAllText((Join-Path $out 'current.txt')).Trim()
    if ($pointer -ne $zipPath) { throw "artifacts package pointer recorded '$pointer'" }
    if ((Get-TreeSignature $publish) -ne $beforeTree) { throw 'Pack changed the publish directory' }
    if (Test-Path -LiteralPath (Join-Path $publish $launcherName)) { throw 'Pack wrote the launcher beside the publish EXE' }
    $setup = @(Get-ChildItem -LiteralPath (Split-Path -Parent $zipPath) -Filter '*setup*.exe' -ErrorAction SilentlyContinue)
    if (-not (Test-InnoPresent) -and $setup.Count -gt 0) { throw 'An installer EXE was written without ISCC.exe' }
    Write-Output 'PASS: generated publish directory packs IndependentOffice.Writer.exe, coreclr.dll, the 独立文字 launcher and no outside files'
    if (-not (Test-InnoPresent)) { Write-Output 'PASS: zip is still written when the Inno Setup compiler is absent' }

    $second = @(& $packScript -PublishDirectory $publish -OutputDirectory $out)
    if ($second.Count -ne 1) { throw 'Second pack did not return one path' }
    $secondPath = [string]$second[0]
    if ($secondPath -eq $zipPath) { throw 'Second pack reused the first zip path' }
    if (-not (Test-Path -LiteralPath $zipPath) -or -not (Test-Path -LiteralPath $secondPath)) { throw 'A later pack removed the earlier zip' }
    if ((Get-TreeSignature $publish) -ne $beforeTree) { throw 'Second pack changed the publish directory' }
    $pointer = [IO.File]::ReadAllText((Join-Path $out 'current.txt')).Trim()
    if ($pointer -ne $secondPath) { throw 'Package pointer does not name the newest zip' }
    Write-Output 'PASS: a second pack writes a new zip and leaves the previous package and publish EXE unchanged'

    $outside = Join-Path ([IO.Path]::GetTempPath()) ('io-pack-outside-' + [Guid]::NewGuid().ToString('N'))
    Assert-Fails { & $packScript -PublishDirectory $publish -OutputDirectory $outside } 'outside artifacts/' | Out-Null
    if (Test-Path -LiteralPath $outside) { throw 'A refused package created a directory outside artifacts/' }
    Assert-Fails { & $packScript -PublishDirectory $writerRoot -OutputDirectory $out } 'repository root' | Out-Null
    $empty = Join-Path $work 'empty-publish'
    New-Item -ItemType Directory -Path $empty | Out-Null
    Assert-Fails { & $packScript -PublishDirectory $empty -OutputDirectory $out } 'Desktop executable missing' | Out-Null
    Assert-Fails { & $packScript -PublishDirectory $publish -OutputDirectory (Join-Path $publish 'nested-out') } 'inside the publish directory' | Out-Null
    if ((Get-TreeSignature $publish) -ne $beforeTree) { throw 'A refused pack changed the publish directory' }
    $evidencePublish = Join-Path $writerRoot ('evidence/pack-check-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $evidencePublish | Out-Null
    [IO.File]::WriteAllBytes((Join-Path $evidencePublish 'IndependentOffice.Writer.exe'), $exeBytes)
    Assert-Fails { & $packScript -PublishDirectory $evidencePublish -OutputDirectory $out } 'evidence/' | Out-Null
    Write-Output 'PASS: pack refuses the repository root, evidence/, a missing EXE, output outside artifacts/, and output inside the publish directory'

    $bad = Join-Path $work 'bad-publish'
    $badOut = Join-Path $work 'bad-out'
    Copy-Item -LiteralPath $publish -Destination $bad -Recurse
    Write-Sample (Join-Path $bad 'ai-settings.json') '{"sample":"settings"}'
    Write-Sample (Join-Path $bad '.env') 'SAMPLE_ENV=1'
    Write-Sample (Join-Path $bad '.env.local') 'SAMPLE_ENV_LOCAL=1'
    Write-Sample (Join-Path $bad 'machine-inventory.json') '{"machines":[]}'
    Write-Sample (Join-Path $bad 'machines.json') '{"machines":[]}'
    Write-Sample (Join-Path $bad 'commands.json') '{"commands":[]}'
    Write-Sample (Join-Path $bad 'wps-registry.json') '{}'
    Write-Sample (Join-Path $bad 'wps-executable.json') '{}'
    Write-Sample (Join-Path $bad 'dotnet-info.txt') 'sample'
    Write-Sample (Join-Path $bad 'mcp-config-sections.json') '[]'
    [IO.File]::WriteAllBytes((Join-Path $bad 'secret.pfx'), [Text.Encoding]::ASCII.GetBytes('not-a-certificate'))
    [IO.File]::WriteAllBytes((Join-Path $bad 'private.pem'), [Text.Encoding]::ASCII.GetBytes("-----BEGIN PRIVATE KEY-----`nsample"))
    [IO.File]::WriteAllBytes((Join-Path $bad 'notes.docx'), [Text.Encoding]::ASCII.GetBytes('generated user document'))
    [IO.File]::WriteAllBytes((Join-Path $bad 'notes.pdf'), [Text.Encoding]::ASCII.GetBytes('generated user pdf'))
    [IO.File]::WriteAllBytes((Join-Path $bad 'photo.jpg'), [Text.Encoding]::ASCII.GetBytes('generated user image'))
    Write-Sample (Join-Path $bad 'leak.txt') $sampleKey
    Write-Sample (Join-Path $bad 'evidence/note.txt') 'generated evidence'
    Write-Sample (Join-Path $bad 'chat-history/a.chat') 'generated chat'
    Write-Sample (Join-Path $bad 'recovery/a.session') 'generated recovery'
    $sensitive = Assert-Fails { & $packScript -PublishDirectory $bad -OutputDirectory $badOut } 'Refusing to pack sensitive or user files'
    foreach ($fragment in @(
            'ai-settings.json', '.env', '.env.local', 'machine-inventory.json', 'machines.json', 'commands.json',
            'wps-registry.json', 'wps-executable.json', 'dotnet-info.txt', 'mcp-config-sections.json',
            'secret.pfx', 'private.pem', 'notes.docx', 'notes.pdf', 'photo.jpg', 'leak.txt',
            'evidence/note.txt', 'chat-history/a.chat', 'recovery/a.session')) {
        if ($sensitive.IndexOf($fragment, [StringComparison]::Ordinal) -lt 0) { throw "Sensitive-file refusal did not mention $fragment. Message: $sensitive" }
    }
    if ($sensitive.Contains($sampleKey)) { throw 'Sensitive-file refusal echoed the generated sample key' }
    if (Test-Path -LiteralPath $badOut) {
        $left = @(Get-ChildItem -LiteralPath $badOut -Recurse -Filter '*.zip' -ErrorAction SilentlyContinue)
        if ($left.Count -gt 0) { throw 'Refused sensitive pack still wrote a zip' }
    }
    Write-Output 'PASS: generated secrets, user documents, chat, recovery and evidence are refused and not packaged'

    $linked = Join-Path $work 'linked-publish'
    Copy-Item -LiteralPath $publish -Destination $linked -Recurse
    $secretTarget = Join-Path $work 'secret-target.txt'
    Write-Sample $secretTarget $sampleKey
    $link = Join-Path $linked 'linked-secret.txt'
    $createdLink = $false
    try {
        New-Item -ItemType SymbolicLink -Path $link -Target $secretTarget -ErrorAction Stop | Out-Null
        $createdLink = $true
    } catch {
        Write-Output 'SKIP: reparse-point rejection (this machine could not create a symlink)'
    }
    if ($createdLink) {
        $linkOut = Join-Path $work 'link-out'
        $linkMessage = Assert-Fails { & $packScript -PublishDirectory $linked -OutputDirectory $linkOut } 'reparse point'
        if ($linkMessage.Contains($sampleKey)) { throw 'Reparse refusal echoed the generated sample key' }
        if (Test-Path -LiteralPath $linkOut) {
            $left = @(Get-ChildItem -LiteralPath $linkOut -Recurse -Filter '*.zip' -ErrorAction SilentlyContinue)
            if ($left.Count -gt 0) { throw 'Refused reparse pack still wrote a zip' }
        }
        Write-Output 'PASS: a generated symlink in the publish directory is not packaged'
    }

    $sdkHost = Find-WriterSdkHost
    if (-not $sdkHost) {
        $desktopBefore = Get-ListedFiles (Join-Path $writerRoot 'artifacts/desktop')
        $packagesBefore = Get-ListedFiles (Join-Path $writerRoot 'artifacts/packages')
        Assert-Fails { & $packScript } 'No .NET SDK' | Out-Null
        $desktopAfter = Get-ListedFiles (Join-Path $writerRoot 'artifacts/desktop')
        $packagesAfter = Get-ListedFiles (Join-Path $writerRoot 'artifacts/packages')
        if (($desktopBefore -join '|') -ne ($desktopAfter -join '|') -or ($packagesBefore -join '|') -ne ($packagesAfter -join '|')) {
            throw 'Pack without an SDK wrote publish or package files'
        }
        Write-Output 'SKIP: .NET SDK version probe (no SDK). The generated publish directory was still packed.'
        Write-Output 'PASS: without a publish directory and without an SDK, pack-desktop.ps1 writes no zip'
    } else {
        $versionText = (& $sdkHost --version | Out-String).Trim()
        if ($LASTEXITCODE -ne 0 -or $versionText -notlike '10.*') { throw "SDK at $sdkHost reported '$versionText', expected .NET 10." }
        Write-Output "PASS: .NET SDK $versionText at $sdkHost can run scripts/update-desktop.ps1"
        Write-Output 'SKIP: live self-contained publish (this check packs a generated directory and does not replace a running EXE)'
    }
    $global:LASTEXITCODE = 0
} catch {
    throw "Package checks failed: $($_.Exception.Message)"
} finally {
    if ($work -and (Test-Path -LiteralPath $work)) { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue }
    if ($evidencePublish -and (Test-Path -LiteralPath $evidencePublish)) { Remove-Item -LiteralPath $evidencePublish -Recurse -Force -ErrorAction SilentlyContinue }
}
