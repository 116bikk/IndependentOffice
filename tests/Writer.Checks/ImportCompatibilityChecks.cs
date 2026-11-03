using IndependentOffice.Writer;
using System.IO;
using DocumentFormat.OpenXml.Packaging;
using W=DocumentFormat.OpenXml.Wordprocessing;

internal static class ImportCompatibilityChecks
{
    internal static List<string> Run(string root)
    {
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
