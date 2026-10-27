using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Xml.Linq;
using IndependentOffice.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;

internal static class ParagraphChecks
{
    private static TextDocument Sample() => new(new() {
        new(ParagraphAlignment.Left, new(){new("首行缩进：中文\n同段换行",true,true,false,"宋体",14)}, 6,12,36,18,24,28),
        new(ParagraphAlignment.Justify, new(){new("悬挂缩进：😀，格式保留。",false,false,true)}, 3.05,7.5,30,12,-18,0),
        new(ParagraphAlignment.Right, new(), 0,6,0,0,0,18) });
    private static void Require(bool value, string message) { if(!value) throw new Exception(message); }
    private static void Equal(TextDocument expected, TextDocument actual)
    {
        Require(expected.Paragraphs.Count == actual.Paragraphs.Count,"Paragraph count differs");
        for (var i=0;i<expected.Paragraphs.Count;i++)
        {
            var e=expected.Paragraphs[i]; var a=actual.Paragraphs[i];
            Require(e with { Segments = a.Segments } == a, $"Paragraph layout differs at {i}: {a}");
            Require(e.Segments.SelectMany(s=>s.Text.Select(c=>(c,s.Bold,s.Italic,s.Underline,s.FontFamily,s.FontSizePoints))).SequenceEqual(
                a.Segments.SelectMany(s=>s.Text.Select(c=>(c,s.Bold,s.Italic,s.Underline,s.FontFamily,s.FontSizePoints)))),"Paragraph text typography differs");
        }
    }
    internal static List<string> Run(string root, bool verify)
    {
        var results=new List<string>(); var sample=Sample(); var path=Path.Combine(root,"paragraph-roundtrip.docx");
        if (verify)
        {
            Equal(sample,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));
            results.Add("PASS: separate process reopens exact paragraph spacing/indents/line height and every character's typography");
            var next=Path.Combine(root,"paragraph-second-generation.docx");
            DocxStore.Save(next,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path)))); Equal(sample,DocxStore.Load(next));
            using var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(next,false);
            Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(),"Second generation schema invalid");
            results.Add("PASS: second-generation paragraph save/reopen and schema validation preserve all fields including empty paragraphs");
            return results;
        }
        Equal(sample,DocumentBridge.FromFlow(DocumentBridge.ToFlow(sample)));
        results.Add("PASS: WPF paragraph bridge preserves twip precision, automatic/exact line spacing and hanging indent");
        DocxStore.Save(path,sample); Equal(sample,DocxStore.Load(path));
        using(var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(path,false))
        {
            Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(),"Paragraph schema invalid");
            var xml=XDocument.Parse(package.MainDocumentPart!.Document.OuterXml); XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var paragraphs=xml.Descendants(w+"p").ToList(); var first=paragraphs[0].Element(w+"pPr")!; var second=paragraphs[1].Element(w+"pPr")!;
            Require(first.Element(w+"spacing")?.Attribute(w+"line")?.Value=="560" && first.Element(w+"spacing")?.Attribute(w+"lineRule")?.Value=="exact" &&
                first.Element(w+"ind")?.Attribute(w+"firstLine")?.Value=="480" && second.Element(w+"ind")?.Attribute(w+"hanging")?.Value=="360" &&
                second.Element(w+"spacing")?.Attribute(w+"before")?.Value=="61","Paragraph independent XML assertions failed");
            File.WriteAllText(Path.Combine(root,"paragraph-document.xml"),package.MainDocumentPart.Document.OuterXml);
        }
        results.Add("PASS: DOCX layout roundtrip, OpenXmlValidator and independent XML assertions for exact/auto/twips/firstLine/hanging");
        var baseline=new TextDocument(new(){ new(ParagraphAlignment.Left,new(){new("第一段",false)}),new(ParagraphAlignment.Center,new(){new("第二段",true)}),new(ParagraphAlignment.Right,new(){new("不修改",false)}) });
        var plain=Path.Combine(root,"paragraph-plain.docx"); DocxStore.Save(plain,baseline);
        var window=new MainWindow(); window.Editor.ApplyTemplate(); window.LoadDocument(plain);
        var blocks=window.Editor.Document.Blocks.OfType<Paragraph>().ToList();
        window.Editor.Selection.Select(blocks[0].ContentStart,blocks[2].ContentStart);
        Require(window.SelectedParagraphs().Count==2,"Selection ending at third paragraph start includes third paragraph");
        Require(window.ApplyParagraphLayout(6,12,36,18,-18,28,out var error),error);
        var expected=baseline with { Paragraphs=baseline.Paragraphs.Select((p,i)=>i<2?p with {SpaceBefore=6,SpaceAfter=12,LeftIndent=36,RightIndent=18,FirstLineIndent=-18,ExactLineHeight=28}:p).ToList() };
        Equal(expected,DocumentBridge.FromFlow(window.Editor.Document));
        results.Add("PASS: multi-paragraph UI operation changes only selected paragraphs and preserves text/inline formats/alignment");
        Require(window.Editor.Undo(),"Paragraph undo missing"); Equal(baseline,DocumentBridge.FromFlow(window.Editor.Document));
        Require(blocks.Take(2).All(p=>p.LineStackingStrategy==LineStackingStrategy.MaxHeight),"Undo left exact line stacking strategy");
        Require(!window.Title.EndsWith(" *"),"Paragraph undo did not restore clean state");
        Require(window.Editor.Redo(),"Paragraph redo missing"); Equal(expected,DocumentBridge.FromFlow(window.Editor.Document));
        Require(blocks.Take(2).All(p=>p.LineStackingStrategy==LineStackingStrategy.BlockLineHeight),"Redo did not restore exact line stacking strategy");
        results.Add("PASS: multi-paragraph layout edits form a single undo/redo unit and restore saved clean state");
        window.SaveDocument(Path.Combine(root,"paragraph-selection.docx")); Equal(expected,DocxStore.Load(Path.Combine(root,"paragraph-selection.docx")));
        Require(!window.ApplyParagraphLayout(null,null,0,null,-18,null,out _),"Invalid hanging indent accepted");
        Require(!window.ApplyParagraphLayout(double.NaN,null,null,null,null,null,out _),"NaN accepted");
        Equal(expected,DocumentBridge.FromFlow(window.Editor.Document)); Require(!window.Title.EndsWith(" *"),"Rejected paragraph edit changed dirty state");
        results.Add("PASS: invalid paragraph edits reject atomically without changing content, formatting or saved state");
        window.Editor.Selection.Select(blocks[1].ContentStart,blocks[1].ContentStart);
        Require(window.ApplyParagraphLayout(null,24,null,null,null,null,out error),error);
        var partial=expected with { Paragraphs=expected.Paragraphs.Select((p,i)=>i==1?p with {SpaceAfter=24}:p).ToList() };
        Equal(partial,DocumentBridge.FromFlow(window.Editor.Document));
        results.Add("PASS: caret-only paragraph edit and blank fields preserve other properties and unselected paragraphs");
        var bytes=File.ReadAllBytes(path); var rejected=false;
        try {DocxStore.Save(path,sample with {Paragraphs=new(){sample.Paragraphs[0] with {SpaceAfter=-1}}});} catch(InvalidDataException){rejected=true;}
        Require(rejected && bytes.SequenceEqual(File.ReadAllBytes(path)) && !Directory.EnumerateFiles(root,"*.tmp").Any(),"Invalid layout damaged file");
        results.Add("PASS: invalid paragraph model save preserves existing DOCX bytes and cleans temporary package");
        var unsupported=Path.Combine(root,"unsupported-multiple.docx"); File.Copy(path,unsupported,true);
        using(var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(unsupported,true)) {
            var spacing=package.MainDocumentPart!.Document.Body!.Elements<W.Paragraph>().First().ParagraphProperties!.SpacingBetweenLines!;
            spacing.LineRule=W.LineSpacingRuleValues.Auto; spacing.Line="360"; package.MainDocumentPart.Document.Save();
        }
        var before=DocumentBridge.FromFlow(window.Editor.Document); rejected=false;
        try {window.LoadDocument(unsupported);} catch(NotSupportedException){rejected=true;}
        Require(rejected,"Unsupported multiple line spacing silently accepted");Equal(before,DocumentBridge.FromFlow(window.Editor.Document));
        results.Add("PASS: unsupported multiple line spacing rejects import while retaining current document");
        var dialog=new ParagraphDialog(window,partial.Paragraphs);
        Require(dialog.Before.Text=="" && dialog.Line.Text=="","Mixed paragraph fields should be blank");
        dialog.Before.Text="不是数字"; dialog.ApplyButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Require(dialog.Error.Text.Contains("请输入数字"),"Dialog parse error missing"); Equal(before,DocumentBridge.FromFlow(window.Editor.Document));
        dialog.Close();
        results.Add("PASS: actual paragraph dialog XAML initializes mixed fields blank and rejects invalid input without editing");
        window.LoadDocument(plain); window.Close(); return results;
    }
    internal static List<string> Desktop(string root)
    {
        var expected=Sample() with { Paragraphs=Sample().Paragraphs.Select(p=>p with {SpaceBefore=12,ExactLineHeight=32}).ToList() };
        var path=Path.Combine(root,"desktop-paragraph.docx"); Equal(expected,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));
        using var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(path,false);
        Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(),"Desktop paragraph schema invalid");
        XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var xml=XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
        Require(xml.Descendants(w+"spacing").Count(s=>s.Attribute(w+"before")?.Value=="240" && s.Attribute(w+"line")?.Value=="640" && s.Attribute(w+"lineRule")?.Value=="exact")==3,"Desktop independent XML spacing differs");
        File.WriteAllText(Path.Combine(root,"desktop-document.xml"),package.MainDocumentPart.Document.OuterXml);
        return new(){"PASS: actual desktop paragraph DOCX reopens with all paragraph and character properties exact", "PASS: actual desktop paragraph DOCX schema and independent XML assert three paragraphs before=240 and exact line=640"};
    }
}
