using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Documents;

namespace IndependentOffice.Writer;

internal record SearchMatch(TextPointer Start, TextPointer End);

internal static class DocumentSearch
{
    // Index visible UTF-16 text while retaining WPF positions across formatting
    // boundaries. Paragraph markers are never searchable document characters.
    internal static List<SearchMatch> Find(FlowDocument document, string query, bool matchCase)
    {
        var matches = new List<SearchMatch>();
        if (string.IsNullOrEmpty(query) || query.IndexOfAny(new[] { '\r', '\n', '\uFFFC' }) >= 0) return matches;
        foreach (var paragraph in DocumentBridge.Paragraphs(document))
        {
            var text = new StringBuilder();
            var starts = new List<TextPointer>();
            var ends = new List<TextPointer>();
            var cursor = paragraph.ContentStart;
            while (cursor != null && cursor.CompareTo(paragraph.ContentEnd) < 0)
            {
                if (cursor.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
                {
                    var run = cursor.GetTextInRun(LogicalDirection.Forward);
                    for (var i = 0; i < run.Length; i++)
                    {
                        text.Append(run[i]);
                        starts.Add(cursor.GetPositionAtOffset(i)!);
                        ends.Add(cursor.GetPositionAtOffset(i + 1)!);
                    }
                    cursor = cursor.GetPositionAtOffset(run.Length);
                }
                else if (cursor.GetAdjacentElement(LogicalDirection.Forward) is LineBreak line)
                {
                    text.Append('\n'); starts.Add(cursor); ends.Add(line.ElementEnd);
                    cursor = line.ElementEnd;
                }
                else if (cursor.GetAdjacentElement(LogicalDirection.Forward) is InlineUIContainer picture)
                {
                    // A picture is a search boundary: replacing surrounding text
                    // must never delete a picture hidden between matching letters.
                    text.Append('\uFFFC'); starts.Add(cursor); ends.Add(picture.ElementEnd);
                    cursor = picture.ElementEnd;
                }
                else cursor = cursor.GetNextContextPosition(LogicalDirection.Forward);
            }
            var value = text.ToString();
            var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            for (var offset = 0; offset <= value.Length - query.Length;)
            {
                var index = value.IndexOf(query, offset, comparison);
                if (index < 0) break;
                matches.Add(new(starts[index], ends[index + query.Length - 1]));
                offset = index + query.Length; // Non-overlapping, finite snapshot.
            }
        }
        return matches;
    }

    internal static void Replace(SearchMatch match, string replacement)
    {
        if (replacement.IndexOfAny(new[] { '\r', '\n' }) >= 0)
            throw new ArgumentException("当前替换只支持单行文字。", nameof(replacement));
        var startLink = Hyperlinks.Containing(match.Start);
        var endLink = ContainingEnd(match.End);
        if (!ReferenceEquals(startLink, endLink))
            throw new InvalidOperationException("替换范围跨越超链接，已取消。请在链接内部替换，或先删除超链接。");
        var linkData = startLink == null ? null : Hyperlinks.Read(startLink);
        var firstCharacter = new TextRange(match.Start, match.Start.GetPositionAtOffset(1)!);
        var weight = firstCharacter.GetPropertyValue(TextElement.FontWeightProperty);
        var style = firstCharacter.GetPropertyValue(TextElement.FontStyleProperty);
        var family = firstCharacter.GetPropertyValue(TextElement.FontFamilyProperty);
        var size = firstCharacter.GetPropertyValue(TextElement.FontSizeProperty);
        var decorations = firstCharacter.GetPropertyValue(Inline.TextDecorationsProperty);
        var range = new TextRange(match.Start, match.End);
        range.Text = replacement;
        if (replacement.Length > 0 && weight is FontWeight)
        {
            range.ApplyPropertyValue(TextElement.FontWeightProperty, weight);
            if (style is FontStyle) range.ApplyPropertyValue(TextElement.FontStyleProperty, style);
            if (family is System.Windows.Media.FontFamily) range.ApplyPropertyValue(TextElement.FontFamilyProperty, family);
            if (size is double) range.ApplyPropertyValue(TextElement.FontSizeProperty, size);
            if (decorations is TextDecorationCollection collection) range.ApplyPropertyValue(Inline.TextDecorationsProperty, collection.Clone());
        }
        if (linkData != null && replacement.Length > 0 && Hyperlinks.Containing(range.Start) == null && range.Start.CompareTo(range.End) < 0)
            Hyperlinks.Stamp(new Hyperlink(range.Start, range.End), linkData);
    }

    // The match end is exclusive. A position just after a hyperlink still belongs to that link.
    private static Hyperlink? ContainingEnd(TextPointer end)
    {
        var direct = Hyperlinks.Containing(end);
        if (direct != null) return direct;
        if (end.GetPointerContext(LogicalDirection.Backward) == TextPointerContext.ElementEnd && end.GetAdjacentElement(LogicalDirection.Backward) is Hyperlink link)
            return link;
        var previous = end.GetPositionAtOffset(-1);
        return previous == null ? null : Hyperlinks.Containing(previous);
    }
}
