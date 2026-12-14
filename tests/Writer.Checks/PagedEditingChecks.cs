using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using IndependentOffice.Writer;
using DocumentPage = IndependentOffice.Writer.DocumentPage;

internal static class PagedEditingChecks
{
    internal static void Host(string root)
    {
        var window=new MainWindow();
        window.Editor.Document=DocumentBridge.ToFlow(new TextDocument(Enumerable.Range(1,60).Select(i=>
            new TextParagraph(ParagraphAlignment.Left,new(){new($"跨页选区验证第{i:D2}段：中文原文保持。",false)},SpaceAfter:12)).ToList()));
        window.ZoomControl.Value=.55;
        window.SaveDocument(System.IO.Path.Combine(root,"selection-host.docx"));
        window.Closed+=(_,_)=>Dispatcher.CurrentDispatcher.InvokeShutdown();
        window.Show();Dispatcher.Run();
    }
    internal static List<string> VerifyDesktopSelection(string root)
    {
        var model=DocxStore.Load(System.IO.Path.Combine(root,"selection-host.docx"));
        if(model.Paragraphs.Count!=60)throw new Exception("Desktop selection changed paragraph count");
        for(int i=0;i<60;i++)
        {
            var paragraph=model.Paragraphs[i];
            if(string.Concat(paragraph.Segments.Select(s=>s.Text))!=$"跨页选区验证第{i+1:D2}段：中文原文保持。")throw new Exception("Desktop selection changed original text");
            var bold=string.Concat(paragraph.Segments.Where(s=>s.Bold).Select(s=>s.Text));
            var expected=i is 24 or 25?$"跨页选区验证第{i+1:D2}段：中文原文保持。":i==26?"跨页选区验证第27段：":"";
            if(bold!=expected)throw new Exception($"Desktop cross-sheet bold differs at paragraph {i+1}");
        }
        return new(){"PASS desktop forward/reverse cross-sheet selection preserves 60 paragraphs and exact saved bold boundaries"};
    }
    private static void Pump(MainWindow window)
    {
        window.UpdateLayout();
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame); window.UpdateLayout(); window.PagePresenter.Reflow(); window.UpdateLayout();
    }
    internal static List<string> Run(string root)
    {
        var results = new List<string>();
        results.AddRange(PlanAndAddress());
        var window = new MainWindow(); window.Show(); Pump(window);
        var editor = window.Editor;
        editor.Document = DocumentBridge.Empty(); editor.Focus();
        for (int i=0;i<90;i++) System.Windows.Documents.EditingCommands.EnterParagraphBreak.Execute(null,editor);
        Pump(window);
        if(window.PagePresenter.PageCount<2)throw new Exception("Enter did not create a second editing sheet");
        if(window.PagePresenter.CaretPage!=window.PagePresenter.PageCount)throw new Exception("Caret remained on first sheet after Enter");
        editor.BeginChange(); editor.SelectAll();editor.Selection.Text="删除后回流"; editor.EndChange();Pump(window);
        if(window.PagePresenter.PageCount!=1)throw new Exception("Deleting content left empty sheets");
        editor.Undo();Pump(window);
        if(window.PagePresenter.PageCount<2)throw new Exception("Undo did not restore sheets");
        editor.Redo();Pump(window);
        if(window.PagePresenter.PageCount!=1)throw new Exception("Redo did not reflow sheets");
        editor.Document=DocumentBridge.ToFlow(new TextDocument(Enumerable.Range(1,150).Select(i=>new TextParagraph(ParagraphAlignment.Left,new(){new($"分页验证第{i}段：中文内容保持。",false)},SpaceAfter:12)).ToList()));
        Pump(window);
        int count=window.PagePresenter.PageCount;
        if(count<2 || window.PagePresenter.Slices.Zip(window.PagePresenter.Slices.Skip(1)).Any(p=>Math.Abs(p.First.End-p.Second.Start)>.001))
            throw new Exception("Long document page slices lost source lines");
        foreach(var paragraph in editor.Document.Blocks.OfType<Paragraph>())
        {
            var pointer=paragraph.ContentStart.GetInsertionPosition(LogicalDirection.Forward)!;
            var rect=pointer.GetCharacterRect(LogicalDirection.Forward);
            int sheet=window.PagePresenter.Slices.Select((s,i)=>(s,i)).Last(p=>rect.Top>=p.s.Start-.5).i;
            var display=new Point(rect.X+.1,sheet*(DocumentPage.Get(editor.Document).HeightDip+24)+DocumentPage.Get(editor.Document).Padding.Top+rect.Top-window.PagePresenter.Slices[sheet].Start+rect.Height/2);
            var hit=window.PagePresenter.PositionAt(display);
            if(hit==null || hit.Paragraph!=paragraph)throw new Exception("Projected sheet hit returned another paragraph");
        }
        var layout=DocumentPage.Get(editor.Document);
        for(int sheet=0;sheet<count;sheet++)
        foreach(double localY in new[]{0.0,layout.HeightDip-1})
        {
            var hit=window.PagePresenter.PositionAt(new Point(layout.Padding.Left+5,sheet*(layout.HeightDip+24)+localY));
            if(hit==null)throw new Exception("Paper margin click did not resolve a text position");
            var rect=hit.GetCharacterRect(LogicalDirection.Forward);
            var slice=window.PagePresenter.Slices[sheet];
            if(rect.Top<slice.Start-.5 || (sheet<count-1 && rect.Top>=slice.End-.5))
                throw new Exception($"Paper margin on sheet {sheet+1} resolved to another sheet");
        }
        AssertSamePages(window, "Long Chinese sample");
        results.Add("PASS editor sheets match print pages for the long Chinese sample");
        if(window.WorkspaceScroll.ScrollableHeight<80)throw new Exception("Long sample did not extend past the viewport");
        editor.CaretPosition=editor.Document.ContentStart; window.WorkspaceScroll.ScrollToVerticalOffset(0); Pump(window);
        window.PagePresenter.DragOutside(1, 240);
        if(window.WorkspaceScroll.VerticalOffset<80)throw new Exception("Drag below the viewport did not scroll");
        if(editor.Selection.IsEmpty)throw new Exception("Drag below the viewport did not extend the selection");
        double scrolled=window.WorkspaceScroll.VerticalOffset;
        window.PagePresenter.DragOutside(-1, 200);
        if(window.WorkspaceScroll.VerticalOffset>scrolled-40)throw new Exception("Drag above the viewport did not scroll upward");
        if(editor.Selection.IsEmpty)throw new Exception("Upward drag did not keep a selection");
        results.Add("PASS dragging past the viewport scrolls and extends the selection in both directions");
        editor.CaretPosition=editor.Document.ContentStart; window.WorkspaceScroll.ScrollToVerticalOffset(0); Pump(window);
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(794,2300,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(window.PagePresenter);
        byte[] pixel=new byte[4];
        bitmap.CopyPixels(new Int32Rect(10,10,1,1),pixel,4,0);
        if(!pixel.All(v=>v==255))throw new Exception("Sheet is not white");
        bitmap.CopyPixels(new Int32Rect(10,1130,1,1),pixel,4,0);
        if(pixel[3]!=0)throw new Exception("Page gap was painted as continuous paper");
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using(var file=System.IO.File.Create(System.IO.Path.Combine(root,"sheets.png")))encoder.Save(file);
        var path=System.IO.Path.Combine(root,"editing-roundtrip.docx");
        var before=System.Text.Json.JsonSerializer.Serialize(DocumentBridge.FromFlow(editor.Document));
        DocxStore.Save(path,DocumentBridge.FromFlow(editor.Document));editor.Document=DocumentBridge.ToFlow(DocxStore.Load(path));Pump(window);
        if(window.PagePresenter.PageCount!=count || before!=System.Text.Json.JsonSerializer.Serialize(DocumentBridge.FromFlow(editor.Document)))
            throw new Exception("Reopen changed content or editing page count");
        window.SearchPanel.Visibility=Visibility.Visible;window.SearchQuery.Text="第150段";Pump(window);
        if(window.PagePresenter.CaretPage!=count || window.WorkspaceScroll.VerticalOffset<100)
            throw new Exception("Find did not reveal the final sheet");
        window.SearchQuery.Text="";window.SearchPanel.Visibility=Visibility.Collapsed;
        var portrait=DocumentPage.Get(editor.Document);
        var landscape=portrait with {WidthTwips=portrait.HeightTwips,HeightTwips=portrait.WidthTwips};
        if(!window.ApplyPageLayout(landscape))throw new Exception("Landscape paper rejected");
        Pump(window);
        int landscapeCount=window.PagePresenter.PageCount;
        if(landscapeCount<=count)throw new Exception("Shorter landscape sheets did not repaginate short paragraphs");
        var landscapeFile=System.IO.Path.Combine(root,"landscape-editing.docx");
        DocxStore.Save(landscapeFile,DocumentBridge.FromFlow(editor.Document));
        editor.Document=DocumentBridge.ToFlow(DocxStore.Load(landscapeFile));Pump(window);
        if(window.PagePresenter.PageCount!=landscapeCount || DocumentPage.Get(editor.Document)!=landscape)
            throw new Exception("Landscape reopen changed editing pagination");
        if(!window.ApplyPageLayout(portrait))throw new Exception("Portrait paper rejected");
        Pump(window);
        if(window.PagePresenter.PageCount!=count)throw new Exception("Returning to portrait left stale page slices");
        editor.Document=DocumentBridge.Empty();editor.Selection.Text=string.Concat(Enumerable.Repeat("中文长段落自动换行测试。",1000));Pump(window);
        if(window.PagePresenter.PageCount<2 || editor.Document.Blocks.Count!=1)throw new Exception("Single long paragraph did not paginate");
        ComplexObjects(window, root);
        EmptyTableAtBreak(window);
        results.Add("PASS an empty table near a sheet edge keeps its border with the row");
        results.Add("PASS fitting table rows, images and formulas stay intact and match print page text");
        results.Add("PASS an image taller than the body continues on later editing sheets");
        results.Add("PASS print preview and PDF continue that tall image onto later pages");
        editor.Document=DocumentBridge.Empty(); Pump(window); window.Close();
        results.Add("PASS live editing Enter creates fixed sheets and moves caret to last sheet");
        results.Add("PASS delete reflows sheets; undo/redo restore pagination");
        results.Add("PASS long paragraphs wrap across sheets without inserting document breaks");
        results.Add("PASS DOCX reopen preserves content and editing page count");
        results.Add("PASS projected hit testing maps every paragraph across all sheets");
        results.Add("PASS find reveals match and scrolls to final editing sheet");
        return results;
    }
    private static List<string> PlanAndAddress()
    {
        Expect("one page", 0, 100, new[]{new PageFragment(0,20,0,false), new PageFragment(30,50,0,false)}, 0, 50);
        Expect("line moves", 0, 100, new[]{new PageFragment(0,80,0,false), new PageFragment(90,140,0,false)}, 0, 90, 140);
        Expect("row stays", 0, 100, new[]{new PageFragment(0,20,0,false), new PageFragment(30,80,7,false)}, 0, 80);
        Expect("row moves", 0, 100, new[]{new PageFragment(0,40,0,false), new PageFragment(60,90,3,false), new PageFragment(90,130,3,false)}, 0, 60, 130);
        Expect("tall bands", 0, 100, new[]{new PageFragment(0,250,0,false)}, 0, 100, 200, 250);
        Expect("tall after text", 0, 100, new[]{new PageFragment(0,30,0,false), new PageFragment(40,240,4,false)}, 0, 40, 140, 240);
        Expect("break before", 0, 100, new[]{new PageFragment(0,30,0,false), new PageFragment(40,60,0,true)}, 0, 40, 60);
        Expect("empty", 64, 100, Array.Empty<PageFragment>(), 64, 65);
        var kept=PageSlicePlanner.KeepRows(new[]{(0d,50d),(50d,120d)}, new[]{new PageFragment(40,60,1,false), new PageFragment(60,80,1,false)}, 100);
        if(kept.Count!=2 || Math.Abs(kept[0].End-80)>.001 || Math.Abs(kept[1].Start-80)>.001)throw new Exception("KeepRows moved a row that still fits onto the next page");
        var pushed=PageSlicePlanner.KeepRows(new[]{(0d,70d),(70d,220d)}, new[]{new PageFragment(60,90,1,false), new PageFragment(90,150,1,false)}, 100);
        if(pushed.Count!=2 || Math.Abs(pushed[0].End-60)>.001 || Math.Abs(pushed[1].Start-60)>.001)throw new Exception("KeepRows left a cut inside a row that does not fit");
        var border=new PageFragment(90,112,1,false,96,112);
        var lifted=PageSlicePlanner.KeepRows(new[]{(0d,96d),(96d,220d)}, new[]{border}, 100);
        if(lifted.Count!=2 || Math.Abs(lifted[0].End-90)>.001 || Math.Abs(lifted[1].Start-90)>.001)throw new Exception("A cut at the text left the cell border on the previous page");
        var keptText=PageSlicePlanner.KeepRows(new[]{(0d,114d),(114d,220d)}, new[]{border}, 100);
        if(Math.Abs(keptText[0].End-114)>.001)throw new Exception("KeepRows dropped a row whose text already ended before the cut");
        var tall=PageSlicePlanner.KeepRows(new[]{(0d,50d),(50d,220d)}, new[]{new PageFragment(10,200,2,false)}, 100);
        if(Math.Abs(tall[0].End-50)>.001)throw new Exception("KeepRows moved a cut inside an oversized row");
        var flow=DocumentBridge.ToFlow(TextDocument.FromBlocks(new DocumentBlock[]{
            new TextParagraph(ParagraphAlignment.Left,new(){new("甲\n乙",false)}),
            new DocumentTable(new(){216,216},new(){new(new(){Cell("左"), Cell("右")})})}));
        var full=DocumentBridge.Text(flow.ContentStart, flow.ContentEnd);
        for(int n=0;n<=full.Length;n++)
        {
            var pointer=DocumentBridge.AtTextLength(flow, n) ?? throw new Exception($"No pointer at text length {n}");
            int actual=DocumentBridge.Text(flow.ContentStart, pointer).Length;
            if(actual!=n)throw new Exception($"Text length {n} mapped to {actual}");
        }
        if(DocumentBridge.AtTextLength(flow, full.Length+1)!=null)throw new Exception("Text length past the end returned a pointer");
        var page=PageLayout.Default;
        PageFlow.Configure(flow, page);
        double body=page.WidthDip-page.Padding.Left-page.Padding.Right;
        if(Math.Abs(flow.ColumnWidth-body)>.01 || flow.PagePadding!=page.Padding)throw new Exception("Shared page setup does not use the editor body width");
        return new(){"PASS page planner keeps fitting rows together and continues oversized fragments", "PASS text-length mapping round-trips paragraph, line-break and table text"};
    }
    private static DocumentCell Cell(string text) => new(new(){new(ParagraphAlignment.Left,new(){new(text,false)})});
    private static void Expect(string name, double origin, double height, PageFragment[] lines, params double[] edges)
    {
        var actual=PageSlicePlanner.Plan(lines, origin, height);
        if(actual.Count!=edges.Length-1)throw new Exception($"{name} produced {actual.Count} slices");
        for(int i=0;i<actual.Count;i++)
        {
            if(Math.Abs(actual[i].Start-edges[i])>.001 || Math.Abs(actual[i].End-edges[i+1])>.001)
                throw new Exception($"{name} slice {i} is {actual[i].Start:0.##}-{actual[i].End:0.##}");
            if(i>0 && Math.Abs(actual[i-1].End-actual[i].Start)>.001)throw new Exception($"{name} slices are not contiguous");
        }
    }
    private static string Compact(string value) => string.Concat(value.Where(c=>!char.IsWhiteSpace(c)));
    private static void AssertSamePages(MainWindow window, string label)
    {
        var model=DocumentBridge.FromFlow(window.Editor.Document);
        var printPages=new EditablePageLayout(model).Pages.Select(page=>DocumentBridge.Text(page.Start, page.End)).ToList();
        var editorPages=PageSlicePlanner.SliceText(window.Editor.Document, window.PagePresenter.Slices);
        if(editorPages.Count!=printPages.Count)
            throw new Exception($"{label} editor pages {editorPages.Count} != print pages {printPages.Count}");
        for(int i=0;i<printPages.Count;i++)
        {
            var actual=Compact(editorPages[i]); var expected=Compact(printPages[i]);
            if(actual==expected)continue;
            static string Brief(string text)=>text.Length<=48?text:text[..48];
            throw new Exception($"{label} page {i+1} differs. Editor '{Brief(actual)}' print '{Brief(expected)}'");
        }
    }
    private static int SheetOf(MainWindow window, double y)
    {
        var slices=window.PagePresenter.Slices;
        for(int i=slices.Count-1;i>=0;i--)if(y>=slices[i].Start-.5)return i;
        return 0;
    }
    private static void ComplexObjects(MainWindow window, string root)
    {
        var blocks=new List<DocumentBlock>();
        blocks.AddRange(Enumerable.Range(1,36).Select(i=>new TextParagraph(ParagraphAlignment.Left,new(){new($"跨页对象前第{i}段。",false)},SpaceAfter:12)));
        blocks.Add(new DocumentTable(new(){216,216}, Enumerable.Range(1,16).Select(row=>new DocumentRow(new(){Cell($"表{row}甲"), Cell($"表{row}乙")})).ToList()));
        blocks.Add(new TextParagraph(ParagraphAlignment.Left,new(){new("段前分页后的正文。",false)},PageBreakBefore:true));
        var png=new byte[32*32*4];
        for(int i=0;i<png.Length;i+=4){png[i]=30;png[i+1]=120;png[i+2]=180;png[i+3]=255;}
        var source=System.Windows.Media.Imaging.BitmapSource.Create(32,32,96,96,System.Windows.Media.PixelFormats.Bgra32,null,png,32*4);
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source));
        using var stream=new System.IO.MemoryStream(); encoder.Save(stream);
        var picture=PictureCodec.FromBytes(stream.ToArray());
        blocks.Add(new TextParagraph(ParagraphAlignment.Left,new(){new("",false,Picture:picture)}));
        blocks.Add(new TextParagraph(ParagraphAlignment.Left,new(){new("",false,Equation:new InlineEquation(EquationKind.Fraction,"跨页","分母"))}));
        blocks.AddRange(Enumerable.Range(1,24).Select(i=>new TextParagraph(ParagraphAlignment.Left,new(){new($"跨页对象后第{i}段。",false)},SpaceAfter:12)));
        var editor=window.Editor;
        editor.Document=DocumentBridge.ToFlow(TextDocument.FromBlocks(blocks)); Pump(window);
        if(window.PagePresenter.PageCount<2)throw new Exception("Mixed document stayed on one sheet");
        AssertSamePages(window, "Mixed objects");
        double body=DocumentPage.Get(editor.Document).HeightDip-DocumentPage.Get(editor.Document).Padding.Top-DocumentPage.Get(editor.Document).Padding.Bottom;
        var table=editor.Document.Blocks.OfType<Table>().Single();
        var rowSheets=new HashSet<int>();
        foreach(var row in table.RowGroups[0].Rows)
        {
            double top=double.PositiveInfinity, bottom=double.NegativeInfinity;
            foreach(var paragraph in row.Cells.SelectMany(cell=>cell.Blocks.OfType<Paragraph>()))
            {
                var start=paragraph.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                var end=paragraph.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
                if(!start.IsEmpty){top=Math.Min(top,start.Top); bottom=Math.Max(bottom,start.Bottom);}
                if(!end.IsEmpty){top=Math.Min(top,end.Top); bottom=Math.Max(bottom,end.Bottom);}
            }
            if(double.IsInfinity(top) || bottom-top>body+.5)continue;
            int sheet=SheetOf(window, top);
            if(SheetOf(window, Math.Max(top, bottom-1))!=sheet)throw new Exception("A fitting table row was split across editing sheets");
            rowSheets.Add(sheet);
        }
        if(rowSheets.Count<2)throw new Exception("Table did not cross an editing sheet");
        foreach(var box in editor.Document.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines.OfType<InlineUIContainer>()))
        {
            var rect=box.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            if(rect.IsEmpty || rect.Height>body)throw new Exception("Fitting image or formula was not measured inside one body");
            if(SheetOf(window, rect.Top)!=SheetOf(window, rect.Bottom-1))throw new Exception("Fitting image or formula crossed an editing sheet");
        }
        var tallBytes=new byte[20*400*4];
        // Bgra32 is blue, green, red, alpha. The later-page checks look for this blue.
        for(int i=0;i<tallBytes.Length;i+=4){tallBytes[i]=140;tallBytes[i+1]=80;tallBytes[i+2]=20;tallBytes[i+3]=255;}
        var tallSource=System.Windows.Media.Imaging.BitmapSource.Create(20,400,96,96,System.Windows.Media.PixelFormats.Bgra32,null,tallBytes,20*4);
        var tallEncoder=new System.Windows.Media.Imaging.PngBitmapEncoder(); tallEncoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(tallSource));
        using var tallStream=new System.IO.MemoryStream(); tallEncoder.Save(tallStream);
        var tall=PictureCodec.FromBytes(tallStream.ToArray());
        var shortPage=PageLayout.Default with {HeightTwips=4000};
        var tallDocument=TextDocument.FromBlocks(new DocumentBlock[]{
            new TextParagraph(ParagraphAlignment.Left,new(){new("超高图片之前。",false)}),
            new TextParagraph(ParagraphAlignment.Left,new(){new("",false,Picture:tall)}),
            new TextParagraph(ParagraphAlignment.Left,new(){new("超高图片之后。",false)})}) with {Page=shortPage};
        editor.Document=DocumentBridge.ToFlow(tallDocument); Pump(window);
        if(DocumentPage.Get(editor.Document).HeightTwips!=4000)throw new Exception("Short page was not applied");
        var shortBody=DocumentPage.Get(editor.Document).HeightDip-DocumentPage.Get(editor.Document).Padding.Top-DocumentPage.Get(editor.Document).Padding.Bottom;
        var image=editor.Document.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines.OfType<InlineUIContainer>()).Single();
        var imageRect=image.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        if(imageRect.IsEmpty || imageRect.Height<=shortBody)throw new Exception("Test image was not taller than a page body");
        double covered=0; int hits=0;
        foreach(var slice in window.PagePresenter.Slices)
        {
            double lower=Math.Max(imageRect.Top, slice.Start), upper=Math.Min(imageRect.Bottom, slice.End);
            if(upper>lower+.5){covered+=upper-lower; hits++;}
        }
        if(hits<2 || covered<imageRect.Height-2)throw new Exception($"Tall image covered {covered:0.#} of {imageRect.Height:0.#} on {hits} sheets");
        int pages=window.PagePresenter.PageCount;
        editor.CaretPosition=editor.Document.ContentEnd; editor.Selection.Text="续"; Pump(window);
        if(!editor.Undo())throw new Exception("Undo after a tall-image edit was unavailable");
        Pump(window);
        if(window.PagePresenter.PageCount!=pages)throw new Exception("Undo did not restore tall-image sheets");
        if(!editor.Document.Blocks.OfType<Paragraph>().SelectMany(p=>p.Inlines.OfType<InlineUIContainer>()).Any())
            throw new Exception("Undo dropped the tall image");
        var snapshot=System.Text.Json.JsonSerializer.Serialize(DocumentBridge.FromFlow(editor.Document));
        bool canUndo=editor.CanUndo;
        var preview=new PrintPreviewWindow(window, DocumentBridge.FromFlow(editor.Document));
        try
        {
            if(preview.Pages.PageCount!=pages || preview.Pages.PageCount<2)
                throw new Exception($"Print preview pages {preview.Pages.PageCount} != editor sheets {pages}");
            AssertContinued(preview.Pages);
        }
        finally { preview.Close(); }
        if(System.Text.Json.JsonSerializer.Serialize(DocumentBridge.FromFlow(editor.Document))!=snapshot || editor.CanUndo!=canUndo)
            throw new Exception("Print preview changed the editor document or undo history");
        var pdf=System.IO.Path.Combine(root, "tall-image.pdf");
        int saved=PdfExporter.Save(pdf, DocumentBridge.FromFlow(editor.Document));
        if(saved!=pages)throw new Exception($"PDF pages {saved} != editor sheets {pages}");
        if(System.Text.Json.JsonSerializer.Serialize(DocumentBridge.FromFlow(editor.Document))!=snapshot)
            throw new Exception("PDF export changed the editor document");
        var images=PdfImages(pdf);
        if(images.Count!=saved || images.Count<2 || !RgbHasBlue(images[1]))
            throw new Exception("A later PDF page does not continue the tall image");
    }
    private static void AssertContinued(SlicePaginator pages)
    {
        var text=PageSlicePlanner.SliceText(pages.MeasuredDocument, pages.Slices);
        int before=text.FindIndex(item=>item.Contains("超高图片之前"));
        int after=text.FindIndex(item=>item.Contains("超高图片之后"));
        if(before!=0 || after<1)throw new Exception($"Tall image text landed on pages {before+1} and {after+1}");
        bool blue=false;
        var glyphs=new List<string>();
        for(int i=0;i<pages.PageCount;i++)
        {
            using var page=pages.GetPage(i);
            if(page.Size!=pages.PageSize)throw new Exception("Slice page size is not the document paper");
            glyphs.Add(string.Concat(PdfTextCollector.Collect(page.Visual).OrderBy(fragment=>fragment.Bounds.Top).ThenBy(fragment=>fragment.Bounds.Left).Select(fragment=>fragment.Text)));
            if(i>0 && VisualHasBlue(page.Visual, page.Size)) blue=true;
        }
        if(!blue)throw new Exception("A later print page did not show the rest of the tall image");
        if(glyphs.FindIndex(item=>item.Contains("超高图片之后"))<1 || glyphs[0].Contains("超高图片之后"))
            throw new Exception("Searchable text lost 超高图片之后 on later pages");
    }
    private static bool VisualHasBlue(Visual visual, Size size)
    {
        int width=Math.Max(1,(int)Math.Ceiling(size.Width)), height=Math.Max(1,(int)Math.Ceiling(size.Height));
        var bitmap=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var pixels=new byte[width*4*height];
        bitmap.CopyPixels(pixels,width*4,0);
        for(int i=0;i+3<pixels.Length;i+=4)
            if(pixels[i]>80 && pixels[i+2]<90 && pixels[i+1]<160 && pixels[i+3]>200) return true;
        return false;
    }
    private static bool RgbHasBlue(byte[] rgb)
    {
        for(int i=0;i+2<rgb.Length;i+=3)
            if(rgb[i]<90 && rgb[i+1]<160 && rgb[i+2]>80 && rgb[i+2]>rgb[i]) return true;
        return false;
    }
    private static List<byte[]> PdfImages(string path)
    {
        var pdf=System.IO.File.ReadAllBytes(path);
        var marker=Encoding.ASCII.GetBytes("/Filter /FlateDecode");
        var stream=Encoding.ASCII.GetBytes("stream\n");
        var end=Encoding.ASCII.GetBytes("\nendstream");
        var images=new List<byte[]>();
        int from=0;
        while(true)
        {
            int at=IndexOf(pdf,marker,from);
            if(at<0)break;
            int start=IndexOf(pdf,stream,at);
            if(start<0)break;
            start+=stream.Length;
            int stop=IndexOf(pdf,end,start);
            if(stop<0)break;
            var raw=new byte[stop-start];
            Buffer.BlockCopy(pdf,start,raw,0,raw.Length);
            using var input=new System.IO.MemoryStream(raw);
            using var zlib=new ZLibStream(input,CompressionMode.Decompress);
            using var output=new System.IO.MemoryStream();
            zlib.CopyTo(output);
            images.Add(output.ToArray());
            from=stop+end.Length;
        }
        return images;
    }
    private static int IndexOf(byte[] buffer, byte[] pattern, int start)
    {
        for(int i=start;i<=buffer.Length-pattern.Length;i++)
        {
            bool match=true;
            for(int j=0;j<pattern.Length;j++) if(buffer[i+j]!=pattern[j]) { match=false; break; }
            if(match)return i;
        }
        return -1;
    }
    private static void EmptyTableAtBreak(MainWindow window)
    {
        var editor=window.Editor;
        double body=DocumentPage.Get(editor.Document).HeightDip-DocumentPage.Get(editor.Document).Padding.Top-DocumentPage.Get(editor.Document).Padding.Bottom;
        bool nearBreak=false;
        for(int count=4;count<=70 && !nearBreak;count++)
        {
            var blocks=new List<DocumentBlock>();
            blocks.AddRange(Enumerable.Range(1,count).Select(i=>new TextParagraph(ParagraphAlignment.Left,new(){new($"编号靠近页底第{i}条。",false)},SpaceAfter:6)));
            blocks.Add(TableBridge.Create(3,3));
            editor.Document=DocumentBridge.ToFlow(TextDocument.FromBlocks(blocks));
            Pump(window);
            foreach(var row in editor.Document.Blocks.OfType<Table>().Single().RowGroups[0].Rows)
            {
                var cell=row.Cells[0];
                var start=cell.Blocks.FirstBlock!.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                var end=cell.Blocks.FirstBlock.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
                if(start.IsEmpty || end.IsEmpty)throw new Exception("Empty table cell has no line box");
                double visualTop=start.Top-cell.Padding.Top-cell.BorderThickness.Top;
                double visualBottom=end.Bottom+cell.Padding.Bottom+cell.BorderThickness.Bottom;
                if(SheetOf(window, visualTop+.2)!=SheetOf(window, start.Top))
                    throw new Exception("Empty table border stayed on the previous sheet");
                if(visualBottom-visualTop<=body+.5 && SheetOf(window, visualTop+.2)!=SheetOf(window, Math.Max(visualTop+.2, visualBottom-.2)))
                    throw new Exception("Fitting empty table row was sliced by the sheet gutter");
                foreach(var slice in window.PagePresenter.Slices)
                    if(Math.Abs(slice.Start-start.Top)<48 || Math.Abs(slice.End-start.Top)<48) nearBreak=true;
            }
        }
        if(!nearBreak)throw new Exception("Could not place an empty table near a sheet boundary");
    }
}
