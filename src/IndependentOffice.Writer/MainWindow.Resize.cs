using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace IndependentOffice.Writer;
public partial class MainWindow
{
    private ResizeOverlay? resizeOverlay;
    private ResizeTarget? resizeDrag;
    private Point resizeOrigin;
    private double resizeValue;
    private sealed record ResizeTarget(Rect Bounds, InlineUIContainer? Picture = null, Table? Table = null, int Column = -1, int X = 0, int Y = 0);
    private void InitializeResize()
    {
        Editor.PreviewMouseMove += ResizeMouseMove;
        Editor.PreviewMouseLeftButtonDown += ResizeMouseDown;
        Editor.PreviewMouseLeftButtonUp += ResizeMouseUp;
        Editor.LostMouseCapture += (_,_) => { if (resizeDrag != null) CancelResize(); };
        Editor.PreviewKeyDown += (_,e) => { if (resizeDrag != null && e.Key == Key.Escape) { CancelResize(); e.Handled = true; } };
        Editor.MouseLeave += (_,_) => { if (resizeDrag == null) { Editor.Cursor = null; RefreshResizeOverlay(); } };
    }
    private void EnsureResizeOverlay()
    {
        if (resizeOverlay != null) return;
        var layer = AdornerLayer.GetAdornerLayer(Editor); if (layer == null) return;
        resizeOverlay = new(Editor); layer.Add(resizeOverlay);
    }
    internal Rect PictureBounds(InlineUIContainer picture)
    {
        if (picture.Child is not Image image || !image.IsArrangeValid || image.RenderSize.Width <= 0) return Rect.Empty;
        try { return image.TransformToAncestor(Editor).TransformBounds(new Rect(image.RenderSize)); }
        catch (InvalidOperationException) { return Rect.Empty; }
    }
    internal Rect TableBounds(Table table)
    {
        if (!table.ContentStart.HasValidLayout) return Rect.Empty;
        var peer = ContentElementAutomationPeer.FromElement(table) ?? new TableAutomationPeer(table);
        var screen = peer.GetBoundingRectangle(); if (screen.IsEmpty || screen.Width <= 0) return Rect.Empty;
        return new Rect(Editor.PointFromScreen(screen.TopLeft),Editor.PointFromScreen(screen.BottomRight));
    }
    private ResizeTarget? HitResize(Point point)
    {
        const double tolerance = 6;
        foreach (var picture in DocumentBridge.Paragraphs(Editor.Document).SelectMany(p => Pictures(p.Inlines)))
        {
            var bounds = PictureBounds(picture); if (bounds.IsEmpty) continue;
            var hit = bounds; hit.Inflate(tolerance,tolerance); if (!hit.Contains(point)) continue;
            var x = Math.Abs(point.X-bounds.Left)<=tolerance ? -1 : Math.Abs(point.X-bounds.Right)<=tolerance ? 1 : 0;
            var y = Math.Abs(point.Y-bounds.Top)<=tolerance ? -1 : Math.Abs(point.Y-bounds.Bottom)<=tolerance ? 1 : 0;
            if (x!=0 || y!=0) return new(bounds,Picture:picture,X:x,Y:y);
        }
        foreach (var table in Editor.Document.Blocks.OfType<Table>())
        {
            var bounds = TableBounds(table); if (bounds.IsEmpty || point.Y<bounds.Top || point.Y>bounds.Bottom) continue;
            var x = bounds.Left;
            for (var i=0;i<table.Columns.Count;i++)
            {
                x += table.Columns[i].Width.Value;
                if (Math.Abs(point.X-x)<=tolerance) return new(bounds,Table:table,Column:i);
            }
        }
        return null;
    }
    private void ResizeMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || e.ClickCount != 1) return;
        e.Handled = BeginResizeAt(e.GetPosition(Editor));
    }
    internal bool BeginResizeAt(Point point, bool captureMouse = true)
    {
        var target = HitResize(point); if (target == null) return false;
        Editor.Focus();
        if (target.Picture != null) SelectPicture(target.Picture);
        resizeDrag = target; resizeOrigin = point;
        resizeValue = target.Picture != null ? PictureCodec.FromInline(target.Picture).WidthPoints : target.Table!.Columns[target.Column].Width.Value * .75;
        if (captureMouse && !Editor.CaptureMouse()) { CancelResize(); return false; }
        EnsureResizeOverlay(); return true;
    }
    private void ResizeMouseMove(object sender, MouseEventArgs e)
    {
        var point = e.GetPosition(Editor);
        if (UpdateResizeAt(point)) { e.Handled = true; return; }
        if (e.LeftButton == MouseButtonState.Pressed) return;
        var hover = HitResize(point);
        Editor.Cursor = hover == null ? null : hover.Table != null || hover.Y == 0 ? Cursors.SizeWE : hover.X == 0 ? Cursors.SizeNS : hover.X == hover.Y ? Cursors.SizeNWSE : Cursors.SizeNESW;
        EnsureResizeOverlay();
        if (hover != null) resizeOverlay?.Set(hover.Bounds,hover.Table != null ? hover.Bounds.Left+hover.Table.Columns.Take(hover.Column+1).Sum(c=>c.Width.Value) : null);
        else RefreshResizeOverlay();
    }
    internal bool UpdateResizeAt(Point point)
    {
        if (resizeDrag is { } target)
        {
            if (target.Picture != null)
            {
                var picture = PictureCodec.FromInline(target.Picture);
                resizeValue = PictureDragWidth(picture,point.X-resizeOrigin.X,point.Y-resizeOrigin.Y,target.X,target.Y);
                var size = new Size(resizeValue*4/3,resizeValue*picture.HeightPoints/picture.WidthPoints*4/3);
                resizeOverlay?.Set(new Rect(new Point(target.X<0 ? target.Bounds.Right-size.Width : target.Bounds.Left,
                    target.Y<0 ? target.Bounds.Bottom-size.Height : target.Bounds.Top),size));
                SelectionInfo.Text = $"图片预览 {resizeValue:0.#} × {resizeValue*picture.HeightPoints/picture.WidthPoints:0.#} 磅 · Esc 取消";
            }
            else
            {
                var model = TableBridge.FromFlow(target.Table!);
                var width = model.ColumnWidths[target.Column] + (point.X-resizeOrigin.X)*.75;
                var cap = Math.Min(TableBridge.MaxWidthPoints, TableBridge.BodyWidthPoints(DocumentPage.Get(Editor.Document)));
                var max = target.Column<model.ColumnWidths.Count-1 ? model.ColumnWidths[target.Column]+model.ColumnWidths[target.Column+1]-18 : cap-model.ColumnWidths.Sum()+model.ColumnWidths[target.Column];
                resizeValue = Math.Round(Math.Clamp(width,18,Math.Max(18,max))*20)/20;
                var boundary = target.Bounds.Left + (model.ColumnWidths.Take(target.Column).Sum()+resizeValue)*4/3;
                var preview = target.Bounds;
                if (target.Column==model.ColumnWidths.Count-1) preview.Width=(model.ColumnWidths.Sum()-model.ColumnWidths[target.Column]+resizeValue)*4/3;
                resizeOverlay?.Set(preview,boundary); SelectionInfo.Text = $"列宽预览 {resizeValue:0.##} 磅 · Esc 取消";
            }
            return true;
        }
        return false;
    }
    private void ResizeMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (resizeDrag == null) return;
        FinishResize(); e.Handled = true;
    }
    internal void FinishResize()
    {
        if (resizeDrag is not { } target) return;
        var value = resizeValue; resizeDrag = null; Editor.ReleaseMouseCapture();
        try
        {
            if (target.Picture != null && Math.Abs(PictureCodec.FromInline(target.Picture).WidthPoints-value)>.0001) { SelectPicture(target.Picture); ResizePicture(value); }
            else if (target.Table != null && Math.Abs(target.Table.Columns[target.Column].Width.Value*.75-value)>.0001) ResizeTableColumn(target.Table,target.Column,value);
        }
        catch (Exception ex) { MessageBox.Show(this,ex.Message,"尺寸调整未完成"); }
        RefreshResizeOverlay(); UpdateFormattingState();
    }
    internal void CancelResize()
    {
        resizeDrag = null; if (Editor.IsMouseCaptured) Editor.ReleaseMouseCapture(); Editor.Cursor = null;
        RefreshResizeOverlay(); UpdateFormattingState();
    }
    private void RefreshResizeOverlay()
    {
        if (resizeDrag != null) return;
        var picture = SelectedPicture(); resizeOverlay?.Set(picture == null ? Rect.Empty : PictureBounds(picture));
    }
    internal static double PictureDragWidth(InlinePicture picture,double dx,double dy,int x,int y)
    {
        if ((x==0 && y==0) || !double.IsFinite(dx) || !double.IsFinite(dy)) throw new ArgumentException("无效的图片拖动方向或位置。");
        var w=picture.WidthPoints*4/3; var h=picture.HeightPoints*4/3;
        var scale = 1 + (dx*x*w+dy*y*h)/(w*w*x*x+h*h*y*y);
        var aspect = picture.WidthPoints/picture.HeightPoints;
        return Math.Round(Math.Clamp(picture.WidthPoints*scale,Math.Max(1,aspect),Math.Min(720,720*aspect)),4);
    }
    internal void ResizeTableColumn(Table table,int column,double width)
    {
        var model = TableBridge.FromFlow(table);
        if (column<0 || column>=model.ColumnWidths.Count || !double.IsFinite(width)) throw new ArgumentOutOfRangeException(nameof(column));
        var widths = model.ColumnWidths.ToList(); var difference = width-widths[column]; widths[column]=width;
        if (column<widths.Count-1) widths[column+1]=Math.Round((widths[column+1]-difference)*20)/20;
        var candidate=model with { ColumnWidths=widths }; TableBridge.Validate(candidate);
        if (candidate.ColumnWidths.SequenceEqual(model.ColumnWidths)) return;
        var replacement=TableBridge.ToFlow(candidate, TableBridge.BodyWidthPoints(DocumentPage.Get(Editor.Document)));
        Editor.BeginChange();
        try { Editor.Document.Blocks.InsertBefore(table,replacement); Editor.Document.Blocks.Remove(table);
            Editor.CaretPosition=replacement.RowGroups[0].Rows[0].Cells[column].Blocks.FirstBlock.ContentStart; }
        finally { Editor.EndChange(); }
        Editor.Focus();
    }
}
