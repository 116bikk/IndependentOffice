using System.Windows;
using System.Windows.Documents;
using System.Windows.Threading;
using IndependentOffice.Writer;

internal static class PagedEditingChecks
{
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
        editor.Document=DocumentBridge.Empty();editor.Selection.Text=string.Concat(Enumerable.Repeat("中文长段落自动换行测试。",1000));Pump(window);
        if(window.PagePresenter.PageCount<2 || editor.Document.Blocks.Count!=1)throw new Exception("Single long paragraph did not paginate");
        editor.Document=DocumentBridge.Empty(); Pump(window); window.Close();
        return new(){"PASS live editing Enter creates fixed sheets and moves caret to last sheet", "PASS delete reflows sheets; undo/redo restore pagination", "PASS long paragraphs wrap across sheets without inserting document breaks", "PASS DOCX reopen preserves content and editing page count"};
    }
}
