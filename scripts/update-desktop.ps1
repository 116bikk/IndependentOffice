$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot 'dotnet-env.ps1')
$writerRoot=Split-Path -Parent $PSScriptRoot
$desktopRoot=Join-Path $writerRoot 'artifacts/desktop'
$versionDirectory=Join-Path $desktopRoot ((Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[Guid]::NewGuid().ToString('N').Substring(0,6))
dotnet publish (Join-Path $writerRoot 'src/IndependentOffice.Writer/IndependentOffice.Writer.csproj') -c Release -r win-x64 --self-contained true -o $versionDirectory
if($LASTEXITCODE -ne 0){throw 'Desktop build failed; previous version is still selected.'}
$desktopExe=Join-Path $versionDirectory 'IndependentOffice.Writer.exe'
if(-not(Test-Path -LiteralPath $desktopExe)){throw 'Desktop executable missing.'}
$pointer=Join-Path $desktopRoot 'current.txt'
$temporaryPointer=Join-Path $desktopRoot ('current-'+[Guid]::NewGuid().ToString('N')+'.tmp')
try {
    [IO.File]::WriteAllText($temporaryPointer,$desktopExe,[Text.UTF8Encoding]::new($false))
    if(Test-Path -LiteralPath $pointer){
        $previousPointer=Join-Path $desktopRoot ('previous-'+[Guid]::NewGuid().ToString('N')+'.txt')
        [IO.File]::Replace($temporaryPointer,$pointer,$previousPointer)
    }
    else{[IO.File]::Move($temporaryPointer,$pointer)}
} finally {if(Test-Path -LiteralPath $temporaryPointer){Remove-Item -LiteralPath $temporaryPointer}}
Write-Output ('Desktop build ready: '+$desktopExe)
