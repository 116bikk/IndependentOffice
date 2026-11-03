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
    private bool printing;
    internal FlowDocumentPageViewer Viewer {get;}
    internal FlowDocument CreatePrintDocument()
    {
        var document=DocumentBridge.ToFlow(DocumentBridge.FromFlow(PreviewDocument));
        var page=DocumentPage.Get(PreviewDocument);
        document.PageWidth=page.WidthDip;document.PageHeight=page.HeightDip;
        document.PagePadding=page.Padding;document.ColumnWidth=page.WidthDip;document.ColumnGap=0;
        document.Background=Brushes.White;document.Foreground=Brushes.Black;
        return document;
    }
    internal void FitPage()
    {
        if(Viewer.ActualWidth<=60 || Viewer.ActualHeight<=80)return;
        Viewer.Zoom=Math.Clamp(100*Math.Min((Viewer.ActualWidth-60)/PreviewDocument.PageWidth,
            (Viewer.ActualHeight-80)/PreviewDocument.PageHeight),Viewer.MinZoom,Viewer.MaxZoom);
    }
    internal PrintPreviewWindow(Window owner,TextDocument model)
    {
        Owner=owner; Title="分页预览与打印"; Width=1000; Height=800;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=owner.Background; Foreground=owner.Foreground;
        Resources.MergedDictionaries.Add(owner.Resources);
        PreviewDocument=DocumentBridge.ToFlow(model);
        PreviewDocument.PageWidth=model.Page.WidthDip;
        PreviewDocument.PageHeight=model.Page.HeightDip;
        PreviewDocument.PagePadding=model.Page.Padding;
        PreviewDocument.ColumnWidth=model.Page.WidthDip;
        PreviewDocument.ColumnGap=0;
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
        Viewer=new FlowDocumentPageViewer {Document=PreviewDocument}; panel.Children.Add(Viewer);
        fit.Click+=(_,_)=>FitPage();
        Loaded+=(_,_)=>FitPage();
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
            var paginator=((IDocumentPaginatorSource)printDocument).DocumentPaginator; paginator.ComputePageCount();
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
