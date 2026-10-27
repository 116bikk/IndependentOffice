using System.IO;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Documents;
using IndependentOffice.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;

internal static class TypographyChecks
{
    private static TextDocument Sample() => new(new() {
        new(ParagraphAlignment.Center,new(){new("普通中文 ",false),new("粗斜线😀",true,true,true,"Arial",24),new(" 普通恢复",false)}),
        new(ParagraphAlignment.Right,new(){new("半磅字号\t中文\n第二行",false,true,false,"宋体",10.5),new("单下划线",false,false,true,"Microsoft YaHei",16.5)}) });
    private static void Require(bool value,string message) { if(!value) throw new Exception(message); }
    private static void Equal(TextDocument expected,TextDocument actual)
    {
        Require(expected.Paragraphs.Count==actual.Paragraphs.Count,"Typography paragraph count differs");
        for(var i=0;i<expected.Paragraphs.Count;i++)
        {
            var e=expected.Paragraphs[i]; var a=actual.Paragraphs[i];
            Require(e.Alignment==a.Alignment,"Typography alignment differs");
            var ec=e.Segments.SelectMany(s=>s.Text.Select(c=>(c,s.Bold,s.Italic,s.Underline,s.FontFamily,s.FontSizePoints)));
            var ac=a.Segments.SelectMany(s=>s.Text.Select(c=>(c,s.Bold,s.Italic,s.Underline,s.FontFamily,s.FontSizePoints)));
            Require(ec.SequenceEqual(ac),$"Typography per-character properties differ at paragraph {i}");
        }
    }
    internal static List<string> Run(string root,bool verify)
    {
        var results=new List<string>();
        var path=Path.Combine(root,"typography-roundtrip.docx");
        var sample=Sample();
        if(verify)
        {
            var chinese=DocxStore.Load(Path.Combine(root,"chinese-size-names.docx"));
            Require(chinese.Paragraphs.Single().Segments.All(s=>s.FontFamily=="黑体" && s.FontSizePoints==12),"Chinese font/size names lost after reopen");
            var chineseWindow=new MainWindow(); chineseWindow.LoadDocument(Path.Combine(root,"chinese-size-names.docx")); chineseWindow.Editor.SelectAll();
            Require(chineseWindow.SizeChoice.Text=="小四" && chineseWindow.FontChoice.Text=="黑体","Reopen did not restore named size"); chineseWindow.Close();
            results.Add("PASS: fresh process restores Chinese font and named size from actual DOCX point values");
            var loaded=DocxStore.Load(path);
            Equal(sample,loaded); Equal(sample,DocumentBridge.FromFlow(DocumentBridge.ToFlow(loaded)));
            results.Add("PASS: separate process restores every character's font, half-point size, bold, italic, underline and paragraph alignment");
            var next=Path.Combine(root,"typography-second-generation.docx");
            DocxStore.Save(next,DocumentBridge.FromFlow(DocumentBridge.ToFlow(loaded))); Equal(sample,DocxStore.Load(next));
            using var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(next,false);
            Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(),"Typography second generation schema invalid");
            results.Add("PASS: second-generation typography save/reopen and OpenXmlValidator preserve mixed Chinese/emoji/tab/line-break formatting");
            return results;
        }
        Equal(sample,DocumentBridge.FromFlow(DocumentBridge.ToFlow(sample)));
        results.Add("PASS: model/WPF roundtrip preserves all typography fields and explicit normal formatting beside styled text");
        DocxStore.Save(path,sample); Equal(sample,DocxStore.Load(path));
        using(var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(path,false))
        {
            Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(),"Typography schema invalid");
            var xml=XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
            XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var styled=xml.Descendants(w+"r").Single(r=>r.Element(w+"t")?.Value=="粗斜线😀").Element(w+"rPr")!;
            Require(styled.Element(w+"rFonts")?.Attribute(w+"eastAsia")?.Value=="Arial" && styled.Element(w+"sz")?.Attribute(w+"val")?.Value=="48" &&
                styled.Element(w+"i")?.Attribute(w+"val")?.Value=="true" && styled.Element(w+"u")?.Attribute(w+"val")?.Value=="single","Independent XML style assertion failed");
            Require(xml.Descendants(w+"sz").Any(s=>s.Attribute(w+"val")?.Value=="21"),"Half-point size XML assertion failed");
            File.WriteAllText(Path.Combine(root,"typography-document.xml"),package.MainDocumentPart.Document.OuterXml);
        }
        results.Add("PASS: independent XML font/size/italic/underline and half-point assertions; OpenXmlValidator zero errors");
        var window=new MainWindow();
        var editor=window.Editor; editor.ApplyTemplate();
        var plain=Path.Combine(root,"typography-plain.docx");
        var baseline=new TextDocument(new(){new(ParagraphAlignment.Left,new(){new("前文字后",false)})});
        DocxStore.Save(plain,baseline); window.LoadDocument(plain);
        var run=(Run)((Paragraph)editor.Document.Blocks.FirstBlock).Inlines.FirstInline;
        editor.Selection.Select(run.ContentStart.GetPositionAtOffset(1)!,run.ContentStart.GetPositionAtOffset(3)!);
        Require(window.ApplyFontFamily("宋体") && window.ApplyFontSize(16.5),"Typography UI setters failed");
        EditingCommands.ToggleItalic.Execute(null,editor); EditingCommands.ToggleUnderline.Execute(null,editor);
        var expected=new TextDocument(new(){new(ParagraphAlignment.Left,new(){new("前",false),new("文字",false,true,true,"宋体",16.5),new("后",false)})});
        Equal(expected,DocumentBridge.FromFlow(editor.Document));
        Require(window.ItalicButton.IsChecked==true && window.UnderlineButton.IsChecked==true,"Typography toolbar state not selected");
        results.Add("PASS: partial-selection font/size/italic/underline edits preserve adjacent characters and toolbar state");
        for(var i=0;i<4;i++) Require(editor.Undo(),"Typography undo unavailable");
        Equal(baseline,DocumentBridge.FromFlow(editor.Document)); Require(!window.Title.EndsWith(" *"),"Typography undo did not restore clean state");
        for(var i=0;i<4;i++) Require(editor.Redo(),"Typography redo unavailable");
        Equal(expected,DocumentBridge.FromFlow(editor.Document));
        window.SaveDocument(Path.Combine(root,"typography-selection.docx")); Equal(expected,DocxStore.Load(Path.Combine(root,"typography-selection.docx")));
        results.Add("PASS: typography undo/redo restores exact formatting and clean state; UI save persists all selection formats");
        editor.SelectAll();
        Require(window.FontChoice.Text=="" && window.SizeChoice.Text=="","Mixed font/size selection should display blank");
        var before=DocumentBridge.FromFlow(editor.Document);
        foreach(var size in new[]{0.0,401,double.NaN,12.3}) Require(!window.ApplyFontSize(size),"Invalid UI size accepted");
        Equal(before,DocumentBridge.FromFlow(editor.Document)); Require(!window.Title.EndsWith(" *"),"Rejected font size changed saved state");
        results.Add("PASS: mixed font/size selection displays blank; invalid/non-half-point sizes do not edit the document");
        var styledFlow=DocumentBridge.ToFlow(sample);
        var match=DocumentSearch.Find(styledFlow,"粗斜线",true).Single(); DocumentSearch.Replace(match,"替换");
        var replacementExpected=sample with { Paragraphs=sample.Paragraphs.Select(p=>p with { Segments=p.Segments.Select(s=>s with {Text=s.Text.Replace("粗斜线","替换")}).ToList() }).ToList() };
        Equal(replacementExpected,DocumentBridge.FromFlow(styledFlow));
        results.Add("PASS: search replacement preserves the first character's entire typography, including font/size/italic/underline");
        var nested=DocumentBridge.Empty();
        ((Paragraph)nested.Blocks.FirstBlock).Inlines.Add(new Underline(new Italic(new Run("继承"))));
        var inherited=DocumentBridge.FromFlow(nested).Paragraphs.Single().Segments.Single();
        Require(inherited.Italic && inherited.Underline,"Nested italic/underline inheritance lost");
        results.Add("PASS: nested WPF italic and underline spans export their effective text formatting");
        var original=File.ReadAllBytes(path);
        var invalid=new TextDocument(new(){new(ParagraphAlignment.Left,new(){new("无效",false,FontSizePoints:12.3)})});
        var rejected=false;
        try { DocxStore.Save(path,invalid); } catch(InvalidDataException){rejected=true;}
        Require(rejected && original.SequenceEqual(File.ReadAllBytes(path)) && !Directory.EnumerateFiles(root,"*.tmp").Any(),"Invalid typography damaged target or leaked temporary package");
        window.LoadDocument(plain); editor.SelectAll();
        Require(window.FontChoice.Items.Cast<string>().Take(7).SequenceEqual(ChineseTypography.Fonts),"Common Chinese fonts not first");
        foreach(var size in ChineseTypography.Sizes)
        {
            Require(ChineseTypography.TryParse(size.Name,out var value) && value==size.Points && ChineseTypography.Format(value)==size.Name,"Chinese size mapping differs");
            var label=$"{size.Name} · {size.Points.ToString("0.#",System.Globalization.CultureInfo.InvariantCulture)} 磅";
            Require(window.SizeChoice.Items.Contains(label),"Named size missing from dropdown");
            window.CommitTypography(window.SizeChoice,label);
            Require(DocumentBridge.FromFlow(editor.Document).Paragraphs.Single().Segments.All(s=>s.FontSizePoints==size.Points),"Named dropdown label not applied");
        }
        window.CommitTypography(window.SizeChoice,"四号");
        Require(window.SizeChoice.Text=="四号","Typed Chinese size not synchronized");
        window.CommitTypography(window.FontChoice,"黑体");
        window.CommitTypography(window.SizeChoice,"小四");
        Require(editor.Undo() && window.SizeChoice.Text=="四号","Named size undo failed");
        Require(editor.Redo() && window.SizeChoice.Text=="小四","Named size redo failed");
        var chineseBefore=DocumentBridge.FromFlow(editor.Document);
        window.CommitTypography(window.SizeChoice,"十号"); Equal(chineseBefore,DocumentBridge.FromFlow(editor.Document));
        window.SaveDocument(Path.Combine(root,"chinese-size-names.docx"));
        results.Add("PASS: sixteen Chinese sizes map to exact points; actual commit supports labels/names, rejects invalid input, preserves undo/redo and saves 黑体 小四");
        window.LoadDocument(plain); window.Close();
        results.Add("PASS: invalid model typography fails without truncating the existing DOCX or leaking a temporary package");
        return results;
    }
}
