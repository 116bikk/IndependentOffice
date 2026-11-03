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
                body.Append(WritePage(document.Page));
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
        return TextDocument.FromBlocks(paragraphs) with { Page = page };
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
        foreach (var segment in para.Segments)
        {
            if (segment.Equation != null)
            {
                if(segment.Text.Length!=0 || segment.Picture!=null)throw new InvalidDataException("公式片段不能同时包含文字或图片。");
                p.Append(WriteEquation(segment.Equation));continue;
            }
            if (segment.Picture != null)
            {
                if (segment.Text.Length != 0) throw new InvalidDataException("图片片段不能同时包含文字。");
                p.Append(WritePicture(part, segment.Picture, ++pictureId)); continue;
            }
            if (!double.IsFinite(segment.FontSizePoints) || segment.FontSizePoints < 1 || segment.FontSizePoints > 400 ||
                Math.Abs(segment.FontSizePoints * 2 - Math.Round(segment.FontSizePoints * 2)) > 0.00001 ||
                string.IsNullOrWhiteSpace(segment.FontFamily)) throw new InvalidDataException("字体或字号无效，支持 1–400 磅。");
            var halfPoints = Math.Round(segment.FontSizePoints * 2, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);
            var run = new W.Run(new W.RunProperties(
                new W.RunFonts { Ascii = segment.FontFamily, HighAnsi = segment.FontFamily, EastAsia = segment.FontFamily, ComplexScript = segment.FontFamily },
                new W.Bold { Val = segment.Bold }, new W.BoldComplexScript { Val = segment.Bold },
                new W.Italic { Val = segment.Italic }, new W.ItalicComplexScript { Val = segment.Italic },
                new W.FontSize { Val = halfPoints }, new W.FontSizeComplexScript { Val = halfPoints },
                new W.Underline { Val = segment.Underline ? W.UnderlineValues.Single : W.UnderlineValues.None }));
            var buffer = "";
            void Flush() { if (buffer.Length > 0) { run.Append(new W.Text(buffer) { Space = SpaceProcessingModeValues.Preserve }); buffer = ""; } }
            foreach (char c in segment.Text)
            {
                if (c == '\n') { Flush(); run.Append(new W.Break()); }
                else if (c == '\t') { Flush(); run.Append(new W.TabChar()); }
                else buffer += c;
            }
            Flush(); p.Append(run);
        }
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
        foreach (var node in p.ChildElements)
        {
            if (node is W.ParagraphProperties) continue;
            // WPS adds _GoBack bookmark markers to an otherwise plain paragraph.
            // They carry no text or direct formatting in this supported subset.
            if (node is W.BookmarkStart or W.BookmarkEnd or W.ProofError) continue;
            if (node is DocumentFormat.OpenXml.Math.OfficeMath math) { segments.Add(new("",false,Equation:ReadEquation(math)));continue; }
            if (node is not W.Run run) throw new NotSupportedException("仅支持直接格式文本，不支持超链接、域、修订等对象。");
            if (run.RunProperties?.RunStyle != null) throw new NotSupportedException("当前不支持字符样式继承。");
            var bold = run.RunProperties?.Bold;
            var isBold = bold != null && (bold.Val == null || bold.Val.Value);
            var properties = run.RunProperties;
            var italic = properties?.Italic;
            var isItalic = italic != null && (italic.Val == null || italic.Val.Value);
            var underline = properties?.Underline;
            if (underline?.Val != null && underline.Val.Value != W.UnderlineValues.Single && underline.Val.Value != W.UnderlineValues.None)
                throw new NotSupportedException("当前只支持单下划线，不支持其他下划线样式。");
            var isUnderline = underline != null && (underline.Val == null || underline.Val.Value != W.UnderlineValues.None);
            var fonts = properties?.RunFonts;
            var family = fonts?.EastAsia?.Value ?? fonts?.Ascii?.Value ?? fonts?.HighAnsi?.Value ?? "Microsoft YaHei";
            var points = 13.5;
            var size = properties?.FontSize?.Val?.Value;
            if (size != null)
            {
                if (!int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var halfPoints) || halfPoints < 2 || halfPoints > 800)
                    throw new InvalidDataException("字号无效，支持 1–400 磅。");
                points = halfPoints / 2.0;
            }
            var text = "";
            void FlushText() { if (text.Length > 0) { segments.Add(new(text, isBold, isItalic, isUnderline, family, points)); text = ""; } }
            foreach (var item in run.ChildElements)
            {
                if (item is W.RunProperties) continue;
                if (item is W.LastRenderedPageBreak) continue;
                if (item is W.Text t) text += t.Text;
                else if (item is W.TabChar) text += "\t";
                else if (item is W.Break br && (br.Type == null || br.Type.Value == W.BreakValues.TextWrapping)) text += "\n";
                else if (item is W.CarriageReturn) text += "\n";
                else if (item is W.Drawing drawing) { FlushText(); segments.Add(new("", false, Picture: ReadPicture(part, drawing))); }
                else throw new NotSupportedException("不支持该文本对象或分页符。");
            }
            FlushText();
        }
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
