using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace IndependentOffice.Writer;

internal sealed class PrintPaginator : DocumentPaginator
{
    private readonly DocumentPaginator source;
    private readonly int first;
    private readonly int last;
    private readonly Rect printable;
    private Size sheet;
    internal PrintPaginator(DocumentPaginator source,Size sheet,Rect printable,int first,int last)
    {
        source.ComputePageCount();
        if(first<1 || last<first || last>source.PageCount || printable.IsEmpty ||
            !double.IsFinite(printable.X) || !double.IsFinite(printable.Y) || !double.IsFinite(printable.Width) || !double.IsFinite(printable.Height) || printable.Width<=0 || printable.Height<=0 ||
            !double.IsFinite(sheet.Width) || !double.IsFinite(sheet.Height) || sheet.Width<=0 || sheet.Height<=0 ||
            printable.Left<0 || printable.Top<0 || printable.Right>sheet.Width+0.1 || printable.Bottom>sheet.Height+0.1)
            throw new ArgumentException("打印页码或可打印范围无效。");
        this.source=source; this.sheet=sheet; this.printable=printable; this.first=first; this.last=last;
    }
    public override bool IsPageCountValid=>true;
    public override int PageCount=>last-first+1;
    public override Size PageSize {get=>sheet;set {if(value!=sheet)throw new InvalidOperationException("打印纸张在创建任务后不可改变。");}}
    public override IDocumentPaginatorSource Source=>source.Source;
    public override System.Windows.Documents.DocumentPage GetPage(int pageNumber)
    {
        if(pageNumber<0 || pageNumber>=PageCount)return System.Windows.Documents.DocumentPage.Missing;
        var page=source.GetPage(first-1+pageNumber);
        if(page==System.Windows.Documents.DocumentPage.Missing)return page;
        var scale=Math.Min(1,Math.Min(printable.Width/page.Size.Width,printable.Height/page.Size.Height));
        var target=new Rect(printable.X+(printable.Width-page.Size.Width*scale)/2,
            printable.Y+(printable.Height-page.Size.Height*scale)/2,page.Size.Width*scale,page.Size.Height*scale);
        var visual=new DrawingVisual();
        using(var drawing=visual.RenderOpen())
        {
            drawing.PushClip(new RectangleGeometry(printable));
            drawing.DrawRectangle(new VisualBrush(page.Visual) {Stretch=Stretch.Fill,ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(page.Size)},null,target);
            drawing.Pop();
        }
        return new System.Windows.Documents.DocumentPage(visual,sheet,new Rect(sheet),target);
    }
}
