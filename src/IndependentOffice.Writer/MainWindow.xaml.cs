using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Xml;
using DocumentFormat.OpenXml.Packaging;
using Microsoft.Win32;

namespace IndependentOffice.Writer;
public partial class MainWindow : Window
{
    private string? path;
    private string? openedName;
    private string? importNotice;
    private bool dirty;
    private bool focusMode;
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WindowBoundsHook);
    }
    // Borderless windows need explicit native working-area bounds to keep the
    // status bar above the taskbar, including on monitors with a different origin.
    private static IntPtr WindowBoundsHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message != 0x0024) return IntPtr.Zero; // WM_GETMINMAXINFO
        var monitor = MonitorFromWindow(hwnd, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return IntPtr.Zero;
        var bounds = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        bounds.MaxPosition = new NativePoint { X = info.Work.Left - info.Monitor.Left, Y = info.Work.Top - info.Monitor.Top };
        bounds.MaxSize = new NativePoint { X = info.Work.Right - info.Work.Left, Y = info.Work.Bottom - info.Work.Top };
        Marshal.StructureToPtr(bounds, lParam, false);
        handled = true;
        return IntPtr.Zero;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    public MainWindow()
    {
        InitializeComponent();
        InitializeAppearance();
        InitializeTypography();
        InitializePageControls();
        PagePresenter.PagesChanged += () => PageCountStatus.Text = $"第 {PagePresenter.CaretPage} / {PagePresenter.PageCount} 页";
        InitializeStories();
        InitializeAssistant();
        InitializeResize();
        Editor.PreviewMouseLeftButtonDown += FormulaMouseDown;
        Editor.PreviewMouseLeftButtonDown += (_, e) => {
            if (e.OriginalSource is System.Windows.Controls.Image image && image.Parent is InlineUIContainer picture)
            { SelectPicture(picture); e.Handled = true; }
        };
        Editor.Document = DocumentBridge.Empty(); MarkClean(); ResetHistory(); UpdateDocumentInfo(); UpdateFormattingState();
        CommandBindings.Add(new CommandBinding(ApplicationCommands.New, (_, _) => NewClick(this, new())));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Open, (_, _) => OpenClick(this, new())));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Save, (_, _) => Save()));
        CommandBindings.Add(new CommandBinding(ApplicationCommands.Print, (_, _) => OpenPrintPreview()));
        Editor.Focus();
    }
    private void EditorChanged(object sender, TextChangedEventArgs e)
    {
        if (resizeDrag != null) CancelResize();
        RefreshDirtyState(); UpdateTitle(); UpdateDocumentInfo(); UpdateFormattingState(); RefreshSearch(false);
    }
    private void UpdateTitle()
    {
        var name = path != null ? Path.GetFileName(path) : openedName ?? (workspaceDocument != null ? $"未命名文档 {workspaceDocument.Number}" : "未命名文档");
        Title = $"独立文字 · {name}{(dirty ? " *" : "")}";
        if (DocumentName == null || SaveState == null || SaveIndicator == null) return;
        DocumentName.Text = name;
        var state = dirty ? "有未保存的更改" : path != null ? "已保存到本机" : openedName != null ? "已打开 · 保存时创建副本" : "新文档 · 尚未保存";
        if (!dirty && path == null && openedName != null && !string.IsNullOrEmpty(importNotice)) state += " · " + importNotice;
        SaveState.Text = state;
        SaveState.ToolTip = path == null && !string.IsNullOrEmpty(importNotice) ? importNotice + "。原文件保持不变。" : state;
        SaveIndicator.Fill = new SolidColorBrush(dirty ? Color.FromRgb(213, 158, 59) : path != null ? Color.FromRgb(67, 167, 136) : Color.FromRgb(155, 165, 184));
        workspace?.NotifyChanged();
    }
    private static int CountCharacters(string text) => text.EnumerateRunes().Count(r => !Rune.IsWhiteSpace(r));
    private void UpdateDocumentInfo()
    {
        if (Editor == null || CharacterCount == null || SidebarCharacters == null || ParagraphCount == null || EmptyHint == null) return;
        var text = DocumentBridge.Text(Editor.Document.ContentStart, Editor.Document.ContentEnd);
        var count = CountCharacters(text);
        CharacterCount.Text = $"{count:N0} 字符";
        SidebarCharacters.Text = count.ToString("N0");
        ParagraphCount.Text = DocumentBridge.Paragraphs(Editor.Document).Count().ToString("N0");
        UpdateNavigation();
        UpdatePagePresentation();
        // Paragraph terminators are supplied by WPF even for an untouched document.
        EmptyHint.Visibility = text.TrimEnd('\r', '\n').Length == 0 && !Editor.Document.Blocks.OfType<System.Windows.Documents.List>().Any() &&
            !Editor.Document.Blocks.OfType<Table>().Any() &&
            !DocumentBridge.Paragraphs(Editor.Document).SelectMany(p => Equations(p.Inlines)).Any() &&
            !DocumentBridge.Paragraphs(Editor.Document).SelectMany(p => Pictures(p.Inlines)).Any() ? Visibility.Visible : Visibility.Collapsed;
    }
    private void EditorSelectionChanged(object sender, RoutedEventArgs e) => UpdateFormattingState();
    private void UpdateFormattingState()
    {
        if (Editor == null || BoldButton == null || LeftButton == null || CenterButton == null || RightButton == null || JustifyButton == null || SelectionInfo == null) return;
        var box = FormatTarget;
        var weight = box.Selection.GetPropertyValue(TextElement.FontWeightProperty);
        BoldButton.IsChecked = weight is FontWeight fontWeight && fontWeight.ToOpenTypeWeight() >= 700;
        var alignment = box.Selection.GetPropertyValue(Paragraph.TextAlignmentProperty);
        LeftButton.IsChecked = alignment is TextAlignment left && left == TextAlignment.Left;
        CenterButton.IsChecked = alignment is TextAlignment center && center == TextAlignment.Center;
        RightButton.IsChecked = alignment is TextAlignment right && right == TextAlignment.Right;
        JustifyButton.IsChecked = alignment is TextAlignment justify && justify == TextAlignment.Justify;
        var count = CountCharacters(DocumentBridge.Text(box.Selection.Start, box.Selection.End));
        SelectionInfo.Text = count > 0 ? $"已选择 {count:N0} 字符" : "";
        UpdateTypographyState();
        UpdateInspectorState();
        UpdateListState();
        UpdatePictureState();
        UpdateTableState();
        RefreshResizeOverlay();
    }
    private bool CanLeave()
    {
        if (!dirty) return true;
        var answer = MessageBox.Show(this, "保存当前文档的更改？", "未保存的更改", MessageBoxButton.YesNoCancel);
        return CanLeaveAfter(answer, Save);
    }
    // No always leaves without saving; Yes only leaves when Save reports success.
    internal static bool CanLeaveAfter(MessageBoxResult answer, Func<bool> save) =>
        answer == MessageBoxResult.No || (answer == MessageBoxResult.Yes && save());
    private void NewClick(object sender, RoutedEventArgs e)
    {
        if (workspace != null)
        {
            try { workspace.NewDocument(workspaceDocument?.Group); }
            catch (InvalidOperationException ex) { MessageBox.Show(this, ex.Message, "文档工作区"); }
            return;
        }
        if (!CanLeave()) return;
        Editor.Document = DocumentBridge.Empty(); path = null; sourceFile = null; openedName = null; importNotice = null; MarkClean(); ResetHistory(); UpdateDocumentInfo(); RefreshSearch(false); WorkspaceScroll.ScrollToTop(); Editor.Focus();
    }
    private void OpenClick(object sender, RoutedEventArgs e)
    {
        if (workspace != null) { OpenWorkspaceFiles(workspaceDocument?.Group); return; }
        if (!CanLeave()) return;
        var dialog = new OpenFileDialog { Filter = "DOCX 文档|*.docx" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            LoadDocument(dialog.FileName);
        }
        catch (Exception ex) { MessageBox.Show(this, DescribeOpenFailure(ex, dialog.FileName), OpenFailureTitle); }
    }
    internal const string OpenFailureTitle = "打开失败";
    // Keep the dialog actionable and truthful: LoadDocument commits only after
    // a successful read, so every failure path leaves the current document intact.
    internal static string DescribeOpenFailure(Exception ex, string fileName)
    {
        var name = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(name)) name = fileName;
        var nl = Environment.NewLine;
        const string preserved = "当前文档未改变。";
        string body;
        switch (ex)
        {
            case FileNotFoundException:
                body = $"找不到“{name}”。它可能已被移动、重命名或删除。{nl}{nl}{preserved}请确认文件仍在原位置，或选择其他 DOCX 文件。";
                break;
            case DirectoryNotFoundException:
                body = $"找不到“{name}”所在的文件夹。{nl}{nl}{preserved}请检查路径后重试，或选择其他 DOCX 文件。";
                break;
            case UnauthorizedAccessException:
                body = $"没有读取“{name}”的权限。{nl}{nl}{preserved}请检查文件或文件夹权限，或将文件复制到可访问的位置后重试。";
                break;
            case IOException:
                body = $"无法读取“{name}”。文件可能正被其他程序使用，或存储设备暂时不可用。{nl}{nl}{preserved}请关闭占用该文件的应用后重试，或选择其他文件。";
                break;
            case NotSupportedException:
                body = $"无法打开“{name}”。{nl}{ex.Message}{nl}{nl}{preserved}请选择受支持的基础格式 DOCX，或先在其他文字处理软件中另存为简化副本。";
                break;
            case FileFormatException:
            case OpenXmlPackageException:
            case InvalidDataException:
            case XmlException:
                body = $"“{name}”已损坏，或不是有效的 DOCX 文档。{nl}{nl}{preserved}请确认该文件能正常打开，或从备份恢复后重试。";
                break;
            default:
                body = $"无法打开“{name}”。发生了未预期的读取错误。{nl}{nl}{preserved}请稍后重试或选择其他 DOCX 文件。{nl}{nl}技术信息：{ex.GetType().Name}: {ex.Message}";
                break;
        }
        return body;
    }
    // Convert the whole file before touching editor state so a failed open
    // leaves the current document, path and dirty flag untouched.
    internal void LoadDocument(string fileName)
    {
        var loaded = DocxStore.Load(fileName);
        var flow = DocumentBridge.ToFlow(loaded);
        Editor.Document = flow;
        // Imported files save to a new path because only a formatting subset is supported.
        path = null; sourceFile = Path.GetFullPath(fileName); openedName = Path.GetFileName(fileName); importNotice = loaded.ImportNotice; MarkClean(); ResetHistory();
        UpdateDocumentInfo(); RefreshSearch(false); WorkspaceScroll.ScrollToTop(); Editor.Focus();
    }
    private void SaveClick(object sender, RoutedEventArgs e) => Save();
    private bool Save()
    {
        var destination = path;
        if (destination == null)
        {
            var dialog = new SaveFileDialog { Filter = "DOCX 文档|*.docx", DefaultExt = ".docx", AddExtension = true };
            if (dialog.ShowDialog(this) != true) return false;
            destination = dialog.FileName;
        }
        try
        {
            SaveDocument(destination); return true;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "保存失败"); return false; }
    }
    internal void SaveDocument(string destination)
    {
        workspace?.CheckSaveTarget(this, destination);
        DocxStore.Save(destination, DocumentBridge.FromFlow(Editor.Document));
        path = Path.GetFullPath(destination); openedName = Path.GetFileName(destination); importNotice = null; MarkClean();
    }
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if(workspace?.Recovery?.Suspended==true) return;
        if(!CanLeave()) {e.Cancel=true;return;}
        // Preserve previous valid recovery on write failure; allow ordinary close
        // only after an explicit choice. Never silently lose a failed final checkpoint.
        if(workspace?.Recovery is {} recovery && !recovery.PrepareClose(this))
            e.Cancel=MessageBox.Show(this,"恢复副本未能更新。仍要关闭此文档吗？","恢复副本保存失败",MessageBoxButton.YesNo)==MessageBoxResult.No;
    }
    private void MinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    private void MaximizeClick(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    private void CloseClick(object sender, RoutedEventArgs e) => Close();
    private void WindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowFrame != null) WindowFrame.CornerRadius = WindowState == WindowState.Maximized ? new CornerRadius(0) : new CornerRadius(10);
    }
    private void FocusClick(object sender, RoutedEventArgs e)
    {
        HideWorkspace();
        focusMode = !focusMode;
        UpdateShellLayout();
        FocusLabel.Text = focusMode ? "退出专注" : "专注";
        Editor.Focus();
    }
    private void WindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && storyActive && PagePresenter.StoryEditor.IsKeyboardFocusWithin)
        { CloseStory(); e.Handled = true; return; }
        if (WorkspaceKey(e)) { e.Handled = true; return; }
        if (TableKey(e)) { e.Handled = true; return; }
        if (ListKey(e)) { e.Handled = true; return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.K && Editor.IsKeyboardFocusWithin)
        { ShowHyperlinkDialog(SelectedHyperlink()); e.Handled = true; return; }
        if (Keyboard.Modifiers == ModifierKeys.Control && (e.Key == Key.F || e.Key == Key.H))
        { ShowSearch(e.Key == Key.H); e.Handled = true; return; }
        if (e.Key == Key.F3 && SearchQuery.Text.Length > 0)
        { FindNextMatch(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; return; }
        if (e.Key == Key.F11) { FocusClick(sender, e); e.Handled = true; }
    }
    private void BackToTopClick(object sender, RoutedEventArgs e)
    {
        Editor.CaretPosition = Editor.Document.ContentStart; WorkspaceScroll.ScrollToTop(); Editor.Focus();
    }
    private void ZoomChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (ZoomLabel != null) ZoomLabel.Text = $"{e.NewValue:P0}";
    }
    private void ZoomOutClick(object sender, RoutedEventArgs e) => ZoomControl.Value = Math.Max(ZoomControl.Minimum, ZoomControl.Value - 0.1);
    private void ZoomInClick(object sender, RoutedEventArgs e) => ZoomControl.Value = Math.Min(ZoomControl.Maximum, ZoomControl.Value + 0.1);
    private void ZoomResetClick(object sender, RoutedEventArgs e) => ZoomControl.Value = 1;
}
