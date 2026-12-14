using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace IndependentOffice.Writer;

internal sealed class DocumentGroup
{
    internal Guid Id { get; } = Guid.NewGuid();
    public string Name { get; internal set; }
    internal DocumentGroup(string name) => Name = name;
}
internal sealed class WorkspaceDocument
{
    internal MainWindow Window { get; }
    internal DocumentGroup Group { get; set; }
    internal int Number { get; }
    internal WorkspaceDocument(MainWindow window, DocumentGroup group, int number) { Window = window; Group = group; Number = number; }
}

// Each document keeps its own live editor/window, including native undo, selection and search.
// Background documents are minimized rather than hidden, so they remain reachable from Windows.
internal sealed class DocumentWorkspace
{
    private readonly List<DocumentGroup> groups = new();
    private readonly List<WorkspaceDocument> documents = new();
    private readonly bool showWindows;
    private int nextNumber;
    internal WorkspaceRecovery? Recovery {get;private set;}
    internal void EnableRecovery(string root)
    {
        Recovery=new WorkspaceRecovery(this,root);
        try { Recovery.Flush(Recovery.Capture(false)); }
        catch {Recovery.Dispose(); Recovery=null; throw;}
    }
    internal void Restore(RecoverySnapshot snapshot)
    {
        if(documents.Count!=0) throw new InvalidOperationException("请在空工作区恢复。");
        // Validate and construct every rich document before registering any windows.
        foreach(var draft in snapshot.Documents) DocumentBridge.ToFlow(TextDocument.FromBlocks(draft.Blocks) with {Page=draft.Page});
        groups.Clear(); foreach(var name in snapshot.Groups) groups.Add(new DocumentGroup(name));
        foreach(var draft in snapshot.Documents)
        {
            var window=new MainWindow(); window.RestoreRecovery(draft); Register(window,groups[draft.Group]);
            if(showWindows) window.Show();
        }
        if(documents.Count>0) Activate(documents[snapshot.Active].Window);
    }
    internal IReadOnlyList<DocumentGroup> Groups => groups;
    internal IReadOnlyList<WorkspaceDocument> Documents => documents;
    internal DocumentGroup DefaultGroup => groups[0];
    internal DocumentWorkspace(bool showWindows = true)
    {
        this.showWindows = showWindows;
        groups.Add(new DocumentGroup("工作区 1"));
    }
    internal DocumentGroup CreateGroup()
    {
        int index = 2;
        while (groups.Any(g => g.Name == $"工作区 {index}")) index++;
        var group = new DocumentGroup($"工作区 {index}"); groups.Add(group); NotifyChanged(); return group;
    }
    internal bool RenameGroup(DocumentGroup group, string name, out string error)
    {
        name = name.Trim();
        if (!groups.Contains(group) || name.Length is < 1 or > 24 || name.Any(char.IsControl))
        { error = "组名请输入 1–24 个字符"; return false; }
        if (groups.Any(g => g != group && string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase)))
        { error = "已有同名文档组"; return false; }
        group.Name = name; error = ""; NotifyChanged(); return true;
    }
    private void ValidateGroup(DocumentGroup group)
    {
        if (!groups.Contains(group)) throw new ArgumentException("文档组不属于当前工作区");
    }
    internal MainWindow NewDocument(DocumentGroup? group = null)
    {
        group ??= DefaultGroup; ValidateGroup(group);
        if (documents.Count >= 32) throw new InvalidOperationException("当前最多同时打开 32 份文档，请先关闭不使用的文档。");
        var window = new MainWindow(); Register(window, group); Activate(window); return window;
    }
    internal MainWindow OpenDocument(string fileName, DocumentGroup? group = null)
    {
        var fullPath = Path.GetFullPath(fileName);
        var existing = documents.FirstOrDefault(d => string.Equals(d.Window.WorkspaceFile, fullPath, StringComparison.OrdinalIgnoreCase));
        if (existing != null) { Activate(existing.Window); return existing.Window; }
        group ??= DefaultGroup; ValidateGroup(group);
        if (documents.Count >= 32) throw new InvalidOperationException("当前最多同时打开 32 份文档，请先关闭不使用的文档。");
        var window = new MainWindow();
        try { window.OpenDocument(fullPath); }
        catch { window.Close(); throw; }
        Register(window, group); Activate(window); return window;
    }
    private void Register(MainWindow window, DocumentGroup group)
    {
        var item = new WorkspaceDocument(window, group, ++nextNumber);
        documents.Add(item); window.AttachWorkspace(this, item);
        window.Closed += (_, _) => { documents.Remove(item); NotifyChanged(); if(documents.Count==0) Recovery?.Dispose(); };
        NotifyChanged();
    }
    internal void Activate(MainWindow window)
    {
        if (!documents.Any(d => d.Window == window)) return;
        window.HideWorkspace();
        if (!showWindows) return;
        if (!window.IsVisible) window.Show();
        if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
        window.Activate(); window.Editor.Focus();
    }
    internal void Move(WorkspaceDocument document, DocumentGroup group)
    {
        ValidateGroup(group);
        if (!documents.Contains(document)) return;
        document.Group = group; NotifyChanged();
    }
    internal void EnterGroup(DocumentGroup group)
    {
        ValidateGroup(group);
        var targets = documents.Where(d => d.Group == group).ToArray();
        if (targets.Length == 0) { NewDocument(group); return; }
        if (showWindows)
            foreach (var item in documents.Where(d => d.Group != group)) item.Window.WindowState = WindowState.Minimized;
        foreach (var item in targets) Activate(item.Window);
    }
    internal bool TileGroup(DocumentGroup group, out string message)
    {
        ValidateGroup(group);
        var targets = documents.Where(d => d.Group == group).Take(2).ToArray();
        var area = SystemParameters.WorkArea;
        if (targets.Length < 2) { message = "组内至少打开两份文档，才能并排显示"; return false; }
        if (area.Width < targets.Sum(d => d.Window.MinWidth) || area.Height < targets.Max(d => d.Window.MinHeight))
        { message = "当前屏幕空间不足以并排放下两个完整编辑窗口；可以通过卡片或 Ctrl+Tab 切换"; return false; }
        if (showWindows)
            for (int i = 0; i < targets.Length; i++)
            {
                var w = targets[i].Window; Activate(w); w.WindowState = WindowState.Normal;
                w.Left = area.Left + i * area.Width / 2; w.Top = area.Top;
                w.Width = area.Width / 2; w.Height = area.Height;
            }
        message = ""; return true;
    }
    internal MainWindow? Cycle(MainWindow current, bool previous)
    {
        int index = documents.FindIndex(d => d.Window == current);
        if (index < 0 || documents.Count < 2) return null;
        var next = documents[(index + (previous ? documents.Count - 1 : 1)) % documents.Count].Window;
        Activate(next); return next;
    }
    internal void CheckSaveTarget(MainWindow window, string destination)
    {
        var fullPath = Path.GetFullPath(destination);
        if (documents.Any(d => d.Window != window && string.Equals(d.Window.WorkspaceFile, fullPath, StringComparison.OrdinalIgnoreCase)))
            throw new IOException("此文件已在另一个文档窗口打开，请选择其他文件名保存，避免覆盖其编辑内容。");
    }
    internal void NotifyChanged()
    {
        foreach (var document in documents.ToArray()) document.Window.RefreshWorkspace();
    }
}
