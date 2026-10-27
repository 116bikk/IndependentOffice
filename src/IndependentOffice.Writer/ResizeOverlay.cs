using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace IndependentOffice.Writer;
internal sealed class ResizeOverlay : Adorner
{
    private Rect bounds = Rect.Empty;
    private double? boundary;
    internal ResizeOverlay(RichTextBox editor) : base(editor) { IsHitTestVisible = false; }
    internal void Set(Rect rect, double? line = null) { bounds = rect; boundary = line; InvalidateVisual(); }
    protected override void OnRender(DrawingContext dc)
    {
        if (bounds.IsEmpty) return;
        var brush = new SolidColorBrush(Color.FromRgb(47,107,217));
        var pen = new Pen(brush,1.3);
        dc.DrawRectangle(null,pen,bounds);
        if (boundary is double lineX) { dc.DrawLine(pen,new Point(lineX,bounds.Top),new Point(lineX,bounds.Bottom)); return; }
        foreach (var x in new[]{bounds.Left,(bounds.Left+bounds.Right)/2,bounds.Right})
            foreach (var y in new[]{bounds.Top,(bounds.Top+bounds.Bottom)/2,bounds.Bottom})
                if (x!=(bounds.Left+bounds.Right)/2 || y!=(bounds.Top+bounds.Bottom)/2)
                    dc.DrawRoundedRectangle(Brushes.White,pen,new Rect(x-3,y-3,6,6),1,1);
    }
}
