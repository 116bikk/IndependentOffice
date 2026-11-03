using System;
using System.Collections.Generic;
using System.Linq;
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
    private bool pending;
    private TextPointer? anchor;
    private double sourceHeight;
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
            editor.TextChanged += (_, _) => Schedule();
            editor.SelectionChanged += (_, _) => Schedule();
            editor.SizeChanged += (_, _) => Schedule();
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
        page = value; InvalidateMeasure(); Schedule();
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
        if (editor == null || !editor.Document.ContentStart.HasValidLayout) return;
        var lines = new List<(double Top, double Bottom)>();
        TextPointer? position = editor.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        while (position != null)
        {
            var rect = position.GetCharacterRect(LogicalDirection.Forward);
            if (!rect.IsEmpty && (lines.Count == 0 || rect.Top > lines[^1].Top + .1)) lines.Add((rect.Top, rect.Bottom));
            var next = position.GetLineStartPosition(1);
            if (next == null || next.CompareTo(position) <= 0) break;
            position = next;
        }
        var forced = DocumentBridge.Paragraphs(editor.Document).Where(p => p.BreakPageBefore)
            .Select(p => p.ContentStart.GetCharacterRect(LogicalDirection.Forward).Top).ToArray();
        var updated = new List<(double Start, double End)>();
        double start = page.Padding.Top;
        foreach (var line in lines)
        {
            if (line.Top > start + .5 && (line.Bottom > start + ContentHeight + .5 || forced.Any(y => Math.Abs(y - line.Top) < .5)))
            { updated.Add((start, line.Top)); start = line.Top; }
        }
        updated.Add((start, Math.Max(start + 1, lines.Count > 0 ? lines[^1].Bottom : start + 1)));
        bool changed = !slices.SequenceEqual(updated);
        if (changed) { slices.Clear(); slices.AddRange(updated); }
        var caret = editor.CaretPosition.GetCharacterRect(LogicalDirection.Forward);
        int active = 1;
        for (int i = slices.Count - 1; i >= 0; i--) if (caret.Top >= slices[i].Start - .5) { active = i + 1; break; }
        bool moved = CaretPage != active; CaretPage = active;
        if (changed || moved) PagesChanged?.Invoke();
        if (changed) InvalidateMeasure();
        if (changed || moved) InvalidateArrange();
        InvalidateVisual();
        if (moved || (changed && editor.IsKeyboardFocusWithin))
        {
            var target = new Rect(page.Padding.Left, (active - 1) * (page.HeightDip + Gap) + page.Padding.Top + caret.Top - slices[active - 1].Start,
                Math.Max(2, caret.Width), Math.Max(20, caret.Height));
            BringIntoView(target);
        }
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
        if (anchor == null || e.LeftButton != MouseButtonState.Pressed) return;
        var point = e.GetPosition(this);
        int index = Math.Clamp((int)(Math.Max(0, point.Y) / (page.HeightDip + Gap)), 0, PageCount - 1);
        if (!IsMouseCaptured && index == CaretPage - 1) return;
        if (PositionAt(point) is not { } end || !anchor.IsInSameDocument(end)) return;
        CaptureMouse(); editor!.Selection.Select(anchor, end); Reflow(); e.Handled = true;
    }
    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    { anchor = null; if (IsMouseCaptured) { ReleaseMouseCapture(); e.Handled = true; } }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    { if (ReferenceEquals(e.OriginalSource, this)) anchor = null; base.OnLostMouseCapture(e); }
}
