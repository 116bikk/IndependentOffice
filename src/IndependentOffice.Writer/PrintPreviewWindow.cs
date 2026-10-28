using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace IndependentOffice.Writer;

internal sealed class PrintPreviewWindow : Window
{
    internal FlowDocument PreviewDocument {get;}
    internal PrintPreviewWindow(Window owner,TextDocument model)
    {
        Owner=owner; Title="分页预览与打印"; Width=1000; Height=800;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        PreviewDocument=DocumentBridge.ToFlow(model);
        PreviewDocument.PageWidth=model.Page.WidthDip;
        PreviewDocument.PageHeight=model.Page.HeightDip;
        PreviewDocument.PagePadding=model.Page.Padding;
        PreviewDocument.ColumnWidth=model.Page.WidthDip;
        PreviewDocument.ColumnGap=0;
        var panel=new DockPanel(); Content=panel;
        var toolbar=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(12)};
        DockPanel.SetDock(toolbar,Dock.Top); panel.Children.Add(toolbar);
        var print=new Button {Content="打印…",Padding=new Thickness(16,7,16,7)};
        toolbar.Children.Add(print);
        toolbar.Children.Add(new TextBlock {Text="独立分页预览 · 正文编辑与撤销历史保持不变",Margin=new Thickness(16,0,0,0),VerticalAlignment=VerticalAlignment.Center});
        var viewer=new FlowDocumentPageViewer {Document=PreviewDocument}; panel.Children.Add(viewer);
        print.Click+=(_,_)=> {
            var dialog=new PrintDialog();
            if(dialog.ShowDialog()!=true)return;
            try {dialog.PrintDocument(((IDocumentPaginatorSource)PreviewDocument).DocumentPaginator,"独立文字");}
            catch(Exception) {MessageBox.Show(this,"打印未完成，请检查打印机连接与纸张设置。","打印失败");}
        };
    }
}
