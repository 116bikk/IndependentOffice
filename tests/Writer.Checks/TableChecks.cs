using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Documents;
using System.Xml.Linq;
using IndependentOffice.Writer;
using DocumentPage = IndependentOffice.Writer.DocumentPage;
using W = DocumentFormat.OpenXml.Wordprocessing;
using DocumentFormat.OpenXml.Packaging;

internal static class TableChecks
{
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    private static string Snapshot(TextDocument doc) => JsonSerializer.Serialize(doc);
    private static void Equal(TextDocument expected, TextDocument actual) => Require(Snapshot(expected) == Snapshot(actual), "Table document differs: " + Snapshot(actual));
    private static TextParagraph P(string text, bool bold = false) => new(ParagraphAlignment.Left, new() { new(text, bold) });
    private static DocumentTable Table(TextDocument doc) => doc.Blocks.OfType<DocumentTable>().Single();
    internal static List<string> Desktop(string root)
    {
        var path=Path.Combine(root,"desktop-table.docx");var doc=DocxStore.Load(path);var table=Table(doc);
        Require(doc.Blocks.Count==3 && doc.Blocks[0] is TextParagraph before && string.Concat(before.Segments.Select(s=>s.Text))=="表格验收" &&
            doc.Blocks[2] is TextParagraph after && string.Concat(after.Segments.Select(s=>s.Text))=="表格后","Desktop outer paragraphs differ");
        Require(table.ColumnWidths.SequenceEqual(new double[]{216,216}) && table.Rows.Count==2 && table.Rows.All(r=>r.Cells.Count==2),"Desktop table dimensions differ");
        var cells=table.Rows.SelectMany(r=>r.Cells).ToList();Require(cells.Select(c=>string.Concat(c.Paragraphs.SelectMany(p=>p.Segments.Select(s=>s.Text)))).SequenceEqual(new[]{"姓名","金额","张三","123.45"}),"Desktop cell text differs");
        var first=cells[0].Paragraphs.Single();Require(first.Alignment==ParagraphAlignment.Center && first.Segments.All(s=>s.Bold),"Desktop first cell lost bold/center");
        Require(cells.Skip(1).All(c=>c.Paragraphs.All(p=>p.Alignment==ParagraphAlignment.Left && p.Segments.All(s=>!s.Bold))),"First cell formatting leaked into other cells");
        Equal(doc,DocumentBridge.FromFlow(DocumentBridge.ToFlow(doc)));
        using var package=WordprocessingDocument.Open(path,false);Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(),"Desktop table schema invalid");
        XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main";var xml=XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
        var tc=xml.Descendants(w+"tc").First();Require(xml.Descendants(w+"tr").Count()==2 && xml.Descendants(w+"tc").Count()==4 &&
            xml.Descendants(w+"gridCol").All(c=>(string?)c.Attribute(w+"w")=="4320") &&
            (string?)tc.Descendants(w+"jc").Single().Attribute(w+"val")=="center" && tc.Descendants(w+"b").Any(b=>(string?)b.Attribute(w+"val")=="true" || (string?)b.Attribute(w+"val")=="1"),"Desktop independent table XML differs");
        File.WriteAllText(Path.Combine(root,"desktop-table.xml"),package.MainDocumentPart.Document.OuterXml);
        return new(){"PASS: actual desktop table DOCX restores four cell texts, first-cell bold/center, other-cell normal formatting and surrounding Chinese",
            "PASS: desktop table schema and independent XML prove 2x2 structure, 4320-twip columns and cell bold/center"};
    }
    private static TextDocument Sample(string root)
    {
        var picture = PictureCodec.Load(Path.GetFullPath(Path.Combine(root, "../pictures/sample.png"))) with { WidthPoints = 36, HeightPoints = 18 };
        var table = new DocumentTable(new() { 144, 288 }, new() {
            new(new() { new(new() { new(ParagraphAlignment.Center,new(){ new("姓名",true,false,false,"宋体",14)},SpaceAfter:6) }),
                        new(new() { new(ParagraphAlignment.Right,new(){ new("数值😀",false,true,true)}) }) }),
            new(new() { new(new() { P("中文\t A\n同行"),new(ParagraphAlignment.Left,new(){ new("",false,Picture:picture)}) }),
                        new(new() { P("查找中文") }) }) });
        return TextDocument.FromBlocks(new DocumentBlock[] { P("表格前"), P("列表前") with { ListKind = ListKind.Bullet, ListId = 1 }, table,
            P("列表后") with { ListKind = ListKind.Decimal, ListId = 2, ListStart = 3 }, P("表格后") });
    }
    internal static List<string> Run(string root, bool verify)
    {
        var results = new List<string>(); var sample = Sample(root); var path = Path.Combine(root, "table-roundtrip.docx");
        if (verify)
        {
            Equal(sample, DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path))));
            results.Add("PASS: fresh process restores ordered table/cells, Chinese typography, image bytes, dimensions and surrounding lists");
            var next = Path.Combine(root,"table-second-generation.docx"); DocxStore.Save(next, DocumentBridge.FromFlow(DocumentBridge.ToFlow(DocxStore.Load(path)))); Equal(sample, DocxStore.Load(next));
            using var package = WordprocessingDocument.Open(next,false);
            Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(), "Second generation table schema invalid");
            results.Add("PASS: second-generation table DOCX and schema retain cell paragraphs, fixed widths and embedded picture"); return results;
        }
        Equal(sample, DocumentBridge.FromFlow(DocumentBridge.ToFlow(sample)));
        Require(DocumentBridge.Paragraphs(DocumentBridge.ToFlow(sample)).Count() == sample.Paragraphs.Count, "Cell paragraphs omitted from traversal");
        results.Add("PASS: block tree/WPF roundtrip retains table order, cell paragraphs, character/paragraph formatting, image and lists");
        DocxStore.Save(path,sample); Equal(sample,DocxStore.Load(path));
        using (var package = WordprocessingDocument.Open(path,false))
        {
            var errors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).ToList();
            Require(errors.Count == 0,string.Join(";",errors.Select(e=>e.Description)));
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var xml = XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
            var table = xml.Descendants(w+"tbl").Single();
            Require(table.Elements(w+"tr").Count()==2 && table.Descendants(w+"tc").Count()==4 &&
                table.Descendants(w+"gridCol").Select(c=>(string?)c.Attribute(w+"w")).SequenceEqual(new[]{"2880","5760"}) &&
                table.Descendants(w+"tcW").Select(c=>(string?)c.Attribute(w+"w")).SequenceEqual(new[]{"2880","5760","2880","5760"}) &&
                xml.Descendants(w+"body").Single().Elements().Select(e=>e.Name.LocalName).SequenceEqual(new[]{"p","p","tbl","p","p","sectPr"}),"Independent table XML differs");
            File.WriteAllText(Path.Combine(root,"table-document.xml"),package.MainDocumentPart.Document.OuterXml);
        }
        results.Add("PASS: DOCX table schema and independent XML assert two rows/four cells, ordered blocks, fixed grid and twip widths");
        var plain = new TextDocument(new(){P("保留中文")}); var plainPath=Path.Combine(root,"table-plain.docx"); DocxStore.Save(plainPath,plain);
        var window = new MainWindow(); window.Editor.ApplyTemplate(); window.LoadDocument(plainPath); var clean=DocumentBridge.FromFlow(window.Editor.Document);
        window.InsertTable(2,2); var inserted=DocumentBridge.FromFlow(window.Editor.Document);
        Require(inserted.Blocks.Count==3 && inserted.Blocks[0] is TextParagraph && Table(inserted).Rows.Count==2 && MainWindow.CellAt(window.Editor.Selection.Start)!=null,"Insertion did not preserve text/select first cell: " + Snapshot(inserted));
        window.Editor.Undo(); Equal(clean,DocumentBridge.FromFlow(window.Editor.Document)); Require(!window.Title.EndsWith(" *"),"Undo did not restore clean state");
        window.Editor.Redo(); Equal(inserted,DocumentBridge.FromFlow(window.Editor.Document));
        results.Add("PASS: insert 2x2 after Chinese paragraph selects first cell, preserves tail and undo/redo restores saved clean state");
        var cell=window.Editor.Document.Blocks.OfType<Table>().Single().RowGroups[0].Rows[0].Cells[0];
        window.Editor.BeginChange();
        try { window.Editor.Selection.Text="单元格中文"; window.Editor.Selection.Select(cell.Blocks.FirstBlock.ContentStart,cell.Blocks.FirstBlock.ContentEnd);
            EditingCommands.ToggleBold.Execute(null,window.Editor); EditingCommands.AlignCenter.Execute(null,window.Editor); }
        finally { window.Editor.EndChange(); }
        var edited=DocumentBridge.FromFlow(window.Editor.Document); var first=Table(edited).Rows[0].Cells[0].Paragraphs.Single();
        Require(first.Alignment==ParagraphAlignment.Center && first.Segments.All(s=>s.Bold) && string.Concat(first.Segments.Select(s=>s.Text))=="单元格中文","Cell edit or format lost");
        window.Editor.Undo(); Equal(inserted,DocumentBridge.FromFlow(window.Editor.Document)); window.Editor.Redo(); Equal(edited,DocumentBridge.FromFlow(window.Editor.Document));
        results.Add("PASS: cell Chinese typing/bold/alignment forms one native undo unit and redo restores table without editing other cells");
        cell=window.Editor.Document.Blocks.OfType<Table>().Single().RowGroups[0].Rows[0].Cells[0]; window.Editor.CaretPosition=cell.Blocks.FirstBlock.ContentStart;
        Require(window.MoveTableCell(false) && MainWindow.CellAt(window.Editor.CaretPosition)==((TableRow)cell.Parent).Cells[1],"Next cell navigation failed");
        window.MoveTableCell(true); Require(MainWindow.CellAt(window.Editor.CaretPosition)==cell,"Previous cell navigation failed");
        var last=window.Editor.Document.Blocks.OfType<Table>().Single().RowGroups[0].Rows[1].Cells[1];window.Editor.CaretPosition=last.Blocks.FirstBlock.ContentStart;window.MoveTableCell(false);
        Require(MainWindow.CellAt(window.Editor.CaretPosition)==null && window.Editor.CaretPosition.Paragraph==window.Editor.Document.Blocks.LastBlock,"Last cell did not exit to ordinary paragraph");
        Equal(edited,DocumentBridge.FromFlow(window.Editor.Document));
        results.Add("PASS: forward/backward cell navigation and final-cell exit preserve content and do not append hidden rows");
        window.LoadDocument(path); var flow=window.Editor.Document;
        Require(DocumentSearch.Find(flow,"姓名数值",false).Count==0,"Search crossed cell boundary");
        var matches=DocumentSearch.Find(flow,"中文",false);Require(matches.Count==2,"Search omitted table cells");
        window.Editor.BeginChange();try { foreach(var m in matches.AsEnumerable().Reverse()) DocumentSearch.Replace(m,"替换"); } finally { window.Editor.EndChange(); }
        var replaced=DocumentBridge.FromFlow(flow);Require(Table(replaced).Rows[1].Cells.All(c=>c.Paragraphs.Any(p=>p.Segments.Any(s=>s.Text.Contains("替换")))) && replaced.Blocks.OfType<TextParagraph>().Count()==4,"Replace lost cell/table/outer blocks");
        window.Editor.Undo(); Equal(sample,DocumentBridge.FromFlow(flow));
        results.Add("PASS: search includes cell text, rejects cross-cell matches and batch replacement undo preserves table/image/list tree");
        cell=flow.Blocks.OfType<Table>().Single().RowGroups[0].Rows[0].Cells[0];window.Editor.CaretPosition=cell.Blocks.FirstBlock.ContentStart;
        Require(window.ApplyParagraphLayout(12,null,null,null,null,null,out var error),error);
        var layout=DocumentBridge.FromFlow(flow);Require(Table(layout).Rows[0].Cells[0].Paragraphs[0].SpaceBefore==12 && Table(layout).Rows[0].Cells[1].Paragraphs[0].SpaceBefore==0,"Paragraph edit reached adjacent cell");
        window.Editor.Undo();Equal(sample,DocumentBridge.FromFlow(flow));window.ToggleList(ListKind.Bullet);Equal(sample,DocumentBridge.FromFlow(flow));
        results.Add("PASS: cell paragraph layout changes only selected cell and table list toggle cannot create unsupported cell lists");
        var before=Snapshot(DocumentBridge.FromFlow(flow));
        foreach (var size in new[]{(0,2),(51,2),(2,13),(50,12)}) { bool rejected=false;try{window.InsertTable(size.Item1,size.Item2);}catch(InvalidDataException){rejected=true;}Require(rejected,"Invalid table dimensions accepted"); }
        bool nested=false;try{window.InsertTable(2,2);}catch(InvalidOperationException){nested=true;}Require(nested && before==Snapshot(DocumentBridge.FromFlow(flow)),"Invalid/nested insert modified document");
        results.Add("PASS: zero/oversize/cell-budget and nested insertion reject atomically without editing current document");
        var selectedBefore=Snapshot(DocumentBridge.FromFlow(flow));
        var outside=flow.Blocks.OfType<Paragraph>().First();window.Editor.Selection.Select(outside.ContentStart,outside.ContentEnd);
        bool selectionRejected=false;try{window.InsertTable(2,2);}catch(InvalidOperationException){selectionRejected=true;}
        Require(selectionRejected && selectedBefore==Snapshot(DocumentBridge.FromFlow(flow)),"Table insertion replaced selected text");
        window.Editor.CaretPosition=outside.ContentStart;window.InsertTable(1,3);
        var middle=DocumentBridge.FromFlow(flow);Require(middle.Blocks.OfType<DocumentTable>().Count()==2 && middle.Paragraphs.Last().Segments[0].Text=="表格后","Middle insertion lost following table/list/text");
        window.Editor.Undo();Equal(sample,DocumentBridge.FromFlow(flow));
        results.Add("PASS: nonempty selection insertion rejects intact; insertion before existing lists/table retains all following blocks and undoes once");
        window.SaveDocument(Path.Combine(root,"table-editor.docx"));Equal(sample,DocxStore.Load(Path.Combine(root,"table-editor.docx")));
        Require(!window.Title.EndsWith(" *"),"Successful table save remains dirty");
        var bytes=File.ReadAllBytes(path);bool failed=false;
        var badTable=Table(sample) with { ColumnWidths=new(){144, double.NaN} };
        try{DocxStore.Save(path,TextDocument.FromBlocks(new DocumentBlock[]{badTable}));}catch(InvalidDataException){failed=true;}
        Require(failed && bytes.SequenceEqual(File.ReadAllBytes(path)) && !Directory.GetFiles(root,"*.tmp").Any(),"Bad table save damaged existing package");
        results.Add("PASS: actual editor save clears dirty; invalid table save preserves target bytes and removes temporary package");
        foreach(var mutation in new[]{"merge","nested","vmerge","ragged"})
        {
            var bad=Path.Combine(root,"unsupported-"+mutation+".docx");File.Copy(path,bad,true);
            using(var package=WordprocessingDocument.Open(bad,true))
            {
                var table=package.MainDocumentPart!.Document.Body!.Elements<W.Table>().Single();var tc=table.Elements<W.TableRow>().First().Elements<W.TableCell>().First();
                if(mutation=="merge")tc.TableCellProperties!.Append(new W.GridSpan{Val=2});
                if(mutation=="nested")tc.Append(new W.Table());
                if(mutation=="vmerge")tc.TableCellProperties!.Append(new W.VerticalMerge{Val=W.MergedCellValues.Restart});
                if(mutation=="ragged")table.Elements<W.TableRow>().Last().Elements<W.TableCell>().Last().Remove();
                package.MainDocumentPart.Document.Save();
            }
            var instance=window.Editor.Document;var previous=Snapshot(DocumentBridge.FromFlow(instance));bool rejected=false;
            try{window.LoadDocument(bad);}catch(Exception ex)when(ex is NotSupportedException or InvalidDataException){rejected=true;}
            Require(rejected && ReferenceEquals(instance,window.Editor.Document) && previous==Snapshot(DocumentBridge.FromFlow(instance)),"Unsupported table replaced current editor: "+mutation);
        }
        results.Add("PASS: merged/nested/vmerged/ragged DOCX tables reject without replacing current document or embedded picture");
        var wordStyle=Path.Combine(root,"unsupported-wordstyle.docx");File.Copy(path,wordStyle,true);
        using(var package=WordprocessingDocument.Open(wordStyle,true))
        {
            var table=package.MainDocumentPart!.Document.Body!.Elements<W.Table>().Single();
            var props=table.GetFirstChild<W.TableProperties>()!;
            props.PrependChild(new W.TableStyle{Val="TableGrid"});props.Append(new W.TableLook{Val="04A0"});
            foreach(var wr in table.Elements<W.TableRow>()){wr.PrependChild(new W.TableRowProperties(new W.TableRowHeight{Val=400}));
                foreach(var wc in wr.Elements<W.TableCell>())wc.TableCellProperties!.Append(new W.Shading{Val=W.ShadingPatternValues.Clear,Fill="EEEEEE"},new W.TableCellVerticalAlignment{Val=W.TableVerticalAlignmentValues.Center});}
            package.MainDocumentPart.Document.Save();
        }
        Equal(sample,DocxStore.Load(wordStyle));
        results.Add("PASS: Word/WPS-style table markup (style, look, row height, shading, vAlign) opens with the same content");
        var widthPath=Path.Combine(root,"table-body-width.docx");
        DocxStore.Save(widthPath,new TextDocument(new(){P("栏宽")}));
        window.LoadDocument(widthPath); window.InsertTable(2,2);
        var fitted=Table(DocumentBridge.FromFlow(window.Editor.Document));
        double body=TableBridge.BodyWidthPoints(DocumentPage.Get(window.Editor.Document));
        Require(body>432 && Math.Abs(fitted.ColumnWidths.Sum()-body)<.001 && fitted.Alignment==TableAlignment.Left,"Inserted table left a gap beside the body column");
        results.Add("PASS: a newly inserted table uses the current body width instead of a fixed 432-point row");
        var narrow=TableBridge.Create(1,2);
        var narrowDoc=TextDocument.FromBlocks(new DocumentBlock[]{P("窄表前"), narrow, P("窄表后")});
        var narrowPath=Path.Combine(root,"table-narrow.docx"); DocxStore.Save(narrowPath,narrowDoc); window.LoadDocument(narrowPath);
        void InTable() => window.Editor.CaretPosition=window.Editor.Document.Blocks.OfType<Table>().Single().RowGroups[0].Rows[0].Cells[0].Blocks.FirstBlock.ContentStart;
        InTable(); window.FitTableToBody();
        var widened=Table(DocumentBridge.FromFlow(window.Editor.Document));
        Require(Math.Abs(widened.ColumnWidths.Sum()-body)<.001 && widened.ColumnWidths.All(w=>w>=18),"Fit-to-body did not fill the text column");
        window.Editor.Undo(); Require(Math.Abs(Table(DocumentBridge.FromFlow(window.Editor.Document)).ColumnWidths.Sum()-432)<.001,"Undo did not restore the narrow table");
        InTable(); window.AlignTable(TableAlignment.Center);
        var centered=Table(DocumentBridge.FromFlow(window.Editor.Document));
        Require(centered.Alignment==TableAlignment.Center && Math.Abs(centered.ColumnWidths.Sum()-432)<.001,"Center command changed the narrow table width");
        var centeredPath=Path.Combine(root,"table-centered.docx"); window.SaveDocument(centeredPath);
        Require(DocxStore.Load(centeredPath).Blocks.OfType<DocumentTable>().Single().Alignment==TableAlignment.Center,"Centered table alignment was lost on reload");
        var placed=DocumentBridge.ToFlow(DocxStore.Load(centeredPath)).Blocks.OfType<Table>().Single();
        double slack=body*4/3-432*4/3.0;
        Require(placed.Margin.Left>1 && Math.Abs(placed.Margin.Left-slack/2)<.6,"Centered narrow table was not placed in the body column");
        results.Add("PASS: fit-to-body fills the text column, and centering a narrower table survives DOCX reload and print layout");
        return results;
    }
}
