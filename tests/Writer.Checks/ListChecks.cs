using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Documents;
using System.Xml.Linq;
using IndependentOffice.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;

internal static class ListChecks
{
    private static TextDocument Sample() => new(new() {
        new(ParagraphAlignment.Left,new(){new("圆点中文",true,true,false,"宋体",14)},6,8,0,0,0,24,ListKind.Bullet,1),
        new(ParagraphAlignment.Center,new(){new("圆点第二项😀",false)},ListKind:ListKind.Bullet,ListId:1),
        new(ParagraphAlignment.Left,new(){new("列表之间普通段落",false)}),
        new(ParagraphAlignment.Left,new(){new("编号从三开始",false,false,true)},ListKind:ListKind.Decimal,ListId:2,ListStart:3),
        new(ParagraphAlignment.Right,new(){new("编号第四项\t内容",false)},ListKind:ListKind.Decimal,ListId:2,ListStart:3),
        new(ParagraphAlignment.Left,new(),ListKind:ListKind.Decimal,ListId:3) });
    private static void Require(bool value,string message) { if(!value) throw new Exception(message); }
    private static void Equal(TextDocument e,TextDocument a) => Require(JsonSerializer.Serialize(e)==JsonSerializer.Serialize(a),"List document differs: "+JsonSerializer.Serialize(a));
    private static void TextEqual(TextDocument e,TextDocument a) => Require(e.Paragraphs.SelectMany(p=>p.Segments.SelectMany(s=>s.Text.Select(c=>(c,s.Bold,s.Italic,s.Underline,s.FontFamily,s.FontSizePoints)))).SequenceEqual(
        a.Paragraphs.SelectMany(p=>p.Segments.SelectMany(s=>s.Text.Select(c=>(c,s.Bold,s.Italic,s.Underline,s.FontFamily,s.FontSizePoints))))),"List changed text/typography");
    internal static List<string> Run(string root,bool verify)
    {
        var results=new List<string>();var sample=Sample();var path=Path.Combine(root,"list-roundtrip.docx");
        if(verify)
        {
            Equal(sample,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));
            results.Add("PASS: separate process restores bullet/decimal groups, start numbers, empty item, paragraph layout and text typography");
            var next=Path.Combine(root,"list-second-generation.docx");DocxStore.Save(next,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));Equal(sample,DocxStore.Load(next));
            using var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(next,false);
            Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(),"Second generation list schema invalid");
            results.Add("PASS: second-generation numbered DOCX save/reopen and schema preserve separate list restart and continuation");return results;
        }
        Equal(sample,DocumentBridge.FromFlow(DocumentBridge.ToFlow(sample)));
        Require(DocumentBridge.Paragraphs(DocumentBridge.ToFlow(sample)).Count()==6,"List paragraphs not traversed");
        results.Add("PASS: WPF list/model roundtrip and flat traversal preserve groups, starts and six paragraph properties");
        DocxStore.Save(path,sample);Equal(sample,DocxStore.Load(path));
        using(var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(path,false))
        {
            Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(),"List schema invalid");
            XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var numbering=XDocument.Parse(package.MainDocumentPart!.NumberingDefinitionsPart!.Numbering!.OuterXml);
            var body=XDocument.Parse(package.MainDocumentPart.Document.OuterXml);
            Require(numbering.Descendants(w+"num").Count()==3 && body.Descendants(w+"numPr").Count()==5 &&
                numbering.Descendants(w+"start").Any(n=>n.Attribute(w+"val")?.Value=="3") &&
                numbering.Descendants(w+"lvlText").Any(n=>n.Attribute(w+"val")?.Value=="%1.") &&
                !body.Descendants(w+"t").Any(t=>t.Value.StartsWith("3.")),"Independent numbering XML differs");
            File.WriteAllText(Path.Combine(root,"numbering.xml"),package.MainDocumentPart.NumberingDefinitionsPart.Numbering.OuterXml);
            File.WriteAllText(Path.Combine(root,"list-document.xml"),package.MainDocumentPart.Document.OuterXml);
        }
        results.Add("PASS: DOCX numbering relationship, schema and independent XML prove structural bullet/decimal/start, without marker text in body");
        var baseline=new TextDocument(new(){new(ParagraphAlignment.Left,new(){new("第一项",false)}),new(ParagraphAlignment.Center,new(){new("第二项",true)}),new(ParagraphAlignment.Right,new(){new("普通尾段",false)})});
        var plain=Path.Combine(root,"list-plain.docx");DocxStore.Save(plain,baseline);
        var window=new MainWindow();window.Editor.ApplyTemplate();window.LoadDocument(plain);
        var paragraphs=DocumentBridge.Paragraphs(window.Editor.Document).ToList();
        window.Editor.Selection.Select(paragraphs[0].ContentStart,paragraphs[1].ContentEnd);window.ToggleList(ListKind.Bullet);
        var bullet=DocumentBridge.FromFlow(window.Editor.Document);TextEqual(baseline,bullet);
        Require(bullet.Paragraphs.Take(2).All(p=>p.ListKind==ListKind.Bullet) && bullet.Paragraphs[2].ListKind==ListKind.None,"Toggle changed unselected tail");
        Require(window.BulletsButton.IsChecked==true && window.ParagraphCount.Text=="3" && window.CharacterCount.Text=="10 字符" && window.SelectionInfo.Text=="已选择 6 字符",$"List toolbar/count includes generated markers: {window.CharacterCount.Text}, {window.SelectionInfo.Text}");
        results.Add("PASS: selected two paragraphs become bullets, keep text/typography/alignment and count, leave ordinary tail untouched");
        Require(window.Editor.Undo(),"List undo missing");Equal(baseline,DocumentBridge.FromFlow(window.Editor.Document));Require(!window.Title.EndsWith(" *"),"List undo not clean");
        Require(window.Editor.Redo(),"List redo missing");Equal(bullet,DocumentBridge.FromFlow(window.Editor.Document));
        results.Add("PASS: structural list toggle and layout normalization undo/redo together and restore saved clean state");
        window.ToggleList(ListKind.Decimal);var numbered=DocumentBridge.FromFlow(window.Editor.Document);TextEqual(baseline,numbered);
        Require(numbered.Paragraphs.Take(2).All(p=>p.ListKind==ListKind.Decimal),"Switch bullets to numbers failed");
        window.ToggleList(ListKind.Decimal);var removed=DocumentBridge.FromFlow(window.Editor.Document);TextEqual(baseline,removed);
        Require(removed.Paragraphs.All(p=>p.ListKind==ListKind.None),"Toggle numbering off failed");
        results.Add("PASS: bullets switch to decimal and repeated toggle removes list while preserving all character formatting");
        window.LoadDocument(path);window.Editor.SelectAll();
        Require(DocumentSearch.Find(window.Editor.Document,"编号",true).Count==2,"Search missed list items");
        var match=DocumentSearch.Find(window.Editor.Document,"圆点中文",true).Single();DocumentSearch.Replace(match,"替换圆点");
        var searched=DocumentBridge.FromFlow(window.Editor.Document);Require(searched.Paragraphs[0].ListKind==ListKind.Bullet && searched.Paragraphs[0].Segments[0].Bold,"Replace lost list/style");
        window.Editor.Selection.Select(DocumentBridge.Paragraphs(window.Editor.Document).First().ContentStart,DocumentBridge.Paragraphs(window.Editor.Document).First().ContentEnd);
        Require(window.ApplyParagraphLayout(12,null,null,null,null,null,out var error),error);
        Require(DocumentBridge.FromFlow(window.Editor.Document).Paragraphs[0].SpaceBefore==12,"Paragraph setting skipped list");
        results.Add("PASS: search/replace and paragraph settings traverse list items and retain structural list and inline formatting");
        window.LoadDocument(path);var decimalItem=DocumentBridge.Paragraphs(window.Editor.Document).ElementAt(3);
        window.Editor.Selection.Select(decimalItem.ContentStart,decimalItem.ContentStart);window.RestartList();
        Require(DocumentBridge.FromFlow(window.Editor.Document).Paragraphs[3].ListStart==1,"Restart not applied");
        Require(window.Editor.Undo(),"Restart undo missing");Equal(sample,DocumentBridge.FromFlow(window.Editor.Document));
        results.Add("PASS: whole current decimal list restarts from one and undo restores its original start and saved content");
        var malformed=Path.Combine(root,"missing-numbering.docx");File.Copy(path,malformed,true);
        using(var pkg=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(malformed,true)){pkg.MainDocumentPart!.DeletePart(pkg.MainDocumentPart.NumberingDefinitionsPart!);}
        var rejected=false;try{window.LoadDocument(malformed);}catch(InvalidDataException){rejected=true;}
        Require(rejected,"Missing numbering accepted");Equal(sample,DocumentBridge.FromFlow(window.Editor.Document));
        var nested=DocumentBridge.Empty();nested.Blocks.Clear();var outer=new System.Windows.Documents.List();var li=new ListItem(new Paragraph(new Run("外")));li.Blocks.Add(new System.Windows.Documents.List(new ListItem(new Paragraph(new Run("内")))));outer.ListItems.Add(li);nested.Blocks.Add(outer);
        rejected=false;try{DocumentBridge.FromFlow(nested);}catch(NotSupportedException){rejected=true;}Require(rejected,"Nested list silently flattened");
        results.Add("PASS: missing numbering definitions and nested WPF lists reject explicitly without replacing current document");
        var bytes=File.ReadAllBytes(path);rejected=false;
        try{DocxStore.Save(path,sample with {Paragraphs=new(){sample.Paragraphs[0] with {ListStart=0}}});}catch(InvalidDataException){rejected=true;}
        Require(rejected && bytes.SequenceEqual(File.ReadAllBytes(path)) && !Directory.EnumerateFiles(root,"*.tmp").Any(),"Invalid list damaged file");
        results.Add("PASS: invalid list model cannot truncate existing DOCX or leave temporary package");
        window.LoadDocument(plain);window.Close();return results;
    }
    internal static List<string> Desktop(string root)
    {
        var expected=new TextDocument(new(){
            new(ParagraphAlignment.Left,new(){new("第一项：中文编号",false)},ListKind:ListKind.Decimal,ListId:1),
            new(ParagraphAlignment.Left,new(){new("第二项：保存验证",false)},ListKind:ListKind.Decimal,ListId:1),
            new(ParagraphAlignment.Left,new(){new("退出列表后的普通段落",false)}) });
        var path=Path.Combine(root,File.Exists(Path.Combine(root,"desktop-lists-final.docx")) ? "desktop-lists-final.docx" : "desktop-lists.docx");Equal(expected,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));
        using var pkg=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(path,false);
        Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(pkg).Any(),"Desktop list schema invalid");
        XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        var body=XDocument.Parse(pkg.MainDocumentPart!.Document.OuterXml);
        Require(body.Descendants(w+"numPr").Count()==2 && body.Descendants(w+"numId").All(n=>n.Attribute(w+"val")?.Value=="1") &&
            !body.Descendants(w+"t").Any(t=>t.Value.StartsWith("1.") || t.Value.StartsWith("2.")),"Desktop marker XML differs");
        File.WriteAllText(Path.Combine(root,"desktop-document.xml"),pkg.MainDocumentPart.Document.OuterXml);
        return new(){"PASS: actual keyboard-created desktop list DOCX reopens two numbered items and ordinary exit paragraph with exact text/layout/typography", "PASS: desktop numbering schema and independent XML prove two structural items and no literal markers in body"};
    }
}

