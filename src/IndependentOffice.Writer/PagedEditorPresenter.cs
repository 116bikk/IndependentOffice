using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

namespace IndependentOffice.Writer;

// Keep one live text container (including its IME, selection and undo history).
// Present its line boxes on fixed sheets; move the live input surface to the
// caret's sheet so Windows receives the correct on-screen caret coordinates.
[ContentProperty(nameof(Content))]
public sealed class PagedEditorPresenter : FrameworkElement
{
    private const double Gap = 24;
    private readonly Decorator input = new();
    private readonly List<(double Start, double End)> slices = new();
    private RichTextBox? editor;
    private PageLayout page = PageLayout.Default;
    private bool pending, layoutDirty = true, reflowing;
    private TextPointer? anchor;
    private double sourceHeight;
    private string? pageBreakKey;
    private List<int>? pageBreakLengths;
    private DispatcherTimer? dragScroll;
    private int dragDirection;
    public UIElement? Content { get => input.Child; set { input.Child = value; InvalidateMeasure(); } }
    internal int PageCount => Math.Max(1, slices.Count);
    internal int CaretPage { get; private set; } = 1;
    internal event Action? PagesChanged;
    internal IReadOnlyList<(double Start, double End)> Slices => slices;
    public PagedEditorPresenter()
    {
        AddVisualChild(input); AddLogicalChild(input);
        Loaded += (_, _) => {
            editor = FindEditor(input);
            if (editor == null) return;
            editor.TextChanged += (_, _) => { layoutDirty = true; pageBreakKey = null; Schedule(); };
            editor.SelectionChanged += (_, _) => Schedule();
            // Height changes with the text. Relayout only when the measure width changes,
            // otherwise arranging the caret sheet schedules another reflow forever.
            editor.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > .5) { layoutDirty = true; Schedule(); } };
            editor.LayoutUpdated += (_, _) => { if (slices.Count == 0 && editor.Document.ContentStart.HasValidLayout) Schedule(); };
            // The editor is offset onto the caret sheet, so its own bring-into-view
            // rectangle is not the scroll coordinate. Reveal that sheet instead.
            editor.RequestBringIntoView += (_, e) =>
            {
                e.Handled = true;
                if (anchor != null || reflowing) return;
                Reflow();
            };
            Schedule();
        };
    }
    private static RichTextBox? FindEditor(DependencyObject node)
    {
        if (node is RichTextBox box) return box;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindEditor(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
        return null;
    }
    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => index == 0 ? input : throw new ArgumentOutOfRangeException(nameof(index));
    internal void SetPage(PageLayout value)
    {
        if (page == value) return;
        page = value; layoutDirty = true; pageBreakKey = null; InvalidateMeasure(); Schedule();
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        input.Measure(new Size(page.WidthDip, double.PositiveInfinity));
        sourceHeight = Math.Max(input.DesiredSize.Height, page.Padding.Top + page.Padding.Bottom + 1);
        return new Size(page.WidthDip, PageCount * (page.HeightDip + Gap) - Gap);
    }
    protected override Size ArrangeOverride(Size finalSize)
    {
        var slice = slices.Count == 0 ? (page.Padding.Top, sourceHeight - page.Padding.Bottom) : slices[Math.Min(CaretPage - 1, slices.Count - 1)];
        double offset = (CaretPage - 1) * (page.HeightDip + Gap) + page.Padding.Top - slice.Item1;
        input.Arrange(new Rect(0, offset, page.WidthDip, sourceHeight));
        input.Clip = new RectangleGeometry(new Rect(0, slice.Item1, page.WidthDip,
            Math.Max(1, Math.Min(slice.Item2 - slice.Item1, ContentHeight))));
        return finalSize;
    }
    private double ContentHeight => page.HeightDip - page.Padding.Top - page.Padding.Bottom;
    private void Schedule()
    {
        if (pending || !IsLoaded) return;
        pending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { pending = false; Reflow(); }));
    }
    internal void Reflow()
    {
        if (reflowing || editor == null || !editor.Document.ContentStart.HasValidLayout) return;
        reflowing = true;
        try
        {
            bool structureChanged = false;
            if (layoutDirty || slices.Count == 0)
            {
                var lines = MeasureLines();
                var updated = ChooseSlices(lines);
                structureChanged = !slices.SequenceEqual(updated);
                if (structureChanged) { slices.Clear(); slices.AddRange(updated); }
                layoutDirty = false;
                if (structureChanged) InvalidateMeasure();
            }
            var caret = editor.CaretPosition.GetCharacterRect(LogicalDirection.Forward);
            // An unmeasured caret reports an infinite top and would be treated as the
            // last sheet, after which a real measurement no longer counts as a move.
            if (caret.IsEmpty || !double.IsFinite(caret.Top) || !double.IsFinite(caret.Bottom))
            {
                if (structureChanged)
                {
                    PagesChanged?.Invoke();
                    InvalidateArrange();
                    InvalidateVisual();
                }
                return;
            }
            int active = 1;
            for (int i = slices.Count - 1; i >= 0; i--) if (caret.Top >= slices[i].Start - .5) { active = i + 1; break; }
            bool moved = CaretPage != active; CaretPage = active;
            if (structureChanged || moved) PagesChanged?.Invoke();
            if (structureChanged || moved) InvalidateArrange();
            InvalidateVisual();
            // A drag owns the scroll position. Find can move the caret while the
            // search box has focus, and that match still has to reach the viewport.
            if (anchor == null && moved)
            {
                var target = new Rect(page.Padding.Left, (active - 1) * (page.HeightDip + Gap) + page.Padding.Top + caret.Top - slices[active - 1].Start,
                    Math.Max(2, caret.Width), Math.Max(20, caret.Height));
                BringIntoView(target);
            }
        }
        finally { reflowing = false; }
    }
    private List<PageFragment> MeasureLines() => PageLineMeasure.Collect(editor!.Document);
    private List<(double Start, double End)> ChooseSlices(List<PageFragment> lines)
        => PageSlicePlanner.Compose(editor!.Document, page, lines, TryBreakLengths());
    private List<int>? TryBreakLengths()
    {
        if (editor == null) return null;
        try
        {
            var model = DocumentBridge.FromFlow(editor.Document);
            var signature = page.WidthTwips + ":" + page.HeightTwips + ":" + page.LeftTwips + ":" + page.TopTwips + ":" +
                page.RightTwips + ":" + page.BottomTwips + "\n" + JsonSerializer.Serialize(model);
            if (signature != pageBreakKey || pageBreakLengths == null)
            {
                var mirror = DocumentBridge.ToFlow(model);
                PageFlow.Configure(mirror, page);
                var lengths = PageFlow.BreakLengths(mirror);
                if (lengths.Count == 0) return null;
                pageBreakLengths = lengths;
                pageBreakKey = signature;
            }
            return pageBreakLengths;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException or InvalidOperationException or IOException or JsonException)
        { return null; }
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        for (int i = 0; i < PageCount; i++)
        {
            double top = i * (page.HeightDip + Gap);
            dc.DrawRoundedRectangle(Brushes.White, new Pen(new SolidColorBrush(Color.FromRgb(220, 225, 233)), 1),
                new Rect(0, top, page.WidthDip, page.HeightDip), 3, 3);
            if (i == CaretPage - 1 || Content is not Visual visual || i >= slices.Count) continue;
            var slice = slices[i]; double height = Math.Min(ContentHeight, slice.End - slice.Start);
            if (height <= 0) continue;
            var brush = new VisualBrush(visual) { ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, slice.Start, page.WidthDip, height), Stretch = Stretch.Fill };
            dc.DrawRectangle(brush, null, new Rect(0, top + page.Padding.Top, page.WidthDip, height));
        }
    }
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (editor == null) return;
        var point = e.GetPosition(this);
        int index = Math.Clamp((int)(point.Y / (page.HeightDip + Gap)), 0, PageCount - 1);
        var position = PositionAt(point);
        if (position == null) return;
        // Let the live sheet retain native word selection and object handlers.
        // Remember its anchor so a drag can transfer to another sheet later.
        var opposite = editor.CaretPosition.CompareTo(editor.Selection.Start) == 0 ? editor.Selection.End : editor.Selection.Start;
        bool extend = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        bool nativeInput = e.OriginalSource is Visual source &&
            (ReferenceEquals(source, editor) || editor.IsAncestorOf(source)) ||
            e.OriginalSource is TextElement text && text.ContentStart.IsInSameDocument(editor.Document.ContentStart);
        if (index == CaretPage - 1 && nativeInput)
        { anchor = e.ClickCount == 1 && e.OriginalSource is not Image && e.OriginalSource is not System.Windows.Controls.Primitives.Thumb ? extend ? opposite : position : null; return; }
        editor.Focus();
        if (extend) { anchor = opposite; editor.Selection.Select(opposite, position); }
        else { anchor = position; editor.CaretPosition = position; }
        CaptureMouse(); Reflow(); e.Handled = true;
    }
    internal TextPointer? PositionAt(Point point)
    {
        if (editor == null || slices.Count == 0) return null;
        int index = Math.Clamp((int)(Math.Max(0, point.Y) / (page.HeightDip + Gap)), 0, slices.Count - 1);
        double y = Math.Clamp(point.Y - index * (page.HeightDip + Gap) - page.Padding.Top, 0,
            Math.Min(ContentHeight, slices[index].End - slices[index].Start) - .01) + slices[index].Start;
        var hit = editor.GetPositionFromPoint(new Point(point.X, y), true);
        // Nearest-position snapping can cross the page cut through paragraph
        // whitespace. Keep margin clicks on the requested sheet's last line.
        if (hit != null && index < slices.Count - 1 &&
            hit.GetCharacterRect(LogicalDirection.Forward).Top >= slices[index].End - .5)
            hit = hit.GetLineStartPosition(-1) ?? hit;
        return hit;
    }
    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        if (anchor == null || e.LeftButton != MouseButtonState.Pressed || editor == null) return;
        var scroll = ScrollHost;
        if (scroll != null && scroll.ViewportHeight > 1)
        {
            var view = e.GetPosition(scroll);
            const double edge = 32;
            int direction = view.Y < edge ? -1 : view.Y > scroll.ViewportHeight - edge ? 1 : 0;
            if (direction != 0)
            {
                dragDirection = direction;
                CaptureMouse();
                EnsureDragTimer();
                StepDragScroll(true, 0);
                e.Handled = true;
                return;
            }
            dragDirection = 0;
        }
        var point = e.GetPosition(this);
        int index = Math.Clamp((int)(Math.Max(0, point.Y) / (page.HeightDip + Gap)), 0, PageCount - 1);
        if (!IsMouseCaptured && index == CaretPage - 1) return;
        if (PositionAt(point) is not { } end || !anchor.IsInSameDocument(end)) return;
        CaptureMouse(); editor.Selection.Select(anchor, end); Reflow(); e.Handled = true;
    }
    // Checks call this without injecting a mouse button. Direction is -1 or +1.
    internal void DragOutside(int direction, double distance)
    {
        if (editor == null) throw new InvalidOperationException("编辑器尚未就绪。");
        if (direction == 0) throw new ArgumentOutOfRangeException(nameof(direction));
        anchor = editor.CaretPosition.GetInsertionPosition(LogicalDirection.Forward) ?? editor.CaretPosition;
        dragDirection = direction;
        StepDragScroll(false, distance);
        anchor = null;
        dragDirection = 0;
        dragScroll?.Stop();
    }
    private ScrollViewer? ScrollHost
    {
        get
        {
            DependencyObject? node = this;
            while (node != null)
            {
                if (node is ScrollViewer viewer && viewer.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled) return viewer;
                node = VisualTreeHelper.GetParent(node);
            }
            return null;
        }
    }
    private void EnsureDragTimer()
    {
        if (dragScroll != null) { if (!dragScroll.IsEnabled) dragScroll.Start(); return; }
        dragScroll = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Input, (_, _) => StepDragScroll(true, 0), Dispatcher);
        dragScroll.Start();
    }
    private void StepDragScroll(bool requireButton, double distance)
    {
        var origin = anchor;
        var box = editor;
        if (origin == null || box == null || dragDirection == 0)
        { dragScroll?.Stop(); return; }
        if (requireButton && Mouse.LeftButton != MouseButtonState.Pressed)
        { dragScroll?.Stop(); anchor = null; dragDirection = 0; return; }
        var scroll = ScrollHost;
        if (scroll == null || scroll.ViewportHeight <= 1) return;
        double step = Math.Abs(distance) > 0 ? Math.Abs(distance) : 28;
        double next = Math.Clamp(scroll.VerticalOffset + dragDirection * step, 0, Math.Max(0, scroll.ScrollableHeight));
        if (Math.Abs(next - scroll.VerticalOffset) > .5)
        {
            scroll.ScrollToVerticalOffset(next);
            scroll.UpdateLayout();
        }
        double edgeY = dragDirection < 0 ? 4 : Math.Max(4, scroll.ViewportHeight - 4);
        var point = scroll.TranslatePoint(new Point(Math.Max(page.Padding.Left + 8, scroll.ViewportWidth / 2), edgeY), this);
        var end = PositionAt(point);
        if (end == null)
            end = dragDirection < 0
                ? box.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward)
                : box.Document.ContentEnd.GetInsertionPosition(LogicalDirection.Backward);
        if (end != null && origin.IsInSameDocument(end)) box.Selection.Select(origin, end);
        Reflow();
    }
    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        anchor = null; dragDirection = 0; dragScroll?.Stop();
        if (IsMouseCaptured) { ReleaseMouseCapture(); e.Handled = true; }
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, this)) { anchor = null; dragDirection = 0; dragScroll?.Stop(); }
        base.OnLostMouseCapture(e);
    }
}
