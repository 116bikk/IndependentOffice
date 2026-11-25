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
    private readonly RichTextBox story = new()
    {
        Visibility = Visibility.Collapsed,
        Focusable = false,
        IsHitTestVisible = false,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        AcceptsReturn = true,
        AcceptsTab = true,
        FontFamily = new FontFamily("Microsoft YaHei"),
        FontSize = 14,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Padding = new Thickness(2, 0, 2, 0)
    };
    private bool storyOpen, storyHeader;
    private int storyPage = 1;
    public UIElement? Content { get => input.Child; set { input.Child = value; InvalidateMeasure(); } }
    internal RichTextBox StoryEditor => story;
    internal bool StoryOpen => storyOpen;
    internal event Action<bool, int>? StoryInvoked;
    internal int PageCount => Math.Max(1, slices.Count);
    internal int CaretPage { get; private set; } = 1;
    internal event Action? PagesChanged;
    internal IReadOnlyList<(double Start, double End)> Slices => slices;
    public PagedEditorPresenter()
    {
        AddVisualChild(input); AddLogicalChild(input);
        AddVisualChild(story); AddLogicalChild(story);
        System.Windows.Automation.AutomationProperties.SetName(story, "页眉页脚");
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
    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index switch { 0 => input, 1 => story, _ => throw new ArgumentOutOfRangeException(nameof(index)) };
    internal void SetPage(PageLayout value)
    {
        if (page == value) return;
        page = value; layoutDirty = true; pageBreakKey = null; InvalidateMeasure(); Schedule();
    }
    protected override Size MeasureOverride(Size availableSize)
    {
        input.Measure(new Size(page.WidthDip, double.PositiveInfinity));
        if (storyOpen) story.Measure(new Size(Math.Max(40, ContentWidth), BandHeight(storyHeader)));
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
        if (storyOpen)
        {
            var band = Band(storyHeader, storyPage - 1);
            story.Arrange(band);
            story.Clip = new RectangleGeometry(new Rect(0, 0, band.Width, band.Height));
        }
        return finalSize;
    }
    private double ContentHeight => page.HeightDip - page.Padding.Top - page.Padding.Bottom;
    private double ContentWidth => Math.Max(40, page.WidthDip - page.Padding.Left - page.Padding.Right);
    private double BandHeight(bool header) => Math.Max(16, (header ? page.Padding.Top : page.Padding.Bottom) - 8);
    private Rect Band(bool header, int pageIndex)
    {
        double top = pageIndex * (page.HeightDip + Gap);
        return header
            ? new Rect(page.Padding.Left, top + 4, ContentWidth, BandHeight(true))
            : new Rect(page.Padding.Left, top + page.HeightDip - page.Padding.Bottom + 4, ContentWidth, BandHeight(false));
    }
    internal void ShowStory(FlowDocument document, bool header, int pageNumber)
    {
        storyPage = Math.Max(1, pageNumber);
        storyHeader = header;
        storyOpen = true;
        document.PageWidth = ContentWidth;
        document.ColumnWidth = ContentWidth;
        document.PagePadding = new Thickness(0);
        story.IsUndoEnabled = false;
        story.Document = document;
        story.IsUndoEnabled = true;
        story.Visibility = Visibility.Visible;
        story.Focusable = true;
        story.IsHitTestVisible = true;
        InvalidateMeasure();
        InvalidateVisual();
    }
    internal void HideStory()
    {
        storyOpen = false;
        story.Visibility = Visibility.Collapsed;
        story.Focusable = false;
        story.IsHitTestVisible = false;
        InvalidateVisual();
    }
    internal string StoryPreview(bool header, int pageNumber)
    {
        var chrome = editor == null ? null : DocumentChrome.Get(editor.Document);
        return StoryPlacement.Visible(StoryPlacement.Pick(chrome, header, pageNumber), pageNumber, PageCount);
    }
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
            DrawStory(dc, true, i);
            DrawStory(dc, false, i);
            if (i == CaretPage - 1 || Content is not Visual visual || i >= slices.Count) continue;
            var slice = slices[i]; double height = Math.Min(ContentHeight, slice.End - slice.Start);
            if (height <= 0) continue;
            var brush = new VisualBrush(visual) { ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, slice.Start, page.WidthDip, height), Stretch = Stretch.Fill };
            dc.DrawRectangle(brush, null, new Rect(0, top + page.Padding.Top, page.WidthDip, height));
        }
    }
    private void DrawStory(DrawingContext dc, bool header, int pageIndex)
    {
        if (editor == null) return;
        if (storyOpen && storyHeader == header && storyPage == pageIndex + 1) return;
        var chrome = DocumentChrome.Get(editor.Document);
        var content = StoryPlacement.Pick(chrome, header, pageIndex + 1);
        if (content == null || content.Paragraphs.Count == 0) return;
        var band = Band(header, pageIndex);
        if (band.Width < 8 || band.Height < 8) return;
        dc.PushClip(new RectangleGeometry(band));
        try
        {
        double y = band.Top;
        var pixels = 1.0;
        try { pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip; } catch (InvalidOperationException) { pixels = 1; }
        if (pixels <= 0) pixels = 1;
        foreach (var paragraph in content.Paragraphs)
        {
            var text = StoryPlacement.Visible(new StoryContent { Paragraphs = new() { paragraph } }, pageIndex + 1, PageCount);
            if (text.Length == 0 || band.Bottom - y < 8) continue;
            var sample = paragraph.Segments.FirstOrDefault();
            var familyName = sample?.FontFamily ?? "Microsoft YaHei";
            FontFamily family;
            try { family = new FontFamily(familyName); }
            catch (ArgumentException) { family = new FontFamily("Microsoft YaHei"); }
            var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var formatted = new FormattedText(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                typeface, Math.Max(8, (sample?.FontSizePoints ?? 10.5) * 96 / 72), new SolidColorBrush(Color.FromRgb(70, 84, 104)), pixels)
            {
                TextAlignment = paragraph.Alignment switch
                {
                    ParagraphAlignment.Center => TextAlignment.Center,
                    ParagraphAlignment.Right => TextAlignment.Right,
                    ParagraphAlignment.Justify => TextAlignment.Justify,
                    _ => TextAlignment.Left
                },
                MaxTextWidth = band.Width,
                MaxTextHeight = Math.Max(8, band.Bottom - y),
                Trimming = TextTrimming.CharacterEllipsis
            };
            var index = 0;
            foreach (var segment in paragraph.Segments)
            {
                var piece = segment.Field?.Kind switch
                {
                    StoryFieldKind.Page => (pageIndex + 1).ToString(),
                    StoryFieldKind.NumPages => PageCount.ToString(),
                    _ => segment.Text
                };
                if (piece.Length == 0) continue;
                var take = Math.Min(piece.Length, Math.Max(0, text.Length - index));
                if (take == 0) break;
                try
                {
                    formatted.SetFontFamily(segment.FontFamily, index, take);
                    formatted.SetFontSize(Math.Max(8, segment.FontSizePoints * 96 / 72), index, take);
                    formatted.SetFontWeight(segment.Bold ? FontWeights.Bold : FontWeights.Normal, index, take);
                    formatted.SetFontStyle(segment.Italic ? FontStyles.Italic : FontStyles.Normal, index, take);
                    if (segment.Underline) formatted.SetTextDecorations(TextDecorations.Underline, index, take);
                }
                catch (ArgumentException) { /* A short field token can be smaller than the source text. */ }
                index += take;
            }
            dc.DrawText(formatted, new Point(band.Left, y));
            y += formatted.Height;
            if (y >= band.Bottom - 1) break;
        }
        }
        finally { dc.Pop(); }
    }
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (editor == null) return;
        if (storyOpen && e.OriginalSource is DependencyObject source && IsStorySource(source)) return;
        var point = e.GetPosition(this);
        if (TryBand(point, out var headerBand, out var bandPage))
        {
            var shown = StoryPlacement.Pick(DocumentChrome.Get(editor.Document), headerBand, bandPage);
            if (shown != null || e.ClickCount >= 2)
            {
                StoryInvoked?.Invoke(headerBand, bandPage);
                e.Handled = true;
                return;
            }
        }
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
    private bool IsStorySource(DependencyObject source)
    {
        for (DependencyObject? node = source; node != null; node = node is Visual visual ? VisualTreeHelper.GetParent(visual) : LogicalTreeHelper.GetParent(node))
            if (ReferenceEquals(node, story)) return true;
        return false;
    }
    private bool TryBand(Point point, out bool header, out int pageNumber)
    {
        header = false;
        pageNumber = 1;
        if (point.Y < 0) return false;
        double stride = page.HeightDip + Gap;
        int index = (int)(point.Y / stride);
        if (index < 0 || index >= PageCount) return false;
        double local = point.Y - index * stride;
        if (local < 0 || local > page.HeightDip) return false;
        pageNumber = index + 1;
        if (local < page.Padding.Top) { header = true; return true; }
        if (local > page.HeightDip - page.Padding.Bottom) return true;
        return false;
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
