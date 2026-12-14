using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Printing;
using System.Windows.Media;

namespace IndependentOffice.Writer;

internal sealed class PrintPreviewWindow : Window
{
    internal FlowDocument PreviewDocument {get;}
    internal SlicePaginator Pages {get;}
    private readonly SlicePreviewView sheets;
    private bool printing;
    internal FlowDocumentPageViewer Viewer {get;}
    internal FlowDocument CreatePrintDocument()
    {
        var document=DocumentBridge.ToFlow(DocumentBridge.FromFlow(PreviewDocument));
        PageFlow.Configure(document, DocumentPage.Get(PreviewDocument));
        document.Background=Brushes.White;document.Foreground=Brushes.Black;
        return document;
    }
    internal void FitPage()
    {
        // The old page viewer is not shown. A collapsed element ignores Measure,
        // so an explicit 900×650 arrange would leave zoom at 100. Prefer the
        // visible sheet viewport, and use the viewer only after it has a real size.
        double width=sheets.ActualWidth, height=sheets.ActualHeight;
        if(width<=60 || height<=80) { width=Viewer.ActualWidth; height=Viewer.ActualHeight; }
        if(width<=60 || height<=80)return;
        var zoom=Math.Clamp(100*Math.Min((width-60)/PreviewDocument.PageWidth,
            (height-80)/PreviewDocument.PageHeight),Viewer.MinZoom,Viewer.MaxZoom);
        Viewer.Zoom=zoom; sheets.Zoom=zoom;
    }
    internal PrintPreviewWindow(Window owner,TextDocument model)
    {
        Owner=owner; Title="分页预览与打印"; Width=1000; Height=800;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=owner.Background; Foreground=owner.Foreground;
        Resources.MergedDictionaries.Add(owner.Resources);
        PreviewDocument=DocumentBridge.ToFlow(model);
        PageFlow.Configure(PreviewDocument, model.Page);
        PreviewDocument.Background=Brushes.White;
        PreviewDocument.Foreground=Brushes.Black;
        var panel=new DockPanel(); Content=panel;
        var toolbar=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(12)};
        DockPanel.SetDock(toolbar,Dock.Top); panel.Children.Add(toolbar);
        var print=new Button {Content="打印…",Padding=new Thickness(16,7,16,7),Style=(Style)owner.FindResource("Primary")};
        toolbar.Children.Add(print);
        var fit=new Button {Content="适合整页",Margin=new Thickness(10,0,0,0),Padding=new Thickness(12,7,12,7)};
        toolbar.Children.Add(fit);
        toolbar.Children.Add(new TextBlock {Text="独立分页预览 · 打印时缩小适应可打印区域",Margin=new Thickness(16,0,0,0),VerticalAlignment=VerticalAlignment.Center});
        // Hidden, not collapsed, and kept out of the dock layout. Checks arrange this
        // viewer directly; collapsed would report no size. The sheets are what is shown.
        Viewer=new FlowDocumentPageViewer {Document=PreviewDocument, Visibility=Visibility.Hidden, IsHitTestVisible=false};
        Pages=new SlicePaginator(CreatePrintDocument());
        sheets=new SlicePreviewView(Pages);
        panel.Children.Add(sheets);
        fit.Click+=(_,_)=>FitPage();
        Loaded+=(_,_)=>FitPage();
        Closed+=(_,_)=>Pages.Dispose();
        print.Click+=(_,_)=>Print();
        CommandManager.AddPreviewExecutedHandler(this,(_,e)=> {if(e.Command==ApplicationCommands.Print){e.Handled=true; Print();}});
    }
    private void Print()
    {
        if(printing)return;
        printing=true;
        try {
            // The viewer may reformat its attached document for screen layout.
            // Print an independent finite document at the stored paper size.
            var printDocument=CreatePrintDocument();
            using var paginator=new SlicePaginator(printDocument); paginator.ComputePageCount();
            var dialog=new PrintDialog {UserPageRangeEnabled=true,MinPage=1,MaxPage=(uint)paginator.PageCount,
                PageRange=new PageRange(1,paginator.PageCount)};
            bool landscape=PreviewDocument.PageWidth>PreviewDocument.PageHeight;
            dialog.PrintTicket=new PrintTicket {PageOrientation=landscape?PageOrientation.Landscape:PageOrientation.Portrait,
                PageMediaSize=new PageMediaSize(Math.Min(PreviewDocument.PageWidth,PreviewDocument.PageHeight),Math.Max(PreviewDocument.PageWidth,PreviewDocument.PageHeight))};
            // WPF's native print dialog takes Application.MainWindow as its
            // owner, regardless of which secondary window requested printing.
            var application=Application.Current;
            var previous=application?.MainWindow;
            bool? accepted;
            try {if(application!=null)application.MainWindow=this; accepted=dialog.ShowDialog();}
            finally {if(application!=null)application.MainWindow=previous;}
            if(accepted!=true)return;
            var capabilities=dialog.PrintQueue.GetPrintCapabilities(dialog.PrintTicket);
            var area=capabilities.PageImageableArea;
            if(area==null)throw new InvalidOperationException("打印机未报告可打印区域。");
            var sheet=new Size(capabilities.OrientedPageMediaWidth ?? dialog.PrintableAreaWidth,
                capabilities.OrientedPageMediaHeight ?? dialog.PrintableAreaHeight);
            int first=dialog.PageRangeSelection==PageRangeSelection.UserPages?dialog.PageRange.PageFrom:1;
            int last=dialog.PageRangeSelection==PageRangeSelection.UserPages?dialog.PageRange.PageTo:paginator.PageCount;
            var printable=new Rect(area.OriginWidth,area.OriginHeight,area.ExtentWidth,area.ExtentHeight);
            dialog.PrintDocument(new PrintPaginator(paginator,sheet,printable,first,last),"独立文字");
        }
        catch(Exception) {MessageBox.Show(this,"打印未完成，请检查页码范围、打印机连接与纸张设置。","打印失败");}
        finally {printing=false;}
    }
}

internal sealed class SlicePreviewView : DockPanel
{
    private readonly SlicePaginator paginator;
    private readonly ScrollViewer scroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly System.Windows.Shapes.Rectangle sheet = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 16, 0, 16) };
    private readonly TextBlock label = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private System.Windows.Documents.DocumentPage? shown;
    private int index;
    private double zoom = 100;

    internal double Zoom
    {
        get => zoom;
        set { zoom = value; Show(); }
    }

    internal SlicePreviewView(SlicePaginator paginator)
    {
        this.paginator = paginator;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 12, 12), HorizontalAlignment = HorizontalAlignment.Center };
        var previous = new Button { Content = "上一页", Padding = new Thickness(12, 6, 12, 6) };
        var next = new Button { Content = "下一页", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
        previous.Click += (_, _) => Go(-1);
        next.Click += (_, _) => Go(1);
        bar.Children.Add(previous);
        bar.Children.Add(next);
        bar.Children.Add(label);
        DockPanel.SetDock(bar, Dock.Bottom);
        Children.Add(bar);
        var host = new Grid();
        host.Children.Add(sheet);
        scroll.Content = host;
        scroll.PreviewMouseWheel += (_, e) =>
        {
            if (scroll.ScrollableHeight > 1) return;
            Go(e.Delta < 0 ? 1 : -1);
            e.Handled = true;
        };
        Children.Add(scroll);
        Loaded += (_, _) => Show();
    }

    private void Go(int delta)
    {
        paginator.ComputePageCount();
        if (paginator.PageCount < 1) return;
        index = Math.Clamp(index + delta, 0, paginator.PageCount - 1);
        Show();
    }

    private void Show()
    {
        paginator.ComputePageCount();
        if (paginator.PageCount < 1) return;
        index = Math.Clamp(index, 0, paginator.PageCount - 1);
        var next = paginator.GetPage(index);
        double scale = Math.Max(.05, zoom / 100);
        sheet.Width = paginator.PageSize.Width * scale;
        sheet.Height = paginator.PageSize.Height * scale;
        sheet.Fill = new VisualBrush(next.Visual) { Stretch = Stretch.Fill };
        var previous = shown;
        shown = next;
        previous?.Dispose();
        label.Text = $"{index + 1} / {paginator.PageCount}";
    }
}
