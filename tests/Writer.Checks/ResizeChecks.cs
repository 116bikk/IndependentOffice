using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using IndependentOffice.Writer;
using DocumentFormat.OpenXml.Packaging;

internal static class ResizeChecks
{
    private static void Require(bool b,string message) { if(!b) throw new Exception(message); }
    private static void Equal(TextDocument a,TextDocument b) => Require(JsonSerializer.Serialize(a)==JsonSerializer.Serialize(b),"Resize changed document: "+JsonSerializer.Serialize(b));
    private static TextDocument Capture(MainWindow w) => DocumentBridge.FromFlow(w.Editor.Document);
    private static DocumentTable Table(TextDocument d) => d.Blocks.OfType<DocumentTable>().Single();
    private static InlinePicture Picture(TextDocument d) => ((TextParagraph)d.Blocks[0]).Segments.Single(s=>s.Picture!=null).Picture!;
    private static Table FlowTable(MainWindow w) => w.Editor.Document.Blocks.OfType<Table>().Single();
    internal static List<string> Desktop(string root)
    {
        var file=Path.Combine(root,"desktop-resize.docx");var doc=DocxStore.Load(file);var image=Picture(doc);var table=Table(doc);var expected=Sample(root);
        Require(image.WidthPoints>180 && image.WidthPoints<300 && Math.Abs(image.WidthPoints/image.HeightPoints-2)<.00001,"Desktop picture was not enlarged proportionally");
        Require(table.ColumnWidths.Count==2 && table.ColumnWidths[0]>216 && table.ColumnWidths[0]<400 && Math.Abs(table.ColumnWidths.Sum()-432)<.001,"Desktop internal edge did not transfer width to adjacent column");
        var paragraph=(TextParagraph)expected.Blocks[0];paragraph.Segments[1]=paragraph.Segments[1] with {Picture=Picture(expected) with {WidthPoints=image.WidthPoints,HeightPoints=image.HeightPoints}};
        expected=TextDocument.FromBlocks(expected.Blocks.Select(b=>b is DocumentTable t?t with {ColumnWidths=table.ColumnWidths.ToList()}:b));Equal(expected,doc);Schema(file);
        using var package=WordprocessingDocument.Open(file,false);XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main",dw="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
        var xml=XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);Require(long.Parse(xml.Descendants(dw+"extent").First().Attribute("cx")!.Value)==(long)Math.Round(image.WidthPoints*12700) &&
            xml.Descendants(w+"gridCol").Sum(c=>int.Parse(c.Attribute(w+"w")!.Value))==8640,"Desktop independent sizes do not match embedded DrawingML/grid");
        File.WriteAllText(Path.Combine(root,"desktop-resize.xml"),package.MainDocumentPart.Document.OuterXml);
        File.WriteAllText(Path.Combine(root,"desktop-measurements.json"),JsonSerializer.Serialize(new {image.WidthPoints,image.HeightPoints,table.ColumnWidths}));
        return new(){"PASS: actual desktop mouse-drag DOCX retains enlarged image ratio/bytes and adjusted adjacent columns with all other text/format/image data exact",
            "PASS: desktop resize schema and independent XML preserve image EMU and fixed total 8640-twip table grid"};
    }
    private static TextDocument Sample(string root)
    {
        var picture=PictureCodec.Load(Path.GetFullPath(Path.Combine(root,"../pictures/sample.png"))) with {WidthPoints=180,HeightPoints=90};
        var table=TableBridge.Create(2,2);
        table.Rows[0].Cells[0].Paragraphs[0]=new(ParagraphAlignment.Center,new(){new("左列",true)});
        table.Rows[0].Cells[1].Paragraphs[0]=new(ParagraphAlignment.Left,new(){new("右列",false)});
        table.Rows[1].Cells[0].Paragraphs[0]=new(ParagraphAlignment.Left,new(){new("格内图片",false),new("",false,Picture:picture with {WidthPoints=36,HeightPoints=18})});
        table.Rows[1].Cells[1].Paragraphs[0]=new(ParagraphAlignment.Right,new(){new("保留格式",false,true,true)});
        return TextDocument.FromBlocks(new DocumentBlock[]{new TextParagraph(ParagraphAlignment.Center,new(){new("图片前",true),new("",false,Picture:picture),new("图片后",false)}),table,new TextParagraph(ParagraphAlignment.Left,new(){new("表格后",false)})});
    }
    private static void Schema(string file)
    {
        using var p=WordprocessingDocument.Open(file,false);var errors=new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(p).ToList();
        Require(errors.Count==0,string.Join(";",errors.Select(e=>e.Description)));
    }
    internal static List<string> Run(string root,bool verify)
    {
        var results=new List<string>();var sample=Sample(root);var original=Path.Combine(root,"resize-base.docx");var path=Path.Combine(root,"resize-roundtrip.docx");
        if(verify)
        {
            var loaded=DocxStore.Load(path);var table=Table(loaded);Require(Picture(loaded).WidthPoints==240 && Picture(loaded).HeightPoints==120 && table.ColumnWidths.SequenceEqual(new double[]{180,252}),"Reopen sizes differ");
            Equal(loaded,DocumentBridge.FromFlow(DocumentBridge.ToFlow(loaded)));Schema(path);
            results.Add("PASS: fresh process restores resized image 240x120 points and table columns 180/252 with text/image metadata intact");
            var next=Path.Combine(root,"resize-second-generation.docx");DocxStore.Save(next,DocumentBridge.FromFlow(DocumentBridge.ToFlow(loaded)));Equal(loaded,DocxStore.Load(next));Schema(next);
            results.Add("PASS: second-generation DOCX retains resized image/table widths and schema-valid relationships");return results;
        }
        DocxStore.Save(original,sample);
        var window=new MainWindow { Left=-20000,Top=0,Width=1280,Height=900,ShowActivated=false,ShowInTaskbar=false };
        window.Show();
        try
        {
            window.LoadDocument(original);window.UpdateLayout();window.Editor.UpdateLayout();
            var picture=MainWindow.Pictures(((Paragraph)window.Editor.Document.Blocks.FirstBlock).Inlines).Single();
            var bounds=window.PictureBounds(picture);Require(!bounds.IsEmpty && Math.Abs(bounds.Width-240)<.1 && Math.Abs(bounds.Height-120)<.1,"Image geometry differs from rendered DIP size");
            var tableBounds=window.TableBounds(FlowTable(window));
            Require(!tableBounds.IsEmpty && Math.Abs(tableBounds.Width-576)<2,"Table geometry differs from fixed columns: "+tableBounds);
            File.WriteAllText(Path.Combine(root,"geometry.json"),JsonSerializer.Serialize(new {image=bounds.ToString(),table=tableBounds.ToString()}));
            window.ZoomControl.Value=1.25;window.UpdateLayout();
            Require(Math.Abs(window.TableBounds(FlowTable(window)).Width-576)<2 && Math.Abs(window.PictureBounds(picture).Width-240)<.1,"125% zoom broke editor-relative geometry");
            window.ZoomControl.Value=.9;window.UpdateLayout();
            results.Add("PASS: live WPF image/table edge geometry is in editor coordinates despite centered text and page padding");
            var start=bounds.BottomRight;Require(window.BeginResizeAt(start,false),"Image corner not hit");
            window.UpdateResizeAt(new Point(start.X+80,start.Y+40));Equal(sample,Capture(window));Require(!window.Editor.CanUndo,"Preview polluted undo");window.CancelResize();Equal(sample,Capture(window));
            Require(!window.Title.EndsWith(" *"),"Cancel preview left dirty");
            results.Add("PASS: image drag preview/cancel preserves content, saved state and undo history");
            window.BeginResizeAt(start,false);window.UpdateResizeAt(new Point(start.X+80,start.Y+40));window.FinishResize();
            var resized=Capture(window);Require(Picture(resized).WidthPoints==240 && Picture(resized).HeightPoints==120,"Proportional corner drag size incorrect");
            Require(window.Editor.Undo(),"Drag undo unavailable");Equal(sample,Capture(window));window.Editor.Redo();Equal(resized,Capture(window));
            results.Add("PASS: image corner drag commits proportional resize once and native undo/redo restores bytes and sizes");
            window.LoadDocument(original);window.UpdateLayout();var t=FlowTable(window);var tb=window.TableBounds(t);var boundary=new Point(tb.Left+288,tb.Top+10);
            Require(window.BeginResizeAt(boundary,false),"Internal column boundary not hit");window.UpdateResizeAt(new Point(boundary.X-48,boundary.Y));Equal(sample,Capture(window));window.FinishResize();
            var column=Capture(window);Require(Table(column).ColumnWidths.SequenceEqual(new double[]{180,252}),"Adjacent column adjustment lost total width");
            window.Editor.Undo();Equal(sample,Capture(window));window.Editor.Redo();Equal(column,Capture(window));
            results.Add("PASS: internal table edge drag changes adjacent widths to 180/252, keeps content/total width and undoes once");
            window.ResizeTableColumn(FlowTable(window),1,200);var outer=Capture(window);Require(Table(outer).ColumnWidths.SequenceEqual(new double[]{180,200}),"Right outer edge size incorrect");window.Editor.Undo();Equal(column,Capture(window));
            results.Add("PASS: table right-edge width can change total width while native undo restores original table/content");
            var before=Capture(window);var history=window.Editor.CanUndo;
            foreach(var width in new[]{0.0,17.95,500,double.NaN})
            { bool rejected=false;try{window.ResizeTableColumn(FlowTable(window),0,width);}catch(Exception ex)when(ex is InvalidDataException or ArgumentOutOfRangeException){rejected=true;}Require(rejected,"Invalid column size accepted");Equal(before,Capture(window)); }
            Require(window.Editor.CanUndo==history,"Rejected resize changed undo history");
            results.Add("PASS: invalid/too-narrow/oversize/NaN column resize rejects before edits or undo changes");
            Require(MainWindow.PictureDragWidth(Picture(sample),-100000,-100000,1,1)==2 && MainWindow.PictureDragWidth(Picture(sample),100000,100000,1,1)==720,"Picture drag limits incorrect");
            window.UpdateLayout();tb=window.TableBounds(FlowTable(window));var edge=new Point(tb.Left+240,tb.Top+10);
            Require(window.BeginResizeAt(edge,false),"Column edge lost after undo");window.UpdateResizeAt(new Point(edge.X+100000,edge.Y));window.FinishResize();
            Require(Table(Capture(window)).ColumnWidths.SequenceEqual(new double[]{414,18}),"Column clamp did not retain 18pt neighbor");window.Editor.Undo();Equal(before,Capture(window));
            results.Add("PASS: overshooting drag clamps image ratio/size and column neighbor minimum without corrupting geometry");
            window.LoadDocument(original);window.UpdateLayout();var image=MainWindow.Pictures(((Paragraph)window.Editor.Document.Blocks.FirstBlock).Inlines).Single();window.SelectPicture(image);window.ResizePicture(240);window.ResizeTableColumn(FlowTable(window),0,180);window.SaveDocument(path);
            var final=Capture(window);Equal(final,DocxStore.Load(path));Schema(path);Require(!window.Title.EndsWith(" *"),"Saved resize still dirty");
            using(var package=WordprocessingDocument.Open(path,false))
            {
                XNamespace w="http://schemas.openxmlformats.org/wordprocessingml/2006/main",dw="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";
                var xml=XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
                Require(xml.Descendants(w+"gridCol").Select(e=>(string?)e.Attribute(w+"w")).SequenceEqual(new[]{"3600","5040"}) && xml.Descendants(dw+"extent").First().Attribute("cx")?.Value=="3048000","Independent dimensions differ");
                File.WriteAllText(Path.Combine(root,"resize-document.xml"),package.MainDocumentPart.Document.OuterXml);
            }
            results.Add("PASS: actual editor save and independent XML preserve image EMU/table twip sizes with schema-valid DOCX");
            Require(window.Icon is BitmapFrame && window.Icon.Width>0,"Window icon missing");
            var exe=Path.Combine(AppContext.BaseDirectory,"IndependentOffice.Writer.exe");var bytes=File.ReadAllBytes(exe);
            var icon=File.ReadAllBytes(Path.GetFullPath(Path.Combine(root,"../../../src/IndependentOffice.Writer/Assets/Writer.ico")));
            var entry=6+(BitConverter.ToUInt16(icon,4)-1)*16;var length=BitConverter.ToInt32(icon,entry+8);var offset=BitConverter.ToInt32(icon,entry+12);
            Require(bytes.AsSpan().IndexOf(icon.AsSpan(offset,length))>=0,"Authored icon PNG payload missing from executable resources");
            results.Add("PASS: actual MainWindow loads multi-resolution icon resource and apphost is built with authored icon");
        }
        finally { window.LoadDocument(original);window.Close(); }
        return results;
    }
}
