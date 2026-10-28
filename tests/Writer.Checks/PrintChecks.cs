using IndependentOffice.Writer;
using System.Text.Json;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows;

internal static class PrintChecks
{
    internal static List<string> Run(string root)
    {
        var owner=new MainWindow(); new WindowInteropHelper(owner).EnsureHandle();
        var before=JsonSerializer.Serialize(DocumentBridge.FromFlow(owner.Editor.Document));
        var model=new TextDocument(Enumerable.Range(1,150).Select(i=>new TextParagraph(ParagraphAlignment.Left,new(){new($"分页验证第{i}段：中文内容保持。",false)},SpaceAfter:12)).ToList());
        DocxStore.Save(System.IO.Path.Combine(root,"print-long.docx"),model);
        owner.Foreground=System.Windows.Media.Brushes.White;
        var preview=new PrintPreviewWindow(owner,model);
        if(preview.PreviewDocument.Foreground!=System.Windows.Media.Brushes.Black || preview.PreviewDocument.Background!=System.Windows.Media.Brushes.White)
            throw new Exception("Print preview inherited dark-mode document ink or lost white paper");
        var paginator=((IDocumentPaginatorSource)preview.PreviewDocument).DocumentPaginator;
        paginator.ComputePageCount();
        if(paginator.PageCount<2)throw new Exception("Long preview was not paginated");
        if(before!=JsonSerializer.Serialize(DocumentBridge.FromFlow(owner.Editor.Document)))throw new Exception("Preview changed editor");
        if(preview.PreviewDocument.PageWidth!=model.Page.WidthDip || preview.PreviewDocument.PageHeight!=model.Page.HeightDip)throw new Exception("Paper dimensions differ");
        var originalSize=paginator.PageSize;
        var printable=new Rect(24,30,450,650); var sheet=new Size(500,720);
        var range=new PrintPaginator(paginator,sheet,printable,2,3);
        if(range.PageCount!=2 || range.GetPage(-1)!=System.Windows.Documents.DocumentPage.Missing || range.GetPage(2)!=System.Windows.Documents.DocumentPage.Missing)
            throw new Exception("Print range bounds differ");
        using(var output=range.GetPage(0))
        {
            if(output.Size!=sheet || !printable.Contains(output.ContentBox) || output.ContentBox.Width>originalSize.Width || output.ContentBox.Height>originalSize.Height)
                throw new Exception("Print scaling did not stay within printable area");
            var drawing=System.Windows.Media.VisualTreeHelper.GetDrawing(output.Visual);
            IEnumerable<System.Windows.Media.GeometryDrawing> Shapes(System.Windows.Media.Drawing current) =>
                current is System.Windows.Media.GeometryDrawing shape ? new[]{shape} :
                current is System.Windows.Media.DrawingGroup group ? group.Children.SelectMany(Shapes) : Enumerable.Empty<System.Windows.Media.GeometryDrawing>();
            var image=Shapes(drawing).Single();
            var brush=(System.Windows.Media.VisualBrush)image.Brush;
            using var expectedPage=paginator.GetPage(1);
            var actualText=string.Concat(PdfTextCollector.Collect(brush.Visual).Select(f=>f.Text));
            var expectedText=string.Concat(PdfTextCollector.Collect(expectedPage.Visual).Select(f=>f.Text));
            if(actualText.Length==0 || actualText!=expectedText)throw new Exception("Selected print range did not map to source page 2");
        }
        if(paginator.PageSize!=originalSize)throw new Exception("Print scaling repaginated source");
        foreach(var pair in new[]{(0,1),(3,2),(1,paginator.PageCount+1)})
        {
            bool rejected=false; try{new PrintPaginator(paginator,sheet,printable,pair.Item1,pair.Item2);}catch(ArgumentException){rejected=true;}
            if(!rejected)throw new Exception("Invalid page range accepted");
        }
        preview.Close(); owner.Close();
        return new(){"PASS: independent Chinese multi-page print preview honors document paper dimensions without changing editor content",
            "PASS: print range, shrink-to-fit, printable margins and invalid-page guards preserve source pagination"};
    }
}
