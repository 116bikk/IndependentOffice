using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using IndependentOffice.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;

internal static class HyperlinkChecks
{
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }

    // Diagnostic only. Printed and flushed before the edit assertion can throw.
    private static void DumpEditor(string stage, MainWindow window, Hyperlink? saved)
    {
        var text = new StringBuilder();
        text.Append("HYPERLINK-DIAG stage=").Append(stage).Append('\n');
        try
        {
            var document = window.Editor.Document;
            var links = new List<Hyperlink>();
            var paragraphIndex = 0;
            foreach (var paragraph in DocumentBridge.Paragraphs(document))
            {
                text.Append(" paragraph=").Append(paragraphIndex).Append('\n');
                DumpInlines(paragraph.Inlines, 0, links, text);
                paragraphIndex++;
            }
            text.Append(" caret ").Append(DescribePointer(window.Editor.CaretPosition)).Append('\n');
            text.Append(" selectionEmpty=").Append(window.Editor.Selection.IsEmpty ? "true" : "false");
            text.Append(" start ").Append(DescribePointer(window.Editor.Selection.Start));
            text.Append(" end ").Append(DescribePointer(window.Editor.Selection.End)).Append('\n');
            Hyperlink? selected = null;
            try { selected = window.SelectedHyperlink(); }
            catch (Exception ex) { text.Append(" selectedHyperlink=threw:").Append(ex.GetType().Name).Append('\n'); }
            if (selected == null) text.Append(" selectedHyperlink=null\n");
            else text.Append(" selectedHyperlink=index:").Append(IndexOf(links, selected)).Append('\n');
            text.Append(" savedLink=").Append(DescribeSaved(saved, document, links)).Append('\n');
            try
            {
                var model = DocumentBridge.FromFlow(document);
                var paragraphNumber = 0;
                foreach (var paragraph in model.Paragraphs)
                {
                    text.Append(" modelParagraph=").Append(paragraphNumber).Append(" segments=").Append(paragraph.Segments.Count).Append('\n');
                    string? previous = null;
                    var group = 0;
                    for (var i = 0; i < paragraph.Segments.Count; i++)
                    {
                        var segment = paragraph.Segments[i];
                        var signature = LinkSignature(segment.Link);
                        if (segment.Link != null && signature != previous) group++;
                        if (segment.Link == null) previous = null;
                        else previous = signature;
                        text.Append("  segment[").Append(i).Append("] text=").Append(Show(segment.Text));
                        text.Append(" bold=").Append(segment.Bold ? "true" : "false");
                        text.Append(" italic=").Append(segment.Italic ? "true" : "false");
                        text.Append(" underline=").Append(segment.Underline ? "true" : "false");
                        text.Append(" font=").Append(Show(segment.FontFamily));
                        text.Append(" size=").Append(segment.FontSizePoints.ToString("0.###", CultureInfo.InvariantCulture));
                        text.Append(" linkGroup=").Append(segment.Link == null ? "none" : group.ToString(CultureInfo.InvariantCulture));
                        text.Append(" link=").Append(signature).Append('\n');
                    }
                    paragraphNumber++;
                }
            }
            catch (Exception ex)
            {
                text.Append(" model=threw:").Append(ex.GetType().Name).Append(' ').Append(Show(ex.Message)).Append('\n');
            }
        }
        catch (Exception ex)
        {
            text.Append(" dump=threw:").Append(ex.GetType().Name).Append(' ').Append(Show(ex.Message)).Append('\n');
        }
        var output = text.ToString();
        Console.Out.Write(output);
        Console.Out.Flush();
        Console.Error.Write(output);
        Console.Error.Flush();
    }

    private static void DumpInlines(InlineCollection inlines, int depth, List<Hyperlink> links, StringBuilder text)
    {
        var index = 0;
        var runGroup = 0;
        string? previousKey = null;
        foreach (var inline in inlines)
        {
            text.Append("  inline depth=").Append(depth).Append(" index=").Append(index);
            text.Append(" type=").Append(inline.GetType().Name);
            text.Append(" parent=").Append(inline.Parent?.GetType().Name ?? "null");
            if (inline is Hyperlink link)
            {
                if (!links.Contains(link)) links.Add(link);
                text.Append(" linkIndex=").Append(links.IndexOf(link));
                text.Append(" navigate=").Append(Show(link.NavigateUri?.OriginalString));
                text.Append(" target=").Append(ReadTarget(link)).Append('\n');
                DumpInlines(link.Inlines, depth + 1, links, text);
                previousKey = null;
            }
            else if (inline is Run run)
            {
                var key = RunKey(run);
                if (previousKey != null && key != previousKey) runGroup++;
                if (previousKey == null) runGroup = 0;
                previousKey = key;
                text.Append(" text=").Append(Show(run.Text));
                text.Append(" runGroup=").Append(runGroup);
                text.Append(' ').Append(key).Append('\n');
            }
            else if (inline is Span span)
            {
                text.Append('\n');
                DumpInlines(span.Inlines, depth + 1, links, text);
                previousKey = null;
            }
            else text.Append('\n');
            index++;
        }
    }

    private static string RunKey(Run run)
    {
        var underline = run.TextDecorations != null && run.TextDecorations.Any(item => item.Location == TextDecorationLocation.Underline);
        return "bold=" + (run.FontWeight.ToOpenTypeWeight() >= 700 ? "true" : "false")
            + " italic=" + (run.FontStyle == FontStyles.Italic || run.FontStyle == FontStyles.Oblique ? "true" : "false")
            + " underline=" + (underline ? "true" : "false")
            + " font=" + Show(run.FontFamily?.Source)
            + " size=" + run.FontSize.ToString("0.###", CultureInfo.InvariantCulture);
    }

    private static string ReadTarget(Hyperlink link)
    {
        try
        {
            var data = Hyperlinks.Read(link);
            return LinkSignature(data);
        }
        catch (Exception ex) { return "read-threw:" + ex.GetType().Name; }
    }

    private static string LinkSignature(HyperlinkData? link)
    {
        if (link == null) return "none";
        return "kind=" + link.Kind
            + " target=" + Show(link.Target)
            + " anchor=" + Show(link.Anchor)
            + " tooltip=" + Show(link.Tooltip)
            + " history=" + (link.History ? "true" : "false")
            + " frame=" + Show(link.TargetFrame)
            + " docLocation=" + Show(link.DocLocation)
            + " preservedText=" + Show(link.PreservedText)
            + " preservedRel=" + Show(link.PreservedRelationshipTarget)
            + " preservedMarkupChars=" + (link.PreservedMarkup?.Length ?? 0).ToString(CultureInfo.InvariantCulture);
    }

    private static string DescribeSaved(Hyperlink? saved, FlowDocument document, List<Hyperlink> links)
    {
        if (saved == null) return "none";
        var parent = saved.Parent == null ? "null" : saved.Parent.GetType().Name;
        var same = "unchecked";
        try { same = saved.ElementStart.IsInSameDocument(document.ContentStart) ? "yes" : "no"; }
        catch (Exception ex) { same = "threw:" + ex.GetType().Name; }
        return "parent=" + parent + " inWalk=" + (links.Contains(saved) ? "yes" : "no") + " index=" + IndexOf(links, saved) + " sameDocument=" + same;
    }

    private static string DescribePointer(TextPointer pointer)
    {
        var parent = pointer.Parent;
        var offset = "na";
        var runText = "";
        if (parent is Run run)
        {
            runText = run.Text;
            try { offset = run.ContentStart.GetOffsetToPosition(pointer).ToString(CultureInfo.InvariantCulture); }
            catch (Exception ex) { offset = "threw:" + ex.GetType().Name; }
        }
        return "parent=" + (parent?.GetType().Name ?? "null")
            + " runText=" + Show(runText)
            + " offset=" + offset
            + " back=" + pointer.GetPointerContext(LogicalDirection.Backward)
            + " fwd=" + pointer.GetPointerContext(LogicalDirection.Forward);
    }

    private static int IndexOf(List<Hyperlink> links, Hyperlink link)
    {
        for (var i = 0; i < links.Count; i++) if (ReferenceEquals(links[i], link)) return i;
        return -1;
    }

    private static string Show(string? value) => value == null ? "" : value.Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    private static string Json(TextDocument document) => JsonSerializer.Serialize(document);
    private static void Equal(TextDocument expected, TextDocument actual) => Require(Json(expected) == Json(actual), "Hyperlink document differs: " + Json(actual));

    internal static List<string> Run(string root, bool verify)
    {
        Directory.CreateDirectory(root);
        var results = new List<string>();
        var authored = Authored();
        var path = Path.Combine(root, "hyperlink-authored.docx");
        if (verify)
        {
            Equal(authored, DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));
            results.Add("PASS: separate process reopens web, mail, file and in-document hyperlinks with display text and targets");
            var next = Path.Combine(root, "hyperlink-authored-second.docx");
            DocxStore.Save(next, DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));
            Equal(authored, DocxStore.Load(next));
            results.Add("PASS: second-generation hyperlink DOCX keeps targets, tooltips and mixed formatting");
            return results;
        }
        Equal(authored, DocumentBridge.FromFlow(DocumentBridge.ToFlow(authored)));
        results.Add("PASS: WPF hyperlink round-trip keeps web, mail, file, in-document targets, tooltips and bold inside a link");
        DocxStore.Save(path, authored);
        Equal(authored, DocxStore.Load(path));
        using (var package = WordprocessingDocument.Open(path, false))
        {
            var errors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).ToList();
            Require(errors.Count == 0, "Hyperlink schema invalid: " + string.Join(";", errors.Select(error => error.Description)));
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            var xml = XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
            var links = xml.Descendants(w + "hyperlink").ToList();
            Require(links.Count == 4, "Expected four hyperlink elements, got " + links.Count);
            Require(links.All(link => link.Attribute(r + "id") != null || link.Attribute(w + "anchor") != null), "Hyperlink is missing a target");
            Require(package.MainDocumentPart.HyperlinkRelationships.Any(item => item.Uri.OriginalString.Contains("example.com/docs", StringComparison.Ordinal)), "Web relationship missing");
            Require(package.MainDocumentPart.StyleDefinitionsPart?.Styles?.Elements<W.Style>().Any(style => style.StyleId?.Value == "Hyperlink") == true, "Hyperlink character style missing");
            File.WriteAllText(Path.Combine(root, "hyperlink-authored.xml"), package.MainDocumentPart.Document.OuterXml);
        }
        results.Add("PASS: saved hyperlinks are schema-valid, use relationships or anchors, and define the Hyperlink character style");

        var word = Path.Combine(root, "word-like-links.docx");
        WriteWordLike(word);
        var wordBytes = File.ReadAllBytes(word);
        var wordLoaded = DocxStore.Load(word);
        Require(wordBytes.SequenceEqual(File.ReadAllBytes(word)), "Loading a Word-like hyperlink file changed the original bytes");
        var wordLink = wordLoaded.Paragraphs[0].Segments.Single(segment => segment.Text == "独立文字说明").Link;
        Require(wordLink is { Kind: HyperlinkKind.Web, Target: "https://example.com/docs", Tooltip: "打开示例", History: true }, "Word-like web link target, tooltip or history changed");
        Require(wordLoaded.Paragraphs[0].Segments.Single(segment => segment.Text == "独立文字说明").FontFamily == "宋体" &&
            Math.Abs(wordLoaded.Paragraphs[0].Segments.Single(segment => segment.Text == "独立文字说明").FontSizePoints - 10.5) < 0.001 &&
            wordLoaded.Paragraphs[0].Segments.Single(segment => segment.Text == "粗体链接").Bold, "Word-like direct formatting was not read from the hyperlink runs");
        var wordSaved = Path.Combine(root, "word-like-links-roundtrip.docx");
        DocxStore.Save(wordSaved, wordLoaded);
        Equal(wordLoaded, DocxStore.Load(wordSaved));
        results.Add("PASS: Word-like http hyperlink, Hyperlink style, east-Asian font, tooltip and history round-trip without rewriting the source file");

        var wps = Path.Combine(root, "wps-like-links.docx");
        WriteWpsLike(wps);
        var wpsLoaded = DocxStore.Load(wps);
        Require(wpsLoaded.Paragraphs[0].Segments.Single(segment => segment.Link?.Kind == HyperlinkKind.Web).Link!.Target == "https://www.wps.cn/help/writer", "WPS-like web target changed");
        Require(wpsLoaded.Paragraphs[1].Segments.Single(segment => segment.Link?.Kind == HyperlinkKind.File).Link!.Target.Contains("notes.docx", StringComparison.Ordinal), "WPS-like file target changed");
        Require(wpsLoaded.Paragraphs[2].Segments.Single(segment => segment.Link?.Kind == HyperlinkKind.Internal).Link!.Anchor == "概述", "In-document anchor was not kept");
        var wpsSaved = Path.Combine(root, "wps-like-links-roundtrip.docx");
        DocxStore.Save(wpsSaved, wpsLoaded);
        Equal(wpsLoaded, DocxStore.Load(wpsSaved));
        results.Add("PASS: WPS-like character style id, file link and in-document anchor round-trip");

        var field = Path.Combine(root, "simple-hyperlink-field.docx");
        WriteSimpleField(field);
        var fieldLoaded = DocxStore.Load(field);
        Require(fieldLoaded.Paragraphs[0].Segments.Single(segment => segment.Text == "字段链接").Link is { Kind: HyperlinkKind.Web, Target: "https://example.com/simple-field" }, "Simple HYPERLINK field was not read");
        var fieldSaved = Path.Combine(root, "simple-hyperlink-field-roundtrip.docx");
        DocxStore.Save(fieldSaved, fieldLoaded);
        using (var package = WordprocessingDocument.Open(fieldSaved, false))
        {
            Require(!package.MainDocumentPart!.Document.InnerXml.Contains("instrText", StringComparison.Ordinal) &&
                package.MainDocumentPart.HyperlinkRelationships.Any(item => item.Uri.OriginalString.Contains("simple-field", StringComparison.Ordinal)),
                "Simple HYPERLINK field did not become a hyperlink element");
        }
        results.Add("PASS: a simple HYPERLINK field becomes an editable hyperlink and keeps its target");

        var keep = Path.Combine(root, "preserved-hyperlink-field.docx");
        WritePreservedField(keep);
        var keepLoaded = DocxStore.Load(keep);
        Require(keepLoaded.Paragraphs[0].Segments.Any(segment => segment.Link?.Kind == HyperlinkKind.Preserved && segment.Text == "保留字段"), "Unsupported HYPERLINK switch was dropped");
        var keepSaved = Path.Combine(root, "preserved-hyperlink-field-roundtrip.docx");
        DocxStore.Save(keepSaved, keepLoaded);
        using (var package = WordprocessingDocument.Open(keepSaved, false))
        {
            var xml = package.MainDocumentPart!.Document.InnerXml;
            Require(xml.Contains("instrText", StringComparison.Ordinal) && xml.Contains("\\n", StringComparison.Ordinal) && xml.Contains("keep-field", StringComparison.Ordinal), "Saving dropped the unsupported HYPERLINK field switch");
        }
        var keepAgain = DocxStore.Load(keepSaved);
        var keepSecond = Path.Combine(root, "preserved-hyperlink-field-second.docx");
        DocxStore.Save(keepSecond, keepAgain);
        using (var package = WordprocessingDocument.Open(keepSecond, false))
            Require(package.MainDocumentPart!.Document.InnerXml.Contains("\\n", StringComparison.Ordinal), "Second save dropped the preserved field");
        results.Add("PASS: a HYPERLINK field with an unknown switch is preserved on save instead of being dropped");

        var revision = Path.Combine(root, "preserved-revision-link.docx");
        WriteRevisionLink(revision);
        var revisionBytes = File.ReadAllBytes(revision);
        var revisionLoaded = DocxStore.Load(revision);
        Require(revisionBytes.SequenceEqual(File.ReadAllBytes(revision)), "Loading a revision hyperlink changed the original bytes");
        Require(revisionLoaded.Paragraphs[0].Segments.Any(segment => segment.Link?.Kind == HyperlinkKind.Preserved && segment.Text == "修订链接" && segment.Link.PreservedMarkup!.Contains("ins", StringComparison.Ordinal)), "Revision inside a hyperlink was flattened");
        var revisionFlow = DocumentBridge.ToFlow(revisionLoaded);
        var revisionLink = DocumentBridge.Paragraphs(revisionFlow).SelectMany(paragraph => paragraph.Inlines.OfType<Hyperlink>()).Single();
        var xaml = System.Windows.Markup.XamlWriter.Save(revisionLink);
        var restored = (Hyperlink)System.Windows.Markup.XamlReader.Parse(xaml, true);
        Require(Hyperlinks.Read(restored).PreservedMarkup!.Contains("修订链接", StringComparison.Ordinal), "XAML undo carrier lost the preserved hyperlink");
        var revisionSaved = Path.Combine(root, "preserved-revision-link-roundtrip.docx");
        DocxStore.Save(revisionSaved, DocumentBridge.FromFlow(revisionFlow));
        using (var package = WordprocessingDocument.Open(revisionSaved, false))
        {
            var document = package.MainDocumentPart!.Document;
            Require(document.Descendants().Any(node => node.LocalName == "ins"), "Saving removed the revision wrapper");
            Require(package.MainDocumentPart.HyperlinkRelationships.Any(item => item.Uri.OriginalString.Contains("revision-link", StringComparison.Ordinal)), "Saving removed the revision link target");
        }
        results.Add("PASS: a hyperlink wrapped in a revision is preserved through WPF and save, and the XAML payload survives a restrictive reader");

        var plain = Path.Combine(root, "hyperlink-plain.docx");
        var baseline = new TextDocument(new() { new(ParagraphAlignment.Left, new() { new("前后", false) }) });
        DocxStore.Save(plain, baseline);
        var window = new MainWindow();
        window.Editor.ApplyTemplate();
        window.LoadDocument(plain);
        var run = (Run)((Paragraph)window.Editor.Document.Blocks.FirstBlock).Inlines.FirstInline;
        window.Editor.Selection.Select(run.ContentStart.GetPositionAtOffset(1)!, run.ContentStart.GetPositionAtOffset(1)!);
        window.ApplyHyperlink("说明", "https://example.com/docs", "打开示例");
        // Unproven premise, recorded here and not treated as a fix: more than one model
        // segment with Link != null means a leftover second WPF Hyperlink. One hyperlink
        // can also contain several runs, and the saved link reference can leave the tree.
        DumpEditor("after-insert", window, null);
        var inserted = DocumentBridge.FromFlow(window.Editor.Document);
        Require(inserted.Paragraphs[0].Segments.Count == 3 && inserted.Paragraphs[0].Segments[0].Text == "前" && inserted.Paragraphs[0].Segments[2].Text == "后" &&
            inserted.Paragraphs[0].Segments[1].Link is { Kind: HyperlinkKind.Web, Target: "https://example.com/docs", Tooltip: "打开示例" } && inserted.Paragraphs[0].Segments[1].Text == "说明",
            "Inserting a hyperlink did not keep the surrounding Chinese text");
        Require(window.InsertMenuButton.ContextMenu.Items.OfType<MenuItem>().Any(item => item.Header as string == "超链接…"), "Insert menu is missing 超链接");
        Require(window.Editor.Undo(), "Hyperlink insert undo missing");
        DumpEditor("after-undo", window, null);
        Equal(baseline, DocumentBridge.FromFlow(window.Editor.Document));
        Require(!window.Title.EndsWith(" *", StringComparison.Ordinal), "Insert undo did not return to a clean document");
        var rejected = false;
        try { window.ApplyHyperlink("说明", "不是链接"); }
        catch (InvalidDataException) { rejected = true; }
        Require(rejected && !window.Title.EndsWith(" *", StringComparison.Ordinal), "Invalid hyperlink target changed the clean document");
        Require(window.Editor.Redo(), "Hyperlink insert redo missing");
        var link = DocumentBridge.Paragraphs(window.Editor.Document).SelectMany(paragraph => paragraph.Inlines.OfType<Hyperlink>()).Single();
        DumpEditor("after-redo", window, link);
        window.Editor.CaretPosition = link.ContentStart.GetPositionAtOffset(1) ?? link.ContentStart;
        DumpEditor("after-caret", window, link);
        window.ApplyHyperlink("新说明", "mailto:editor@example.com");
        DumpEditor("after-edit", window, link);
        var edited = DocumentBridge.FromFlow(window.Editor.Document);
        Require(edited.Paragraphs[0].Segments.Single(segment => segment.Link != null).Link is { Kind: HyperlinkKind.Mail } && edited.Paragraphs[0].Segments.Single(segment => segment.Link != null).Text == "新说明", "Editing the hyperlink did not replace the target and display text");
        Require(window.Editor.Undo(), "Hyperlink edit undo missing");
        Require(DocumentBridge.FromFlow(window.Editor.Document).Paragraphs[0].Segments.Single(segment => segment.Link != null).Text == "说明", "Edit undo did not restore the previous link text");
        Require(window.Editor.Redo(), "Hyperlink edit redo missing");
        var menu = window.CreateEditorContextMenu(DocumentBridge.Paragraphs(window.Editor.Document).SelectMany(paragraph => paragraph.Inlines.OfType<Hyperlink>()).Single(), false);
        Require(menu.Items.OfType<MenuItem>().Any(item => item.Header as string == "编辑超链接…") && menu.Items.OfType<MenuItem>().Any(item => item.Header as string == "删除超链接"), "Hyperlink context menu is missing edit or remove");
        menu.Items.OfType<MenuItem>().Single(item => item.Header as string == "删除超链接").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        var removed = DocumentBridge.FromFlow(window.Editor.Document);
        Require(!removed.Paragraphs[0].Segments.Any(segment => segment.Link != null) && string.Concat(removed.Paragraphs[0].Segments.Select(segment => segment.Text)) == "前新说明后", "Removing a hyperlink dropped its display text");
        Require(window.Editor.Undo(), "Hyperlink remove undo missing");
        window.SaveDocument(Path.Combine(root, "hyperlink-editor.docx"));
        var savedEditor = DocxStore.Load(Path.Combine(root, "hyperlink-editor.docx"));
        Require(savedEditor.Paragraphs[0].Segments.Single(segment => segment.Link != null).Link!.Kind == HyperlinkKind.Mail, "Editor save lost the mailto link");
        results.Add("PASS: editor insert, invalid target, edit, undo, redo and remove keep one text container and the surrounding Chinese text");

        var searchFlow = DocumentBridge.ToFlow(inserted);
        var inside = DocumentSearch.Find(searchFlow, "说明", true).Single();
        DocumentSearch.Replace(inside, "文档");
        var replaced = DocumentBridge.FromFlow(searchFlow);
        Require(replaced.Paragraphs[0].Segments.Single(segment => segment.Link != null) is { Text: "文档", Link.Target: "https://example.com/docs" }, "Replacing text inside a hyperlink dropped the target");
        var blocked = false;
        try { DocumentSearch.Replace(DocumentSearch.Find(searchFlow, "前文档", true).Single(), "替换"); }
        catch (InvalidOperationException) { blocked = true; }
        Require(blocked && DocumentBridge.FromFlow(searchFlow).Paragraphs[0].Segments.Single(segment => segment.Link != null).Text == "文档", "A replacement across a hyperlink boundary changed the link");
        results.Add("PASS: replacement inside a hyperlink keeps the target, and a match that crosses the link is refused");

        var notice = Path.Combine(root, "hyperlink-with-unmodeled-parts.docx");
        WriteNoticePackage(notice);
        var noticeBytes = File.ReadAllBytes(notice);
        window.LoadDocument(notice);
        Require(noticeBytes.SequenceEqual(File.ReadAllBytes(notice)), "Opening a file with a header changed the original bytes");
        Require(window.SaveState.Text.Contains("保存时创建副本", StringComparison.Ordinal) && window.SaveState.Text.Contains("页眉页脚", StringComparison.Ordinal) && window.SaveState.Text.Contains("脚注", StringComparison.Ordinal) && window.SaveState.Text.Contains("批注", StringComparison.Ordinal), "Import notice did not name the unmodeled stories");
        var copy = Path.Combine(root, "hyperlink-notice-copy.docx");
        window.SaveDocument(copy);
        Require(noticeBytes.SequenceEqual(File.ReadAllBytes(notice)), "Saving the copy overwrote the imported original");
        using (var package = WordprocessingDocument.Open(copy, false))
        {
            Require(!package.MainDocumentPart!.HeaderParts.Any() && package.MainDocumentPart.FootnotesPart == null && package.MainDocumentPart.WordprocessingCommentsPart == null, "The saved copy still claims to contain header, footnote or comment parts");
            Require(package.MainDocumentPart.HyperlinkRelationships.Any(item => item.Uri.OriginalString.Contains("example.com/docs", StringComparison.Ordinal)), "The saved copy lost the body hyperlink");
        }
        results.Add("PASS: headers, footnotes and comments stay out of the saved copy, the original file is unchanged, and the body hyperlink remains");

        foreach (var (name, write) in new (string, Action<string>)[] { ("page-field.docx", WritePageField), ("revision-paragraph.docx", WriteDeletedParagraph), ("link-drawing.docx", WriteLinkDrawing), ("styled-run.docx", WriteStyledRun), ("auto-table.docx", WriteAutoTable) })
        {
            var refused = Path.Combine(root, name);
            write(refused);
            var before = File.ReadAllBytes(refused);
            var failed = false;
            try { DocxStore.Load(refused); }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException) { failed = true; }
            Require(failed && before.SequenceEqual(File.ReadAllBytes(refused)), name + " was opened or its bytes changed");
        }
        results.Add("PASS: page fields, paragraph revisions, drawings inside links, character styles and unsupported tables are still refused without changing the file");
        window.Close();
        return results;
    }

    private static TextDocument Authored()
    {
        var web = new HyperlinkData(HyperlinkKind.Web, "https://example.com/docs", Tooltip: "打开示例", History: true);
        var mail = new HyperlinkData(HyperlinkKind.Mail, "mailto:editor@example.com", History: true);
        var file = new HyperlinkData(HyperlinkKind.File, "notes/readme.docx", History: true);
        var anchor = new HyperlinkData(HyperlinkKind.Internal, "概述", "概述", History: true);
        var table = TableBridge.Create(1, 1);
        table.Rows[0].Cells[0].Paragraphs[0] = new TextParagraph(ParagraphAlignment.Left, new() { new("格内链接", false, Link: anchor) });
        return TextDocument.FromBlocks(new DocumentBlock[]
        {
            new TextParagraph(ParagraphAlignment.Left, new() { new("前文", false), new("网页", true, Link: web), new("普通", false), new("邮箱", false, true, Link: mail) }),
            new TextParagraph(ParagraphAlignment.Left, new() { new("文件", false, Link: file) }, ListKind: ListKind.Bullet, ListId: 1),
            table
        });
    }

    private static void WriteWordLike(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var styles = main.AddNewPart<StyleDefinitionsPart>();
        styles.Styles = new W.Styles(new W.Style(new W.StyleName { Val = "Hyperlink" }, new W.UIPriority { Val = 99 }, new W.UnhideWhenUsed(),
            new W.StyleRunProperties(new W.Color { Val = "0563C1" }, new W.Underline { Val = W.UnderlineValues.Single }))
        { Type = W.StyleValues.Character, StyleId = "Hyperlink" });
        styles.Styles.Save();
        var rel = main.AddHyperlinkRelationship(new Uri("https://example.com/docs"), true);
        var link = new W.Hyperlink { Id = rel.Id, Tooltip = "打开示例", History = new OnOffValue(true) };
        link.Append(LinkRun("独立文字说明", false));
        link.Append(LinkRun("粗体链接", true));
        main.Document = new W.Document(new W.Body(
            new W.Paragraph(new W.BookmarkStart { Id = "0", Name = "_GoBack" }, new W.ProofError { Type = W.ProofingErrorValues.SpellStart },
                new W.Run(new W.Text("详见")), link, new W.Run(new W.Text("。")), new W.BookmarkEnd { Id = "0" })));
        main.Document.Save();
    }

    private static W.Run LinkRun(string text, bool bold)
    {
        var properties = new W.RunProperties(
            new W.RunStyle { Val = "Hyperlink" },
            new W.RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", EastAsia = "宋体", ComplexScript = "Calibri" },
            new W.Color { Val = "0563C1" },
            new W.FontSize { Val = "21" }, new W.FontSizeComplexScript { Val = "21" },
            new W.Underline { Val = W.UnderlineValues.Single });
        if (bold) properties.InsertAt(new W.Bold(), 2);
        return new W.Run(properties, new W.Text(text));
    }

    private static void WriteWpsLike(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var styles = main.AddNewPart<StyleDefinitionsPart>();
        styles.Styles = new W.Styles(new W.Style(new W.StyleName { Val = "Hyperlink" }, new W.UIPriority { Val = 99 },
            new W.StyleRunProperties(new W.Color { Val = "0000FF" }, new W.Underline { Val = W.UnderlineValues.Single }))
        { Type = W.StyleValues.Character, StyleId = "a" });
        styles.Styles.Save();
        var web = main.AddHyperlinkRelationship(new Uri("https://www.wps.cn/help/writer"), true);
        var file = main.AddHyperlinkRelationship(new Uri("file:///C:/Users/Public/notes.docx"), true);
        W.Run Styled(string text) => new(new W.RunProperties(
            new W.RunStyle { Val = "a" },
            new W.RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", EastAsia = "宋体", ComplexScript = "Times New Roman" },
            new W.Color { Val = "0000FF" },
            new W.FontSize { Val = "21" },
            new W.Underline { Val = W.UnderlineValues.Single }), new W.Text(text));
        main.Document = new W.Document(new W.Body(
            new W.Paragraph(new W.Hyperlink(Styled("WPS 帮助")) { Id = web.Id, History = new OnOffValue(true) }),
            new W.Paragraph(new W.Hyperlink(Styled("本地笔记")) { Id = file.Id, History = new OnOffValue(true) }),
            new W.Paragraph(new W.Hyperlink(Styled("见概述")) { Anchor = "概述", History = new OnOffValue(true) })));
        main.Document.Save();
    }

    private static void WriteSimpleField(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var paragraph = new W.Paragraph(
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin }),
            new W.Run(new W.FieldCode { Text = " HYPERLINK \"https://example.com/simple-field\" ", Space = SpaceProcessingModeValues.Preserve }),
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate }),
            new W.Run(new W.RunProperties(new W.RunStyle { Val = "Hyperlink" }, new W.Underline { Val = W.UnderlineValues.Single }), new W.Text("字段链接")),
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.End }));
        main.Document = new W.Document(new W.Body(paragraph));
        main.Document.Save();
    }

    private static void WritePreservedField(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var paragraph = new W.Paragraph(
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin }),
            new W.Run(new W.FieldCode { Text = " HYPERLINK \"https://example.com/keep-field\" \\n ", Space = SpaceProcessingModeValues.Preserve }),
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate }),
            new W.Run(new W.Text("保留字段")),
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.End }));
        main.Document = new W.Document(new W.Body(paragraph));
        main.Document.Save();
    }

    private static void WriteRevisionLink(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var rel = main.AddHyperlinkRelationship(new Uri("https://example.com/revision-link"), true);
        var inserted = new W.InsertedRun { Author = "编辑", Id = "1" };
        inserted.Append(new W.Run(new W.Text("修订链接")));
        var link = new W.Hyperlink(inserted) { Id = rel.Id, History = new OnOffValue(true) };
        main.Document = new W.Document(new W.Body(new W.Paragraph(link)));
        main.Document.Save();
    }

    private static void WriteNoticePackage(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var header = main.AddNewPart<HeaderPart>();
        header.Header = new W.Header(new W.Paragraph(new W.Run(new W.Text("页眉文字"))));
        header.Header.Save();
        var notes = main.AddNewPart<FootnotesPart>();
        notes.Footnotes = new W.Footnotes(new W.Footnote(new W.Paragraph(new W.Run(new W.Text("脚注正文")))) { Id = 1 });
        notes.Footnotes.Save();
        var comments = main.AddNewPart<WordprocessingCommentsPart>();
        comments.Comments = new W.Comments(new W.Comment(new W.Paragraph(new W.Run(new W.Text("一条批注")))) { Author = "甲", Id = "1" });
        comments.Comments.Save();
        var rel = main.AddHyperlinkRelationship(new Uri("https://example.com/docs"), true);
        main.Document = new W.Document(new W.Body(new W.Paragraph(new W.Hyperlink(new W.Run(new W.Text("正文链接"))) { Id = rel.Id })));
        main.Document.Save();
    }

    private static void WritePageField(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        main.Document = new W.Document(new W.Body(new W.Paragraph(
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin }),
            new W.Run(new W.FieldCode { Text = " PAGE ", Space = SpaceProcessingModeValues.Preserve }),
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate }),
            new W.Run(new W.Text("1")),
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.End }))));
        main.Document.Save();
    }

    private static void WriteDeletedParagraph(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var deleted = new W.DeletedRun { Author = "编辑", Id = "2" };
        deleted.Append(new W.Run(new W.DeletedText { Text = "被删文字" }));
        main.Document = new W.Document(new W.Body(new W.Paragraph(deleted)));
        main.Document.Save();
    }

    private static void WriteLinkDrawing(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var rel = main.AddHyperlinkRelationship(new Uri("https://example.com/docs"), true);
        var drawing = new W.Drawing();
        drawing.SetAttribute(new OpenXmlAttribute("r", "embed", "http://schemas.openxmlformats.org/officeDocument/2006/relationships", "rId9"));
        var link = new W.Hyperlink(new W.Run(new W.Text("带图")), new W.Run(drawing)) { Id = rel.Id };
        main.Document = new W.Document(new W.Body(new W.Paragraph(link)));
        main.Document.Save();
    }

    private static void WriteStyledRun(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        main.Document = new W.Document(new W.Body(new W.Paragraph(new W.Run(new W.RunProperties(new W.RunStyle { Val = "Strong" }), new W.Text("样式文字")))));
        main.Document.Save();
    }

    private static void WriteAutoTable(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var table = new W.Table(new W.TableProperties(new W.TableWidth { Type = W.TableWidthUnitValues.Auto }),
            new W.TableGrid(new W.GridColumn { Width = "2400" }),
            new W.TableRow(new W.TableCell(new W.Paragraph(new W.Run(new W.Text("表格"))))));
        main.Document = new W.Document(new W.Body(table));
        main.Document.Save();
    }
}
