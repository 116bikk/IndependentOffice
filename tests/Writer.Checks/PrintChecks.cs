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
        var configured=DocumentBridge.ToFlow(model); PageFlow.Configure(configured, model.Page);
        double body=model.Page.WidthDip-model.Page.Padding.Left-model.Page.Padding.Right;
        if(Math.Abs(configured.ColumnWidth-body)>.01 || configured.PagePadding!=model.Page.Padding)
            throw new Exception("Print column width is not the editor body width");
        DocxStore.Save(System.IO.Path.Combine(root,"print-long.docx"),model);
        owner.Foreground=System.Windows.Media.Brushes.White;
        var preview=new PrintPreviewWindow(owner,model);
        var fitPreview=new PrintPreviewWindow(owner,model);
        fitPreview.Viewer.Measure(new Size(900,650));fitPreview.Viewer.Arrange(new Rect(0,0,900,650));fitPreview.Viewer.UpdateLayout();fitPreview.FitPage();
        if(fitPreview.Viewer.Zoom>=100 || fitPreview.Viewer.Zoom<fitPreview.Viewer.MinZoom)
            throw new Exception("Fit-page zoom did not fit portrait paper into preview viewport");
        var detached=fitPreview.CreatePrintDocument();
        var detachedPaginator=((IDocumentPaginatorSource)detached).DocumentPaginator;
        detachedPaginator.ComputePageCount();
        using(var printedPage=detachedPaginator.GetPage(0))
            if(printedPage.Size!=new Size(model.Page.WidthDip,model.Page.HeightDip))
                throw new Exception("Screen preview changed physical print paper size");
        if(System.Text.Json.JsonSerializer.Serialize(DocumentBridge.FromFlow(detached))!=System.Text.Json.JsonSerializer.Serialize(model))
            throw new Exception("Detached printing changed document content");
        var pageMap=new EditablePageLayout(model);
        if(pageMap.Pages.Count<2)throw new Exception("Editable page map did not paginate");
        foreach(var mapped in pageMap.Pages)
            if(pageMap.FindPage(mapped.Start)!=mapped.Number || mapped.Start.CompareTo(mapped.End)>0)throw new Exception("Editable page boundaries not stable");
        var collected=string.Concat(pageMap.Pages.Select(p=>DocumentBridge.Text(p.Start,p.End)));
        if(collected!=DocumentBridge.Text(pageMap.Document.ContentStart,pageMap.Document.ContentEnd))throw new Exception("Page map lost or duplicated boundary text");
        var larger=TextDocument.FromBlocks(model.Paragraphs.Select(p=>p with {Segments=p.Segments.Select(s=>s with {FontSizePoints=26}).ToList()}));
        if(new EditablePageLayout(larger).Pages.Count<=pageMap.Pages.Count)throw new Exception("Page map ignored actual font size");
        var compact=new EditablePageLayout(new TextDocument(new(){new(ParagraphAlignment.Left,new(){new("删除后只剩一段",false)})}));
        if(compact.Pages.Count!=1)throw new Exception("Deleted content did not reflow to one page");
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
        using(var sliced=new SlicePaginator(model))
        {
            sliced.ComputePageCount();
            var layout=new EditablePageLayout(model);
            if(sliced.PageCount!=layout.Pages.Count || sliced.PageCount!=paginator.PageCount || preview.Pages.PageCount!=sliced.PageCount)
                throw new Exception($"Long sample page count changed: slice {sliced.PageCount}, map {layout.Pages.Count}, preview {paginator.PageCount}/{preview.Pages.PageCount}");
            var actual=PageSlicePlanner.SliceText(sliced.MeasuredDocument, sliced.Slices).Select(Compact).ToList();
            var expected=layout.Pages.Select(p=>Compact(DocumentBridge.Text(p.Start, p.End))).ToList();
            if(actual.Count!=expected.Count)throw new Exception("Long sample slice text count differs");
            for(int i=0;i<expected.Count;i++)
            {
                if(actual[i]==expected[i])continue;
                static string Brief(string text)=>text.Length<=48?text:text[..48];
                throw new Exception($"Long sample page {i+1} text changed. Slice '{Brief(actual[i])}' print '{Brief(expected[i])}'");
            }
            using(var first=sliced.GetPage(0))
            {
                if(first.Size!=new Size(model.Page.WidthDip, model.Page.HeightDip))throw new Exception("Slice page size is not the document paper");
                var glyphs=string.Concat(PdfTextCollector.Collect(first.Visual).OrderBy(f=>f.Bounds.Top).ThenBy(f=>f.Bounds.Left).Select(f=>f.Text));
                if(!glyphs.Contains("分页验证第1段") || glyphs.Contains("分页验证第150段"))
                    throw new Exception("First slice page text layer is not limited to its own paragraphs");
            }
            using(var secondPage=sliced.GetPage(1))
            {
                var glyphs=string.Concat(PdfTextCollector.Collect(secondPage.Visual).OrderBy(f=>f.Bounds.Top).ThenBy(f=>f.Bounds.Left).Select(f=>f.Text));
                if(glyphs.Length==0 || glyphs.Contains("分页验证第1段"))
                    throw new Exception("Second slice page lost its own text or repeated page 1");
            }
            var sliceRange=new PrintPaginator(sliced,sheet,printable,2,3);
            using(var output=sliceRange.GetPage(0))
            {
                var drawing=System.Windows.Media.VisualTreeHelper.GetDrawing(output.Visual);
                IEnumerable<System.Windows.Media.GeometryDrawing> Shapes(System.Windows.Media.Drawing current)=>
                    current is System.Windows.Media.GeometryDrawing shape ? new[]{shape} :
                    current is System.Windows.Media.DrawingGroup group ? group.Children.SelectMany(Shapes) : Enumerable.Empty<System.Windows.Media.GeometryDrawing>();
                var brush=(System.Windows.Media.VisualBrush)Shapes(drawing).Single().Brush;
                using var expectedPage=sliced.GetPage(1);
                var actualText=string.Concat(PdfTextCollector.Collect(brush.Visual).Select(f=>f.Text));
                var expectedText=string.Concat(PdfTextCollector.Collect(expectedPage.Visual).Select(f=>f.Text));
                if(actualText.Length==0 || actualText!=expectedText)throw new Exception("Slice print range did not map to source page 2");
            }
            if(sliced.PageSize!=new Size(model.Page.WidthDip, model.Page.HeightDip))throw new Exception("Print scaling repaginated slice source");
        }
        preview.Close(); fitPreview.Close(); owner.Close();
        var split=new TextDocument(new(){new(ParagraphAlignment.Left,new(){new("第一页",false)}),new(ParagraphAlignment.Left,new(){new("第二页",true)},PageBreakBefore:true)});
        var splitPath=System.IO.Path.Combine(root,"paragraph-page-break.docx"); DocxStore.Save(splitPath,split);
        var restored=DocxStore.Load(splitPath);
        if(!restored.Paragraphs[1].PageBreakBefore || !DocumentBridge.FromFlow(DocumentBridge.ToFlow(restored)).Paragraphs[1].PageBreakBefore)throw new Exception("Paragraph page break was lost");
        using(var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(splitPath,false))
            if(new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any())throw new Exception("Page break DOCX schema invalid");
        var splitFlow=DocumentBridge.ToFlow(restored); splitFlow.PageWidth=restored.Page.WidthDip; splitFlow.PageHeight=restored.Page.HeightDip;
        var splitPages=((IDocumentPaginatorSource)splitFlow).DocumentPaginator; splitPages.ComputePageCount();
        if(splitPages.PageCount!=2)throw new Exception("Paragraph break did not produce two real pages");
        var edit=new MainWindow(); edit.Editor.ApplyTemplate(); edit.LoadDocument(splitPath);
        var second=(Paragraph)edit.Editor.Document.Blocks.LastBlock;
        edit.Editor.CaretPosition=second.ContentStart; edit.RefreshPaperMenu();
        var toggle=edit.PaperToolbarButton.ContextMenu.Items.OfType<System.Windows.Controls.MenuItem>().Single(i=>i.Header as string=="当前段落从新页开始");
        if(!toggle.IsChecked || !toggle.IsEnabled)throw new Exception("Page-break menu not synchronized");
        toggle.IsChecked=false; toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.MenuItem.ClickEvent));
        if(second.BreakPageBefore || !edit.WorkspaceDirty)throw new Exception("Page-break menu failed to change document");
        if(!edit.Editor.Undo() || !second.BreakPageBefore || edit.WorkspaceDirty)throw new Exception("Page-break undo did not restore clean state");
        edit.Close();
        return new(){"PASS: independent Chinese multi-page print preview honors document paper dimensions without changing editor content",
            "PASS: print range, shrink-to-fit, printable margins and invalid-page guards preserve source pagination",
            "PASS: long Chinese print sample keeps its page count and page text when tall objects continue onto later pages",
            "PASS: paragraph-before page break persists through DOCX, validates schema and yields two true pages"};
    }
    private static string Compact(string value)=>string.Concat(value.Where(c=>!char.IsWhiteSpace(c)));
}
