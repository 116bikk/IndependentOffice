using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using IndependentOffice.Writer;

internal static class ShellChecks
{
    private static void Require(bool ok, string message) { if (!ok) throw new Exception(message); }
    private static TextDocument Capture(MainWindow w) => DocumentBridge.FromFlow(w.Editor.Document);
    private static string Snapshot(MainWindow w) => JsonSerializer.Serialize(Capture(w));
    internal static List<string> Desktop(string root)
    {
        var file = Path.Combine(root, "desktop-ui.docx");
        var expected = new TextDocument(new() { new(ParagraphAlignment.Center,
            new() { new("新版界面验收：中文格式保持一致。", true, FontSizePoints: 18) }, SpaceBefore: 12, ExactLineHeight: 24) });
        Require(JsonSerializer.Serialize(expected) == JsonSerializer.Serialize(DocxStore.Load(file)), "Desktop UI document differs from observed values");
        var w = new MainWindow(); w.Editor.ApplyTemplate(); w.LoadDocument(file); w.Editor.SelectAll();
        Require(Snapshot(w) == JsonSerializer.Serialize(expected) && w.BeforeSpacing.Text == "12" && w.LineSpacingChoice.Text == "24" &&
            w.SizeChoice.Text == "小二" && w.BoldButton.IsChecked == true && w.CenterButton.IsChecked == true, "Desktop UI reopen lost model or inspector state");
        using var package = WordprocessingDocument.Open(file, false);
        var errors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).ToArray();
        Require(errors.Length == 0, "Desktop UI DOCX schema invalid");
        XNamespace ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var xml = XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
        Require(xml.Descendants(ns + "t").Single().Value == "新版界面验收：中文格式保持一致。" &&
            (string?)xml.Descendants(ns + "jc").Single().Attribute(ns + "val") == "center" &&
            (string?)xml.Descendants(ns + "sz").Single().Attribute(ns + "val") == "36" &&
            (string?)xml.Descendants(ns + "spacing").Single().Attribute(ns + "before") == "240" &&
            (string?)xml.Descendants(ns + "spacing").Single().Attribute(ns + "line") == "480" &&
            (string?)xml.Descendants(ns + "spacing").Single().Attribute(ns + "lineRule") == "exact" &&
            xml.Descendants(ns + "b").Any(), "Independent desktop UI XML assertions failed");
        xml.Save(Path.Combine(root, "desktop-ui.xml"));
        return new() { "PASS: desktop-created Chinese/bold/18-point/center/12-point-before/24-point-exact DOCX restores exact model and inspector",
            "PASS: desktop UI DOCX schema and independent XML prove exact text, character formatting and paragraph layout" };
    }
    internal static List<string> Run(string root, bool verify)
    {
        var results = new List<string>();
        var path = Path.Combine(root, "inspector-roundtrip.docx");
        if (verify)
        {
            var restored = DocxStore.Load(path);
            Require(restored.Paragraphs[0].SpaceBefore == 12 && restored.Paragraphs[0].SpaceAfter == 8 &&
                restored.Paragraphs[0].Segments[0].Bold && restored.Paragraphs[0].Alignment == ParagraphAlignment.Center,
                "Inspector formatting lost on new-process reopening");
            var w = new MainWindow(); w.Editor.ApplyTemplate(); w.LoadDocument(path);
            w.Editor.SelectAll();
            Require(w.BeforeSpacing.Text == "12" && w.AfterSpacing.Text == "8" && w.BoldButton.IsChecked == true &&
                w.CenterButton.IsChecked == true, "Inspector not restored from opened DOCX");
            results.Add("PASS: fresh process restores text/bold/alignment/spacing and synchronizes inspector from saved DOCX");
            return results;
        }
        var sample = new TextDocument(new() { new(ParagraphAlignment.Left, new() { new("界面验收：中文与格式同步。", false) }) });
        var seed = Path.Combine(root, "inspector-seed.docx"); DocxStore.Save(seed, sample);
        var window = new MainWindow(); window.Editor.ApplyTemplate(); window.LoadDocument(seed); window.Editor.SelectAll();
        window.BeforeSpacing.Text = "12"; Require(window.ApplyInspectorSpacing(window.BeforeSpacing), "Before spacing failed");
        window.AfterSpacing.Text = "8"; Require(window.ApplyInspectorSpacing(window.AfterSpacing), "After spacing failed");
        Require(Capture(window).Paragraphs.Single().SpaceBefore == 12 && Capture(window).Paragraphs.Single().SpaceAfter == 8,
            "Inspector spacing changed wrong values");
        window.Editor.Undo(); Require(Capture(window).Paragraphs.Single().SpaceAfter == 0, "Spacing not single undo");
        window.Editor.Redo(); Require(window.AfterSpacing.Text == "8", "Redo did not synchronize inspector");
        results.Add("PASS: inspector applies exact paragraph spacing in one undo unit and follows undo/redo");
        var saved = Snapshot(window);
        foreach (var bad in new[] { "abc", "201", "0.01", "NaN", "" })
        {
            window.BeforeSpacing.Text = bad;
            Require(!window.ApplyInspectorSpacing(window.BeforeSpacing) && Snapshot(window) == saved && window.InspectorStatus.Text.Length > 0,
                "Invalid inspector input modified document");
        }
        results.Add("PASS: invalid/out-of-range/non-twip inspector input preserves document and reports error");
        EditingCommands.ToggleBold.Execute(null, window.Editor); EditingCommands.AlignCenter.Execute(null, window.Editor);
        Require(window.BoldButton.IsChecked == true && window.CenterButton.IsChecked == true,
            "Toolbar state lost after editing commands");
        window.SaveDocument(path);
        Require(!window.Title.EndsWith(" *"), "Save not clean");
        results.Add("PASS: shared editor commands synchronize formatting states and save text/bold/alignment/spacing");
        var before = Snapshot(window);
        window.FocusButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Require(window.CommandBar.Visibility == Visibility.Collapsed && window.SidebarColumn.Width.Value == 0 && window.InspectorColumn.Width.Value == 0,
            "Focus mode did not hide all three panels");
        window.FocusButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Require(window.CommandRow.Height.Value == 78 && Snapshot(window) == before && !window.Title.EndsWith(" *"), "Focus mode mutated content or failed to restore toolbar");
        results.Add("PASS: focus mode hides/restores capsule and panels without changing document or save state");
        var nav = window.DocumentItems.Children.OfType<Button>().Single();
        var selectionBefore = window.Editor.Selection.Text;
        nav.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Require(window.Editor.Selection.Text == selectionBefore && Snapshot(window) == before && nav.Tag == window,
            "Document sidebar changed selection/content or did not refer to the document");
        results.Add("PASS: document sidebar replaces paragraph previews and preserves current selection, formatting and content");
        Demo(root);
        return results;
    }
    private static void Demo(string root)
    {
        TextParagraph P(string text, double size = 12, bool bold = false, double before = 0, double after = 10) =>
            new(ParagraphAlignment.Left, new() { new(text, bold, FontFamily: size >= 19 ? "宋体" : "Microsoft YaHei", FontSizePoints: size) }, SpaceBefore: before, SpaceAfter: after);
        var table = TableBridge.Create(3, 3);
        var cells = new[] { "阶段", "状态", "说明", "界面设计", "已完成", "磨砂工具栏与格式面板", "编辑体验", "持续完善", "文字、图片、表格与公式" };
        for (var i = 0; i < cells.Length; i++) table.Rows[i / 3].Cells[i % 3].Paragraphs[0] = P(cells[i], 11, i < 3, after: 6);
        DocxStore.Save(Path.Combine(root, "界面体验.docx"), TextDocument.FromBlocks(new DocumentBlock[] {
            P("独立文字 · 界面体验样本", 10, after: 20),
            P("让想法，自然成文。", 30, true, after: 16),
            P("从一页清晰的文字开始，记录值得被看见的想法。", 14, after: 24),
            P("专注每一次表达", 19, true, after: 12),
            P("简洁的工具，安静的画布。常用格式触手可及，让文字、图片、表格与公式自然融入同一份文档。", after: 14),
            P("顶部工具栏保留常用操作，右侧面板提供细致排版。使用 F11 进入专注模式，把更多空间留给内容。", after: 22),
            table,
            P("自然流畅的书写体验", 19, true, before: 24, after: 14),
            P("选中文字，尝试调整粗体、字号或对齐方式；也可以在段落之间切换，观察格式面板同步更新。", after: 20),
            new TextParagraph(ParagraphAlignment.Left, new() { new("表达一个简单的公式：  ", false, FontSizePoints: 12),
                new("", false, Equation: new(EquationKind.Fraction, "a+b", "2")) }, SpaceAfter: 18),
            P("此文件是本项目自建的界面体验样本，可自由修改。", 10)
        }));
    }
}
