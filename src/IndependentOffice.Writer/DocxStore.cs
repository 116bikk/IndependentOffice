using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;
namespace IndependentOffice.Writer;
public static partial class DocxStore
{
    public static void Save(string path, TextDocument document)
    {
        PageLayout.Validate(document.Page);
        var full = Path.GetFullPath(path);
        var temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var package = WordprocessingDocument.Create(temp, WordprocessingDocumentType.Document))
            {
                var part = package.AddMainDocumentPart(); var body = new W.Body();
                WriteNumbering(part, document);
                uint pictureId = 0;
                foreach (var block in document.Blocks)
                {
                    if (block is DocumentTable table) body.Append(WriteTable(part, table, ref pictureId));
                    else body.Append(WriteParagraph(part, (TextParagraph)block, ref pictureId));
                }
                if (document.Chrome != null) ValidateChrome(document.Chrome);
                body.Append(WritePage(part, document.Page, document.Chrome));
                part.Document = new W.Document(body); part.Document.Save();
            }
            File.Move(temp, full, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    public static TextDocument Load(string path)
    {
        using var package = WordprocessingDocument.Open(path, false);
        var body = package.MainDocumentPart?.Document.Body ?? throw new InvalidDataException("DOCX 缺少正文。");
        var page = ReadPage(body);
        var paragraphs = new List<DocumentBlock>();
        var numbering = new NumberingReader(package.MainDocumentPart!);
        foreach (var block in body.ChildElements)
        {
            if (block is W.SectionProperties) continue;
            if (block is W.Table table) { numbering.Read(null); paragraphs.Add(ReadTable(package.MainDocumentPart!, table)); continue; }
            if (block is not W.Paragraph p) throw new NotSupportedException("不支持该正文块对象。");
            paragraphs.Add(ReadParagraph(package.MainDocumentPart!, p, numbering));
        }
        return TextDocument.FromBlocks(paragraphs) with { Page = page, Chrome = ReadChrome(package, body), ImportNotice = UnmodeledPartsNotice(package) };
    }
    private static W.Paragraph WriteParagraph(MainDocumentPart part, TextParagraph para, ref uint pictureId)
    {
        ParagraphLayout.Validate(para);
        string Twips(double points) => Math.Round(points * 20).ToString(CultureInfo.InvariantCulture);
        var p = new W.Paragraph(new W.ParagraphProperties(new W.Justification { Val = para.Alignment switch {
            ParagraphAlignment.Center => W.JustificationValues.Center,
            ParagraphAlignment.Right => W.JustificationValues.Right,
            ParagraphAlignment.Justify => W.JustificationValues.Both,
            _ => W.JustificationValues.Left } }));
        var indentation = new W.Indentation { Left = Twips(para.LeftIndent + (para.ListKind == ListKind.None ? 0 : 18)), Right = Twips(para.RightIndent) };
        if (para.FirstLineIndent < 0) indentation.Hanging = Twips(-para.FirstLineIndent);
        else indentation.FirstLine = Twips(para.FirstLineIndent);
        p.ParagraphProperties!.PrependChild(indentation);
        p.ParagraphProperties.PrependChild(new W.SpacingBetweenLines { Before = Twips(para.SpaceBefore), After = Twips(para.SpaceAfter),
            Line = para.ExactLineHeight == 0 ? "240" : Twips(para.ExactLineHeight),
            LineRule = para.ExactLineHeight == 0 ? W.LineSpacingRuleValues.Auto : W.LineSpacingRuleValues.Exact });
        if (para.ListKind != ListKind.None) p.ParagraphProperties.PrependChild(new W.NumberingProperties(
            new W.NumberingLevelReference { Val = 0 }, new W.NumberingId { Val = para.ListId }));
        if(para.PageBreakBefore) p.ParagraphProperties.PrependChild(new W.PageBreakBefore());
        WriteSegments(part, p, para.Segments, ref pictureId);
        return p;
    }
    private static TextParagraph ReadParagraph(MainDocumentPart part, W.Paragraph p, NumberingReader numbering)
    {
        if (p.ParagraphProperties?.ParagraphStyleId != null) throw new NotSupportedException("当前不支持段落样式继承，请使用直接格式的测试文档。");
        var jc = p.ParagraphProperties?.Justification?.Val?.Value;
        var alignment = jc == W.JustificationValues.Center ? ParagraphAlignment.Center :
            jc == W.JustificationValues.Right ? ParagraphAlignment.Right :
            jc == W.JustificationValues.Both ? ParagraphAlignment.Justify : ParagraphAlignment.Left;
        var segments = new List<TextSegment>();
        ReadParagraphChildren(part, p, segments);
        var spacing = p.ParagraphProperties?.SpacingBetweenLines;
        var indent = p.ParagraphProperties?.Indentation;
        // Character/line-relative and automatic spacing require a separate layout model.
        if (spacing?.BeforeLines != null || spacing?.AfterLines != null || spacing?.BeforeAutoSpacing?.Value == true || spacing?.AfterAutoSpacing?.Value == true ||
            indent?.LeftChars != null || indent?.RightChars != null || indent?.FirstLineChars != null || indent?.HangingChars != null ||
            indent?.Start != null || indent?.End != null)
            throw new NotSupportedException("当前仅支持以磅设置的段落间距与左右缩进。");
        static double ReadTwips(string? text)
        {
            if (text == null) return 0;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException("段落数值无效。");
            return value / 20.0;
        }
        double lineHeight = 0;
        var rule = spacing?.LineRule?.Value;
        if (rule == W.LineSpacingRuleValues.Exact)
        {
            lineHeight = ReadTwips(spacing?.Line?.Value);
            if (lineHeight < 1) throw new InvalidDataException("固定行距无效。");
        }
        else if (rule == W.LineSpacingRuleValues.AtLeast || (spacing?.Line != null && spacing.Line.Value != "240"))
            throw new NotSupportedException("当前支持自动行距和固定磅数行距，尚不支持倍数或最小值行距。");
        if (indent?.FirstLine != null && indent.Hanging != null) throw new NotSupportedException("不支持同时指定首行与悬挂缩进。");
        var listInfo = numbering.Read(p.ParagraphProperties?.NumberingProperties);
        var paragraph = new TextParagraph(alignment, segments, ReadTwips(spacing?.Before?.Value), ReadTwips(spacing?.After?.Value),
            ReadTwips(indent?.Left?.Value) - (listInfo.Kind == ListKind.None ? 0 : 18), ReadTwips(indent?.Right?.Value),
            indent?.Hanging != null ? -ReadTwips(indent.Hanging.Value) : ReadTwips(indent?.FirstLine?.Value), lineHeight,
            listInfo.Kind, listInfo.Id, listInfo.Start,p.ParagraphProperties?.PageBreakBefore is {} pageBreak && (pageBreak.Val==null || pageBreak.Val.Value));
        ParagraphLayout.Validate(paragraph);
        return paragraph;
    }

}
