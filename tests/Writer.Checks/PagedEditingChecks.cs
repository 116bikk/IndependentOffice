using System.Windows;
using System.Windows.Documents;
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
        editor.Document=DocumentBridge.Empty(); Pump(window); window.Close();
        return new(){"PASS live editing Enter creates fixed sheets and moves caret to last sheet", "PASS delete reflows sheets; undo/redo restore pagination", "PASS long paragraphs wrap across sheets without inserting document breaks", "PASS DOCX reopen preserves content and editing page count", "PASS projected hit testing maps every paragraph across all sheets", "PASS find reveals match and scrolls to final editing sheet"};
    }
}
