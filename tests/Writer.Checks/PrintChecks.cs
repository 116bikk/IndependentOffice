using IndependentOffice.Writer;
using System.Text.Json;
using System.Windows.Documents;
using System.Windows.Interop;

internal static class PrintChecks
{
    internal static List<string> Run()
    {
        var owner=new MainWindow(); new WindowInteropHelper(owner).EnsureHandle();
        var before=JsonSerializer.Serialize(DocumentBridge.FromFlow(owner.Editor.Document));
        var model=new TextDocument(Enumerable.Range(1,150).Select(i=>new TextParagraph(ParagraphAlignment.Left,new(){new($"分页验证第{i}段：中文内容保持。",false)},SpaceAfter:12)).ToList());
        var preview=new PrintPreviewWindow(owner,model);
        var paginator=((IDocumentPaginatorSource)preview.PreviewDocument).DocumentPaginator;
        paginator.ComputePageCount();
        if(paginator.PageCount<2)throw new Exception("Long preview was not paginated");
        if(before!=JsonSerializer.Serialize(DocumentBridge.FromFlow(owner.Editor.Document)))throw new Exception("Preview changed editor");
        if(preview.PreviewDocument.PageWidth!=model.Page.WidthDip || preview.PreviewDocument.PageHeight!=model.Page.HeightDip)throw new Exception("Paper dimensions differ");
        preview.Close(); owner.Close();
        return new(){"PASS: independent Chinese multi-page print preview honors document paper dimensions without changing editor content"};
    }
}
