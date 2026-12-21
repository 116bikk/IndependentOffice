using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
namespace IndependentOffice.Writer;
public static class DocumentBridge
{
    // TextRange.Text includes generated list markers. Walk text positions so
    // counters and query seeding use document text only.
    internal static string Text(TextPointer start, TextPointer end)
    {
        var text = new System.Text.StringBuilder();
        var cursor = start;
        while (cursor != null && cursor.CompareTo(end) < 0)
        {
            if (cursor.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                var run = cursor.GetTextInRun(LogicalDirection.Forward);
                var length = Math.Min(run.Length, cursor.GetOffsetToPosition(end));
                text.Append(run, 0, length); cursor = cursor.GetPositionAtOffset(length);
            }
            else
            {
                if (cursor.GetAdjacentElement(LogicalDirection.Forward) is LineBreak) text.Append('\n');
                if (cursor.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.ElementEnd && cursor.Parent is Paragraph) text.Append('\n');
                cursor = cursor.GetNextContextPosition(LogicalDirection.Forward);
            }
        }
        return text.ToString();
    }
    // Pointer where Text(ContentStart, pointer) has exactly `length` characters.
    // Same newline rules as Text, so print page starts can be replayed on the live document.
    internal static TextPointer? AtTextLength(FlowDocument document, int length)
    {
        if (length < 0) return null;
        var cursor = document.ContentStart;
        int count = 0;
        while (cursor != null && cursor.CompareTo(document.ContentEnd) < 0)
        {
            if (count == length) return cursor;
            if (cursor.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.Text)
            {
                var run = cursor.GetTextInRun(LogicalDirection.Forward);
                var room = Math.Max(0, cursor.GetOffsetToPosition(document.ContentEnd));
                var take = Math.Min(run.Length, room);
                if (count + take >= length) return cursor.GetPositionAtOffset(length - count);
                count += take;
                var next = cursor.GetPositionAtOffset(take);
                if (next == null || next.CompareTo(cursor) <= 0) return null;
                cursor = next;
            }
            else
            {
                if (cursor.GetAdjacentElement(LogicalDirection.Forward) is LineBreak) count++;
                if (cursor.GetPointerContext(LogicalDirection.Forward) == TextPointerContext.ElementEnd && cursor.Parent is Paragraph) count++;
                var next = cursor.GetNextContextPosition(LogicalDirection.Forward);
                if (count >= length) return next ?? document.ContentEnd;
                if (next == null || next.CompareTo(cursor) <= 0) break;
                cursor = next;
            }
        }
        return count == length ? cursor ?? document.ContentEnd : null;
    }
    public static IEnumerable<Paragraph> Paragraphs(FlowDocument flow) => WalkParagraphs(flow.Blocks);
    private static IEnumerable<Paragraph> WalkParagraphs(IEnumerable<Block> blocks) => blocks.SelectMany(block => block switch {
        Paragraph p => new[] { p },
        System.Windows.Documents.List list => list.ListItems.SelectMany(item => WalkParagraphs(item.Blocks)),
        Table table => table.RowGroups.SelectMany(g => g.Rows.SelectMany(r => r.Cells.SelectMany(c => WalkParagraphs(c.Blocks)))),
        _ => Enumerable.Empty<Paragraph>() });
    public static FlowDocument Empty() => new(new Paragraph { Margin = new Thickness(0) }) { FontFamily = new("Microsoft YaHei"), FontSize = 18 };
    private static double Points(double dip) => double.IsNaN(dip) ? 0 : Math.Round(dip * 0.75 * 20) / 20;
    public static TextDocument FromFlow(FlowDocument flow) => FromBlocks(flow.Blocks) with { Page = DocumentPage.Get(flow) };
    internal static TextDocument FromBlocks(IEnumerable<Block> blocks)
    {
        var paragraphs = new List<DocumentBlock>();
        int group = 0;
        var entries = new List<(Paragraph? Paragraph, DocumentTable? Table, ListKind Kind, int Id, int Start)>();
        foreach (var block in blocks)
        {
            if (block is Paragraph plain) entries.Add((plain, null, ListKind.None, 0, 1));
            else if (block is System.Windows.Documents.List list)
            {
                var kind = list.MarkerStyle == TextMarkerStyle.Disc ? ListKind.Bullet :
                    list.MarkerStyle == TextMarkerStyle.Decimal ? ListKind.Decimal : throw new NotSupportedException("当前仅支持一级圆点和十进制编号列表。");
                group++;
                foreach (var item in list.ListItems)
                {
                    if (item.Blocks.Count != 1 || item.Blocks.FirstBlock is not Paragraph paragraph)
                        throw new NotSupportedException("当前仅支持一级列表，每项一个段落。");
                    entries.Add((paragraph, null, kind, group, kind == ListKind.Bullet ? 1 : list.StartIndex));
                }
            }
            else if (block is Table table) entries.Add((null, TableBridge.FromFlow(table), ListKind.None, 0, 1));
            else throw new NotSupportedException("当前只支持普通段落、一级列表和基础表格。");
        }
        foreach (var (paragraph, table, kind, id, start) in entries)
        {
            if (table != null) { paragraphs.Add(table); continue; }
            var p = paragraph!;
            var parts = new List<TextSegment>();
            void Add(string text, Inline inline, HyperlinkData? link)
            {
                if (text.Length == 0 && link == null) return;
                var segment = new TextSegment(text, inline.FontWeight.ToOpenTypeWeight() >= 700,
                    inline.FontStyle == FontStyles.Italic || inline.FontStyle == FontStyles.Oblique,
                    HasDecoration(inline, TextDecorationLocation.Underline), inline.FontFamily?.Source ?? "Microsoft YaHei",
                    Math.Round(inline.FontSize * 0.75 * 2, MidpointRounding.AwayFromZero) / 2, Link: link,
                    Color: link == null ? ForegroundHex(inline) : null,
                    Strikethrough: HasDecoration(inline, TextDecorationLocation.Strikethrough));
                var preserved = link?.Kind == HyperlinkKind.Preserved || parts.Count > 0 && parts[^1].Link?.Kind == HyperlinkKind.Preserved;
                if (text.Length > 0 && !preserved && parts.Count > 0 && parts[^1] with { Text = text } == segment)
                    parts[^1] = parts[^1] with { Text = parts[^1].Text + text };
                else parts.Add(segment);
            }
            void Visit(Inline inline, HyperlinkData? link)
            {
                switch (inline)
                {
                    case Hyperlink hyperlink:
                        if (link != null) throw new NotSupportedException("当前不支持嵌套超链接。");
                        var data = Hyperlinks.Read(hyperlink);
                        if (data.Kind == HyperlinkKind.Preserved)
                        {
                            var visible = Text(hyperlink.ContentStart, hyperlink.ContentEnd);
                            Add(visible, hyperlink.Inlines.FirstOrDefault() ?? hyperlink, data);
                            break;
                        }
                        var before = parts.Count;
                        foreach (var child in hyperlink.Inlines) Visit(child, data);
                        if (parts.Count == before) Add("", hyperlink, data);
                        break;
                    case Run run: Add(run.Text, run, link); break;
                    case LineBreak br: Add("\n", br, link); break;
                    case Span span: foreach (var child in span.Inlines) Visit(child, link); break;
                    case InlineUIContainer equation when EquationCodec.IsEquation(equation):
                        if (link != null) throw new NotSupportedException("超链接内暂不支持公式。");
                        parts.Add(new TextSegment("", false, Equation: EquationCodec.FromInline(equation)));
                        break;
                    case InlineUIContainer image:
                        if (link != null) throw new NotSupportedException("超链接内暂不支持图片。");
                        parts.Add(new TextSegment("", false, Picture: PictureCodec.FromInline(image)));
                        break;
                    default: throw new NotSupportedException("当前不支持嵌入对象。");
                }
            }
            foreach (var inline in p.Inlines) Visit(inline, null);
            paragraphs.Add(new TextParagraph(p.TextAlignment switch {
                TextAlignment.Center => ParagraphAlignment.Center,
                TextAlignment.Right => ParagraphAlignment.Right,
                TextAlignment.Justify => ParagraphAlignment.Justify,
                _ => ParagraphAlignment.Left }, parts, Points(p.Margin.Top), Points(p.Margin.Bottom),
                Points(p.Margin.Left), Points(p.Margin.Right), Points(p.TextIndent), Points(p.LineHeight), kind, id, start,p.BreakPageBefore));
        }
        return TextDocument.FromBlocks(paragraphs);
    }
    public static FlowDocument ToFlow(TextDocument document)
    {
        PageLayout.Validate(document.Page);
        var flow = Empty(); flow.Blocks.Clear();
        System.Windows.Documents.List? currentList = null;
        int currentId = 0;
        foreach (var block in document.Blocks)
        {
            if (block is DocumentTable table) { flow.Blocks.Add(TableBridge.ToFlow(table, TableBridge.BodyWidthPoints(document.Page))); currentList = null; currentId = 0; continue; }
            var para = (TextParagraph)block;
            var p = new Paragraph { BreakPageBefore=para.PageBreakBefore, Margin = new Thickness(para.LeftIndent * 4 / 3, para.SpaceBefore * 4 / 3,
                    para.RightIndent * 4 / 3, para.SpaceAfter * 4 / 3), TextIndent = para.FirstLineIndent * 4 / 3,
                LineHeight = para.ExactLineHeight == 0 ? double.NaN : para.ExactLineHeight * 4 / 3,
                LineStackingStrategy = para.ExactLineHeight == 0 ? LineStackingStrategy.MaxHeight : LineStackingStrategy.BlockLineHeight,
                TextAlignment = para.Alignment switch {
                ParagraphAlignment.Center => TextAlignment.Center,
                ParagraphAlignment.Right => TextAlignment.Right,
                ParagraphAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Left } };
            Hyperlink? openLink = null;
            HyperlinkData? openData = null;
            void CloseLink()
            {
                if (openLink != null && !openLink.Inlines.Any()) openLink.Inlines.Add(new Run(""));
                openLink = null; openData = null;
            }
            foreach (var segment in para.Segments)
            {
                if (segment.Equation != null || segment.Picture != null)
                {
                    if (segment.Link != null) throw new InvalidDataException("图片或公式不能带有超链接。");
                    CloseLink();
                    p.Inlines.Add(segment.Equation != null ? EquationCodec.ToInline(segment.Equation) : PictureCodec.ToInline(segment.Picture!));
                    continue;
                }
                if (segment.Link == null)
                {
                    CloseLink();
                    var lines = segment.Text.Split('\n');
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (i > 0) { var br = new LineBreak(); ApplyStyle(br, segment); p.Inlines.Add(br); }
                        if (lines[i].Length > 0) { var run = new Run(lines[i]); ApplyStyle(run, segment); p.Inlines.Add(run); }
                    }
                    continue;
                }
                var same = openLink != null && openData != null && segment.Link.Kind != HyperlinkKind.Preserved && openData == segment.Link;
                if (!same)
                {
                    CloseLink();
                    openLink = Hyperlinks.Build("", segment.Link, segment);
                    openLink.Inlines.Clear();
                    p.Inlines.Add(openLink);
                    openData = segment.Link;
                }
                Hyperlinks.AppendText(openLink!, segment);
            }
            CloseLink();
            if (para.ListKind == ListKind.None) { flow.Blocks.Add(p); currentList = null; currentId = 0; }
            else
            {
                if (currentList == null || currentId != para.ListId)
                {
                    currentList = new System.Windows.Documents.List { MarkerStyle = para.ListKind == ListKind.Bullet ? TextMarkerStyle.Disc : TextMarkerStyle.Decimal,
                        StartIndex = para.ListStart, Margin = new Thickness(0), Padding = new Thickness(24,0,0,0), MarkerOffset = 8 };
                    currentId = para.ListId; flow.Blocks.Add(currentList);
                }
                currentList.ListItems.Add(new ListItem(p) { Margin = new Thickness(0), Padding = new Thickness(0) });
            }
        }
        if (!flow.Blocks.Any()) flow.Blocks.Add(new Paragraph());
        DocumentPage.Set(flow, document.Page);
        return flow;
    }
    private static bool HasDecoration(Inline inline, TextDecorationLocation location)
    {
        // A local value overrides ancestor decorations. Hyperlink's own underline is
        // the link chrome; each run keeps the decorations stored in the document.
        if (inline.ReadLocalValue(Inline.TextDecorationsProperty) is TextDecorationCollection own)
            return own.Any(decoration => decoration.Location == location);
        for (DependencyObject? current = inline.Parent; current is Inline ancestor; current = ancestor.Parent)
        {
            if (ancestor is Hyperlink) continue;
            if (ancestor.TextDecorations?.Any(decoration => decoration.Location == location) == true) return true;
        }
        return false;
    }
    private static string? ForegroundHex(Inline inline)
    {
        for (DependencyObject? current = inline; current is Inline node; current = node.Parent)
        {
            if (node is Hyperlink) return null;
            if (node.ReadLocalValue(TextElement.ForegroundProperty) is System.Windows.Media.SolidColorBrush brush)
            {
                var c = brush.Color;
                if (c.R == 0 && c.G == 0 && c.B == 0) return null;
                return $"{c.R:X2}{c.G:X2}{c.B:X2}";
            }
        }
        return null;
    }
    internal static TextDecorationCollection BuildDecorations(bool underline, bool strikethrough)
    {
        var list = new TextDecorationCollection();
        if (underline) foreach (var d in TextDecorations.Underline) list.Add(d);
        if (strikethrough) foreach (var d in TextDecorations.Strikethrough) list.Add(d);
        return list;
    }
    internal static System.Windows.Media.SolidColorBrush? ParseHexBrush(string? hex)
    {
        if (string.IsNullOrEmpty(hex) || hex.Length != 6 || !hex.All(Uri.IsHexDigit)) return null;
        if (hex.Equals("000000", StringComparison.OrdinalIgnoreCase)) return null;
        var r = byte.Parse(hex[..2], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        var g = byte.Parse(hex[2..4], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        var b = byte.Parse(hex[4..6], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
        return new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
    }
    private static void ApplyStyle(Inline inline, TextSegment segment)
    {
        inline.FontWeight = segment.Bold ? FontWeights.Bold : FontWeights.Normal;
        inline.FontStyle = segment.Italic ? FontStyles.Italic : FontStyles.Normal;
        inline.TextDecorations = BuildDecorations(segment.Underline, segment.Strikethrough);
        inline.FontFamily = new System.Windows.Media.FontFamily(segment.FontFamily);
        inline.FontSize = segment.FontSizePoints * 4 / 3;
        if (ParseHexBrush(segment.Color) is { } brush) inline.Foreground = brush;
    }
}
