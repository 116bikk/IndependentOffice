using IndependentOffice.Writer;
using System.IO;
using DocumentFormat.OpenXml.Packaging;
using W=DocumentFormat.OpenXml.Wordprocessing;

internal static class ImportCompatibilityChecks
{
    internal static List<string> Run(string root)
    {
        var merged=TableBridge.Create(2,3);
        merged.Rows[0].Cells.Clear();
        merged.Rows[0].Cells.Add(new(new(){new(ParagraphAlignment.Center,new(){new("横向合并内容",true)})},3));
        var mergedDocument=TextDocument.FromBlocks(new DocumentBlock[]{merged});
        var appearanceDocument=TextDocument.FromBlocks(new DocumentBlock[]{merged with {Appearance=new(1,"000000",0,5.4,0,5.4)}});
        var appearanceRoundtrip=DocumentBridge.FromFlow(DocumentBridge.ToFlow(appearanceDocument));
        if(System.Text.Json.JsonSerializer.Serialize(appearanceDocument)!=System.Text.Json.JsonSerializer.Serialize(appearanceRoundtrip))
            throw new Exception("Custom table border and padding changed in WPF");
        var appearancePath=Path.Combine(root,"table-appearance.docx");
        DocxStore.Save(appearancePath,appearanceDocument);
        if(System.Text.Json.JsonSerializer.Serialize(DocxStore.Load(appearancePath))!=System.Text.Json.JsonSerializer.Serialize(appearanceDocument))
            throw new Exception("Custom table border and padding changed in DOCX");
        var mergedPath=Path.Combine(root,"merged-grid.docx");
        DocxStore.Save(mergedPath,mergedDocument);
        var mergedLoaded=DocxStore.Load(mergedPath);
        var mergedFlow=DocumentBridge.FromFlow(DocumentBridge.ToFlow(mergedLoaded));
        if(System.Text.Json.JsonSerializer.Serialize(mergedDocument)!=System.Text.Json.JsonSerializer.Serialize(mergedFlow))
            throw new Exception("Horizontal grid span changed through DOCX and WPF");
        var path=Path.Combine(root,"explicit-line-breaks.docx");
        using(var package=WordprocessingDocument.Create(path,DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main=package.AddMainDocumentPart();
            main.Document=new W.Document(new W.Body(new W.Paragraph(new W.Run(
                new W.Text("第一行"),new W.Break{Type=W.BreakValues.TextWrapping},new W.Text("第二行"),
                new W.CarriageReturn(),new W.Text("第三行")))));
        }
        var loaded=DocxStore.Load(path);
        string Text(TextDocument document)=>string.Concat(document.Paragraphs.SelectMany(p=>p.Segments).Select(s=>s.Text));
        if(Text(loaded)!="第一行\n第二行\n第三行")throw new Exception("Explicit line break import lost text");
        var saved=Path.Combine(root,"explicit-line-breaks-roundtrip.docx");
        DocxStore.Save(saved,loaded);
        if(Text(DocxStore.Load(saved))!=Text(loaded))throw new Exception("Line breaks changed after reopen");
        using(var package=WordprocessingDocument.Open(path,true))
        {
            var paragraph=package.MainDocumentPart!.Document.Body!.Elements<W.Paragraph>().Single();
            paragraph.PrependChild(new W.ProofError{Type=W.ProofingErrorValues.SpellStart});
            paragraph.AppendChild(new W.ProofError{Type=W.ProofingErrorValues.SpellEnd});
            paragraph.Elements<W.Run>().Single().AppendChild(new W.LastRenderedPageBreak());
        }
        if(Text(DocxStore.Load(path))!=Text(loaded))throw new Exception("Proofing or layout metadata changed text");
        return new(){"PASS explicit text-wrapping break and carriage return preserve Chinese through DOCX reopen", "PASS spelling markers and last-rendered-page metadata preserve body text without inserting breaks"};
    }
}
