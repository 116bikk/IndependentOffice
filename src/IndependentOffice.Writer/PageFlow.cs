using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Documents;

namespace IndependentOffice.Writer;

// One paper setup for the editor projection, print preview, PDF and the page map.
// The text column is the body box (page width minus padding), matching the editor's
// RichTextBox padding. A full-page column width lays out a wider measure than the editor.
internal static class PageFlow
{
    internal static void Configure(FlowDocument document, PageLayout page)
    {
        PageLayout.Validate(page);
        document.PageWidth = page.WidthDip;
        document.PageHeight = page.HeightDip;
        document.PagePadding = page.Padding;
        document.ColumnGap = 0;
        document.IsColumnWidthFlexible = true;
        document.ColumnWidth = Math.Max(1, page.WidthDip - page.Padding.Left - page.Padding.Right);
    }

    internal static List<int> BreakLengths(FlowDocument document)
    {
        var paginator = (DynamicDocumentPaginator)((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.ComputePageCount();
        if (paginator.PageCount is < 1 or > 200) return new();
        var lengths = new List<int>(paginator.PageCount);
        for (int i = 0; i < paginator.PageCount; i++)
        {
            using var page = paginator.GetPage(i);
            if (paginator.GetPagePosition(page) is not TextPointer position) return new();
            lengths.Add(DocumentBridge.Text(document.ContentStart, position).Length);
        }
        for (int i = 1; i < lengths.Count; i++) if (lengths[i] < lengths[i - 1]) return new();
        return lengths;
    }
}

// TextTop/TextBottom are the character box when Top/Bottom include cell border and padding.
// NaN means the fragment has no extra chrome.
internal readonly record struct PageFragment(double Top, double Bottom, int Group, bool BreakBefore,
    double TextTop = double.NaN, double TextBottom = double.NaN)
{
    internal double ContentTop => double.IsNaN(TextTop) ? Top : TextTop;
    internal double ContentBottom => double.IsNaN(TextBottom) ? Bottom : TextBottom;
}

// Packs measured line boxes into contiguous sheet ranges.
// Grouped fragments (a table row, or one image/formula line) stay together when they
// fit in the body box. A fragment taller than the body continues on the following sheets
// instead of being clipped away. Group 0 is an ordinary text line.
internal static class PageSlicePlanner
{
    internal static List<(double Start, double End)> Plan(IReadOnlyList<PageFragment> lines, double origin, double height)
    {
        if (height <= 1 || !double.IsFinite(height) || !double.IsFinite(origin))
            throw new ArgumentOutOfRangeException(nameof(height));
        var blocks = Collapse(lines);
        var slices = new List<(double Start, double End)>();
        double start = origin;
        foreach (var block in blocks)
        {
            if (block.Top > start + .5 && (block.BreakBefore || block.Bottom > start + height + .5))
            {
                slices.Add((start, block.Top));
                start = block.Top;
            }
            start = Consume(slices, start, block.Bottom, height);
        }
        double end = blocks.Count == 0 ? start + 1 : Math.Max(start, blocks.Max(block => block.Bottom));
        if (end <= start + .5)
        {
            if (slices.Count == 0) slices.Add((origin, origin + 1));
            return slices;
        }
        while (end > start + height + .5)
        {
            slices.Add((start, start + height));
            start += height;
        }
        slices.Add((start, Math.Max(start + 1, end)));
        return slices;
    }

    // Editor sheets and print/PDF pages share this sequence. Breaks come from the
    // stock paginator when they can be projected; an object taller than the body
    // is then continued instead of clipped.
    internal static List<(double Start, double End)> Compose(FlowDocument live, PageLayout page,
        IReadOnlyList<PageFragment> lines, IReadOnlyList<int>? breaks)
    {
        double origin = page.Padding.Top;
        double height = page.HeightDip - page.Padding.Top - page.Padding.Bottom;
        var planned = Plan(lines, origin, height);
        var printed = breaks is { Count: > 0 } ? Project(live, breaks, lines, origin) ?? planned : planned;
        printed = KeepRows(printed, lines, height);
        return BandOversized(printed, lines, height);
    }

    internal static List<(double Start, double End)>? Project(FlowDocument live, IReadOnlyList<int> lengths,
        IReadOnlyList<PageFragment> lines, double origin)
    {
        if (lengths.Count == 0) return null;
        var starts = new List<double> { origin };
        for (int i = 1; i < lengths.Count; i++)
        {
            var pointer = DocumentBridge.AtTextLength(live, lengths[i]);
            if (pointer == null) return null;
            var positioned = pointer.GetInsertionPosition(LogicalDirection.Forward) ?? pointer;
            var rect = positioned.GetCharacterRect(LogicalDirection.Forward);
            if (rect.IsEmpty)
            {
                positioned = pointer.GetInsertionPosition(LogicalDirection.Backward) ?? positioned;
                rect = positioned.GetCharacterRect(LogicalDirection.Forward);
                if (rect.IsEmpty) rect = positioned.GetCharacterRect(LogicalDirection.Backward);
            }
            if (rect.IsEmpty || !double.IsFinite(rect.Top)) return null;
            // A print page pointer at the end of a line still reports that line's top.
            // Using the top pulls the line onto the next sheet. Step forward only when
            // no characters remain on this line, so a real line-start break stays put.
            double y = rect.Top;
            var nextLine = positioned.GetLineStartPosition(1);
            var lineLimit = nextLine ?? live.ContentEnd;
            if (!HasTextBefore(positioned, lineLimit))
            {
                var nextRect = nextLine == null ? Rect.Empty : nextLine.GetCharacterRect(LogicalDirection.Forward);
                if (nextLine != null && !nextRect.IsEmpty && nextRect.Top > y + .5) y = nextRect.Top;
                else if (rect.Bottom > y + .5) y = rect.Bottom;
            }
            else y = Snap(y, lines);
            if (y < starts[^1] - .5) return null;
            if (y <= starts[^1] + .5) return null;
            starts.Add(y);
        }
        double bottom = lines.Count == 0 ? origin + 1 : lines.Max(line => line.Bottom);
        if (bottom < starts[^1] + 1) bottom = starts[^1] + 1;
        var slices = new List<(double Start, double End)>(starts.Count);
        for (int i = 0; i < starts.Count - 1; i++) slices.Add((starts[i], starts[i + 1]));
        slices.Add((starts[^1], bottom));
        return slices;
    }

    internal static List<(double Start, double End)> KeepRows(IReadOnlyList<(double Start, double End)> slices,
        IReadOnlyList<PageFragment> lines, double height)
    {
        var rows = lines.Where(line => line.Group != 0).GroupBy(line => line.Group)
            .Select(group => new PageFragment(group.Min(line => line.Top), group.Max(line => line.Bottom), group.Key, false,
                group.Min(line => line.ContentTop), group.Max(line => line.ContentBottom)))
            .Where(row => row.Bottom > row.Top + .5 && row.Bottom - row.Top <= height + .5).ToList();
        var result = slices.ToList();
        for (int i = 0; i < result.Count - 1; i++)
        {
            double y = result[i].End;
            int row = rows.FindIndex(item => y > item.Top + .5 && y < item.Bottom - .5);
            if (row < 0) continue;
            var item = rows[row];
            double textTop = item.ContentTop;
            // The text line starts below the cell border. A cut there leaves the border
            // on the previous sheet. Move that cut up to the border; do not pull the
            // row's text back onto a page that already ended at the text.
            double edge = y <= textTop + .5 ? item.Top
                : item.Bottom <= result[i].Start + height + .5 ? item.Bottom : item.Top;
            if (Math.Abs(edge - y) < .5) continue;
            if (edge <= result[i].Start + .5 || edge >= result[i + 1].End - .5) continue;
            result[i] = (result[i].Start, edge);
            result[i + 1] = (edge, result[i + 1].End);
        }
        return result;
    }

    // Only a fragment that itself exceeds the body is continued. Ordinary pages stay
    // as the print paginator placed them, even when a line box is a fraction over.
    internal static List<(double Start, double End)> BandOversized(IReadOnlyList<(double Start, double End)> slices,
        IReadOnlyList<PageFragment> lines, double height)
    {
        var result = new List<(double Start, double End)>();
        foreach (var slice in slices)
        {
            bool oversized = slice.End > slice.Start + height + .5 && lines.Any(line =>
                line.Bottom - line.Top > height + .5 && line.Top < slice.End - .5 && line.Bottom > slice.Start + .5);
            if (!oversized) { result.Add(slice); continue; }
            double start = slice.Start;
            while (slice.End > start + height + .5)
            {
                result.Add((start, start + height));
                start += height;
            }
            if (slice.End > start + .5) result.Add((start, slice.End));
        }
        return result.Count == 0 ? new() { (0, 1) } : result;
    }

    internal static List<string> SliceText(FlowDocument document, IReadOnlyList<(double Start, double End)> slices)
    {
        var pages = Enumerable.Range(0, Math.Max(1, slices.Count)).Select(_ => new StringBuilder()).ToList();
        int pageOf = 0;
        int PageOf(double y)
        {
            for (int i = slices.Count - 1; i >= 0; i--) if (y >= slices[i].Start - .5) return i;
            return 0;
        }
        var cursor = document.ContentStart;
        while (cursor != null && cursor.CompareTo(document.ContentEnd) < 0)
        {
            if (cursor.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                var run = cursor.GetTextInRun(LogicalDirection.Forward);
                for (int i = 0; i < run.Length; i++)
                {
                    var at = cursor.GetPositionAtOffset(i) ?? cursor;
                    var rect = at.GetCharacterRect(LogicalDirection.Forward);
                    if (!rect.IsEmpty) pageOf = PageOf(rect.Top);
                    pages[Math.Clamp(pageOf, 0, pages.Count - 1)].Append(run[i]);
                }
                var next = cursor.GetPositionAtOffset(run.Length);
                if (next == null || next.CompareTo(cursor) <= 0) break;
                cursor = next;
            }
            else
            {
                var next = cursor.GetNextContextPosition(LogicalDirection.Forward);
                if (next == null || next.CompareTo(cursor) <= 0) break;
                cursor = next;
            }
        }
        return pages.Select(page => page.ToString()).ToList();
    }

    private static bool HasTextBefore(TextPointer start, TextPointer end)
    {
        var cursor = start;
        while (cursor != null && cursor.CompareTo(end) < 0)
        {
            if (cursor.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text &&
                cursor.GetTextInRun(LogicalDirection.Forward).Length > 0) return true;
            var next = cursor.GetNextContextPosition(LogicalDirection.Forward);
            if (next == null || next.CompareTo(cursor) <= 0) break;
            cursor = next;
        }
        return false;
    }

    private static double Snap(double y, IReadOnlyList<PageFragment> lines)
    {
        foreach (var line in lines)
            if (y > line.Top + .5 && y < line.Bottom - .5) return line.Top;
        return y;
    }

    private static List<PageFragment> Collapse(IReadOnlyList<PageFragment> lines)
    {
        var blocks = new List<PageFragment>();
        for (int i = 0; i < lines.Count;)
        {
            var line = lines[i];
            if (!double.IsFinite(line.Top) || !double.IsFinite(line.Bottom) || line.Bottom <= line.Top + .01) { i++; continue; }
            if (line.Group == 0) { blocks.Add(line); i++; continue; }
            double top = line.Top, bottom = line.Bottom, textTop = line.ContentTop, textBottom = line.ContentBottom;
            int group = line.Group;
            int next = i + 1;
            while (next < lines.Count && lines[next].Group == group)
            {
                top = Math.Min(top, lines[next].Top);
                bottom = Math.Max(bottom, lines[next].Bottom);
                textTop = Math.Min(textTop, lines[next].ContentTop);
                textBottom = Math.Max(textBottom, lines[next].ContentBottom);
                next++;
            }
            if (bottom > top + .01) blocks.Add(new PageFragment(top, bottom, group, line.BreakBefore, textTop, textBottom));
            i = next;
        }
        return blocks;
    }

    private static double Consume(List<(double Start, double End)> slices, double start, double bottom, double height)
    {
        while (bottom > start + height + .5)
        {
            slices.Add((start, start + height));
            start += height;
        }
        return start;
    }
}
