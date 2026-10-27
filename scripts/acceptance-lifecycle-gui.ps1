# Keep this file UTF-8 with BOM: Windows PowerShell 5.1 reads BOM-less UTF-8 as ANSI and would corrupt Chinese literals.
param(
    [string]$Root = (Split-Path -Parent $PSScriptRoot)
)
# Real desktop acceptance for open-failure preservation and the "No" branch,
# including files opened from disk and a sharing-violation open failure.
# Requirements: Windows interactive desktop session, built Release executable.
# This script drives only IndependentOffice.Writer and its own project evidence files.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'dotnet-env.ps1')
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @"
using System;
using System.Text;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public class IOH {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr p, EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, UIntPtr e);
  [DllImport("user32.dll", SetLastError=true)] public static extern uint SendInput(uint n, INPUT[] inputs, int size);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
  [StructLayout(LayoutKind.Sequential)] public struct INPUT { public int type; public InputUnion U; }
  [StructLayout(LayoutKind.Explicit)] public struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; [FieldOffset(0)] public HARDWAREINPUT hi; }
  [StructLayout(LayoutKind.Sequential)] public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
  [StructLayout(LayoutKind.Sequential)] public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
  [StructLayout(LayoutKind.Sequential)] public struct HARDWAREINPUT { public uint uMsg; public ushort wParamL; public ushort wParamH; }
  public static string[] Windows(uint target) {
    var list = new List<string>();
    EnumWindows((h,l) => {
      uint pid; GetWindowThreadProcessId(h, out pid);
      if (pid == target && IsWindowVisible(h)) {
        var t = new StringBuilder(512); GetWindowText(h, t, 512);
        var c = new StringBuilder(256); GetClassName(h, c, 256);
        RECT r; GetWindowRect(h, out r);
        list.Add(h.ToInt64() + "|" + c + "|" + t + "|" + r.Left + "," + r.Top + "," + (r.Right-r.Left) + "," + (r.Bottom-r.Top));
      }
      return true;
    }, IntPtr.Zero);
    return list.ToArray();
  }
  public static string[] Children(IntPtr parent) {
    var list = new List<string>();
    EnumChildWindows(parent, (h,l) => {
      var t = new StringBuilder(256); GetWindowText(h, t, 256);
      var c = new StringBuilder(256); GetClassName(h, c, 256);
      RECT r; GetWindowRect(h, out r);
      list.Add(h.ToInt64() + "|" + c + "|" + t + "|" + GetDlgCtrlID(h) + "|" + IsWindowVisible(h) + "|" + r.Left + "," + r.Top + "," + (r.Right-r.Left) + "," + (r.Bottom-r.Top));
      return true;
    }, IntPtr.Zero);
    return list.ToArray();
  }
  public static string WindowTitle(IntPtr h) { var t = new StringBuilder(512); GetWindowText(h, t, 512); return t.ToString(); }
  public static string WindowClass(IntPtr h) { var c = new StringBuilder(256); GetClassName(h, c, 256); return c.ToString(); }
  public static void Click(int x, int y) { SetCursorPos(x,y); mouse_event(2,0,0,0,UIntPtr.Zero); System.Threading.Thread.Sleep(80); mouse_event(4,0,0,0,UIntPtr.Zero); }
  public static void ClickHandle(IntPtr h) { RECT r; GetWindowRect(h, out r); Click((r.Left+r.Right)/2, (r.Top+r.Bottom)/2); }
  public static uint Chord(ushort mod, ushort key) { int size=Marshal.SizeOf(typeof(INPUT)); INPUT[] s=new INPUT[4]; for(int i=0;i<4;i++) s[i].type=1; s[0].U.ki.wVk=mod; s[1].U.ki.wVk=key; s[2].U.ki.wVk=key; s[2].U.ki.dwFlags=2; s[3].U.ki.wVk=mod; s[3].U.ki.dwFlags=2; return SendInput(4,s,size); }
  public static uint TypeText(string text) { int size=Marshal.SizeOf(typeof(INPUT)); uint ok=0; foreach(char c in text) { INPUT[] d=new INPUT[1]; d[0].type=1; d[0].U.ki.wScan=(ushort)c; d[0].U.ki.dwFlags=4; INPUT[] u=new INPUT[1]; u[0].type=1; u[0].U.ki.wScan=(ushort)c; u[0].U.ki.dwFlags=6; ok+=SendInput(1,d,size)+SendInput(1,u,size); System.Threading.Thread.Sleep(15);} return ok; }
  public static uint Key(ushort vk) { int size=Marshal.SizeOf(typeof(INPUT)); INPUT[] s=new INPUT[2]; s[0].type=1; s[0].U.ki.wVk=vk; s[1].type=1; s[1].U.ki.wVk=vk; s[1].U.ki.dwFlags=2; return SendInput(2,s,size); }
  public static uint AltF4() { int size=Marshal.SizeOf(typeof(INPUT)); INPUT[] s=new INPUT[4]; for(int i=0;i<4;i++) s[i].type=1; s[0].U.ki.wVk=0x12; s[1].U.ki.wVk=0x73; s[2].U.ki.wVk=0x73; s[2].U.ki.dwFlags=2; s[3].U.ki.wVk=0x12; s[3].U.ki.dwFlags=2; return SendInput(4,s,size); }
}
"@
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$exe = Join-Path $Root 'src\IndependentOffice.Writer\bin\Release\net10.0-windows\IndependentOffice.Writer.exe'
$appDll = Join-Path $Root 'src\IndependentOffice.Writer\bin\Release\net10.0-windows\IndependentOffice.Writer.dll'
$ev = Join-Path $Root 'evidence\writer\open-failure'
if (-not (Test-Path -LiteralPath $exe)) { throw "Executable not found: $exe" }
if (-not (Test-Path -LiteralPath $appDll)) { throw "Application assembly not found: $appDll" }
New-Item -ItemType Directory -Force -Path $ev | Out-Null
$corrupt = Join-Path $ev 'corrupt.docx'
$unsupported = Join-Path $ev 'unsupported-table.docx'
$retained = Join-Path $ev 'retained-after-failed-open.docx'
$clean = Join-Path $ev 'clean-base.docx'
$guiLocked = Join-Path $ev 'gui-locked-open.docx'
if (-not (Test-Path -LiteralPath $corrupt) -or -not (Test-Path -LiteralPath $unsupported)) { throw 'Run the lifecycle checks first to create failure fixtures.' }
foreach ($old in @($retained, $clean, $guiLocked)) { if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Force } }
$run = [ordered]@{
    startedUtc = (Get-Date).ToUniversalTime().ToString('o')
    method = 'Windows PowerShell 5.1; SendInput keyboard/mouse; Win32 dialog control IDs; UI Automation readback; interactive desktop session'
    executable = $exe
    executableSha256 = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash
    applicationDll = $appDll
    applicationDllSha256 = (Get-FileHash -LiteralPath $appDll -Algorithm SHA256).Hash
    environment = [ordered]@{
        os = [Environment]::OSVersion.VersionString
        powershell = $PSVersionTable.PSVersion.ToString()
        uiCulture = [Globalization.CultureInfo]::CurrentUICulture.Name
    }
    fixtureSha256 = [ordered]@{
        corrupt = (Get-FileHash -LiteralPath $corrupt -Algorithm SHA256).Hash
        unsupportedTable = (Get-FileHash -LiteralPath $unsupported -Algorithm SHA256).Hash
    }
    status = 'RUNNING'
    scenarios = @()
    screenshots = @()
    limitations = @(
        'Known open-failure classes map to localized guidance; an unexpected exception still appends raw type/message technical detail, which may be English. ACL permission denial and network-share failures were not exercised on the desktop.',
        'Only IndependentOffice.Writer was exercised; no WPS behavior was observed or compared.',
        'UI Automation TextPattern readback can be empty or stale after the editor replaces its FlowDocument (Open and New); CharacterCount, title, state and the screenshot are the authoritative checks.',
        'UI Automation text for an empty editor includes the empty-state placeholder; CharacterCount is the authoritative empty check.',
        'The opened-file No scenarios also compare the source DOCX SHA-256 before and after; that file check complements the GUI state and process-exit evidence rather than replacing it.',
        'The locked-file case is a FileShare.None sharing violation created by a project-only helper process, not an ACL permission-denied test. The native OpenFileDialog intercepts it with its own "该文件正在使用" message, so the application open-failure dialog is not reached; the application-level sharing violation is covered by the headless lifecycle check.',
        'A missing file cannot be submitted through the native OpenFileDialog because the dialog validates the path before the application receives it; missing-file handling is covered by the headless lifecycle check.'
    )
}
$cleanupProblems = @()
$lockers = @()
$currentApp = $null
function FindMain($procId) {
    $rootEl = [System.Windows.Automation.AutomationElement]::RootElement
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)
    return $rootEl.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
}
function FindDoc($win) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Document)
    return $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
}
function FindDialog($procId) {
    foreach ($line in [IOH]::Windows([uint32]$procId)) {
        $parts = $line -split '\|'
        if ($parts[1] -eq '#32770') { return [IntPtr][int64]$parts[0] }
    }
    return [IntPtr]::Zero
}
function FindDialogByTitle($procId, $title) {
    foreach ($line in [IOH]::Windows([uint32]$procId)) {
        $parts = $line -split '\|'
        if ($parts[1] -eq '#32770' -and $parts[2] -like "*$title*") { return [IntPtr][int64]$parts[0] }
    }
    return [IntPtr]::Zero
}
function WaitDialogByTitle($procId, $title, $timeoutMs) {
    $end = [DateTime]::UtcNow.AddMilliseconds($timeoutMs)
    do {
        $d = FindDialogByTitle $procId $title
        if ($d -ne [IntPtr]::Zero) { return $d }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $end)
    return [IntPtr]::Zero
}
function WaitNoDialog($procId, $timeoutMs) {
    $end = [DateTime]::UtcNow.AddMilliseconds($timeoutMs)
    do {
        if ((FindDialog $procId) -eq [IntPtr]::Zero) { return $true }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $end)
    return $false
}
function FindSmallOpenDialog($procId) {
    foreach ($line in [IOH]::Windows([uint32]$procId)) {
        $parts = $line -split '\|'
        if ($parts[1] -ne '#32770' -or $parts[2] -notlike '*打开*') { continue }
        $dims = $parts[3] -split ','
        if ([int]$dims[2] -lt 600) { return [IntPtr][int64]$parts[0] }
    }
    return [IntPtr]::Zero
}
function WaitSmallOpenGone($procId, $timeoutMs) {
    $end = [DateTime]::UtcNow.AddMilliseconds($timeoutMs)
    do {
        if ((FindSmallOpenDialog $procId) -eq [IntPtr]::Zero) { return $true }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $end)
    return $false
}
function GetChildById($hwnd, $id) {
    foreach ($line in [IOH]::Children($hwnd)) {
        $parts = $line -split '\|'
        if ([int]$parts[3] -eq $id) { return [IntPtr][int64]$parts[0] }
    }
    return [IntPtr]::Zero
}
function ClickChild($hwnd, $id) {
    $h = GetChildById $hwnd $id
    if ($h -eq [IntPtr]::Zero) { return $false }
    [IOH]::ClickHandle($h)
    return $true
}
function GetDialogButtons($hwnd) {
    $items = @()
    foreach ($line in [IOH]::Children($hwnd)) {
        $parts = $line -split '\|'
        if ($parts[1] -eq 'Button' -and $parts[4] -eq 'True') { $items += [ordered]@{ id = [int]$parts[3]; text = $parts[2] } }
    }
    return $items
}
function GetDialogText($hwnd) {
    $texts = @()
    foreach ($line in [IOH]::Children($hwnd)) {
        $parts = $line -split '\|'
        if ($parts[1] -eq 'Static' -and $parts[2]) { $texts += $parts[2] }
    }
    if ($texts.Count -eq 0) {
        try {
            $element = [System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
            $items = $element.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
            foreach ($item in $items) {
                if ($item.Current.ControlType -eq [System.Windows.Automation.ControlType]::Text -and $item.Current.Name) { $texts += $item.Current.Name }
            }
        }
        catch { }
    }
    return ($texts -join ' | ')
}
function Shot($hwnd, $name) {
    $file = Join-Path $ev $name
    $r = New-Object IOH+RECT
    [void][IOH]::GetWindowRect($hwnd, [ref]$r)
    if ($r.Right -le $r.Left -or $r.Bottom -le $r.Top) { return $false }
    $bmp = New-Object System.Drawing.Bitmap ($r.Right-$r.Left), ($r.Bottom-$r.Top)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.Left, $r.Top, 0, 0, $bmp.Size)
    $bmp.Save($file, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    $script:run.screenshots += $name
    return $true
}
function GetUiText($win, $automationId) {
    $e = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, $automationId)))
    if ($e) { return $e.Current.Name } else { return '' }
}
function GetDocText($win) {
    $doc = FindDoc $win
    if (-not $doc) { return '' }
    return $doc.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1)
}
function StartApp {
    $script:currentApp = Start-Process -FilePath $exe -PassThru
    for ($i=0; $i -lt 50 -and $script:currentApp.MainWindowHandle -eq [IntPtr]::Zero; $i++) { Start-Sleep -Milliseconds 200; $script:currentApp.Refresh() }
    if ($script:currentApp.MainWindowHandle -eq [IntPtr]::Zero) { throw 'Main window did not appear.' }
    $main = [IntPtr]$script:currentApp.MainWindowHandle
    [void][IOH]::SetForegroundWindow($main)
    $win = $null
    for ($i=0; $i -lt 30 -and $null -eq $win; $i++) { Start-Sleep -Milliseconds 200; $win = FindMain $script:currentApp.Id }
    if ($null -eq $win) { throw 'UI Automation main window was not exposed.' }
    return [pscustomobject]@{ Process = $script:currentApp; Main = $main; Win = $win }
}
function BringToFront($app) {
    for ($i=0; $i -lt 6; $i++) {
        [void][IOH]::SetForegroundWindow($app.Main)
        Start-Sleep -Milliseconds 150
        if ([IOH]::GetForegroundWindow() -eq $app.Main) { return $true }
        # A background process cannot always take the foreground directly. Clicking
        # the title bar also dismisses a Start menu or another overlay holding focus.
        $rect = New-Object 'IOH+RECT'
        [void][IOH]::GetWindowRect($app.Main, [ref]$rect)
        [IOH]::Click([int](($rect.Left + $rect.Right) / 2), $rect.Top + 12)
        Start-Sleep -Milliseconds 250
    }
    return ([IOH]::GetForegroundWindow() -eq $app.Main)
}
function FocusDoc($app) {
    if (-not (BringToFront $app)) { throw 'Main window did not take the foreground.' }
    $doc = $null
    for ($i=0; $i -lt 20 -and $null -eq $doc; $i++) { $doc = FindDoc $app.Win; if (-not $doc) { Start-Sleep -Milliseconds 150 } }
    if (-not $doc) { throw 'Editor document was not exposed.' }
    $doc.SetFocus()
    Start-Sleep -Milliseconds 200
}
function GetState($app) {
    $text = (GetDocText $app.Win).TrimEnd([char]13, [char]10)
    return [ordered]@{
        title = [IOH]::WindowTitle($app.Main)
        documentName = GetUiText $app.Win 'DocumentName'
        state = GetUiText $app.Win 'SaveState'
        characters = GetUiText $app.Win 'CharacterCount'
        text = $text
    }
}
function CloseApp($app) {
    if ($null -eq $app -or $app.Process.HasExited) { return $true }
    [void][IOH]::SetForegroundWindow($app.Main)
    $app.Process.CloseMainWindow() | Out-Null
    if ($app.Process.WaitForExit(3000)) { return $true }
    return $false
}
function OpenViaDialog($app, $filePath, $promptShot) {
    [void][IOH]::SetForegroundWindow($app.Main)
    Start-Sleep -Milliseconds 250
    [void][IOH]::Chord(0x11, 0x4F)
    $prompt = WaitDialogByTitle $app.Process.Id '未保存的更改' 1200
    $promptInfo = $null
    if ($prompt -ne [IntPtr]::Zero) {
        $promptInfo = [ordered]@{ title = [IOH]::WindowTitle($prompt); text = GetDialogText $prompt; buttons = GetDialogButtons $prompt; choice = '否(N) control id 7' }
        if ($promptShot) { [void](Shot $prompt $promptShot) }
        if (-not (ClickChild $prompt 7)) { throw 'No button (id 7) was not found for the open prompt.' }
    }
    $open = WaitDialogByTitle $app.Process.Id '打开' 5000
    if ($open -eq [IntPtr]::Zero) { throw 'Open dialog did not appear.' }
    Start-Sleep -Milliseconds 300
    [void][IOH]::SetForegroundWindow($open)
    $focus = [System.Windows.Automation.AutomationElement]::FocusedElement
    $focusId = $focus.Current.AutomationId
    if ($focusId -ne '1148') {
        $edit = [System.Windows.Automation.AutomationElement]::FromHandle($open).FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants,
            (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty, '1148')))
        if (-not $edit) { throw 'Open dialog filename edit (AutomationId 1148) was not found.' }
        $edit.SetFocus()
        Start-Sleep -Milliseconds 150
    }
    [void][IOH]::Chord(0x11, 0x41)
    [void][IOH]::TypeText($filePath)
    Start-Sleep -Milliseconds 350
    [void][IOH]::Key(0x0D)
    $range = WaitDialogByTitle $app.Process.Id '读取范围' 5000
    if ($range -ne [IntPtr]::Zero) {
        [void][IOH]::SetForegroundWindow($range)
        Start-Sleep -Milliseconds 250
        [void][IOH]::Key(0x0D)
        [void](WaitNoDialog $app.Process.Id 3000)
    }
    $targetName = [IO.Path]::GetFileName($filePath)
    $end = [DateTime]::UtcNow.AddSeconds(6)
    $fail = [IntPtr]::Zero
    do {
        $fail = FindDialogByTitle $app.Process.Id '打开失败'
        if ($fail -ne [IntPtr]::Zero) { break }
        if ((FindSmallOpenDialog $app.Process.Id) -ne [IntPtr]::Zero) { break }
        if ([IOH]::WindowTitle($app.Main) -like "*$targetName*") { break }
        Start-Sleep -Milliseconds 150
    } while ([DateTime]::UtcNow -lt $end)
    $failure = $null
    if ($fail -ne [IntPtr]::Zero) {
        $failure = [ordered]@{ title = [IOH]::WindowTitle($fail); text = GetDialogText $fail }
    }
    return [pscustomobject]@{
        Prompt = $promptInfo
        FocusedAutomationId = $focusId
        RangeShown = ($range -ne [IntPtr]::Zero)
        Failure = $failure
        FailureHandle = $fail
        MainTitle = [IOH]::WindowTitle($app.Main)
        OpenDialogStillOpen = ((FindDialogByTitle $app.Process.Id '打开') -ne [IntPtr]::Zero)
        Windows = [IOH]::Windows([uint32]$app.Process.Id)
    }
}
function AppendToOpenDocument($app, $text) {
    FocusDoc $app
    [void][IOH]::Chord(0x11, 0x23)
    Start-Sleep -Milliseconds 150
    [void][IOH]::TypeText($text)
    Start-Sleep -Milliseconds 300
}
function StartFileLock($path) {
    $env:IO_LOCK_FILE = $path
    $locker = Start-Process -FilePath 'powershell.exe' -ArgumentList '-NoProfile', '-Command', '$fs=[IO.File]::Open($env:IO_LOCK_FILE,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::None); Start-Sleep -Seconds 120; $fs.Dispose()' -PassThru -WindowStyle Hidden
    Remove-Item Env:IO_LOCK_FILE -ErrorAction SilentlyContinue
    $script:lockers += $locker
    $end = [DateTime]::UtcNow.AddSeconds(10)
    do {
        try {
            $probe = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
            $probe.Dispose()
        }
        catch { return $locker }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $end)
    throw "File lock was not acquired: $path"
}
function StopFileLock($locker, $path) {
    if ($null -ne $locker -and -not $locker.HasExited) {
        $locker.Kill()
        [void]$locker.WaitForExit(5000)
    }
    $end = [DateTime]::UtcNow.AddSeconds(10)
    do {
        try {
            $probe = [IO.File]::Open($path, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::None)
            $probe.Dispose()
            return
        }
        catch { Start-Sleep -Milliseconds 200 }
    } while ([DateTime]::UtcNow -lt $end)
    throw "File lock was not released: $path"
}
function FinishScenario($app, $name, $body) {
    $app = StartApp
    try {
        FocusDoc $app
        $scenario = [ordered]@{ name = $name }
        $script:run.scenarios += $scenario
        & $body $app $scenario
    }
    finally {
        if (-not $app.Process.HasExited) {
            $closed = CloseApp $app
            if (-not $closed) {
                $app.Process.Kill()
                $script:cleanupProblems += $name
                $script:run.limitations += "$name required forced process cleanup."
            }
        }
    }
}
$run.status = 'PASS'
try {
    $textOpen = '打开失败保留：当前文档。'
    FinishScenario $null 'open-failure-dirty-no-prompt' {
        param($app, $scenario)
        [void][IOH]::TypeText($textOpen)
        Start-Sleep -Milliseconds 300
        $before = GetState $app
        $scenario.before = $before
        [void](Shot $app.Main '01-open-dirty-before.png')
        [void][IOH]::Chord(0x11, 0x4F)
        $prompt = WaitDialogByTitle $app.Process.Id '未保存的更改' 4000
        if ($prompt -eq [IntPtr]::Zero) { throw 'Unsaved prompt did not appear before open.' }
        $scenario.unsavedPrompt = [ordered]@{ title = [IOH]::WindowTitle($prompt); text = GetDialogText $prompt; buttons = GetDialogButtons $prompt; choice = '否(N) control id 7' }
        [void](Shot $prompt '02-open-unsaved-prompt.png')
        if (-not (ClickChild $prompt 7)) { throw 'No button (id 7) was not found.' }
        $open = WaitDialogByTitle $app.Process.Id '打开' 5000
        if ($open -eq [IntPtr]::Zero) { throw 'Open dialog did not appear.' }
        Start-Sleep -Milliseconds 300
        $focus = [System.Windows.Automation.AutomationElement]::FocusedElement
        $scenario.openDialog = [ordered]@{ title = [IOH]::WindowTitle($open); focusedAutomationId = $focus.Current.AutomationId; focusedClass = $focus.Current.ClassName }
        [void](Shot $open '03-open-dialog-corrupt.png')
        [void][IOH]::TypeText($corrupt)
        Start-Sleep -Milliseconds 400
        [void][IOH]::Key(0x0D)
        $range = WaitDialogByTitle $app.Process.Id '读取范围' 5000
        if ($range -eq [IntPtr]::Zero) { throw 'Read-scope notice did not appear.' }
        $scenario.rangeNotice = [ordered]@{ title = [IOH]::WindowTitle($range); text = GetDialogText $range }
        [void](Shot $range '04-open-range-notice.png')
        [void][IOH]::SetForegroundWindow($range)
        Start-Sleep -Milliseconds 300
        [void][IOH]::Key(0x0D)
        [void](WaitNoDialog $app.Process.Id 3000)
        $fail = WaitDialogByTitle $app.Process.Id '打开失败' 5000
        if ($fail -eq [IntPtr]::Zero) { throw 'Open-failure dialog did not appear.' }
        $scenario.failureDialog = [ordered]@{ title = [IOH]::WindowTitle($fail); text = GetDialogText $fail }
        if ($scenario.failureDialog.text -notlike '*已损坏*' -or $scenario.failureDialog.text -notlike '*当前文档未改变*' -or $scenario.failureDialog.text -like '*File contains corrupted data*') {
            throw "Corrupt-file dialog is not localized or lacks preservation guidance: $($scenario.failureDialog.text)"
        }
        [void](Shot $fail '05-open-failure-corrupt.png')
        [void][IOH]::SetForegroundWindow($fail)
        Start-Sleep -Milliseconds 300
        [void][IOH]::Key(0x0D)
        [void](WaitNoDialog $app.Process.Id 3000)
        $after = GetState $app
        $scenario.afterFailure = $after
        [void](Shot $app.Main '06-open-failure-preserved-dirty.png')
        if ($after.title -ne $before.title) { throw "Title changed after failed open: $($after.title)" }
        if ($after.characters -ne $before.characters) { throw "Character count changed after failed open: $($after.characters)" }
        if ($after.text -ne $before.text) { throw 'Document text changed after failed open.' }
        if ($after.state -ne '有未保存的更改') { throw "Dirty state lost after failed open: $($after.state)" }
        [void][IOH]::SetForegroundWindow($app.Main)
        Start-Sleep -Milliseconds 300
        [void][IOH]::Chord(0x11, 0x53)
        $save = WaitDialogByTitle $app.Process.Id '另存为' 5000
        if ($save -eq [IntPtr]::Zero) { throw 'Save dialog did not appear for retained content.' }
        [void](Shot $save '07-retained-save-dialog.png')
        [void][IOH]::TypeText($retained)
        Start-Sleep -Milliseconds 400
        [void][IOH]::Key(0x0D)
        [void](WaitNoDialog $app.Process.Id 5000)
        $saved = GetState $app
        $scenario.retainedSave = [ordered]@{ path = $retained; title = $saved.title; state = $saved.state; characters = $saved.characters }
        [void](Shot $app.Main '08-retained-saved.png')
        if ($saved.title -notlike '*retained-after-failed-open.docx*' -or $saved.state -ne '已保存到本机') { throw 'Retained document was not saved as expected.' }
    }
    $textClean = '干净文档：基线。'
    FinishScenario $null 'open-failure-clean-unsupported' {
        param($app, $scenario)
        [void][IOH]::TypeText($textClean)
        Start-Sleep -Milliseconds 300
        [void][IOH]::Chord(0x11, 0x53)
        $save = WaitDialogByTitle $app.Process.Id '另存为' 5000
        if ($save -eq [IntPtr]::Zero) { throw 'Save dialog did not appear for clean baseline.' }
        [void][IOH]::TypeText($clean)
        Start-Sleep -Milliseconds 400
        [void][IOH]::Key(0x0D)
        [void](WaitNoDialog $app.Process.Id 5000)
        $before = GetState $app
        $scenario.before = $before
        [void](Shot $app.Main '09-clean-before-open.png')
        [void][IOH]::Chord(0x11, 0x4F)
        $unexpectedPrompt = WaitDialogByTitle $app.Process.Id '未保存的更改' 700
        $scenario.unsavedPromptShown = ($unexpectedPrompt -ne [IntPtr]::Zero)
        if ($scenario.unsavedPromptShown) { throw 'Clean document unexpectedly showed an unsaved prompt on open.' }
        $open = WaitDialogByTitle $app.Process.Id '打开' 5000
        if ($open -eq [IntPtr]::Zero) { throw 'Open dialog did not appear for clean document.' }
        Start-Sleep -Milliseconds 300
        [void][IOH]::TypeText($unsupported)
        Start-Sleep -Milliseconds 400
        [void][IOH]::Key(0x0D)
        $range = WaitDialogByTitle $app.Process.Id '读取范围' 5000
        if ($range -eq [IntPtr]::Zero) { throw 'Read-scope notice did not appear for unsupported file.' }
        [void](Shot $range '10-unsupported-range-notice.png')
        [void][IOH]::SetForegroundWindow($range)
        Start-Sleep -Milliseconds 300
        [void][IOH]::Key(0x0D)
        [void](WaitNoDialog $app.Process.Id 3000)
        $fail = WaitDialogByTitle $app.Process.Id '打开失败' 5000
        if ($fail -eq [IntPtr]::Zero) { throw 'Unsupported-file failure dialog did not appear.' }
        $scenario.failureDialog = [ordered]@{ title = [IOH]::WindowTitle($fail); text = GetDialogText $fail }
        if ($scenario.failureDialog.text -notlike '*不支持表格*' -or $scenario.failureDialog.text -notlike '*当前文档未改变*') {
            throw "Unsupported-file dialog is not localized or lacks preservation guidance: $($scenario.failureDialog.text)"
        }
        [void](Shot $fail '11-open-failure-unsupported.png')
        [void][IOH]::SetForegroundWindow($fail)
        Start-Sleep -Milliseconds 300
        [void][IOH]::Key(0x0D)
        [void](WaitNoDialog $app.Process.Id 3000)
        $after = GetState $app
        $scenario.afterFailure = $after
        [void](Shot $app.Main '12-clean-preserved-after-failure.png')
        if ($after.title -ne $before.title) { throw "Clean title changed after failed open: $($after.title)" }
        if ($after.characters -ne $before.characters -or $after.text -ne $before.text) { throw 'Clean document changed after failed open.' }
        if ($after.state -ne '已保存到本机' -or $after.title.Contains('*')) { throw 'Clean saved state changed after failed open.' }
    }
    $textNew = '不保存新建：丢弃。'
    FinishScenario $null 'new-no-save' {
        param($app, $scenario)
        [void][IOH]::TypeText($textNew)
        Start-Sleep -Milliseconds 300
        $scenario.before = GetState $app
        [void](Shot $app.Main '13-new-unsaved-before.png')
        [void][IOH]::Chord(0x11, 0x4E)
        $prompt = WaitDialogByTitle $app.Process.Id '未保存的更改' 4000
        if ($prompt -eq [IntPtr]::Zero) { throw 'New command did not show the unsaved prompt.' }
        $scenario.prompt = [ordered]@{ title = [IOH]::WindowTitle($prompt); text = GetDialogText $prompt; buttons = GetDialogButtons $prompt; choice = '否(N) control id 7' }
        [void](Shot $prompt '14-new-unsaved-prompt.png')
        if (-not (ClickChild $prompt 7)) { throw 'No button (id 7) was not found for New.' }
        $noDialogAfterNo = WaitNoDialog $app.Process.Id 3000
        $scenario.noDialogAfterNo = $noDialogAfterNo
        if (-not $noDialogAfterNo) { throw 'New/No left an unexpected dialog open (possibly Save As).' }
        $after = GetState $app
        $scenario.after = $after
        [void](Shot $app.Main '15-new-after-no.png')
        if ($after.characters -ne '0 字符') { throw "New/No did not clear the document: $($after.characters)" }
        if ($after.text) { $scenario.textReadbackNote = 'UIA TextPattern returned pre-New text; WPF provider did not refresh after replacing the FlowDocument. Screenshot and CharacterCount show the empty document.' }
        if ($after.title.Contains('*') -or $after.state -ne '新文档 · 尚未保存') { throw 'New/No left a dirty or saved state.' }
    }
    $textClose = '不保存关闭：丢弃。'
    FinishScenario $null 'close-no-save' {
        param($app, $scenario)
        [void][IOH]::TypeText($textClose)
        Start-Sleep -Milliseconds 300
        $scenario.before = GetState $app
        [void](Shot $app.Main '16-close-unsaved-before.png')
        [void][IOH]::SetForegroundWindow($app.Main)
        Start-Sleep -Milliseconds 300
        [void][IOH]::AltF4()
        $prompt = WaitDialogByTitle $app.Process.Id '未保存的更改' 4000
        if ($prompt -eq [IntPtr]::Zero) { throw 'Close did not show the unsaved prompt.' }
        $scenario.prompt = [ordered]@{ title = [IOH]::WindowTitle($prompt); text = GetDialogText $prompt; buttons = GetDialogButtons $prompt; choice = '否(N) control id 7' }
        [void](Shot $prompt '17-close-unsaved-prompt.png')
        if (-not (ClickChild $prompt 7)) { throw 'No button (id 7) was not found for Close.' }
        $exited = $app.Process.WaitForExit(5000)
        $scenario.processExited = $exited
        $scenario.exitCode = if ($exited) { $app.Process.ExitCode } else { $null }
        if (-not $exited) { throw 'Close/No did not exit the process.' }
    }
    FinishScenario $null 'opened-file-new-no-save' {
        param($app, $scenario)
        $opened = OpenViaDialog $app $clean $null
        $scenario.open = [ordered]@{ prompt = $opened.Prompt; rangeShown = $opened.RangeShown; failure = $opened.Failure; focusedAutomationId = $opened.FocusedAutomationId }
        if ($null -ne $opened.Prompt) { throw 'Opening a clean baseline from a clean untitled document showed an unsaved prompt.' }
        if ($null -ne $opened.Failure) { throw "Opening the clean baseline failed: $($opened.Failure.text)" }
        $loaded = GetState $app
        $scenario.afterOpen = $loaded
        if ($loaded.title -notlike '*clean-base.docx*' -or $loaded.state -ne '已打开 · 保存时创建副本' -or $loaded.characters -ne '8 字符')
            { throw 'Clean baseline was not opened and committed as expected.' }
        AppendToOpenDocument $app '未保存追加。'
        $before = GetState $app
        $scenario.beforeNew = $before
        $hashBefore = (Get-FileHash -LiteralPath $clean -Algorithm SHA256).Hash
        [void](Shot $app.Main '18-opened-new-unsaved-before.png')
        if ($before.characters -ne '14 字符' -or $before.state -ne '有未保存的更改' -or -not $before.title.Contains('*'))
            { throw "Opened-file edit was not dirty as expected: $($before.title) / $($before.state) / $($before.characters)" }
        [void][IOH]::Chord(0x11, 0x4E)
        $prompt = WaitDialogByTitle $app.Process.Id '未保存的更改' 4000
        if ($prompt -eq [IntPtr]::Zero) { throw 'New after opening a file did not show the unsaved prompt.' }
        $scenario.prompt = [ordered]@{ title = [IOH]::WindowTitle($prompt); text = GetDialogText $prompt; buttons = GetDialogButtons $prompt; choice = '否(N) control id 7' }
        [void](Shot $prompt '19-opened-new-unsaved-prompt.png')
        if (-not (ClickChild $prompt 7)) { throw 'No button (id 7) was not found for New after open.' }
        $scenario.noDialogAfterNo = WaitNoDialog $app.Process.Id 3000
        if (-not $scenario.noDialogAfterNo) { throw 'New/No after open left an unexpected dialog (possibly Save As).' }
        $after = GetState $app
        $scenario.afterNo = $after
        $hashAfter = (Get-FileHash -LiteralPath $clean -Algorithm SHA256).Hash
        $scenario.file = [ordered]@{ path = $clean; sha256Before = $hashBefore; sha256After = $hashAfter; unchanged = ($hashBefore -eq $hashAfter) }
        [void](Shot $app.Main '20-opened-new-after-no.png')
        if ($after.characters -ne '0 字符') { throw "New/No after open did not clear the document: $($after.characters)" }
        if ($after.title.Contains('*') -or $after.state -ne '新文档 · 尚未保存') { throw 'New/No after open left a dirty or saved state.' }
        if (-not $scenario.file.unchanged) { throw 'New/No after open changed the opened DOCX on disk.' }
    }
    FinishScenario $null 'opened-file-close-no-save' {
        param($app, $scenario)
        $opened = OpenViaDialog $app $clean $null
        $scenario.open = [ordered]@{ prompt = $opened.Prompt; rangeShown = $opened.RangeShown; failure = $opened.Failure }
        if ($null -ne $opened.Failure) { throw "Opening the clean baseline failed: $($opened.Failure.text)" }
        AppendToOpenDocument $app '关闭丢弃。'
        $before = GetState $app
        $scenario.before = $before
        $hashBefore = (Get-FileHash -LiteralPath $clean -Algorithm SHA256).Hash
        [void](Shot $app.Main '21-opened-close-unsaved-before.png')
        if ($before.characters -ne '13 字符' -or $before.state -ne '有未保存的更改' -or -not $before.title.Contains('*'))
            { throw "Opened-file close edit was not dirty as expected: $($before.title) / $($before.state) / $($before.characters)" }
        [void][IOH]::SetForegroundWindow($app.Main)
        Start-Sleep -Milliseconds 300
        [void][IOH]::AltF4()
        $prompt = WaitDialogByTitle $app.Process.Id '未保存的更改' 4000
        if ($prompt -eq [IntPtr]::Zero) { throw 'Close after opening a file did not show the unsaved prompt.' }
        $scenario.prompt = [ordered]@{ title = [IOH]::WindowTitle($prompt); text = GetDialogText $prompt; buttons = GetDialogButtons $prompt; choice = '否(N) control id 7' }
        [void](Shot $prompt '22-opened-close-unsaved-prompt.png')
        if (-not (ClickChild $prompt 7)) { throw 'No button (id 7) was not found for Close after open.' }
        $exited = $app.Process.WaitForExit(5000)
        $scenario.processExited = $exited
        $scenario.exitCode = if ($exited) { $app.Process.ExitCode } else { $null }
        if (-not $exited) { throw 'Close/No after open did not exit the process.' }
        if ($scenario.exitCode -ne 0) { throw "Close/No after open exited with code $($scenario.exitCode)." }
        $hashAfter = (Get-FileHash -LiteralPath $clean -Algorithm SHA256).Hash
        $scenario.file = [ordered]@{ path = $clean; sha256Before = $hashBefore; sha256After = $hashAfter; unchanged = ($hashBefore -eq $hashAfter) }
        if (-not $scenario.file.unchanged) { throw 'Close/No after open changed the opened DOCX on disk.' }
    }
    FinishScenario $null 'locked-open-native-rejection' {
        param($app, $scenario)
        [void][IOH]::TypeText('锁定打开保留：当前文档。')
        Start-Sleep -Milliseconds 300
        $before = GetState $app
        $scenario.before = $before
        [void](Shot $app.Main '23-locked-open-before.png')
        if ($before.characters -ne '12 字符' -or $before.state -ne '有未保存的更改')
            { throw "Locked-open baseline was not dirty as expected: $($before.state) / $($before.characters)" }
        Copy-Item -LiteralPath $clean -Destination $guiLocked -Force
        $hashBefore = (Get-FileHash -LiteralPath $guiLocked -Algorithm SHA256).Hash
        $locker = StartFileLock $guiLocked
        try {
            $attempt = OpenViaDialog $app $guiLocked $null
            $scenario.nativeAttempt = [ordered]@{
                prompt = $attempt.Prompt
                rangeShown = $attempt.RangeShown
                focusedAutomationId = $attempt.FocusedAutomationId
                failure = $attempt.Failure
                mainTitle = $attempt.MainTitle
                openDialogStillOpen = $attempt.OpenDialogStillOpen
                windows = $attempt.Windows
            }
            if ($null -ne $attempt.Failure) { throw 'Locked file unexpectedly reached the application open-failure path.' }
            $nativeError = FindSmallOpenDialog $app.Process.Id
            if ($nativeError -eq [IntPtr]::Zero) {
                if ($app.Process.HasExited) { throw "The application exited during the locked-file attempt (exit code $($app.Process.ExitCode))." }
                throw 'The native open dialog did not report the locked file.'
            }
            $scenario.nativeError = [ordered]@{ title = [IOH]::WindowTitle($nativeError); text = GetDialogText $nativeError; buttons = GetDialogButtons $nativeError; children = [IOH]::Children($nativeError) }
            [void](Shot $nativeError '24-locked-open-native-error.png')
            [void][IOH]::SetForegroundWindow($nativeError)
            Start-Sleep -Milliseconds 300
            [void][IOH]::Key(0x0D)
            if (-not (WaitSmallOpenGone $app.Process.Id 3000)) { throw 'The native locked-file error did not close.' }
            $openDialog = WaitDialogByTitle $app.Process.Id '打开' 3000
            if ($openDialog -eq [IntPtr]::Zero) { throw 'The open dialog closed unexpectedly after the native error.' }
            [void][IOH]::SetForegroundWindow($openDialog)
            Start-Sleep -Milliseconds 300
            [void][IOH]::Key(0x1B)
            if (-not (WaitNoDialog $app.Process.Id 3000)) { throw 'The open dialog did not close after cancellation.' }
            $after = GetState $app
            $scenario.afterNativeRejection = $after
            [void](Shot $app.Main '25-locked-open-preserved.png')
            if ($after.title -ne $before.title) { throw "Title changed after the native rejection: $($after.title)" }
            if ($after.characters -ne $before.characters -or $after.text -ne $before.text) { throw 'Document changed after the native rejection.' }
            if ($after.state -ne '有未保存的更改') { throw "Dirty state lost after the native rejection: $($after.state)" }
        }
        finally {
            StopFileLock $locker $guiLocked
        }
        $retry = OpenViaDialog $app $guiLocked $null
        $scenario.retry = [ordered]@{ prompt = $retry.Prompt; rangeShown = $retry.RangeShown; failure = $retry.Failure }
        if ($null -ne $retry.Failure) { throw "Open after lock release failed: $($retry.Failure.text)" }
        $afterRetry = GetState $app
        $scenario.afterRetry = $afterRetry
        [void](Shot $app.Main '26-locked-open-retry-success.png')
        $hashAfter = (Get-FileHash -LiteralPath $guiLocked -Algorithm SHA256).Hash
        $scenario.file = [ordered]@{ path = $guiLocked; sha256Before = $hashBefore; sha256After = $hashAfter; unchanged = ($hashBefore -eq $hashAfter) }
        if ($afterRetry.title -ne '独立文字 · gui-locked-open.docx' -or $afterRetry.state -ne '已打开 · 保存时创建副本' -or $afterRetry.characters -ne '8 字符')
            { throw "Open after lock release did not commit the file: $($afterRetry.title) / $($afterRetry.state) / $($afterRetry.characters)" }
        if (-not $scenario.file.unchanged) { throw 'Opening the lock file after release changed it on disk.' }
    }
    if ($cleanupProblems.Count -gt 0) { throw "Scenarios did not close cleanly: $($cleanupProblems -join ', ')" }
}
catch {
    $run.status = 'FAIL'
    $run.error = $_.Exception.Message
    if ($null -ne $currentApp -and -not $currentApp.HasExited -and $currentApp.MainWindowHandle -ne [IntPtr]::Zero) {
        [void](Shot ([IntPtr]$currentApp.MainWindowHandle) 'gui-failure-state.png')
    }
    throw
}
finally {
    if ($null -ne $currentApp -and -not $currentApp.HasExited) {
        $currentApp.Kill()
        $run.limitations += 'Acceptance process was still running at cleanup and was killed.'
    }
    foreach ($locker in $lockers) {
        if ($null -ne $locker -and -not $locker.HasExited) {
            $locker.Kill()
            $run.limitations += 'A file-lock helper process was still running at cleanup and was killed.'
        }
    }
    $run.finishedUtc = (Get-Date).ToUniversalTime().ToString('o')
    if ($run.status -eq 'RUNNING') { $run.status = 'FAIL' }
    $run | ConvertTo-Json -Depth 8 | Set-Content -Encoding utf8 (Join-Path $ev 'gui-run.json')
}
