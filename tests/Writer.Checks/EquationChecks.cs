using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Xml.Linq;
using IndependentOffice.Writer;
using DocumentFormat.OpenXml.Packaging;
using M=DocumentFormat.OpenXml.Math;

internal static class EquationChecks
{
    private static void Require(bool value,string message){if(!value)throw new Exception(message);}
    private static void Equal(TextDocument a,TextDocument b)=>Require(JsonSerializer.Serialize(a)==JsonSerializer.Serialize(b),"Equation document differs: "+JsonSerializer.Serialize(b));
    private static TextDocument Capture(MainWindow w)=>DocumentBridge.FromFlow(w.Editor.Document);
    internal static List<string> Desktop(string root)
    {
        var path=Path.Combine(root,"desktop-equation.docx");var expected=new TextDocument(new(){new(ParagraphAlignment.Left,new(){new("",false,Equation:new(EquationKind.Fraction,"x+2","2"))})});
        Equal(expected,DocxStore.Load(path));Equal(expected,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));Schema(path);
        using var p=WordprocessingDocument.Open(path,false);XNamespace m="http://schemas.openxmlformats.org/officeDocument/2006/math";var xml=XDocument.Parse(p.MainDocumentPart!.Document.OuterXml);
        Require(xml.Descendants(m+"oMath").Count()==1 && xml.Descendants(m+"num").Single().Value=="x+2" && xml.Descendants(m+"den").Single().Value=="2" && !p.MainDocumentPart.ImageParts.Any(),"Desktop equation is not the edited native fraction");
        File.WriteAllText(Path.Combine(root,"desktop-equation.xml"),p.MainDocumentPart.Document.OuterXml);
        return new(){"PASS: actual desktop-inserted/double-click-edited fraction restores exact x+2 numerator and 2 denominator in WPF/model",
            "PASS: desktop equation DOCX schema and independent XML prove editable native OMML with no media image parts"};
    }
    private static TextDocument Sample()
    {
        var table=TableBridge.Create(1,2);table.Rows[0].Cells[0].Paragraphs[0]=new(ParagraphAlignment.Left,new(){new("根式",true),new("",false,Equation:new(EquationKind.SquareRoot,"x+1"))});
        table.Rows[0].Cells[1].Paragraphs[0]=new(ParagraphAlignment.Right,new(){new("",false,Equation:new(EquationKind.Subscript,"a","n"))});
        return TextDocument.FromBlocks(new DocumentBlock[]{new TextParagraph(ParagraphAlignment.Center,new(){new("分式前",true),new("",false,Equation:new(EquationKind.Fraction,"α+1","2")),new("分式后",false)}),
            new TextParagraph(ParagraphAlignment.Left,new(){new("",false,Equation:new(EquationKind.Superscript,"x","2"))},ListKind:ListKind.Bullet,ListId:1),table,new TextParagraph(ParagraphAlignment.Left,new(){new("尾段",false)})});
    }
    private static void Schema(string file){using var p=WordprocessingDocument.Open(file,false);var errors=new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(p).ToList();Require(errors.Count==0,string.Join(";",errors.Select(e=>e.Description)));}
    internal static List<string> Run(string root,bool verify)
    {
        var results=new List<string>();var sample=Sample();var path=Path.Combine(root,"equation-roundtrip.docx");
        if(verify)
        {
            Equal(sample,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));Schema(path);
            results.Add("PASS: fresh process restores four editable equation structures with Chinese, paragraph/list/table order exact");
            var next=Path.Combine(root,"equation-second-generation.docx");DocxStore.Save(next,DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));Equal(sample,DocxStore.Load(next));Schema(next);
            results.Add("PASS: second-generation DOCX preserves native OMML equations and schema validity without image replacement");return results;
        }
        Equal(sample,DocumentBridge.FromFlow(DocumentBridge.ToFlow(sample)));DocxStore.Save(path,sample);Equal(sample,DocxStore.Load(path));Schema(path);
        using(var p=WordprocessingDocument.Open(path,false))
        {
            XNamespace m="http://schemas.openxmlformats.org/officeDocument/2006/math";var xml=XDocument.Parse(p.MainDocumentPart!.Document.OuterXml);
            Require(xml.Descendants(m+"oMath").Count()==4 && xml.Descendants(m+"f").Count()==1 && xml.Descendants(m+"sSup").Count()==1 && xml.Descendants(m+"sSub").Count()==1 && xml.Descendants(m+"rad").Count()==1 && !p.MainDocumentPart.ImageParts.Any(),"Equations are not native OMML");
            Require(xml.Descendants(m+"num").Single().Value=="α+1" && xml.Descendants(m+"den").Single().Value=="2","Fraction values incorrect");File.WriteAllText(Path.Combine(root,"equation-document.xml"),p.MainDocumentPart.Document.OuterXml);
        }
        results.Add("PASS: WPF/model/native OMML and independent XML preserve fraction/superscript/subscript/root in mixed list/table document");
        var plain=new TextDocument(new(){new(ParagraphAlignment.Left,new(){new("前后",false)})});var plainPath=Path.Combine(root,"equation-plain.docx");DocxStore.Save(plainPath,plain);
        var w=new MainWindow();w.Editor.ApplyTemplate();w.LoadDocument(plainPath);var run=(Run)((Paragraph)w.Editor.Document.Blocks.FirstBlock).Inlines.FirstInline;
        w.Editor.CaretPosition=run.ContentStart.GetPositionAtOffset(1)!;w.ApplyEquation(new(EquationKind.Fraction,"a+b","c"));var inserted=Capture(w);
        Require(inserted.Paragraphs[0].Segments.Count==3 && inserted.Paragraphs[0].Segments[0].Text=="前" && inserted.Paragraphs[0].Segments[2].Text=="后" && w.SelectedEquation()!=null,"Insert equation lost adjacent Chinese/selection");
        Require(w.SelectedPicture()==null && w.CharacterCount.Text=="2 字符","Equation treated as picture or body characters");w.Editor.Undo();Equal(plain,Capture(w));Require(!w.Title.EndsWith(" *"),"Insert undo not clean");w.Editor.Redo();Equal(inserted,Capture(w));
        results.Add("PASS: actual editor inserts equation between Chinese text, selects it, excludes it from picture operations and undoes/redoes once");
        var container=w.SelectedEquation()!;var serialized=System.Windows.Markup.XamlWriter.Save(container.Child);var restored=(Border)System.Windows.Markup.XamlReader.Parse(serialized,true);var roundtrip=new InlineUIContainer(restored);
        Require(EquationCodec.FromInline(roundtrip)==new InlineEquation(EquationKind.Fraction,"a+b","c") && restored.Child!=null,"Restrictive XAML formula restore lost model/display");
        restored.Child=null;EquationCodec.FromInline(roundtrip);Require(restored.Child!=null,"Missing formula presentation did not recover");
        results.Add("PASS: restrictive native undo serialization preserves editable equation metadata and rebuilds missing presentation without security changes");
        w.ApplyEquation(new(EquationKind.Superscript,"y","n+1"));var changed=Capture(w);Require(changed.Paragraphs[0].Segments[1].Equation?.Kind==EquationKind.Superscript,"Edit appended instead of replacing selected equation");
        w.Editor.Undo();Equal(inserted,Capture(w));w.Editor.Redo();Equal(changed,Capture(w));w.SaveDocument(Path.Combine(root,"equation-editor.docx"));Equal(changed,DocxStore.Load(Path.Combine(root,"equation-editor.docx")));
        results.Add("PASS: edit existing equation changes structure/arguments in one undo unit and saves/reopens as editable native math");
        Require(DocumentSearch.Find(w.Editor.Document,"前后",false).Count==0,"Search crossed equation boundary");var match=DocumentSearch.Find(w.Editor.Document,"前",false).Single();DocumentSearch.Replace(match,"前文");Require(Capture(w).Paragraphs[0].Segments.Any(s=>s.Equation?.Base=="y"),"Adjacent replacement deleted equation");
        results.Add("PASS: equation blocks cross-object text search and adjacent replacement retains equation structure");
        var before=Capture(w);foreach(var bad in new[]{new InlineEquation(EquationKind.Fraction,"a",""),new InlineEquation(EquationKind.SquareRoot,"x","3"),new InlineEquation(EquationKind.Subscript,"a\nb","n"),new InlineEquation(EquationKind.Superscript,new string('x',129),"2")})
        {bool rejected=false;try{w.ApplyEquation(bad);}catch(InvalidDataException){rejected=true;}Require(rejected,"Invalid equation accepted");Equal(before,Capture(w));}
        var bytes=File.ReadAllBytes(path);bool saveRejected=false;
        try{DocxStore.Save(path,new(new(){new(ParagraphAlignment.Left,new(){new("text",false,Equation:new(EquationKind.Fraction,"a","b"))})}));}catch(InvalidDataException){saveRejected=true;}
        Require(saveRejected && bytes.SequenceEqual(File.ReadAllBytes(path)) && !Directory.GetFiles(root,"*.tmp").Any(),"Invalid equation save truncated target");
        results.Add("PASS: invalid/oversize/control-character equations reject before editing and invalid mixed segment save preserves target bytes");
        var badPath=Path.Combine(root,"unsupported-composite.docx");File.Copy(path,badPath,true);using(var p=WordprocessingDocument.Open(badPath,true)){p.MainDocumentPart!.Document.Descendants<M.OfficeMath>().First().Append(new M.Run(new M.Text("extra")));p.MainDocumentPart.Document.Save();}
        var instance=w.Editor.Document;before=Capture(w);bool openRejected=false;try{w.LoadDocument(badPath);}catch(NotSupportedException){openRejected=true;}Require(openRejected && ReferenceEquals(instance,w.Editor.Document),"Unsupported math replaced current document");Equal(before,Capture(w));
        results.Add("PASS: unsupported composite OMML rejects atomically while preserving current document and equation content");
        return results;
    }
}
