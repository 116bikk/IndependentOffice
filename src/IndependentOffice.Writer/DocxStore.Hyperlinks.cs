using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace IndependentOffice.Writer;

public static partial class DocxStore
{
    private const string RelationshipNamespace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string HyperlinkRelationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink";

    private enum FieldParse { NotLink, Simple, Keep }

    private static string? UnmodeledPartsNotice(WordprocessingDocument package)
    {
        var main = package.MainDocumentPart;
        if (main == null) return null;
        var pending = new List<string>();
        if (main.HeaderParts.Any(header => HasStory(header.Header)) || main.FooterParts.Any(footer => HasStory(footer.Footer)))
            pending.Add("页眉页脚");
        if (HasBodyNotes(main.FootnotesPart?.Footnotes)) pending.Add("脚注");
        if (HasBodyNotes(main.EndnotesPart?.Endnotes)) pending.Add("尾注");
        if (main.WordprocessingCommentsPart?.Comments?.Elements<W.Comment>().Any() == true) pending.Add("批注");
        return pending.Count == 0 ? null : "未载入" + string.Join("、", pending) + "，保存副本时不会写入";
    }

    private static bool HasStory(OpenXmlElement? root) =>
        root != null && (root.Descendants<W.Text>().Any(text => text.Text.Any(character => !char.IsWhiteSpace(character))) || root.Descendants<W.Drawing>().Any());

    private static bool HasBodyNotes(OpenXmlElement? root)
    {
        if (root == null) return false;
        foreach (var note in root.Elements())
        {
            var type = note.GetAttributes().FirstOrDefault(attribute => attribute.LocalName == "type").Value;
            if (type is not ("separator" or "continuationSeparator" or "continuationNotice")) return true;
        }
        return false;
    }

    private static void WriteSegments(MainDocumentPart part, W.Paragraph paragraph, List<TextSegment> segments, ref uint pictureId)
    {
        var index = 0;
        while (index < segments.Count)
        {
            var segment = segments[index];
            if (segment.Link != null && (segment.Picture != null || segment.Equation != null))
                throw new InvalidDataException("图片或公式不能带有超链接。");
            if (segment.Equation != null)
            {
                if (segment.Text.Length != 0 || segment.Picture != null) throw new InvalidDataException("公式片段不能同时包含文字或图片。");
                paragraph.Append(WriteEquation(segment.Equation));
                index++;
                continue;
            }
            if (segment.Picture != null)
            {
                if (segment.Text.Length != 0) throw new InvalidDataException("图片片段不能同时包含文字。");
                paragraph.Append(WritePicture(part, segment.Picture, ++pictureId));
                index++;
                continue;
            }
            if (segment.Link?.Kind == HyperlinkKind.Preserved)
            {
                WritePreserved(part, paragraph, segment);
                index++;
                continue;
            }
            if (segment.Link != null)
            {
                var link = segment.Link;
                var hyperlink = StartHyperlink(part, link);
                while (index < segments.Count && segments[index].Link == link && segments[index].Picture == null && segments[index].Equation == null)
                {
                    Hyperlinks.Validate(link, segments[index].Text, false);
                    hyperlink.Append(WriteTextRun(segments[index], true));
                    index++;
                }
                paragraph.Append(hyperlink);
                EnsureHyperlinkStyle(part);
                continue;
            }
            paragraph.Append(WriteTextRun(segment, false));
            index++;
        }
    }

    private static W.Run WriteTextRun(TextSegment segment, bool hyperlink)
    {
        if (!double.IsFinite(segment.FontSizePoints) || segment.FontSizePoints < 1 || segment.FontSizePoints > 400 ||
            Math.Abs(segment.FontSizePoints * 2 - Math.Round(segment.FontSizePoints * 2)) > 0.00001 ||
            string.IsNullOrWhiteSpace(segment.FontFamily)) throw new InvalidDataException("字体或字号无效，支持 1–400 磅。");
        if (segment.Color != null && (segment.Color.Length != 6 || !segment.Color.All(Uri.IsHexDigit)))
            throw new InvalidDataException("文字颜色格式无效，应为 6 位十六进制 RGB。");
        var halfPoints = Math.Round(segment.FontSizePoints * 2, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);
        var properties = new W.RunProperties();
        // Child order follows the strict run-property schema. Strike precedes color; color precedes size and underline.
        if (hyperlink) properties.Append(new W.RunStyle { Val = "Hyperlink" });
        properties.Append(new W.RunFonts { Ascii = segment.FontFamily, HighAnsi = segment.FontFamily, EastAsia = segment.FontFamily, ComplexScript = segment.FontFamily });
        properties.Append(new W.Bold { Val = segment.Bold });
        properties.Append(new W.BoldComplexScript { Val = segment.Bold });
        properties.Append(new W.Italic { Val = segment.Italic });
        properties.Append(new W.ItalicComplexScript { Val = segment.Italic });
        if (segment.Strikethrough) properties.Append(new W.Strike());
        if (hyperlink) properties.Append(new W.Color { Val = "0563C1" });
        else if (segment.Color != null && !segment.Color.Equals("000000", StringComparison.OrdinalIgnoreCase))
            properties.Append(new W.Color { Val = segment.Color.ToUpperInvariant() });
        properties.Append(new W.FontSize { Val = halfPoints });
        properties.Append(new W.FontSizeComplexScript { Val = halfPoints });
        properties.Append(new W.Underline { Val = segment.Underline ? W.UnderlineValues.Single : W.UnderlineValues.None });
        var run = new W.Run(properties);
        var buffer = "";
        void Flush() { if (buffer.Length > 0) { run.Append(new W.Text(buffer) { Space = SpaceProcessingModeValues.Preserve }); buffer = ""; } }
        foreach (var character in segment.Text)
        {
            if (character == '\n' || character == '\r') { Flush(); run.Append(new W.Break()); }
            else if (character == '\t') { Flush(); run.Append(new W.TabChar()); }
            else buffer += character;
        }
        Flush();
        if (segment.Text.Length == 0) run.Append(new W.Text("") { Space = SpaceProcessingModeValues.Preserve });
        return run;
    }

    private static W.Hyperlink StartHyperlink(MainDocumentPart part, HyperlinkData data)
    {
        Hyperlinks.Validate(data, "x", false);
        var hyperlink = new W.Hyperlink();
        if (data.Kind != HyperlinkKind.Internal) hyperlink.Id = AddExternalHyperlink(part, data.Target);
        if (!string.IsNullOrEmpty(data.Anchor)) hyperlink.Anchor = data.Anchor;
        if (!string.IsNullOrEmpty(data.Tooltip)) hyperlink.Tooltip = data.Tooltip;
        if (!string.IsNullOrEmpty(data.TargetFrame)) hyperlink.TargetFrame = data.TargetFrame;
        if (!string.IsNullOrEmpty(data.DocLocation)) hyperlink.DocLocation = data.DocLocation;
        if (data.History) hyperlink.History = new OnOffValue(true);
        return hyperlink;
    }

    private static string AddExternalHyperlink(MainDocumentPart part, string target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Length > 2048 || !Uri.TryCreate(target, UriKind.RelativeOrAbsolute, out var uri))
            throw new InvalidDataException("超链接目标不是有效地址。");
        return part.AddHyperlinkRelationship(uri, true).Id;
    }

    private static void EnsureHyperlinkStyle(MainDocumentPart part)
    {
        var stylesPart = part.StyleDefinitionsPart ?? part.AddNewPart<StyleDefinitionsPart>();
        stylesPart.Styles ??= new W.Styles();
        if (stylesPart.Styles.Elements<W.Style>().Any(style => style.StyleId?.Value == "Hyperlink")) return;
        stylesPart.Styles.Append(new W.Style(
            new W.StyleName { Val = "Hyperlink" },
            new W.UIPriority { Val = 99 },
            new W.UnhideWhenUsed(),
            new W.StyleRunProperties(new W.Color { Val = "0563C1" }, new W.Underline { Val = W.UnderlineValues.Single }))
        { Type = W.StyleValues.Character, StyleId = "Hyperlink" });
        stylesPart.Styles.Save();
    }

    private static void ReadParagraphChildren(MainDocumentPart part, W.Paragraph paragraph, List<TextSegment> segments)
    {
        var nodes = paragraph.ChildElements.ToList();
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node is W.ParagraphProperties) continue;
            if (node is W.BookmarkStart or W.BookmarkEnd or W.ProofError) continue;
            if (node is DocumentFormat.OpenXml.Math.OfficeMath math)
            {
                segments.Add(new TextSegment("", false, Equation: ReadEquation(math)));
                continue;
            }
            if (node is W.Hyperlink link) { ReadHyperlink(part, link, segments); continue; }
            if (node is W.SimpleField field) { ReadSimpleField(part, field, segments); continue; }
            if (node is W.Run fieldRun && fieldRun.Descendants<W.FieldChar>().Any())
            {
                var kind = fieldRun.Descendants<W.FieldChar>().First().FieldCharType?.Value;
                if (kind != W.FieldCharValues.Begin) throw new NotSupportedException("域不完整，已拒绝打开。原文件未改动。");
                i += ReadComplexField(part, nodes, i, segments) - 1;
                continue;
            }
            if (node is not W.Run run) throw new NotSupportedException("仅支持直接格式文本和已识别的超链接，不支持其他域、修订等对象。");
            ReadRun(part, run, null, segments, false);
        }
    }

    private static void ReadHyperlink(MainDocumentPart part, W.Hyperlink link, List<TextSegment> segments)
    {
        if (ReferencesEmbeddedPart(link) || (ContainsDrawing(link) && ReferencesEmbeddedPart(link)))
            throw new NotSupportedException("超链接内含有图片、对象或内部部件引用，当前不会改写。原文件未改动。");
        if (!IsSimpleHyperlink(link))
        {
            if (ReferencesEmbeddedPart(link))
                throw new NotSupportedException("超链接内含有图片、对象或内部部件引用，当前不会改写。原文件未改动。");
            PreserveElement(part, link, segments);
            return;
        }
        string? target = null;
        var relationshipId = link.Id?.Value;
        if (!string.IsNullOrEmpty(relationshipId))
        {
            // HyperlinkRelationship and ExternalRelationship are sibling types, so they cannot be combined with ??.
            var hyperlinkRelationship = part.HyperlinkRelationships.FirstOrDefault(item => item.Id == relationshipId);
            if (hyperlinkRelationship != null)
                target = hyperlinkRelationship.Uri.OriginalString;
            else
            {
                var externalRelationship = part.ExternalRelationships.FirstOrDefault(item => item.Id == relationshipId)
                    ?? throw new InvalidDataException("超链接关系丢失。");
                if (!externalRelationship.IsExternal || externalRelationship.RelationshipType != HyperlinkRelationship)
                {
                    PreserveElement(part, link, segments);
                    return;
                }
                target = externalRelationship.Uri.OriginalString;
            }
            if (string.IsNullOrWhiteSpace(target)) throw new InvalidDataException("超链接目标为空。");
        }
        var anchor = string.IsNullOrEmpty(link.Anchor?.Value) ? null : link.Anchor!.Value;
        HyperlinkData data;
        try
        {
            data = target == null
                ? new HyperlinkData(HyperlinkKind.Internal, anchor!, anchor, EmptyToNull(link.Tooltip?.Value), History(link.History), EmptyToNull(link.TargetFrame?.Value), EmptyToNull(link.DocLocation?.Value))
                : new HyperlinkData(Hyperlinks.ClassifyTarget(target), target, anchor, EmptyToNull(link.Tooltip?.Value), History(link.History), EmptyToNull(link.TargetFrame?.Value), EmptyToNull(link.DocLocation?.Value));
            Hyperlinks.Validate(data, "x", false);
        }
        catch (InvalidDataException)
        {
            PreserveElement(part, link, segments);
            return;
        }
        var before = segments.Count;
        foreach (var child in link.ChildElements)
        {
            if (child is W.BookmarkStart or W.BookmarkEnd or W.ProofError) continue;
            if (child is W.Run run) ReadRun(part, run, data, segments, true);
        }
        if (segments.Count == before) segments.Add(new TextSegment("", false, Link: data));
    }

    private static bool IsSimpleHyperlink(W.Hyperlink link)
    {
        if (link.GetAttributes().Any(attribute => !KnownHyperlinkAttribute(attribute))) return false;
        if (string.IsNullOrEmpty(link.Id?.Value) && string.IsNullOrEmpty(link.Anchor?.Value)) return false;
        foreach (var child in link.ChildElements)
        {
            if (child is W.BookmarkStart or W.BookmarkEnd or W.ProofError) continue;
            if (child is not W.Run run) return false;
            foreach (var item in run.ChildElements)
            {
                if (item is W.RunProperties or W.Text or W.TabChar or W.CarriageReturn or W.LastRenderedPageBreak) continue;
                if (item is W.Break line && (line.Type == null || line.Type.Value == W.BreakValues.TextWrapping)) continue;
                return false;
            }
        }
        return true;
    }

    private static bool KnownHyperlinkAttribute(OpenXmlAttribute attribute)
    {
        if (attribute.LocalName == "id" && attribute.NamespaceUri == RelationshipNamespace) return true;
        if (attribute.NamespaceUri != "http://schemas.openxmlformats.org/wordprocessingml/2006/main") return false;
        return attribute.LocalName is "tgtFrame" or "tooltip" or "docLocation" or "history" or "anchor";
    }

    private static void ReadSimpleField(MainDocumentPart part, W.SimpleField field, List<TextSegment> segments)
    {
        if (ReferencesEmbeddedPart(field) || ContainsDrawing(field))
            throw new NotSupportedException("域内含有图片、对象或内部部件引用，当前不会改写。原文件未改动。");
        var parsed = ParseInstruction(field.Instruction?.Value ?? "", out var data);
        if (parsed == FieldParse.NotLink) throw new NotSupportedException("当前不支持该域，已拒绝打开。原文件未改动。");
        if (parsed != FieldParse.Simple || HasRevision(field) || field.ChildElements.Any(child => child is not W.Run and not W.BookmarkStart and not W.BookmarkEnd and not W.ProofError) ||
            field.Elements<W.Run>().Any(run => !IsPlainRun(run)))
        {
            PreserveSlice(new[] { field }, data?.Target, segments);
            return;
        }
        var before = segments.Count;
        foreach (var run in field.Elements<W.Run>()) ReadRun(part, run, data, segments, true);
        if (segments.Count == before && data != null) segments.Add(new TextSegment("", false, Link: data));
    }

    private static int ReadComplexField(MainDocumentPart part, IReadOnlyList<OpenXmlElement> nodes, int start, List<TextSegment> segments)
    {
        var depth = 0;
        var separateAt = -1;
        var nested = false;
        var slice = new List<OpenXmlElement>();
        for (var i = start; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node is not W.Run && node is not W.BookmarkStart && node is not W.BookmarkEnd && node is not W.ProofError)
                throw new NotSupportedException("当前不支持跨对象的域，已拒绝打开。原文件未改动。");
            slice.Add(node);
            if (node is not W.Run run) continue;
            foreach (var mark in run.Elements<W.FieldChar>())
            {
                var type = mark.FieldCharType?.Value;
                if (type == W.FieldCharValues.Begin) { depth++; if (depth > 1) nested = true; }
                else if (type == W.FieldCharValues.Separate && depth == 1 && separateAt < 0) separateAt = slice.Count - 1;
                else if (type == W.FieldCharValues.End)
                {
                    depth--;
                    if (depth == 0) { FinishField(part, slice, separateAt, nested, segments); return slice.Count; }
                    if (depth < 0) throw new NotSupportedException("域不完整，已拒绝打开。原文件未改动。");
                }
            }
        }
        throw new NotSupportedException("域不完整，已拒绝打开。原文件未改动。");
    }

    private static void FinishField(MainDocumentPart part, List<OpenXmlElement> slice, int separateAt, bool nested, List<TextSegment> segments)
    {
        var parsed = ParseInstruction(InstructionText(slice, separateAt), out var data);
        if (parsed == FieldParse.NotLink) throw new NotSupportedException("当前不支持该域，已拒绝打开。原文件未改动。");
        var result = separateAt < 0 ? new List<OpenXmlElement>() : slice.Skip(separateAt + 1).Take(Math.Max(0, slice.Count - separateAt - 2)).ToList();
        if (nested || separateAt < 0 || parsed != FieldParse.Simple || slice.Any(ReferencesEmbeddedPart) || slice.Any(ContainsDrawing) || slice.Any(HasRevision) ||
            result.Any(item => item is not W.Run and not W.BookmarkStart and not W.BookmarkEnd and not W.ProofError) || result.OfType<W.Run>().Any(run => !IsPlainRun(run)))
        {
            PreserveSlice(slice, data?.Target, segments);
            return;
        }
        var before = segments.Count;
        foreach (var run in result.OfType<W.Run>()) ReadRun(part, run, data, segments, true);
        if (segments.Count == before && data != null) segments.Add(new TextSegment("", false, Link: data));
    }

    private static FieldParse ParseInstruction(string instruction, out HyperlinkData? data)
    {
        data = null;
        var source = instruction.Trim();
        if (!source.StartsWith("HYPERLINK", StringComparison.OrdinalIgnoreCase)) return FieldParse.NotLink;
        if (source.Length > 9 && !char.IsWhiteSpace(source[9])) return FieldParse.NotLink;
        var index = 9;
        string? target = null;
        string? anchor = null;
        string? tooltip = null;
        string? frame = null;
        while (index < source.Length)
        {
            while (index < source.Length && char.IsWhiteSpace(source[index])) index++;
            if (index >= source.Length) break;
            if (source[index] == '\\')
            {
                index++;
                if (index >= source.Length) return FieldParse.Keep;
                var flag = char.ToLowerInvariant(source[index]);
                index++;
                if (flag is not ('l' or 'o' or 't')) return FieldParse.Keep;
                var quoted = ReadQuoted(source, ref index);
                if (quoted == null) return FieldParse.Keep;
                if (flag == 'l') anchor = quoted;
                else if (flag == 'o') tooltip = quoted;
                else frame = quoted;
                continue;
            }
            if (source[index] == '"')
            {
                if (target != null) return FieldParse.Keep;
                target = ReadQuoted(source, ref index);
                if (target == null) return FieldParse.Keep;
                continue;
            }
            return FieldParse.Keep;
        }
        if (string.IsNullOrEmpty(target) && string.IsNullOrEmpty(anchor)) return FieldParse.Keep;
        try
        {
            data = string.IsNullOrEmpty(target)
                ? new HyperlinkData(HyperlinkKind.Internal, anchor!, anchor, tooltip, true, frame)
                : new HyperlinkData(Hyperlinks.ClassifyTarget(target), target, anchor, tooltip, true, frame);
            Hyperlinks.Validate(data, "x", false);
        }
        catch (InvalidDataException) { data = null; return FieldParse.Keep; }
        return FieldParse.Simple;
    }

    private static string? ReadQuoted(string source, ref int index)
    {
        while (index < source.Length && char.IsWhiteSpace(source[index])) index++;
        if (index >= source.Length || source[index] != '"') return null;
        index++;
        var buffer = new StringBuilder();
        while (index < source.Length)
        {
            if (source[index] == '"')
            {
                if (index + 1 < source.Length && source[index + 1] == '"') { buffer.Append('"'); index += 2; continue; }
                index++;
                return buffer.ToString();
            }
            buffer.Append(source[index]);
            index++;
        }
        return null;
    }

    private static string InstructionText(List<OpenXmlElement> slice, int separateAt)
    {
        var text = new StringBuilder();
        var end = separateAt < 0 ? slice.Count : separateAt;
        for (var i = 0; i < end; i++)
            foreach (var piece in slice[i].Descendants().Where(node => node.LocalName == "instrText")) text.Append(piece.InnerText);
        return text.ToString();
    }

    private static void PreserveElement(MainDocumentPart part, W.Hyperlink link, List<TextSegment> segments)
    {
        string? relationshipTarget = null;
        if (!string.IsNullOrEmpty(link.Id?.Value))
        {
            var id = link.Id!.Value!;
            var hyperlinkRelationship = part.HyperlinkRelationships.FirstOrDefault(item => item.Id == id);
            var externalRelationship = part.ExternalRelationships.FirstOrDefault(item => item.Id == id);
            var uri = hyperlinkRelationship?.Uri ?? externalRelationship?.Uri;
            if (uri == null || hyperlinkRelationship == null && externalRelationship?.IsExternal != true)
                throw new NotSupportedException("超链接关系无法保留，已拒绝打开。原文件未改动。");
            relationshipTarget = uri.OriginalString;
        }
        var text = ExtractDisplay(link);
        var data = new HyperlinkData(HyperlinkKind.Preserved, relationshipTarget ?? "", PreservedMarkup: Snapshot(new[] { link }), PreservedText: text, PreservedRelationshipTarget: relationshipTarget);
        segments.Add(StyledPreserved(link, text, data));
    }

    private static void PreserveSlice(IReadOnlyList<OpenXmlElement> slice, string? target, List<TextSegment> segments)
    {
        if (slice.Any(ReferencesEmbeddedPart) || slice.Any(ContainsDrawing))
            throw new NotSupportedException("域内含有图片、对象或内部部件引用，当前不会改写。原文件未改动。");
        var text = new StringBuilder();
        foreach (var item in slice) WalkDisplay(item, text);
        var data = new HyperlinkData(HyperlinkKind.Preserved, target ?? "", PreservedMarkup: Snapshot(slice), PreservedText: text.ToString());
        segments.Add(slice.Count == 1 ? StyledPreserved(slice[0], text.ToString(), data) : new TextSegment(text.ToString(), false, Link: data));
    }

    private static string Snapshot(IEnumerable<OpenXmlElement> elements)
    {
        var holder = new W.Paragraph();
        foreach (var element in elements) holder.Append(element.CloneNode(true));
        var markup = holder.InnerXml;
        if (markup.Length == 0 || markup.Length > 262144) throw new NotSupportedException("超链接结构过大，当前不会改写。原文件未改动。");
        return markup;
    }

    private static void WritePreserved(MainDocumentPart part, W.Paragraph paragraph, TextSegment segment)
    {
        var data = segment.Link ?? throw new InvalidDataException("超链接保留数据无效。");
        Hyperlinks.Validate(data, "x", false);
        var markup = data.PreservedMarkup ?? throw new InvalidDataException("超链接保留数据无效。");
        if (segment.Text != (data.PreservedText ?? ""))
            markup = TryPatchDisplay(markup, data.PreservedText, segment.Text) ?? throw new InvalidDataException("这份超链接含有尚未支持的结构。请撤销对显示文字的修改后再保存；目标文件未被覆盖。");
        W.Paragraph holder;
        try { holder = new W.Paragraph { InnerXml = markup }; }
        catch (XmlException ex) { throw new InvalidDataException("超链接保留数据无效。", ex); }
        if (!holder.ChildElements.Any()) throw new InvalidDataException("超链接保留数据无效。");
        // Append refuses an element that still belongs to holder. Clone, then retarget the copy.
        foreach (var child in holder.ChildElements)
        {
            var copy = child.CloneNode(true);
            if (copy is W.Hyperlink link && !string.IsNullOrEmpty(data.PreservedRelationshipTarget))
                link.Id = AddExternalHyperlink(part, data.PreservedRelationshipTarget);
            paragraph.Append(copy);
        }
    }

    private static string? TryPatchDisplay(string markup, string? original, string updated)
    {
        if (original == updated) return markup;
        if (updated.Any(character => char.IsControl(character) && character is not '\t' and not '\n' and not '\r')) return null;
        try { XmlConvert.VerifyXmlChars(updated); }
        catch (XmlException) { return null; }
        W.Paragraph holder;
        try { holder = new W.Paragraph { InnerXml = markup }; }
        catch (XmlException) { return null; }
        var texts = holder.Descendants<W.Text>().ToList();
        if (texts.Count != 1 || texts[0].Text != original) return null;
        texts[0].Text = updated;
        texts[0].Space = SpaceProcessingModeValues.Preserve;
        return string.Concat(holder.ChildElements.Select(child => child.OuterXml));
    }

    private static void ReadRun(MainDocumentPart part, W.Run run, HyperlinkData? link, List<TextSegment> segments, bool insideHyperlink)
    {
        var styleId = run.RunProperties?.RunStyle?.Val?.Value;
        if (styleId != null && !(insideHyperlink && IsHyperlinkCharacterStyle(part, styleId)))
            throw new NotSupportedException("当前不支持字符样式继承。");
        var bold = run.RunProperties?.Bold;
        var isBold = bold != null && (bold.Val == null || bold.Val.Value);
        var properties = run.RunProperties;
        var italic = properties?.Italic;
        var isItalic = italic != null && (italic.Val == null || italic.Val.Value);
        var strike = properties?.Strike;
        var isStrike = strike != null && (strike.Val == null || strike.Val.Value);
        string? textColor = null;
        if (!insideHyperlink && properties?.Color?.Val?.Value is { Length: 6 } hex &&
            hex.All(Uri.IsHexDigit) && !hex.Equals("000000", StringComparison.OrdinalIgnoreCase))
            textColor = hex.ToUpperInvariant();
        var underline = properties?.Underline;
        if (underline?.Val != null && underline.Val.Value != W.UnderlineValues.Single && underline.Val.Value != W.UnderlineValues.None)
            throw new NotSupportedException("当前只支持单下划线，不支持其他下划线样式。");
        var isUnderline = underline != null && (underline.Val == null || underline.Val.Value != W.UnderlineValues.None);
        if (!isUnderline && insideHyperlink && underline == null) isUnderline = true;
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
        void FlushText()
        {
            if (text.Length == 0) return;
            segments.Add(new TextSegment(text, isBold, isItalic, isUnderline, family, points, Link: link, Color: textColor, Strikethrough: isStrike));
            text = "";
        }
        foreach (var item in run.ChildElements)
        {
            if (item is W.RunProperties) continue;
            if (item is W.LastRenderedPageBreak) continue;
            if (item is W.Text itemText) text += itemText.Text;
            else if (item is W.TabChar) text += "\t";
            else if (item is W.Break line && (line.Type == null || line.Type.Value == W.BreakValues.TextWrapping)) text += "\n";
            else if (item is W.CarriageReturn) text += "\n";
            else if (item is W.Drawing drawing)
            {
                if (link != null) throw new NotSupportedException("超链接内的图片尚未支持，已拒绝打开。原文件未改动。");
                FlushText();
                segments.Add(new TextSegment("", false, Picture: ReadPicture(part, drawing)));
            }
            else throw new NotSupportedException("不支持该文本对象或分页符。");
        }
        FlushText();
    }

    private static bool IsHyperlinkCharacterStyle(MainDocumentPart part, string styleId)
    {
        if (styleId.Equals("Hyperlink", StringComparison.OrdinalIgnoreCase) || styleId.Equals("FollowedHyperlink", StringComparison.OrdinalIgnoreCase))
            return true;
        var style = part.StyleDefinitionsPart?.Styles?.Elements<W.Style>().FirstOrDefault(item => item.StyleId?.Value == styleId);
        if (style?.Type != null && style.Type.Value != W.StyleValues.Character) return false;
        var name = style?.StyleName?.Val?.Value;
        return name != null && (name.Equals("Hyperlink", StringComparison.OrdinalIgnoreCase) || name.Equals("FollowedHyperlink", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPlainRun(W.Run run) =>
        run.ChildElements.All(item => item is W.RunProperties or W.Text or W.TabChar or W.CarriageReturn or W.LastRenderedPageBreak ||
            item is W.Break line && (line.Type == null || line.Type.Value == W.BreakValues.TextWrapping));

    private static bool ReferencesEmbeddedPart(OpenXmlElement element) =>
        element.Descendants().Any(node => node.GetAttributes().Any(attribute => attribute.NamespaceUri == RelationshipNamespace));

    private static bool ContainsDrawing(OpenXmlElement element) =>
        element.Descendants().Any(node => node.LocalName is "drawing" or "pict" or "object");

    private static bool HasRevision(OpenXmlElement element) =>
        element.Descendants().Any(node => node.LocalName is "ins" or "del" or "delInstrText" or "moveFrom" or "moveTo");

    private static TextSegment StyledPreserved(OpenXmlElement element, string text, HyperlinkData data)
    {
        var properties = element.Descendants<W.Run>().Select(run => run.RunProperties).FirstOrDefault(item => item != null);
        if (properties == null) return new TextSegment(text, false, Link: data);
        var bold = properties.Bold;
        var italic = properties.Italic;
        var underline = properties.Underline;
        var fonts = properties.RunFonts;
        var family = fonts?.EastAsia?.Value ?? fonts?.Ascii?.Value ?? fonts?.HighAnsi?.Value ?? "Microsoft YaHei";
        if (string.IsNullOrWhiteSpace(family)) family = "Microsoft YaHei";
        var points = 13.5;
        var size = properties.FontSize?.Val?.Value;
        if (size != null && int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out var halfPoints) && halfPoints is >= 2 and <= 800)
            points = halfPoints / 2.0;
        return new TextSegment(text, bold != null && (bold.Val == null || bold.Val.Value),
            italic != null && (italic.Val == null || italic.Val.Value),
            underline == null || underline.Val == null || underline.Val.Value != W.UnderlineValues.None,
            family, points, Link: data);
    }

    private static string ExtractDisplay(OpenXmlElement element)
    {
        var text = new StringBuilder();
        WalkDisplay(element, text);
        return text.ToString();
    }

    private static void WalkDisplay(OpenXmlElement element, StringBuilder text)
    {
        foreach (var child in element.ChildElements)
        {
            switch (child)
            {
                case W.Text item: text.Append(item.Text); break;
                case W.TabChar: text.Append('\t'); break;
                case W.Break or W.CarriageReturn: text.Append('\n'); break;
                case W.RunProperties or W.FieldChar: break;
                default:
                    if (child.LocalName is "instrText" or "delInstrText") break;
                    WalkDisplay(child, text);
                    break;
            }
        }
    }

    private static bool History(OnOffValue? value)
    {
        if (value == null) return false;
        var text = value.InnerText;
        return string.IsNullOrEmpty(text) || text is not ("0" or "false" or "off" or "False" or "FALSE");
    }

    private static string? EmptyToNull(string? text) => string.IsNullOrEmpty(text) ? null : text;
}
