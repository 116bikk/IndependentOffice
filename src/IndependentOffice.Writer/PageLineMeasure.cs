using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;

namespace IndependentOffice.Writer;

// Line boxes for one continuous text column. The editor and the print/PDF
// paginator both call this after the document has been arranged at the paper
// width with the page padding, so a tall image or table row is measured once.
internal static class PageLineMeasure
{
    internal static List<PageFragment> Collect(FlowDocument document)
    {
        var raw = new List<(double Top, double Bottom, TextPointer Start, TextPointer End)>();
        TextPointer? position = document.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
        while (position != null)
        {
            var rect = position.GetCharacterRect(LogicalDirection.Forward);
            var next = position.GetLineStartPosition(1);
            var end = next ?? document.ContentEnd;
            if (!rect.IsEmpty && double.IsFinite(rect.Top) && double.IsFinite(rect.Bottom) &&
                (raw.Count == 0 || rect.Top > raw[^1].Top + .1))
                raw.Add((rect.Top, Math.Max(rect.Bottom, rect.Top + 1), position, end));
            if (next == null || next.CompareTo(position) <= 0) break;
            position = next;
        }
        CoverTableRows(document, raw);
        raw.Sort((a, b) => a.Top.CompareTo(b.Top));
        var rowGroups = new Dictionary<TableRow, int>();
        int nextGroup = 1;
        foreach (var table in document.Blocks.OfType<Table>())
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

    private static void CoverTableRows(FlowDocument document, List<(double Top, double Bottom, TextPointer Start, TextPointer End)> raw)
    {
        var covered = new HashSet<TableRow>();
        foreach (var line in raw)
        {
            var row = RowOf(line.Start);
            if (row != null) covered.Add(row);
        }
        foreach (var table in document.Blocks.OfType<Table>())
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
}
