param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
# Package checks generate their own publish directory. They do not call dotnet
# and do not replace an EXE that is already running. The SDK is required below.
& (Join-Path $PSScriptRoot 'check-pack.ps1')
. (Join-Path $PSScriptRoot 'dotnet-env.ps1')
function Invoke-WriterChecks([string]$Mode, [string]$EvidenceRoot) {
    if ($OutputDirectory) { dotnet (Join-Path $OutputDirectory 'Writer.Checks.dll') $Mode $EvidenceRoot }
    else { dotnet run --no-build --project tests/Writer.Checks -c Release -- $Mode $EvidenceRoot }
    # Native exit status is global. Do not shadow it with a script-scoped variable:
    # that would hide a later nonzero exit status after the first successful mode.
    $checkExit = $global:LASTEXITCODE
    if ($null -eq $checkExit -or $checkExit -ne 0) { throw "Writer checks '$Mode' failed (exit $checkExit)" }
}
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    if ($OutputDirectory) {
        $OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
        dotnet build tests/Writer.Checks/Writer.Checks.csproj -c Release -o $OutputDirectory
    } else { dotnet build -c Release }
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    Invoke-WriterChecks write evidence/writer
    if ($LASTEXITCODE -ne 0) { throw 'Writer checks failed' }
    # A second process proves file reopening without the first process's document state.
    Invoke-WriterChecks verify evidence/writer
    if ($LASTEXITCODE -ne 0) { throw 'Reopen checks failed' }
    if (Test-Path -LiteralPath evidence/writer/wps-created.docx) {
        Invoke-WriterChecks interop evidence/writer
        if ($LASTEXITCODE -ne 0) { throw 'WPS interoperability checks failed' }
    }
    if (Test-Path -LiteralPath evidence/writer/desktop-roundtrip.docx) {
        Invoke-WriterChecks desktop evidence/writer
        if ($LASTEXITCODE -ne 0) { throw 'Desktop artifact verification failed' }
    }
    if ((Test-Path -LiteralPath evidence/writer/interaction/ime-save-before-new.docx) -and
        (Test-Path -LiteralPath evidence/writer/interaction/save-before-close.docx)) {
        Invoke-WriterChecks interaction evidence/writer/interaction
        if ($LASTEXITCODE -ne 0) { throw 'Interaction artifact verification failed' }
    }
    Get-ChildItem -LiteralPath evidence/writer -File | Where-Object { $_.Extension -in '.docx','.xml','.jpg' } |
      Get-FileHash -Algorithm SHA256 | Select-Object Path,Hash |
      ConvertTo-Json | Set-Content -Encoding utf8 evidence/writer/sha256.json
    Invoke-WriterChecks faults evidence/writer/save-failure
    if ($LASTEXITCODE -ne 0) { throw 'Save fault checks failed' }
    Invoke-WriterChecks editing evidence/writer/editing
    if ($LASTEXITCODE -ne 0) { throw 'Editing checks failed' }
    Invoke-WriterChecks typography-write evidence/writer/typography
    if ($LASTEXITCODE -ne 0) { throw 'Typography write checks failed' }
    Invoke-WriterChecks typography-verify evidence/writer/typography
    if ($LASTEXITCODE -ne 0) { throw 'Typography reopen checks failed' }
    Invoke-WriterChecks paragraph-write evidence/writer/paragraph
    if ($LASTEXITCODE -ne 0) { throw 'Paragraph write checks failed' }
    Invoke-WriterChecks paragraph-verify evidence/writer/paragraph
    if ($LASTEXITCODE -ne 0) { throw 'Paragraph reopen checks failed' }
    if (Test-Path -LiteralPath evidence/writer/paragraph/desktop-paragraph.docx) {
        Invoke-WriterChecks paragraph-desktop evidence/writer/paragraph
        if ($LASTEXITCODE -ne 0) { throw 'Paragraph desktop artifact checks failed' }
    }
    Invoke-WriterChecks lists-write evidence/writer/lists
    if ($LASTEXITCODE -ne 0) { throw 'List write checks failed' }
    Invoke-WriterChecks lists-verify evidence/writer/lists
    if ($LASTEXITCODE -ne 0) { throw 'List reopen checks failed' }
    if (Test-Path -LiteralPath evidence/writer/lists/desktop-lists.docx) {
        Invoke-WriterChecks lists-desktop evidence/writer/lists
        if ($LASTEXITCODE -ne 0) { throw 'List desktop artifact checks failed' }
    }
    Invoke-WriterChecks pictures-write evidence/writer/pictures
    if ($LASTEXITCODE -ne 0) { throw 'Picture write checks failed' }
    Invoke-WriterChecks pictures-verify evidence/writer/pictures
    if ($LASTEXITCODE -ne 0) { throw 'Picture reopen checks failed' }
    if (Test-Path -LiteralPath evidence/writer/pictures/desktop-pictures.docx) {
        Invoke-WriterChecks pictures-desktop evidence/writer/pictures
        if ($LASTEXITCODE -ne 0) { throw 'Picture desktop artifact checks failed' }
    }
    Invoke-WriterChecks hyperlinks-write evidence/writer/hyperlinks
    if ($LASTEXITCODE -ne 0) { throw 'Hyperlink write checks failed' }
    Invoke-WriterChecks hyperlinks-verify evidence/writer/hyperlinks
    if ($LASTEXITCODE -ne 0) { throw 'Hyperlink reopen checks failed' }
    Invoke-WriterChecks headers-write evidence/writer/headers
    if ($LASTEXITCODE -ne 0) { throw 'Header write checks failed' }
    Invoke-WriterChecks headers-verify evidence/writer/headers
    if ($LASTEXITCODE -ne 0) { throw 'Header reopen checks failed' }
    Invoke-WriterChecks tables-write evidence/writer/tables
    if ($LASTEXITCODE -ne 0) { throw 'Table write checks failed' }
    Invoke-WriterChecks tables-verify evidence/writer/tables
    if ($LASTEXITCODE -ne 0) { throw 'Table reopen checks failed' }
    if (Test-Path -LiteralPath evidence/writer/tables/desktop-table.docx) {
        Invoke-WriterChecks tables-desktop evidence/writer/tables
        if ($LASTEXITCODE -ne 0) { throw 'Table desktop artifact checks failed' }
    }
    Invoke-WriterChecks table-edit-write evidence/writer/table-editing
    if ($LASTEXITCODE -ne 0) { throw 'Table editing checks failed' }
    Invoke-WriterChecks table-edit-verify evidence/writer/table-editing
    if ($LASTEXITCODE -ne 0) { throw 'Table editing reopen checks failed' }
    if (Test-Path -LiteralPath evidence/writer/table-editing/desktop-table-edited.docx) {
        Invoke-WriterChecks table-edit-desktop evidence/writer/table-editing
        if ($LASTEXITCODE -ne 0) { throw 'Table editing desktop artifact checks failed' }
    }
    Invoke-WriterChecks resize-write evidence/writer/resize
    if ($LASTEXITCODE -ne 0) { throw 'Resize checks failed' }
    Invoke-WriterChecks resize-verify evidence/writer/resize
    if ($LASTEXITCODE -ne 0) { throw 'Resize reopen checks failed' }
    if (Test-Path -LiteralPath evidence/writer/resize/desktop-resize.docx) {
        Invoke-WriterChecks resize-desktop evidence/writer/resize
        if ($LASTEXITCODE -ne 0) { throw 'Resize desktop artifact checks failed' }
    }
    Invoke-WriterChecks equations-write evidence/writer/equations
    if ($LASTEXITCODE -ne 0) { throw 'Equation checks failed' }
    Invoke-WriterChecks equations-verify evidence/writer/equations
    if ($LASTEXITCODE -ne 0) { throw 'Equation reopen checks failed' }
    if (Test-Path -LiteralPath evidence/writer/equations/desktop-equation.docx) {
        Invoke-WriterChecks equations-desktop evidence/writer/equations
        if ($LASTEXITCODE -ne 0) { throw 'Equation desktop artifact checks failed' }
    }
    Invoke-WriterChecks shell-write evidence/ui/refresh-2026-10
    if ($LASTEXITCODE -ne 0) { throw 'Shell checks failed' }
    Invoke-WriterChecks shell-verify evidence/ui/refresh-2026-10
    if ($LASTEXITCODE -ne 0) { throw 'Shell reopen checks failed' }
    if (Test-Path -LiteralPath evidence/ui/refresh-2026-10/desktop-ui.docx) {
        Invoke-WriterChecks shell-desktop evidence/ui/refresh-2026-10
        if ($LASTEXITCODE -ne 0) { throw 'Shell desktop artifact checks failed' }
    }
    Invoke-WriterChecks appearance-write evidence/ui/appearance
    if ($LASTEXITCODE -ne 0) { throw 'Appearance checks failed' }
    Invoke-WriterChecks appearance-verify evidence/ui/appearance
    if ($LASTEXITCODE -ne 0) { throw 'Appearance reopen checks failed' }
    Invoke-WriterChecks workspace-write evidence/writer/workspace
    if ($LASTEXITCODE -ne 0) { throw 'Workspace checks failed' }
    Invoke-WriterChecks workspace-verify evidence/writer/workspace
    if ($LASTEXITCODE -ne 0) { throw 'Workspace reopen checks failed' }
    if (Test-Path -LiteralPath evidence/writer/workspace/desktop-background.docx) {
        Invoke-WriterChecks workspace-desktop evidence/writer/workspace
        if ($LASTEXITCODE -ne 0) { throw 'Workspace desktop artifact checks failed' }
    }
    Invoke-WriterChecks pages-write evidence/writer/pages
    if ($LASTEXITCODE -ne 0) { throw 'Page settings checks failed' }
    Invoke-WriterChecks pages-verify evidence/writer/pages
    if ($LASTEXITCODE -ne 0) { throw 'Page settings reopen checks failed' }
    if (Test-Path -LiteralPath evidence/writer/pages/desktop-a3-landscape.docx) {
        Invoke-WriterChecks pages-desktop evidence/writer/pages
    }
    Invoke-WriterChecks assistant-write evidence/writer/assistant
    Invoke-WriterChecks assistant-verify evidence/writer/assistant
    if(Test-Path -LiteralPath evidence/writer/assistant/desktop-ai.docx) {
        Invoke-WriterChecks assistant-desktop evidence/writer/assistant
    }
    Invoke-WriterChecks providers evidence/writer/providers
    Invoke-WriterChecks recovery-write evidence/writer/recovery
    Invoke-WriterChecks recovery-verify evidence/writer/recovery
    Invoke-WriterChecks paged-editing evidence/writer/paged-editing
    if ($LASTEXITCODE -ne 0) { throw 'Paged editing checks failed' }
    Invoke-WriterChecks print-preview evidence/writer/print-preview
    Invoke-WriterChecks chat-write evidence/writer/chat
    Invoke-WriterChecks chat-verify evidence/writer/chat
    # Generate lifecycle fixtures in a fresh directory. Rewriting this directory's
    # previous DOCX fixtures is intermittently terminated by the host's document
    # security filter on D:, so the results are copied into evidence afterwards.
    New-Item -ItemType Directory -Path 'evidence/writer/open-failure' -Force | Out-Null
    $lifecycleRoot = Join-Path (Resolve-Path 'evidence/writer/open-failure') ('.lifecycle-run-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $lifecycleRoot | Out-Null
    try {
        Invoke-WriterChecks lifecycle $lifecycleRoot
        if ($LASTEXITCODE -ne 0) { throw 'Open/no-save lifecycle checks failed' }
        foreach ($name in @('checks-lifecycle.json','corrupt.docx','unsupported-table.docx','current-valid.docx','second-valid.docx','locked-open.docx')) {
            $source = Join-Path $lifecycleRoot $name
            $destination = Join-Path 'evidence/writer/open-failure' $name
            Copy-Item -LiteralPath $source -Destination $destination -Force
            if ((Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash) {
                throw "Lifecycle evidence copy differs: $name"
            }
        }
    }
    finally {
        $cleanupTarget = [IO.Path]::GetFullPath($lifecycleRoot)
        $cleanupParent = (Resolve-Path 'evidence/writer/open-failure').Path
        if ([IO.Path]::GetDirectoryName($cleanupTarget) -ne $cleanupParent -or [IO.Path]::GetFileName($cleanupTarget) -notmatch '^\.lifecycle-run-[a-f0-9]{32}$') {
            throw 'Refusing cleanup outside lifecycle evidence directory'
        }
        Remove-Item -LiteralPath $lifecycleRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
} finally { Pop-Location }
