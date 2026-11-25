using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace IndependentOffice.Writer;

public static partial class DocxStore
{
    private static readonly HashSet<string> StoryParagraphProperties = new(StringComparer.Ordinal) { "pStyle", "spacing", "ind", "jc", "rPr" };
    private static readonly HashSet<string> StoryMarkProperties = new(StringComparer.Ordinal) { "rFonts", "b", "bCs", "i", "iCs", "sz", "szCs", "u", "color", "lang", "kern" };

    private static SectionChrome? ReadChrome(WordprocessingDocument package, W.Body body)
    {
        var main = package.MainDocumentPart ?? throw new InvalidDataException("DOCX 缺少正文。");
        var section = body.Elements<W.SectionProperties>().SingleOrDefault();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        StoryContent? header = null;
        StoryContent? footer = null;
        var extras = new List<PreservedStory>();
        if (section != null)
        {
            foreach (var reference in section.Elements<W.HeaderReference>())
                Place(main, reference.Id?.Value, reference.Type?.Value ?? W.HeaderFooterValues.Default, true, ref header, ref footer, extras, seen);
            foreach (var reference in section.Elements<W.FooterReference>())
                Place(main, reference.Id?.Value, reference.Type?.Value ?? W.HeaderFooterValues.Default, false, ref header, ref footer, extras, seen);
        }
        foreach (var part in main.HeaderParts)
            if (seen.Add(main.GetIdOfPart(part))) extras.Add(Capture(part, true, "unused"));
        foreach (var part in main.FooterParts)
            if (seen.Add(main.GetIdOfPart(part))) extras.Add(Capture(part, false, "unused"));
        if (header == null && footer == null && extras.Count == 0) return null;
        var margins = section?.GetFirstChild<W.PageMargin>();
        var oddEven = main.DocumentSettingsPart?.Settings?.Elements<W.EvenAndOddHeaders>().Any(item => item.Val == null || item.Val.Value) == true;
        var title = section?.Elements<W.TitlePage>().Any(item => item.Val == null || item.Val.Value) == true;
        return new SectionChrome
        {
            Header = header,
            Footer = footer,
            Extras = extras,
            HeaderDistanceTwips = Distance(margins, "header"),
            FooterDistanceTwips = Distance(margins, "footer"),
            DifferentFirstPage = title,
            OddAndEven = oddEven
        };
    }

    private static void Place(MainDocumentPart main, string? id, W.HeaderFooterValues type, bool header,
        ref StoryContent? defaultHeader, ref StoryContent? defaultFooter, List<PreservedStory> extras, HashSet<string> seen)
    {
        if (string.IsNullOrEmpty(id)) throw new InvalidDataException("页眉页脚引用无效。");
        OpenXmlPart part;
        try { part = main.GetPartById(id); }
        catch (ArgumentException ex) { throw new InvalidDataException("页眉页脚部件丢失。", ex); }
        if (header && part is not HeaderPart || !header && part is not FooterPart)
            throw new InvalidDataException("页眉页脚引用指向了错误的部件。");
        if (!seen.Add(id)) throw new NotSupportedException("同一节重复引用了页眉或页脚，已拒绝打开。原文件未改动。");
        var slot = type == W.HeaderFooterValues.First ? "first" : type == W.HeaderFooterValues.Even ? "even" : "default";
        var story = ReadStory(main, part, header, slot);
        if (slot == "default")
        {
            if (header)
            {
                if (defaultHeader != null) throw new NotSupportedException("默认页眉重复，已拒绝打开。原文件未改动。");
                defaultHeader = story;
            }
            else
            {
                if (defaultFooter != null) throw new NotSupportedException("默认页脚重复，已拒绝打开。原文件未改动。");
                defaultFooter = story;
            }
            return;
        }
        extras.Add(story.Preserved ?? Capture(part, header, slot));
    }

    private static StoryContent ReadStory(MainDocumentPart main, OpenXmlPart part, bool header, string slot)
    {
        try
        {
            if (slot != "default") throw new NotSupportedException("首页或奇偶页的页眉页脚在本轮原样保留。");
            var root = part.RootElement ?? throw new InvalidDataException("页眉页脚为空。");
            var paragraphs = ReadEditableStory(main, root);
            return new StoryContent { Paragraphs = paragraphs };
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
        {
            var preserved = Capture(part, header, slot);
            return new StoryContent { Paragraphs = preserved.Preview, Preserved = preserved };
        }
    }

    private static List<TextParagraph> ReadEditableStory(MainDocumentPart main, OpenXmlElement root)
    {
        if (root.LocalName is not ("hdr" or "ftr")) throw new NotSupportedException("页眉页脚根元素无法编辑。");
        var paragraphs = new List<TextParagraph>();
        var length = 0;
        foreach (var child in root.ChildElements)
        {
            if (child is W.BookmarkStart or W.BookmarkEnd or W.ProofError) continue;
            if (child is not W.Paragraph paragraph) throw new NotSupportedException("页眉页脚含有表格、内容控件或其他尚未支持的结构。");
            if (HasRevision(paragraph) || ContainsDrawing(paragraph)) throw new NotSupportedException("页眉页脚含有图片、对象或修订。");
            var read = ReadStoryParagraph(main, paragraph);
            length += read.Segments.Sum(segment => segment.Text.Length);
            paragraphs.Add(read);
            if (paragraphs.Count > 30 || length > 8000) throw new NotSupportedException("页眉页脚过长，本轮改为原样保留。");
        }
        if (paragraphs.Count == 0) paragraphs.Add(new TextParagraph(ParagraphAlignment.Left, new()));
        return paragraphs;
    }

    private static TextParagraph ReadStoryParagraph(MainDocumentPart main, W.Paragraph paragraph)
    {
        var properties = paragraph.ParagraphProperties;
        if (properties != null)
        {
            foreach (var child in properties.ChildElements)
            {
                if (!StoryParagraphProperties.Contains(child.LocalName)) throw new NotSupportedException("页眉页脚含有尚未支持的段落属性。");
                if (child is W.ParagraphMarkRunProperties mark && mark.ChildElements.Any(item => !StoryMarkProperties.Contains(item.LocalName)))
                    throw new NotSupportedException("页眉页脚含有尚未支持的段落标记格式。");
            }
        }
        var spacing = properties?.SpacingBetweenLines;
        var indent = properties?.Indentation;
        if (spacing?.BeforeLines != null || spacing?.AfterLines != null || spacing?.BeforeAutoSpacing?.Value == true || spacing?.AfterAutoSpacing?.Value == true ||
            indent?.LeftChars != null || indent?.RightChars != null || indent?.FirstLineChars != null || indent?.HangingChars != null ||
            indent?.Start != null || indent?.End != null)
            throw new NotSupportedException("页眉页脚使用了尚未支持的间距或缩进。");
        static double ReadTwips(StringValue? text)
        {
            if (text?.Value == null) return 0;
            if (!int.TryParse(text.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException("页眉页脚的段落数值无效。");
            return value / 20.0;
        }
        double lineHeight = 0;
        var rule = spacing?.LineRule?.Value;
        if (rule == W.LineSpacingRuleValues.Exact)
        {
            lineHeight = ReadTwips(spacing?.Line);
            if (lineHeight < 1) throw new InvalidDataException("页眉页脚的固定行距无效。");
        }
        else if (rule == W.LineSpacingRuleValues.AtLeast || (spacing?.Line != null && spacing.Line.Value != "240"))
            throw new NotSupportedException("页眉页脚使用了尚未支持的行距。");
        if (indent?.FirstLine != null && indent.Hanging != null) throw new NotSupportedException("页眉页脚同时指定了首行和悬挂缩进。");
        var styleId = properties?.ParagraphStyleId?.Val?.Value;
        var alignment = AlignmentOf(properties?.Justification?.Val?.Value ?? StyleJustification(main, styleId));
        var segments = new List<TextSegment>();
        ReadStoryChildren(main, paragraph, styleId, segments);
        var result = new TextParagraph(alignment, segments, ReadTwips(spacing?.Before), ReadTwips(spacing?.After),
            ReadTwips(indent?.Left), ReadTwips(indent?.Right),
            indent?.Hanging != null ? -ReadTwips(indent.Hanging) : ReadTwips(indent?.FirstLine), lineHeight);
        ParagraphLayout.Validate(result);
        return result;
    }

    private static void ReadStoryChildren(MainDocumentPart main, W.Paragraph paragraph, string? styleId, List<TextSegment> segments)
    {
        var nodes = paragraph.ChildElements.ToList();
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node is W.ParagraphProperties or W.BookmarkStart or W.BookmarkEnd or W.ProofError) continue;
            if (node is W.Hyperlink) throw new NotSupportedException("页眉页脚中的超链接将整段保留。");
            if (node is W.SimpleField simple)
            {
                ReadStorySimpleField(main, simple, styleId, segments);
                continue;
            }
            if (node is W.Run fieldRun && fieldRun.Descendants<W.FieldChar>().Any())
            {
                i += ReadStoryComplexField(main, nodes, i, styleId, segments) - 1;
                continue;
            }
            if (node is not W.Run run) throw new NotSupportedException("页眉页脚含有尚未支持的结构。");
            ReadStoryRun(main, run, styleId, null, segments);
        }
    }

    private static void ReadStorySimpleField(MainDocumentPart main, W.SimpleField field, string? styleId, List<TextSegment> segments)
    {
        if (field.Descendants<W.FieldChar>().Any() || HasRevision(field) || ContainsDrawing(field) || ReferencesEmbeddedPart(field))
            throw new NotSupportedException("页眉页脚中的域将整段保留。");
        if (!TryStoryField(field.Instruction?.Value ?? "", out var storyField)) throw new NotSupportedException("页眉页脚含有除页码以外的域。");
        var before = segments.Count;
        foreach (var child in field.ChildElements)
        {
            if (child is W.BookmarkStart or W.BookmarkEnd or W.ProofError) continue;
            if (child is not W.Run run) throw new NotSupportedException("页眉页脚中的域将整段保留。");
            ReadStoryRun(main, run, styleId, storyField, segments);
        }
        if (segments.Count == before) segments.Add(new TextSegment("", false, Field: storyField));
    }

    private static int ReadStoryComplexField(MainDocumentPart main, IReadOnlyList<OpenXmlElement> nodes, int start, string? styleId, List<TextSegment> segments)
    {
        var depth = 0;
        var separateAt = -1;
        var slice = new List<OpenXmlElement>();
        for (var i = start; i < nodes.Count; i++)
        {
            var node = nodes[i];
            if (node is not W.Run && node is not W.BookmarkStart && node is not W.BookmarkEnd && node is not W.ProofError)
                throw new NotSupportedException("页眉页脚中的域跨过了尚未支持的对象。");
            slice.Add(node);
            if (node is not W.Run run) continue;
            foreach (var mark in run.Elements<W.FieldChar>())
            {
                var type = mark.FieldCharType?.Value;
                if (type == W.FieldCharValues.Begin) { depth++; if (depth > 1) throw new NotSupportedException("页眉页脚含有嵌套域。"); }
                else if (type == W.FieldCharValues.Separate && depth == 1 && separateAt < 0) separateAt = slice.Count - 1;
                else if (type == W.FieldCharValues.End)
                {
                    depth--;
                    if (depth == 0)
                    {
                        FinishStoryField(main, slice, separateAt, styleId, segments);
                        return slice.Count;
                    }
                    if (depth < 0) throw new NotSupportedException("页眉页脚中的域不完整。");
                }
            }
        }
        throw new NotSupportedException("页眉页脚中的域不完整。");
    }

    private static void FinishStoryField(MainDocumentPart main, List<OpenXmlElement> slice, int separateAt, string? styleId, List<TextSegment> segments)
    {
        if (separateAt < 0 || slice.Any(ReferencesEmbeddedPart) || slice.Any(ContainsDrawing) || slice.Any(HasRevision))
            throw new NotSupportedException("页眉页脚中的域将整段保留。");
        if (!TryStoryField(InstructionText(slice, separateAt), out var field)) throw new NotSupportedException("页眉页脚含有除页码以外的域。");
        var result = slice.Skip(separateAt + 1).Take(Math.Max(0, slice.Count - separateAt - 2)).ToList();
        if (result.Any(item => item is not W.Run and not W.BookmarkStart and not W.BookmarkEnd and not W.ProofError))
            throw new NotSupportedException("页眉页脚中的页码结果不是普通文字。");
        var before = segments.Count;
        foreach (var run in result.OfType<W.Run>()) ReadStoryRun(main, run, styleId, field, segments);
        if (segments.Count == before) segments.Add(new TextSegment("", false, Field: field));
    }

    private static void ReadStoryRun(MainDocumentPart main, W.Run run, string? styleId, StoryField? field, List<TextSegment> segments)
    {
        if (run.RunProperties?.ChildElements.Any(item => !StoryMarkProperties.Contains(item.LocalName) || item.LocalName == "rStyle") == true)
            throw new NotSupportedException("页眉页脚含有尚未支持的字符格式。");
        if (run.Descendants<W.Drawing>().Any() || run.Descendants().Any(node => node.LocalName is "pict" or "object"))
            throw new NotSupportedException("页眉页脚中的图片将整段保留。");
        var before = segments.Count;
        ReadRun(main, run, null, segments, false);
        var (family, size) = StoryFont(main, styleId);
        var explicitFont = run.RunProperties?.RunFonts?.EastAsia?.Value != null || run.RunProperties?.RunFonts?.Ascii?.Value != null || run.RunProperties?.RunFonts?.HighAnsi?.Value != null;
        var explicitSize = run.RunProperties?.FontSize?.Val?.Value != null;
        for (var i = before; i < segments.Count; i++)
        {
            var segment = segments[i];
            if (field != null) segment = segment with { Field = field };
            if (!explicitFont && family != null) segment = segment with { FontFamily = family };
            if (!explicitSize && size != null) segment = segment with { FontSizePoints = size.Value };
            segments[i] = segment;
        }
    }

    private static bool TryStoryField(string instruction, out StoryField field)
    {
        field = new StoryField(StoryFieldKind.Page, "");
        if (instruction.Length is < 1 or > 180) return false;
        if (instruction.Any(character => char.IsControl(character) && character != '\t')) return false;
        var name = instruction.Trim().Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (name == null || name.StartsWith('\\')) return false;
        if (name.Equals("PAGE", StringComparison.OrdinalIgnoreCase)) field = new StoryField(StoryFieldKind.Page, instruction);
        else if (name.Equals("NUMPAGES", StringComparison.OrdinalIgnoreCase)) field = new StoryField(StoryFieldKind.NumPages, instruction);
        else return false;
        return true;
    }

    private static ParagraphAlignment AlignmentOf(W.JustificationValues? value)
    {
        if (value == null || value == W.JustificationValues.Left || value == W.JustificationValues.Start) return ParagraphAlignment.Left;
        if (value == W.JustificationValues.Center) return ParagraphAlignment.Center;
        if (value == W.JustificationValues.Right || value == W.JustificationValues.End) return ParagraphAlignment.Right;
        if (value == W.JustificationValues.Both) return ParagraphAlignment.Justify;
        throw new NotSupportedException("页眉页脚使用了尚未支持的对齐方式。");
    }

    private static W.JustificationValues? StyleJustification(MainDocumentPart main, string? styleId)
    {
        foreach (var style in StyleChain(main, styleId))
            if (style.StyleParagraphProperties?.Justification?.Val != null) return style.StyleParagraphProperties.Justification.Val.Value;
        return null;
    }

    private static (string? Family, double? Size) StoryFont(MainDocumentPart main, string? styleId)
    {
        string? family = null;
        double? size = null;
        foreach (var style in StyleChain(main, styleId))
        {
            var fonts = style.StyleRunProperties?.RunFonts;
            family ??= fonts?.EastAsia?.Value ?? fonts?.Ascii?.Value ?? fonts?.HighAnsi?.Value;
            size ??= HalfPoints(style.StyleRunProperties?.FontSize?.Val?.Value);
            if (family != null && size != null) break;
        }
        var defaults = main.StyleDefinitionsPart?.Styles?.DocDefaults;
        var fallbackFonts = defaults?.Descendants<W.RunFonts>().FirstOrDefault();
        family ??= fallbackFonts?.EastAsia?.Value ?? fallbackFonts?.Ascii?.Value ?? fallbackFonts?.HighAnsi?.Value;
        size ??= HalfPoints(defaults?.Descendants<W.FontSize>().FirstOrDefault()?.Val?.Value);
        return (string.IsNullOrWhiteSpace(family) ? null : family, size);
    }

    private static IEnumerable<W.Style> StyleChain(MainDocumentPart main, string? styleId)
    {
        var styles = main.StyleDefinitionsPart?.Styles;
        var guard = new HashSet<string>(StringComparer.Ordinal);
        while (!string.IsNullOrEmpty(styleId) && guard.Add(styleId))
        {
            var style = styles?.Elements<W.Style>().FirstOrDefault(item => item.StyleId?.Value == styleId);
            if (style == null) yield break;
            yield return style;
            styleId = style.BasedOn?.Val?.Value;
        }
    }

    private static double? HalfPoints(string? value)
    {
        if (value == null || !int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var half) || half is < 2 or > 800) return null;
        return half / 2.0;
    }

    private static int Distance(OpenXmlElement? margins, string name)
    {
        if (margins == null) return 0;
        var text = margins.GetAttribute(name, "http://schemas.openxmlformats.org/wordprocessingml/2006/main").Value;
        if (string.IsNullOrEmpty(text)) return 0;
        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value is < 0 or > 31680)
            throw new InvalidDataException("页眉或页脚距离无效。");
        return value;
    }

    private static PreservedStory Capture(OpenXmlPart part, bool header, string slot)
    {
        var root = part.RootElement ?? throw new InvalidDataException("页眉页脚为空。");
        var markup = root.OuterXml;
        if (markup.Length == 0 || markup.Length > 1_000_000)
            throw new NotSupportedException("页眉页脚结构过大，已拒绝打开。原文件未改动。");
        var relations = new List<StoryRelation>();
        foreach (var rel in part.HyperlinkRelationships)
            relations.Add(new StoryRelation(rel.Id, rel.RelationshipType, rel.Uri.OriginalString));
        foreach (var rel in part.ExternalRelationships)
            relations.Add(new StoryRelation(rel.Id, rel.RelationshipType, rel.Uri.OriginalString));
        var blobs = new List<StoryBlob>();
        foreach (var pair in part.Parts)
        {
            var child = pair.OpenXmlPart;
            if (child.Parts.Any() || child.ExternalRelationships.Any() || child.HyperlinkRelationships.Any())
                throw new NotSupportedException("页眉页脚包含尚未支持的嵌套部件，已拒绝打开。原文件未改动。");
            using var stream = child.GetStream(FileMode.Open, FileAccess.Read);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            if (memory.Length > 4_000_000)
                throw new NotSupportedException("页眉页脚包含过大的部件，已拒绝打开。原文件未改动。");
            blobs.Add(new StoryBlob(pair.RelationshipId, child.ContentType, child.RelationshipType, Convert.ToBase64String(memory.ToArray())));
        }
        return new PreservedStory
        {
            Header = header,
            Slot = slot,
            Markup = markup,
            Relations = relations,
            Blobs = blobs,
            Preview = Preview(root)
        };
    }

    private static List<TextParagraph> Preview(OpenXmlElement root)
    {
        var paragraphs = new List<TextParagraph>();
        foreach (var paragraph in root.Descendants<W.Paragraph>())
        {
            paragraphs.Add(new TextParagraph(ParagraphAlignment.Left, PreviewSegments(paragraph)));
            if (paragraphs.Count >= 40) break;
        }
        if (paragraphs.Count == 0) paragraphs.Add(new TextParagraph(ParagraphAlignment.Left, new() { new("（页眉页脚已保留）", false) }));
        return paragraphs;
    }

    private static List<TextSegment> PreviewSegments(W.Paragraph paragraph)
    {
        var segments = new List<TextSegment>();
        var instruction = new StringBuilder();
        var collecting = false;
        var inResult = false;
        StoryField? field = null;
        foreach (var child in paragraph.ChildElements)
        {
            if (child is W.Hyperlink link)
            {
                var linkText = string.Concat(link.Descendants<W.Text>().Select(item => item.Text));
                if (linkText.Length > 0) segments.Add(new TextSegment(linkText.Length > 2000 ? linkText[..2000] : linkText, false));
                continue;
            }
            if (child is W.SimpleField simple)
            {
                var text = string.Concat(simple.Descendants<W.Text>().Select(item => item.Text));
                if (TryStoryField(simple.Instruction?.Value ?? "", out var simpleField)) segments.Add(new TextSegment(text, false, Field: simpleField));
                else if (text.Length > 0) segments.Add(new TextSegment(text, false));
                continue;
            }
            if (child is not W.Run run) continue;
            var mark = run.Elements<W.FieldChar>().FirstOrDefault()?.FieldCharType?.Value;
            if (mark == W.FieldCharValues.Begin) { collecting = true; inResult = false; field = null; instruction.Clear(); continue; }
            if (mark == W.FieldCharValues.Separate)
            {
                field = TryStoryField(instruction.ToString(), out var parsed) ? parsed : null;
                inResult = true;
                continue;
            }
            if (mark == W.FieldCharValues.End) { collecting = false; inResult = false; field = null; continue; }
            if (collecting && !inResult)
            {
                foreach (var piece in run.Descendants().Where(node => node.LocalName == "instrText")) instruction.Append(piece.InnerText);
                continue;
            }
            var text = string.Concat(run.Elements<W.Text>().Select(item => item.Text));
            if (run.Elements<W.TabChar>().Any()) text += "\t";
            if (text.Length == 0 && !(inResult && field != null)) continue;
            if (text.Length > 2000) text = text[..2000];
            segments.Add(new TextSegment(text, false, Field: inResult ? field : null));
        }
        return segments;
    }

    private static void ValidateChrome(SectionChrome chrome)
    {
        if (chrome.HeaderDistanceTwips is < 0 or > 31680 || chrome.FooterDistanceTwips is < 0 or > 31680)
            throw new InvalidDataException("页眉或页脚距离无效。");
        ValidateStory(chrome.Header, true);
        ValidateStory(chrome.Footer, false);
        var slots = new HashSet<string>(StringComparer.Ordinal);
        foreach (var extra in chrome.Extras)
        {
            if (extra.Slot == "default") throw new InvalidDataException("保留的页眉页脚位置无效。");
            if (!slots.Add(extra.Header + ":" + extra.Slot)) throw new InvalidDataException("保留的页眉页脚位置重复。");
            if (string.IsNullOrWhiteSpace(extra.Markup)) throw new InvalidDataException("保留的页眉页脚为空。");
        }
    }

    private static void ValidateStory(StoryContent? story, bool header)
    {
        if (story == null) return;
        if (story.Preserved != null)
        {
            if (story.Preserved.Header != header || story.Preserved.Slot != "default" || string.IsNullOrWhiteSpace(story.Preserved.Markup))
                throw new InvalidDataException("保留的页眉页脚无效。");
            return;
        }
        if (story.Paragraphs.Count is < 1 or > 30) throw new InvalidDataException("页眉或页脚段落数量无效。");
        var length = 0;
        foreach (var paragraph in story.Paragraphs)
        {
            if (paragraph.ListKind != ListKind.None || paragraph.PageBreakBefore)
                throw new InvalidDataException("页眉和页脚暂不支持列表或段前分页。");
            ParagraphLayout.Validate(paragraph);
            foreach (var segment in paragraph.Segments)
            {
            if (segment.Picture != null || segment.Equation != null || segment.Link != null)
                throw new InvalidDataException("页眉和页脚暂不支持图片、公式或超链接。");
            if (segment.Field != null && (!TryStoryField(segment.Field.Instruction, out var parsed) || parsed.Kind != segment.Field.Kind))
                throw new InvalidDataException("页眉页脚中的页码域无效。");
            length += segment.Text.Length;
            }
        }
        if (length > 8000) throw new InvalidDataException("页眉或页脚文字过长。");
    }

    private static void AppendStories(MainDocumentPart part, W.SectionProperties section, SectionChrome chrome)
    {
        ValidateChrome(chrome);
        WriteSlot(part, section, chrome.Header, true, "default");
        WriteSlot(part, section, chrome.Footer, false, "default");
        foreach (var extra in chrome.Extras.OrderBy(item => item.Header ? 0 : 1).ThenBy(item => SlotOrder(item.Slot)))
        {
            var id = WritePreserved(part, extra);
            if (extra.Slot == "unused") continue;
            AppendReference(section, extra.Header, extra.Slot, id);
        }
        if (chrome.OddAndEven) EnsureEvenAndOdd(part);
    }

    private static int SlotOrder(string slot) => slot switch { "even" => 0, "default" => 1, "first" => 2, _ => 3 };

    private static void WriteSlot(MainDocumentPart part, W.SectionProperties section, StoryContent? story, bool header, string slot)
    {
        if (story == null) return;
        var id = story.Preserved != null ? WritePreserved(part, story.Preserved) : WriteEditable(part, story.Paragraphs, header);
        AppendReference(section, header, slot, id);
    }

    private static void AppendReference(W.SectionProperties section, bool header, string slot, string id)
    {
        var type = slot switch
        {
            "first" => W.HeaderFooterValues.First,
            "even" => W.HeaderFooterValues.Even,
            _ => W.HeaderFooterValues.Default
        };
        if (header) section.Append(new W.HeaderReference { Type = type, Id = id });
        else section.Append(new W.FooterReference { Type = type, Id = id });
    }

    private static string WriteEditable(MainDocumentPart part, List<TextParagraph> paragraphs, bool header)
    {
        var storyPart = header ? (OpenXmlPart)part.AddNewPart<HeaderPart>() : part.AddNewPart<FooterPart>();
        EnsureStoryStyle(part, header ? "Header" : "Footer", header ? "header" : "footer");
        var root = header ? (OpenXmlCompositeElement)new W.Header() : new W.Footer();
        foreach (var paragraph in paragraphs) root.Append(WriteStoryParagraph(paragraph, header));
        if (!root.ChildElements.Any()) root.Append(WriteStoryParagraph(new TextParagraph(ParagraphAlignment.Left, new()), header));
        if (storyPart is HeaderPart headerPart) { headerPart.Header = (W.Header)root; headerPart.Header.Save(); }
        else { var footerPart = (FooterPart)storyPart; footerPart.Footer = (W.Footer)root; footerPart.Footer.Save(); }
        return part.GetIdOfPart(storyPart);
    }

    private static W.Paragraph WriteStoryParagraph(TextParagraph paragraph, bool header)
    {
        ParagraphLayout.Validate(paragraph);
        string Twips(double points) => Math.Round(points * 20).ToString(CultureInfo.InvariantCulture);
        var properties = new W.ParagraphProperties(
            new W.ParagraphStyleId { Val = header ? "Header" : "Footer" },
            new W.SpacingBetweenLines
            {
                Before = Twips(paragraph.SpaceBefore),
                After = Twips(paragraph.SpaceAfter),
                Line = paragraph.ExactLineHeight == 0 ? "240" : Twips(paragraph.ExactLineHeight),
                LineRule = paragraph.ExactLineHeight == 0 ? W.LineSpacingRuleValues.Auto : W.LineSpacingRuleValues.Exact
            },
            new W.Indentation
            {
                Left = Twips(paragraph.LeftIndent),
                Right = Twips(paragraph.RightIndent),
                FirstLine = paragraph.FirstLineIndent < 0 ? null : Twips(paragraph.FirstLineIndent),
                Hanging = paragraph.FirstLineIndent < 0 ? Twips(-paragraph.FirstLineIndent) : null
            },
            new W.Justification
            {
                Val = paragraph.Alignment switch
                {
                    ParagraphAlignment.Center => W.JustificationValues.Center,
                    ParagraphAlignment.Right => W.JustificationValues.Right,
                    ParagraphAlignment.Justify => W.JustificationValues.Both,
                    _ => W.JustificationValues.Left
                }
            });
        var result = new W.Paragraph(properties);
        var index = 0;
        while (index < paragraph.Segments.Count)
        {
            var segment = paragraph.Segments[index];
            if (segment.Picture != null || segment.Equation != null || segment.Link != null)
                throw new InvalidDataException("页眉和页脚暂不支持图片、公式或超链接。");
            if (segment.Field == null)
            {
                result.Append(WriteTextRun(segment, false));
                index++;
                continue;
            }
            var field = segment.Field;
            if (!TryStoryField(field.Instruction, out var parsed) || parsed.Kind != field.Kind)
                throw new InvalidDataException("页眉页脚中的页码域无效。");
            var results = new List<TextSegment>();
            while (index < paragraph.Segments.Count && paragraph.Segments[index].Field == field &&
                   paragraph.Segments[index].Picture == null && paragraph.Segments[index].Equation == null && paragraph.Segments[index].Link == null)
                results.Add(paragraph.Segments[index++]);
            result.Append(new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin }));
            result.Append(new W.Run(new W.FieldCode(field.Instruction) { Space = SpaceProcessingModeValues.Preserve }));
            result.Append(new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate }));
            if (results.Count == 0 || results.All(item => item.Text.Length == 0)) result.Append(WriteTextRun(results.FirstOrDefault() ?? new TextSegment("", false), false));
            else foreach (var item in results) result.Append(WriteTextRun(item, false));
            result.Append(new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.End }));
        }
        return result;
    }

    private static void EnsureStoryStyle(MainDocumentPart part, string id, string name)
    {
        var stylesPart = part.StyleDefinitionsPart ?? part.AddNewPart<StyleDefinitionsPart>();
        stylesPart.Styles ??= new W.Styles();
        if (stylesPart.Styles.Elements<W.Style>().Any(style => style.StyleId?.Value == id)) return;
        stylesPart.Styles.Append(new W.Style(new W.StyleName { Val = name }, new W.UIPriority { Val = 99 }, new W.UnhideWhenUsed())
        { Type = W.StyleValues.Paragraph, StyleId = id });
        stylesPart.Styles.Save();
    }

    private static string WritePreserved(MainDocumentPart main, PreservedStory story)
    {
        if (string.IsNullOrWhiteSpace(story.Markup) || story.Markup.Length > 1_000_000)
            throw new InvalidDataException("保留的页眉页脚无效。");
        XElement root;
        try { root = XElement.Parse(story.Markup, LoadOptions.PreserveWhitespace); }
        catch (System.Xml.XmlException ex) { throw new InvalidDataException("保留的页眉页脚无效。", ex); }
        if (root.Name.LocalName != (story.Header ? "hdr" : "ftr")) throw new InvalidDataException("保留的页眉页脚无效。");
        var storyPart = story.Header ? (OpenXmlPart)main.AddNewPart<HeaderPart>() : main.AddNewPart<FooterPart>();
        using (var stream = new MemoryStream())
        {
            using (var writer = System.Xml.XmlWriter.Create(stream, new System.Xml.XmlWriterSettings { OmitXmlDeclaration = false, Encoding = new UTF8Encoding(false) }))
                root.Save(writer);
            stream.Position = 0;
            storyPart.FeedData(stream);
        }
        foreach (var blob in story.Blobs)
        {
            byte[] bytes;
            try { bytes = Convert.FromBase64String(blob.Base64); }
            catch (FormatException ex) { throw new InvalidDataException("保留的页眉页脚部件无效。", ex); }
            if (bytes.Length > 4_000_000) throw new InvalidDataException("保留的页眉页脚部件过大。");
            var child = storyPart.AddExtendedPart(blob.RelationshipType, blob.ContentType, Extension(blob.ContentType), blob.Id);
            using var output = child.GetStream(FileMode.Create, FileAccess.Write);
            output.Write(bytes, 0, bytes.Length);
        }
        foreach (var relation in story.Relations)
        {
            if (string.IsNullOrWhiteSpace(relation.Target) || !Uri.TryCreate(relation.Target, UriKind.RelativeOrAbsolute, out var uri))
                throw new InvalidDataException("保留的页眉页脚关系无效。");
            if (relation.Type.Contains("/hyperlink", StringComparison.Ordinal)) storyPart.AddHyperlinkRelationship(uri, true, relation.Id);
            else storyPart.AddExternalRelationship(relation.Type, uri, relation.Id);
        }
        return main.GetIdOfPart(storyPart);
    }

    private static string Extension(string contentType) => contentType switch
    {
        "image/png" => ".png",
        "image/jpeg" => ".jpg",
        "image/gif" => ".gif",
        "image/bmp" => ".bmp",
        "image/tiff" => ".tif",
        _ => ".bin"
    };

    private static void EnsureEvenAndOdd(MainDocumentPart part)
    {
        var settingsPart = part.DocumentSettingsPart ?? part.AddNewPart<DocumentSettingsPart>();
        settingsPart.Settings ??= new W.Settings();
        if (settingsPart.Settings.Elements<W.EvenAndOddHeaders>().Any(item => item.Val == null || item.Val.Value)) return;
        settingsPart.Settings.Append(new W.EvenAndOddHeaders());
        settingsPart.Settings.Save();
    }
}
