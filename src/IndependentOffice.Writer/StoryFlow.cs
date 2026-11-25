using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace IndependentOffice.Writer;

internal static class StoryMarks
{
    private static readonly DependencyProperty FieldProperty = DependencyProperty.RegisterAttached(
        "Field", typeof(StoryField), typeof(StoryMarks), new FrameworkPropertyMetadata(null));
    internal static void SetField(Run run, StoryField field) => run.SetValue(FieldProperty, field);
    internal static StoryField? GetField(Run run) => run.GetValue(FieldProperty) as StoryField;
}

internal static class StoryPlacement
{
    internal static StoryContent? Pick(SectionChrome? chrome, bool header, int page)
    {
        if (chrome == null || page < 1) return null;
        if (chrome.DifferentFirstPage && page == 1)
            return Extra(chrome, header, "first");
        if (chrome.OddAndEven && page % 2 == 0)
            return Extra(chrome, header, "even");
        return header ? chrome.Header : chrome.Footer;
    }

    private static StoryContent? Extra(SectionChrome chrome, bool header, string slot)
    {
        var found = chrome.Extras.FirstOrDefault(item => item.Header == header && item.Slot == slot);
        return found == null ? null : new StoryContent { Paragraphs = found.Preview, Preserved = found };
    }

    internal static string Visible(StoryContent? story, int page, int pageCount)
    {
        if (story == null) return "";
        var text = new StringBuilder();
        foreach (var paragraph in story.Paragraphs)
        {
            if (text.Length > 0) text.Append('\n');
            foreach (var segment in paragraph.Segments)
            {
                if (segment.Field?.Kind == StoryFieldKind.Page) text.Append(Math.Max(1, page));
                else if (segment.Field?.Kind == StoryFieldKind.NumPages) text.Append(Math.Max(1, pageCount));
                else text.Append(segment.Text);
            }
        }
        return text.ToString();
    }
}

internal static class StoryFlow
{
    internal static FlowDocument ToFlow(IReadOnlyList<TextParagraph> paragraphs, int page, int pageCount)
    {
        var flow = new FlowDocument { FontFamily = new FontFamily("Microsoft YaHei"), FontSize = 14, PagePadding = new Thickness(0) };
        flow.Blocks.Clear();
        foreach (var paragraph in paragraphs) flow.Blocks.Add(ToParagraph(paragraph, page, pageCount));
        if (!flow.Blocks.Any()) flow.Blocks.Add(new Paragraph { Margin = new Thickness(0) });
        return flow;
    }

    internal static List<TextParagraph> FromFlow(FlowDocument flow)
    {
        var paragraphs = new List<TextParagraph>();
        foreach (var block in flow.Blocks)
        {
            if (block is not Paragraph paragraph) throw new NotSupportedException("页眉和页脚只支持文字和页码。");
            paragraphs.Add(FromParagraph(paragraph));
            if (paragraphs.Count > 30) throw new NotSupportedException("页眉或页脚段落过多。");
        }
        if (paragraphs.Count == 0) paragraphs.Add(new TextParagraph(ParagraphAlignment.Left, new()));
        return paragraphs;
    }

    private static Paragraph ToParagraph(TextParagraph paragraph, int page, int pageCount)
    {
        var result = new Paragraph
        {
            Margin = new Thickness(paragraph.LeftIndent * 4 / 3, paragraph.SpaceBefore * 4 / 3, paragraph.RightIndent * 4 / 3, paragraph.SpaceAfter * 4 / 3),
            TextIndent = paragraph.FirstLineIndent * 4 / 3,
            LineHeight = paragraph.ExactLineHeight == 0 ? double.NaN : paragraph.ExactLineHeight * 4 / 3,
            LineStackingStrategy = paragraph.ExactLineHeight == 0 ? LineStackingStrategy.MaxHeight : LineStackingStrategy.BlockLineHeight,
            TextAlignment = paragraph.Alignment switch
            {
                ParagraphAlignment.Center => TextAlignment.Center,
                ParagraphAlignment.Right => TextAlignment.Right,
                ParagraphAlignment.Justify => TextAlignment.Justify,
                _ => TextAlignment.Left
            }
        };
        foreach (var segment in paragraph.Segments)
        {
            if (segment.Picture != null || segment.Equation != null || segment.Link != null)
                throw new NotSupportedException("页眉和页脚只支持文字和页码。");
            var shown = segment.Field?.Kind switch
            {
                StoryFieldKind.Page => Math.Max(1, page).ToString(),
                StoryFieldKind.NumPages => Math.Max(1, pageCount).ToString(),
                _ => segment.Text
            };
            if (segment.Field != null)
            {
                var fieldRun = new Run(shown.Replace('\n', ' '));
                Apply(fieldRun, segment);
                StoryMarks.SetField(fieldRun, segment.Field);
                result.Inlines.Add(fieldRun);
                continue;
            }
            var lines = shown.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    var breakLine = new LineBreak();
                    Apply(breakLine, segment);
                    result.Inlines.Add(breakLine);
                }
                if (lines[i].Length == 0 && segment.Field == null) continue;
                var run = new Run(lines[i]);
                Apply(run, segment);
                if (segment.Field != null) StoryMarks.SetField(run, segment.Field);
                result.Inlines.Add(run);
            }
        }
        return result;
    }

    private static TextParagraph FromParagraph(Paragraph paragraph)
    {
        var parts = new List<TextSegment>();
        var length = 0;
        void Add(string text, Inline inline, StoryField? field)
        {
            if (text.Length == 0 && field == null) return;
            var segment = new TextSegment(text, inline.FontWeight.ToOpenTypeWeight() >= 700,
                inline.FontStyle == FontStyles.Italic || inline.FontStyle == FontStyles.Oblique,
                Underline(inline), inline.FontFamily?.Source ?? "Microsoft YaHei",
                Math.Round(inline.FontSize * 0.75 * 2, MidpointRounding.AwayFromZero) / 2, Field: field);
            length += text.Length;
            if (length > 8000) throw new NotSupportedException("页眉或页脚文字过长。");
            if (field == null && parts.Count > 0 && parts[^1].Field == null && parts[^1] with { Text = text } == segment)
                parts[^1] = parts[^1] with { Text = parts[^1].Text + text };
            else parts.Add(segment);
        }
        void Visit(Inline inline)
        {
            switch (inline)
            {
                case Run run:
                    Add(run.Text, run, StoryMarks.GetField(run));
                    break;
                case LineBreak line:
                    Add("\n", line, null);
                    break;
                case Span span:
                    foreach (var child in span.Inlines) Visit(child);
                    break;
                default:
                    throw new NotSupportedException("页眉和页脚只支持文字和页码。");
            }
        }
        foreach (var inline in paragraph.Inlines) Visit(inline);
        static double Points(double dip) => double.IsNaN(dip) ? 0 : Math.Round(dip * 0.75 * 20) / 20;
        return new TextParagraph(paragraph.TextAlignment switch
        {
            TextAlignment.Center => ParagraphAlignment.Center,
            TextAlignment.Right => ParagraphAlignment.Right,
            TextAlignment.Justify => ParagraphAlignment.Justify,
            _ => ParagraphAlignment.Left
        }, parts, Points(paragraph.Margin.Top), Points(paragraph.Margin.Bottom), Points(paragraph.Margin.Left), Points(paragraph.Margin.Right),
            Points(paragraph.TextIndent), Points(paragraph.LineHeight));
    }

    private static void Apply(Inline inline, TextSegment segment)
    {
        inline.FontWeight = segment.Bold ? FontWeights.Bold : FontWeights.Normal;
        inline.FontStyle = segment.Italic ? FontStyles.Italic : FontStyles.Normal;
        inline.TextDecorations = segment.Underline ? TextDecorations.Underline : new TextDecorationCollection();
        inline.FontFamily = new FontFamily(segment.FontFamily);
        inline.FontSize = segment.FontSizePoints * 4 / 3;
    }

    private static bool Underline(Inline inline) =>
        inline.ReadLocalValue(Inline.TextDecorationsProperty) is TextDecorationCollection own &&
        own.Any(decoration => decoration.Location == TextDecorationLocation.Underline);
}
