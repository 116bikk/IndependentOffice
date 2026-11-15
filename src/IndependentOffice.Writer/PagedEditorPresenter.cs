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
            editor.RequestBringIntoView += (_, e) => { e.Handled = true; };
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
            int active = 1;
            for (int i = slices.Count - 1; i >= 0; i--) if (caret.Top >= slices[i].Start - .5) { active = i + 1; break; }
            bool moved = CaretPage != active; CaretPage = active;
            if (structureChanged || moved) PagesChanged?.Invoke();
            if (structureChanged || moved) InvalidateArrange();
            InvalidateVisual();
            // A drag owns the scroll position. BringIntoView would fight the autoscroll.
            if (anchor == null && moved && editor.IsKeyboardFocusWithin)
            {
                var target = new Rect(page.Padding.Left, (active - 1) * (page.HeightDip + Gap) + page.Padding.Top + caret.Top - slices[active - 1].Start,
                    Math.Max(2, caret.Width), Math.Max(20, caret.Height));
                BringIntoView(target);
            }
        }
        finally { reflowing = false; }
    }
    private List<PageFragment> MeasureLines()
    {
        var raw = new List<(double Top, double Bottom, TextPointer Start, TextPointer End)>();
        TextPointer? position = editor!.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        while (position != null)
        {
            var rect = position.GetCharacterRect(LogicalDirection.Forward);
            var next = position.GetLineStartPosition(1);
            var end = next ?? editor.Document.ContentEnd;
            if (!rect.IsEmpty && double.IsFinite(rect.Top) && double.IsFinite(rect.Bottom) &&
                (raw.Count == 0 || rect.Top > raw[^1].Top + .1))
                raw.Add((rect.Top, Math.Max(rect.Bottom, rect.Top + 1), position, end));
            if (next == null || next.CompareTo(position) <= 0) break;
            position = next;
        }
        CoverTableRows(raw);
        raw.Sort((a, b) => a.Top.CompareTo(b.Top));
        var rowGroups = new Dictionary<TableRow, int>();
        int nextGroup = 1;
        foreach (var table in editor.Document.Blocks.OfType<Table>())
            foreach (var row in table.RowGroups.SelectMany(group => group.Rows))
                rowGroups[row] = nextGroup++;
        var lines = new List<PageFragment>(raw.Count);
        foreach (var line in raw)
        {
            int group = 0;
            bool breakBefore = false;
            var row = RowOf(line.Start);
            double top = line.Top, bottom = line.Bottom;
            if (row != null && rowGroups.TryGetValue(row, out var rowGroup))
            {
                group = rowGroup;
                // Character boxes sit inside the cell. Include the border and padding
                // so a sheet edge cannot keep only the top rule on the previous page.
                if (row.Cells.FirstOrDefault() is { } cell)
                    top -= cell.Padding.Top + cell.BorderThickness.Top;
            }
            else if (ContainsObject(line.Start, line.End)) group = nextGroup++;
            else breakBefore = BreaksBefore(line.Start);
            lines.Add(new PageFragment(top, bottom, group, breakBefore, line.Top, line.Bottom));
        }
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Group == 0) continue;
            double floor = 0;
            bool found = false;
            for (int j = i - 1; j >= 0; j--)
            {
                if (lines[j].Group == lines[i].Group) continue;
                floor = lines[j].Bottom;
                found = true;
                break;
            }
            // Don't pull the break up into the previous paragraph.
            if (found && lines[i].Top < floor) lines[i] = lines[i] with { Top = floor };
        }
        return lines;
    }
    private void CoverTableRows(List<(double Top, double Bottom, TextPointer Start, TextPointer End)> raw)
    {
        var covered = new HashSet<TableRow>();
        foreach (var line in raw)
        {
            var row = RowOf(line.Start);
            if (row != null) covered.Add(row);
        }
        foreach (var table in editor!.Document.Blocks.OfType<Table>())
            foreach (var row in table.RowGroups.SelectMany(group => group.Rows))
            {
                if (covered.Contains(row)) continue;
                foreach (var paragraph in row.Cells.SelectMany(cell => cell.Blocks.OfType<Paragraph>()))
                {
                    var start = paragraph.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
                    if (start == null) continue;
                    var rect = start.GetCharacterRect(LogicalDirection.Forward);
                    if (rect.IsEmpty || !double.IsFinite(rect.Top) || raw.Any(item => Math.Abs(item.Top - rect.Top) < .1)) continue;
                    raw.Add((rect.Top, Math.Max(rect.Bottom, rect.Top + 1), start, paragraph.ContentEnd));
                }
            }
    }
    private static TableRow? RowOf(TextPointer pointer)
    {
        for (DependencyObject? node = pointer.Parent; node != null; node = (node as TextElement)?.Parent)
            if (node is TableRow row) return row;
        return null;
    }
    private static bool ContainsObject(TextPointer start, TextPointer end)
    {
        for (DependencyObject? node = start.Parent; node is Inline inline; node = inline.Parent)
            if (inline is InlineUIContainer) return true;
        var cursor = start;
        while (cursor != null && cursor.CompareTo(end) < 0)
        {
            if (cursor.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.ElementStart &&
                cursor.GetAdjacentElement(LogicalDirection.Forward) is InlineUIContainer) return true;
            var next = cursor.GetNextContextPosition(LogicalDirection.Forward);
            if (next == null || next.CompareTo(cursor) <= 0) break;
            cursor = next;
        }
        return false;
    }
    private static bool BreaksBefore(TextPointer lineStart)
    {
        var paragraph = lineStart.Paragraph;
        if (paragraph?.BreakPageBefore != true || paragraph.Parent is not FlowDocument) return false;
        var first = paragraph.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        if (first == null) return false;
        var firstRect = first.GetCharacterRect(LogicalDirection.Forward);
        var rect = lineStart.GetCharacterRect(LogicalDirection.Forward);
        return !firstRect.IsEmpty && !rect.IsEmpty && Math.Abs(firstRect.Top - rect.Top) < .5;
    }
    private List<(double Start, double End)> ChooseSlices(List<PageFragment> lines)
    {
        var planned = PageSlicePlanner.Plan(lines, page.Padding.Top, ContentHeight);
        var printed = TryPrintSlices(lines) ?? planned;
        printed = PageSlicePlanner.KeepRows(printed, lines, ContentHeight);
        return PageSlicePlanner.BandOversized(printed, lines, ContentHeight);
    }
    private List<(double Start, double End)>? TryPrintSlices(List<PageFragment> lines)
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
            return PageSlicePlanner.Project(editor.Document, pageBreakLengths, lines, page.Padding.Top);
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
