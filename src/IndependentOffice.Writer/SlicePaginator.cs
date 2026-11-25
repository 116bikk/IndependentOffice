using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace IndependentOffice.Writer;

// One paper-sized page for each editor slice. The host is a copy of the document
// arranged like the editor's RichTextBox (paper width, page padding, infinite height).
// Each page draws that host through a viewbox, so an object taller than the body
// continues on the next page instead of stopping at the stock paginator's clip.
internal sealed class SlicePaginator : DocumentPaginator, IDocumentPaginatorSource, IDisposable
{
    private readonly TextDocument model;
    private readonly PageLayout page;
    private readonly Size paper;
    private FlowDocument? live;
    private RichTextBox? host;
    private HwndSource? source;
    private List<(double Start, double End)>? slices;
    private bool disposed;

    internal SlicePaginator(TextDocument model)
    {
        PageLayout.Validate(model.Page);
        this.model = model;
        page = model.Page;
        paper = new Size(page.WidthDip, page.HeightDip);
    }

    internal SlicePaginator(FlowDocument source) : this(DocumentBridge.FromFlow(source)) { }

    internal FlowDocument MeasuredDocument { get { Ensure(); return live!; } }
    internal IReadOnlyList<(double Start, double End)> Slices { get { Ensure(); return slices!; } }
    public override bool IsPageCountValid => slices != null;
    public override int PageCount { get { Ensure(); return slices!.Count; } }
    public override Size PageSize
    {
        get => paper;
        set
        {
            if (Math.Abs(value.Width - paper.Width) > .1 || Math.Abs(value.Height - paper.Height) > .1)
                throw new InvalidOperationException("切片分页器的纸张尺寸不可改变。");
        }
    }
    public override IDocumentPaginatorSource Source => this;
    DocumentPaginator IDocumentPaginatorSource.DocumentPaginator => this;

    public override void ComputePageCount() => Ensure();

    public override System.Windows.Documents.DocumentPage GetPage(int pageNumber)
    {
        Ensure();
        if (pageNumber < 0 || slices == null || pageNumber >= slices.Count || host == null)
            return System.Windows.Documents.DocumentPage.Missing;
        var slice = slices[pageNumber];
        double height = Math.Min(page.HeightDip - page.Padding.Top - page.Padding.Bottom, slice.End - slice.Start);
        if (height < 1) height = 1;
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(Brushes.White, null, new Rect(paper));
            var brush = new VisualBrush(host)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, slice.Start, page.WidthDip, height),
                Stretch = Stretch.Fill,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
                TileMode = TileMode.None
            };
            drawing.DrawRectangle(brush, null, new Rect(0, page.Padding.Top, page.WidthDip, height));
            // A viewbox that starts inside a tall image often rasterizes only the
            // image origin. Paint the continuation from the bitmap itself.
            DrawImageContinuation(drawing, slice.Start, height);
        }
        return new System.Windows.Documents.DocumentPage(visual, paper, new Rect(paper), new Rect(paper));
    }

    private void DrawImageContinuation(DrawingContext drawing, double sliceStart, double sliceHeight)
    {
        if (live == null) return;
        double sliceEnd = sliceStart + sliceHeight;
        foreach (var box in DocumentBridge.Paragraphs(live).SelectMany(paragraph => paragraph.Inlines.OfType<InlineUIContainer>()))
        {
            if (box.Child is not Image image || image.Source is not BitmapSource source) continue;
            if (source.PixelWidth < 1 || source.PixelHeight < 1) continue;
            var rect = box.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            if (rect.IsEmpty || rect.Width < 1 || rect.Height < 1) continue;
            double top = Math.Max(rect.Top, sliceStart);
            double bottom = Math.Min(rect.Bottom, sliceEnd);
            // The slice that contains the image origin is already in the viewbox.
            if (bottom <= top + .5 || top <= rect.Top + .5) continue;
            var frame = source;
            if (!frame.IsFrozen)
            {
                var clone = frame.Clone();
                clone.Freeze();
                frame = clone;
            }
            double scale = frame.PixelHeight / rect.Height;
            int srcY = (int)Math.Floor((top - rect.Top) * scale);
            int srcBottom = (int)Math.Ceiling((bottom - rect.Top) * scale);
            srcY = Math.Clamp(srcY, 0, frame.PixelHeight - 1);
            srcBottom = Math.Clamp(Math.Max(srcBottom, srcY + 1), srcY + 1, frame.PixelHeight);
            var crop = new CroppedBitmap(frame, new Int32Rect(0, srcY, frame.PixelWidth, srcBottom - srcY));
            crop.Freeze();
            drawing.PushClip(new RectangleGeometry(new Rect(0, page.Padding.Top, page.WidthDip, sliceHeight)));
            drawing.DrawImage(crop, new Rect(rect.Left, page.Padding.Top + (top - sliceStart), rect.Width, bottom - top));
            drawing.Pop();
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        var hwnd = source;
        source = null;
        host = null;
        live = null;
        hwnd?.Dispose();
    }

    private void Ensure()
    {
        if (disposed) throw new ObjectDisposedException(nameof(SlicePaginator));
        if (slices != null) return;
        try { Layout(); }
        catch { Dispose(); throw; }
    }

    private void Layout()
    {
        live = DocumentBridge.ToFlow(model);
        live.Foreground = Brushes.Black;
        live.Background = Brushes.White;
        var box = new RichTextBox
        {
            Document = live,
            Width = page.WidthDip,
            Padding = page.Padding,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Foreground = Brushes.Black,
            FontFamily = new FontFamily("Microsoft YaHei"),
            FontSize = 18,
            AcceptsTab = true,
            AcceptsReturn = true,
            IsDocumentEnabled = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        box.ApplyTemplate();
        box.Measure(new Size(page.WidthDip, double.PositiveInfinity));
        int hostWidth = Math.Max(1, (int)Math.Ceiling(page.WidthDip));
        double probed = double.IsFinite(box.DesiredSize.Height) ? box.DesiredSize.Height : page.HeightDip;
        int hostHeight = (int)Math.Clamp(Math.Ceiling(Math.Max(page.HeightDip, probed)), 320, 16000);
        var root = new MeasureRoot(box, page.WidthDip);
        host = box;
        source = new HwndSource(new HwndSourceParameters("IndependentOffice.Slice")
        {
            WindowStyle = 0,
            ExtendedWindowStyle = 0x08000080,
            PositionX = -32000,
            PositionY = -32000,
            Width = hostWidth,
            Height = hostHeight,
            UsesPerPixelOpacity = false
        })
        { RootVisual = root };
        root.Measure(new Size(page.WidthDip, double.PositiveInfinity));
        double content = double.IsFinite(box.DesiredSize.Height) ? box.DesiredSize.Height : page.HeightDip;
        root.Arrange(new Rect(0, 0, page.WidthDip, Math.Max(page.HeightDip, content)));
        if (source.Handle != IntPtr.Zero)
            MoveWindow(source.Handle, -32000, -32000, hostWidth, (int)Math.Clamp(Math.Ceiling(Math.Max(hostHeight, content)), 320, 16000), true);
        root.UpdateLayout();
        if (!live.ContentStart.HasValidLayout)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            root.UpdateLayout();
        }
        if (!live.ContentStart.HasValidLayout)
            throw new InvalidOperationException("正文未能完成排版，打印分页未生成。");
        Warm(box);
        var lines = PageLineMeasure.Collect(live);
        var mirror = DocumentBridge.ToFlow(model);
        PageFlow.Configure(mirror, page);
        var breaks = PageFlow.BreakLengths(mirror);
        slices = PageSlicePlanner.Compose(live, page, lines, breaks.Count == 0 ? null : breaks);
    }

    [DllImport("user32.dll")]
    private static extern bool MoveWindow(IntPtr hwnd, int x, int y, int width, int height, bool repaint);

    private static void Warm(RichTextBox box)
    {
        if (!double.IsFinite(box.DesiredSize.Width) || !double.IsFinite(box.DesiredSize.Height)) return;
        int width = Math.Max(1, (int)Math.Ceiling(box.DesiredSize.Width));
        int height = Math.Max(1, (int)Math.Ceiling(box.DesiredSize.Height));
        if ((long)width * height > 40_000_000) return;
        try
        {
            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(box);
        }
        catch (OutOfMemoryException) { }
    }

    private sealed class MeasureRoot : FrameworkElement
    {
        private readonly RichTextBox box;
        internal MeasureRoot(RichTextBox box, double width)
        {
            this.box = box;
            Width = width;
            AddVisualChild(box);
            AddLogicalChild(box);
        }
        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => index == 0 ? box : throw new ArgumentOutOfRangeException(nameof(index));
        protected override Size MeasureOverride(Size available)
        {
            box.Measure(new Size(Width, double.PositiveInfinity));
            double height = double.IsFinite(box.DesiredSize.Height) ? box.DesiredSize.Height : 1;
            return new Size(Width, Math.Max(1, Math.Min(available.Height, height)));
        }
        protected override Size ArrangeOverride(Size finalSize)
        {
            double height = double.IsFinite(box.DesiredSize.Height) ? Math.Max(1, box.DesiredSize.Height) : Math.Max(1, finalSize.Height);
            box.Arrange(new Rect(0, 0, Width, height));
            return finalSize;
        }
    }
}
