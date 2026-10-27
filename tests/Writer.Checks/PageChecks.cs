using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using IndependentOffice.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;
using DocumentPage = IndependentOffice.Writer.DocumentPage;

internal static class PageChecks
{
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    private static string Json(TextDocument document) => JsonSerializer.Serialize(document);
    private static TextDocument Capture(MainWindow w) => DocumentBridge.FromFlow(w.Editor.Document);
    private static TextDocument Plain() => new(new() { new(ParagraphAlignment.Left, new() { new("纸张测试：中文内容与格式。", false) }) });
    private static TextDocument Rich()
    {
        var bitmap = BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,new byte[] { 80,140,200,255 },4);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var bytes = new MemoryStream(); encoder.Save(bytes);
        var table = TableBridge.Create(1,2);
        table.Rows[0].Cells[0].Paragraphs[0] = new(ParagraphAlignment.Left,new() { new("",false,Picture:new(Convert.ToBase64String(bytes.ToArray()),"image/png",100,50)) });
        table.Rows[0].Cells[1].Paragraphs[0] = new(ParagraphAlignment.Center,new() { new("",false,Equation:new(EquationKind.Fraction,"a+b","2")) });
        return TextDocument.FromBlocks(new DocumentBlock[] { Plain().Paragraphs[0], table });
    }
    private static void CheckFile(string file, PageLayout page)
    {
        using var p = WordprocessingDocument.Open(file,false);
        Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(p).Any(), "Page DOCX schema invalid");
        XNamespace ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var xml = XDocument.Parse(p.MainDocumentPart!.Document.OuterXml); var size = xml.Descendants(ns+"pgSz").Single();
        Require((string?)size.Attribute(ns+"w") == page.WidthTwips.ToString() && (string?)size.Attribute(ns+"h") == page.HeightTwips.ToString() &&
            (string?)size.Attribute(ns+"orient") == (page.WidthTwips > page.HeightTwips ? "landscape" : "portrait"), "Independent paper size/orientation XML differs");
    }
    internal static List<string> Desktop(string root)
    {
        var original = DocxStore.Load(Path.GetFullPath(Path.Combine(root,"../../ui/refresh-2026-10/界面体验.docx")));
        var expected = original with { Page = original.Page with { WidthTwips=23811, HeightTwips=16838 } };
        var file = Path.Combine(root,"desktop-a3-landscape.docx");
        Require(Json(DocxStore.Load(file))==Json(expected),"Desktop save changed content/formatting or lost A3 landscape");
        CheckFile(file,expected.Page);
        var window = new MainWindow(); window.Editor.ApplyTemplate(); window.LoadDocument(file);
        Require(Json(Capture(window))==Json(expected) && window.PaperSizeChoice.Text.StartsWith("A3") &&
            window.PaperDirectionChoice.SelectedIndex==1 && !window.WorkspaceDirty,"Desktop artifact reopen differs");
        return new() { "PASS: native desktop A3 landscape save reopens with identical Chinese text, formatting, table and formula, exact paper XML and matching editor controls" };
    }
    internal static List<string> Run(string root, bool verify)
    {
        if (verify)
        {
            foreach (var preset in PaperPreset.All)
            foreach (bool landscape in new[] { false,true })
            {
                var file = Path.Combine(root,$"paper-{preset.Name.Split(' ')[0]}-{landscape}.docx");
                var expected = PageLayout.Default with { WidthTwips=landscape?preset.HeightTwips:preset.WidthTwips, HeightTwips=landscape?preset.WidthTwips:preset.HeightTwips };
                var model = DocxStore.Load(file); Require(model.Page == expected && DocumentBridge.FromFlow(DocumentBridge.ToFlow(model)).Page == expected,"Fresh process lost paper dimensions");
                CheckFile(file,expected);
            }
            var manager = new DocumentWorkspace(false); var reopenedA=manager.OpenDocument(Path.Combine(root,"page-window-a.docx")); var reopenedB=manager.OpenDocument(Path.Combine(root,"page-window-b.docx"));
            Require(reopenedA.PaperSizeChoice.Text.StartsWith("A3") && reopenedA.PaperDirectionChoice.SelectedIndex==1 &&
                reopenedB.PaperSizeChoice.Text.StartsWith("Letter") && reopenedB.PaperDirectionChoice.SelectedIndex==0,"Fresh workspace did not restore independent page controls");
            return new() { "PASS: fresh process restores all six paper presets in both orientations with exact twips, WPF metadata and valid independent XML",
                "PASS: fresh workspace restores separate A3-landscape and Letter-portrait canvases and paper controls" };
        }
        var results = new List<string>();
        foreach (var preset in PaperPreset.All)
        foreach (bool landscape in new[] { false,true })
        {
            var page = PageLayout.Default with { WidthTwips=landscape?preset.HeightTwips:preset.WidthTwips, HeightTwips=landscape?preset.WidthTwips:preset.HeightTwips };
            var expected=Plain() with { Page=page }; var file=Path.Combine(root,$"paper-{preset.Name.Split(' ')[0]}-{landscape}.docx");
            Require(Json(DocumentBridge.FromFlow(DocumentBridge.ToFlow(expected)))==Json(expected),"Page WPF/model roundtrip differs");
            DocxStore.Save(file,expected); Require(Json(DocxStore.Load(file))==Json(expected),"Page DOCX roundtrip differs"); CheckFile(file,page);
        }
        results.Add("PASS: six paper presets and portrait/landscape preserve exact integer twips through WPF/DOCX with schema and independent XML assertions");
        var seed=Path.Combine(root,"page-seed.docx"); DocxStore.Save(seed,Rich()); var window=new MainWindow(); window.Editor.ApplyTemplate(); window.LoadDocument(seed);
        var flow=window.Editor.Document; var before=Capture(window); window.Editor.SelectAll(); var selection=window.Editor.Selection.Text;
        var a3=PageLayout.Default with { WidthTwips=23811,HeightTwips=16838 };
        Require(window.ApplyPageLayout(a3) && ReferenceEquals(flow,window.Editor.Document) &&
            Json(Capture(window) with { Page=before.Page })==Json(before) && window.Editor.Selection.Text==selection && window.WorkspaceDirty &&
            Math.Abs(window.Paper.Width-a3.WidthDip)<0.001 && window.Editor.Padding==a3.Padding && window.PaperDirectionChoice.SelectedIndex==1,
            "Changing paper rebuilt editor, lost rich content or failed canvas/dirty state");
        results.Add("PASS: actual editor changes A3 landscape canvas/controls/save state while preserving live document, selection, table, image bytes and editable equation");
        var edited=Json(Capture(window)); var a5=PageLayout.Default with { WidthTwips=8391,HeightTwips=11906 };
        Require(!window.ApplyPageLayout(a5) && Json(Capture(window))==edited && window.PaperStatus.Text.Contains("表格或图片"),"Narrow paper clipped wide table instead of preserving state");
        var bytesBefore=File.ReadAllBytes(seed); bool failed=false;
        try { DocxStore.Save(seed,before with { Page=before.Page with { WidthTwips=0 } }); } catch(InvalidDataException) { failed=true; }
        Require(failed && File.ReadAllBytes(seed).SequenceEqual(bytesBefore) && !Directory.GetFiles(root,"*.tmp").Any(),"Invalid page overwrote source file");
        results.Add("PASS: paper too narrow for existing table/image rejects without edits, and invalid page save preserves destination bytes without temporary files");
        var plain=Path.Combine(root,"page-plain.docx"); DocxStore.Save(plain,Plain()); var undo=new MainWindow(); undo.Editor.ApplyTemplate(); undo.LoadDocument(plain); undo.Editor.SelectAll();
        EditingCommands.ToggleBold.Execute(null,undo.Editor); Require(undo.ApplyPageLayout(a3),"Plain A3 apply failed"); undo.Editor.Undo();
        Require(Capture(undo).Page==a3 && !Capture(undo).Paragraphs[0].Segments[0].Bold && undo.WorkspaceDirty,"Paper setting destroyed text undo or dirty checkpoint");
        undo.ApplyPageLayout(PageLayout.Default); Require(!undo.WorkspaceDirty,"Returning to saved paper/text did not restore clean checkpoint");
        results.Add("PASS: paper change preserves text undo history and returning both page and text to saved values restores clean state");
        var custom=Plain() with { Page=new(14100,19000,1400,1200,1300,1100) }; var customPath=Path.Combine(root,"page-custom.docx"); DocxStore.Save(customPath,custom); var customWindow=new MainWindow(); customWindow.Editor.ApplyTemplate(); customWindow.LoadDocument(customPath);
        Require(Json(Capture(customWindow))==Json(custom) && customWindow.PaperSizeChoice.Text=="自定义纸张" && customWindow.Editor.Padding==custom.Page.Padding,"Custom import/margins lost");
        foreach(var type in new[] { "invalid-size","sections" })
        {
            var file=Path.Combine(root,type+".docx"); File.Copy(customPath,file,true);
            using(var p=WordprocessingDocument.Open(file,true))
            {
                var body=p.MainDocumentPart!.Document.Body!;
                if(type=="invalid-size") body.GetFirstChild<W.SectionProperties>()!.GetFirstChild<W.PageSize>()!.Width=0U;
                else body.GetFirstChild<W.Paragraph>()!.ParagraphProperties!.Append(new W.SectionProperties());
                p.MainDocumentPart.Document.Save();
            }
            failed=false; try { customWindow.LoadDocument(file); } catch(Exception e) when(e is InvalidDataException or NotSupportedException) { failed=true; }
            Require(failed && Json(Capture(customWindow))==Json(custom),"Unsupported page import replaced current document");
        }
        results.Add("PASS: custom paper/margins roundtrip intact, while invalid size and section-dependent layout reject atomically on open");
        var manager2=new DocumentWorkspace(false); var a=manager2.OpenDocument(plain); var b=manager2.NewDocument();
        Require(a.ApplyPageLayout(a3) && DocumentPage.Get(b.Editor.Document)==PageLayout.Default,"Paper size leaked to another workspace document");
        var letter=PageLayout.Default with { WidthTwips=12240,HeightTwips=15840 }; b.ApplyPageLayout(letter);
        a.SaveDocument(Path.Combine(root,"page-window-a.docx")); b.SaveDocument(Path.Combine(root,"page-window-b.docx"));
        results.Add("PASS: independent workspace documents keep and save their own paper sizes/orientation without cross-document changes");
        var toolbar=new MainWindow(); toolbar.Editor.ApplyTemplate(); toolbar.LoadDocument(plain); toolbar.Editor.SelectAll();
        var toolbarBefore=Capture(toolbar); var toolbarFlow=toolbar.Editor.Document; var toolbarSelection=toolbar.Editor.Selection.Text;
        toolbar.RefreshPaperMenu();
        toolbar.PaperToolbarButton.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>().Single(i=>i.Tag is PaperPreset p && p.Name=="A3").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        toolbar.RefreshPaperMenu();
        toolbar.PaperToolbarButton.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>().Single(i=>i.Tag is true).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        Require(Capture(toolbar).Page==a3 && ReferenceEquals(toolbarFlow,toolbar.Editor.Document) && toolbar.Editor.Selection.Text==toolbarSelection &&
            Json(Capture(toolbar) with {Page=toolbarBefore.Page})==Json(toolbarBefore),"Top paper menu lost content/selection or did not apply A3 landscape");
        var findItems=toolbar.FindMenuButton.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>().ToArray();
        findItems[1].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        Require(toolbar.SearchPanel.Visibility==Visibility.Visible && toolbar.ReplaceRow.Visibility==Visibility.Visible,"Find menu replacement entry failed");
        findItems[0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        Require(toolbar.ReplaceRow.Visibility==Visibility.Collapsed && Capture(toolbar).Page==a3,"Find menu find entry failed or changed paper");
        results.Add("PASS: top paper dropdown applies A3 landscape preserving live selection/content, and find dropdown opens real find/replace modes");
        return results;
    }
}
