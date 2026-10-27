using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using IndependentOffice.Writer;

internal static class WorkspaceChecks
{
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    private static string Capture(MainWindow w) => JsonSerializer.Serialize(DocumentBridge.FromFlow(w.Editor.Document));
    private static TextDocument Sample(string text) => new(new() { new(ParagraphAlignment.Left, new() { new(text, false) }) });
    internal static List<string> Desktop(string root)
    {
        var path = Path.Combine(root, "desktop-background.docx");
        var expected = Sample("文档甲：保留编辑与撤销。后台编辑保留。");
        Require(JsonSerializer.Serialize(DocxStore.Load(path)) == JsonSerializer.Serialize(expected), "Actual desktop background-edit sample differs");
        var manager = new DocumentWorkspace(false); var window = manager.OpenDocument(path);
        Require(Capture(window) == JsonSerializer.Serialize(expected), "Desktop sample failed workspace/WPF reopen");
        using var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(path, false);
        Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(), "Desktop background-edit DOCX schema invalid");
        File.WriteAllText(Path.Combine(root, "desktop-background.xml"), package.MainDocumentPart!.Document.OuterXml);
        return new() { "PASS: actual desktop-edited/background-switched/undo-redone/saved Chinese DOCX reopens in a fresh workspace with exact content/formatting and valid schema" };
    }
    internal static List<string> Run(string root, bool verify)
    {
        var aPath = Path.Combine(root, "document-a.docx"); var bPath = Path.Combine(root, "document-b.docx");
        if (verify)
        {
            var workspace = new DocumentWorkspace(false);
            var a = workspace.OpenDocument(Path.Combine(root, "saved-a.docx"));
            var b = workspace.OpenDocument(Path.Combine(root, "saved-b.docx"));
            Require(a != b && workspace.Documents.Count == 2 && Capture(a) == File.ReadAllText(Path.Combine(root, "expected-a.json")) &&
                Capture(b) == File.ReadAllText(Path.Combine(root, "expected-b.json")), "Separate-process multi-document reopen lost content/formatting");
            return new() { "PASS: fresh process reopens two independent saved DOCX documents with exact Chinese content and formatting" };
        }
        DocxStore.Save(aPath, Sample("文档甲：保留编辑与撤销。")); DocxStore.Save(bPath, Sample("文档乙：保留独立选区。"));
        var manager = new DocumentWorkspace(false); var aWindow = manager.OpenDocument(aPath); var bWindow = manager.OpenDocument(bPath);
        aWindow.Editor.ApplyTemplate(); bWindow.Editor.ApplyTemplate();
        var aFlow = aWindow.Editor.Document; var bFlow = bWindow.Editor.Document; var aOriginal = Capture(aWindow); var bOriginal = Capture(bWindow);
        Require(manager.Documents.Count == 2 && aFlow != bFlow && aWindow != bWindow, "Documents shared an editor/model");
        aWindow.Editor.SelectAll(); EditingCommands.ToggleBold.Execute(null, aWindow.Editor);
        aWindow.SearchQuery.Text = "甲"; bWindow.SearchQuery.Text = "乙"; aWindow.ZoomControl.Value = 1.2; bWindow.ZoomControl.Value = 0.8;
        var aEdited = Capture(aWindow); var aSelection = aWindow.Editor.Selection.Text;
        Require(aWindow.WorkspaceDirty && !bWindow.WorkspaceDirty && Capture(bWindow) == bOriginal, "Editing A contaminated B");
        manager.Cycle(aWindow, false); manager.Cycle(bWindow, true);
        Require(ReferenceEquals(aFlow, aWindow.Editor.Document) && ReferenceEquals(bFlow, bWindow.Editor.Document) &&
            aWindow.Editor.Selection.Text == aSelection && aWindow.SearchQuery.Text == "甲" && bWindow.SearchQuery.Text == "乙" &&
            aWindow.ZoomControl.Value == 1.2 && bWindow.ZoomControl.Value == 0.8, "Switching lost live editor state");
        var results = new List<string> { "PASS: two documents keep independent live editors, selection, search, zoom and dirty state across switching" };
        aWindow.Editor.Undo(); Require(Capture(aWindow) == aOriginal && !aWindow.WorkspaceDirty && Capture(bWindow) == bOriginal, "Independent undo failed");
        aWindow.Editor.Redo(); Require(Capture(aWindow) == aEdited, "Independent redo failed");
        results.Add("PASS: background document undo/redo and saved checkpoint remain independent of other documents");
        var duplicate = manager.OpenDocument(Path.Combine(root, ".", "document-a.docx"));
        Require(ReferenceEquals(duplicate, aWindow) && manager.Documents.Count == 2 && Capture(aWindow) == aEdited, "Duplicate open replaced unsaved content");
        results.Add("PASS: reopening an already-open normalized path activates the same dirty document without reload or duplicate");
        var blank = manager.NewDocument();
        Require(manager.Documents.Count == 3 && blank.WorkspaceFile == null && !blank.WorkspaceDirty &&
            Capture(aWindow) == aEdited && blank.DocumentName.Text.StartsWith("未命名文档 "), "New document replaced dirty document or lost distinct name");
        blank.Close(); Require(manager.Documents.Count == 2, "Clean blank close changed existing document count");
        results.Add("PASS: new document receives a distinct live editor/name and leaves existing unsaved work intact");
        var group = manager.CreateGroup(); Require(manager.RenameGroup(group, "项目材料", out _), "Group rename failed");
        Require(!manager.RenameGroup(group, " ", out _) && !manager.RenameGroup(group, manager.DefaultGroup.Name, out _) && group.Name == "项目材料", "Invalid group name accepted");
        manager.Move(manager.Documents.Single(d => d.Window == aWindow), group); manager.EnterGroup(group);
        Require(manager.Documents.Single(d => d.Window == aWindow).Group == group && Capture(aWindow) == aEdited && ReferenceEquals(aFlow, aWindow.Editor.Document), "Group move reconstructed editor");
        results.Add("PASS: create/rename/move/enter groups preserve original editor and reject blank or duplicate group names");
        var broken = Path.Combine(root, "corrupt.docx"); File.WriteAllText(broken, "not a package");
        bool failed = false; try { manager.OpenDocument(broken, group); } catch { failed = true; }
        Require(failed && manager.Documents.Count == 2 && Capture(aWindow) == aEdited && Capture(bWindow) == bOriginal, "Failed open changed existing documents or registered a broken window");
        results.Add("PASS: failed open leaves all existing documents and workspace membership unchanged");
        var bytes = File.ReadAllBytes(bPath); failed = false;
        try { aWindow.SaveDocument(bPath); } catch (IOException) { failed = true; }
        Require(failed && File.ReadAllBytes(bPath).SequenceEqual(bytes) && aWindow.WorkspaceDirty && Capture(bWindow) == bOriginal, "Cross-window save overwrote another open document");
        aWindow.SaveDocument(Path.Combine(root, "saved-a.docx")); bWindow.SaveDocument(Path.Combine(root, "saved-b.docx"));
        File.WriteAllText(Path.Combine(root, "expected-a.json"), Capture(aWindow)); File.WriteAllText(Path.Combine(root, "expected-b.json"), Capture(bWindow));
        results.Add("PASS: save refuses another open document's path, while independent destinations persist exact content and clear only their own checkpoint");
        aWindow.WorkspaceButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Require(aWindow.WorkspaceOverlay.Visibility == Visibility.Visible && aWindow.WorkspaceCards.Children.Count == 1 && aWindow.WorkspaceGroups.Children.Count == 2,
            "Workspace overview not populated from actual groups/documents");
        manager.Cycle(aWindow, false); Require(bWindow.WorkspaceOverlay.Visibility == Visibility.Collapsed, "Document activation left overview blocking editor");
        var empty = manager.CreateGroup(); Require(!manager.TileGroup(empty, out var error) && error.Length > 0, "Empty group allowed tiling");
        results.Add("PASS: overview renders real grouped documents and group tiling reports insufficient documents without mutation");
        CancelEventHandler cancel = (_, e) => e.Cancel = true; bWindow.Closing += cancel; bWindow.Close();
        Require(manager.Documents.Count == 2 && ReferenceEquals(bFlow, bWindow.Editor.Document), "Cancelled close removed document");
        bWindow.Closing -= cancel; bWindow.Close(); Require(manager.Documents.Count == 1 && manager.Documents[0].Window == aWindow, "Closing one document removed another");
        aWindow.Close(); Require(manager.Documents.Count == 0, "Closed windows remained registered");
        results.Add("PASS: cancelled close keeps document registered; successful close removes only that window and final close leaves no registered documents");
        return results;
    }
}
