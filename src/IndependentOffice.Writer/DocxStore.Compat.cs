using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace IndependentOffice.Writer;

// Lossy "compatibility mode" import for real Word/WPS files. The strict Load() rejects anything it cannot
// round-trip; this path rewrites an in-memory copy down to the supported subset (styles & theme fonts -> direct formatting,
// sections -> one paper, lists/textboxes/fields/revisions/floating objects normalized) and then reuses the strict readers.
// Nothing is written back to the source file. shortcut: multi-level lists flatten to 1-level indented lists and text boxes extract as body paragraphs; upgrade with the model.
public static partial class DocxStore
{
    private sealed class CompatP
    {
        public W.JustificationValues? Jc; public string? Before, After, Line, Left, Right, FirstLine, Hanging;
        public int? BeforeLines, AfterLines, LeftChars, RightChars, FirstLineChars, HangingChars;
        public W.LineSpacingRuleValues? Rule; public W.NumberingProperties? Num;
    }
    private sealed class CompatR
    {
        public bool? B, I, U, Strike; public string? Sz, Ascii, East, HAnsi, Color;
        public CompatR Copy() => (CompatR)MemberwiseClone();
    }
    private readonly record struct ThemeFonts(string? MajorEa, string? MinorEa, string? MajorLatin, string? MinorLatin);
    private sealed class CompatStats { public int Paragraphs, Tables, Drawings, TextBoxes, Notes; public bool Sections, Fields; }

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static ThemeFonts ReadThemeFonts(MainDocumentPart main)
    {
        var scheme = main.ThemePart?.Theme?.ThemeElements?.FontScheme;
        if (scheme == null) return default;
        static string? PickEa(A.FontCollectionType? fc)
        {
            var ea = fc?.EastAsianFont?.Typeface?.Value;
            if (!string.IsNullOrWhiteSpace(ea)) return ea;
            var hans = fc?.Elements<A.SupplementalFont>().FirstOrDefault(f => string.Equals(f.Script?.Value, "Hans", StringComparison.OrdinalIgnoreCase))?.Typeface?.Value;
            return string.IsNullOrWhiteSpace(hans) ? null : hans;
        }
        static string? PickLatin(A.FontCollectionType? fc) => string.IsNullOrWhiteSpace(fc?.LatinFont?.Typeface?.Value) ? null : fc!.LatinFont!.Typeface!.Value;
        return new(PickEa(scheme.MajorFont), PickEa(scheme.MinorFont), PickLatin(scheme.MajorFont), PickLatin(scheme.MinorFont));
    }

    private static string? ResolveThemeFont(W.ThemeFontValues? value, ThemeFonts theme)
    {
        if (value == null) return null;
        if (value == W.ThemeFontValues.MajorEastAsia) return theme.MajorEa;
        if (value == W.ThemeFontValues.MinorEastAsia) return theme.MinorEa;
        if (value == W.ThemeFontValues.MajorAscii || value == W.ThemeFontValues.MajorHighAnsi) return theme.MajorLatin;
        if (value == W.ThemeFontValues.MinorAscii || value == W.ThemeFontValues.MinorHighAnsi) return theme.MinorLatin;
        return null;
    }

    private static string? CompatInt(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (int.TryParse(text, NumberStyles.Integer, Inv, out var whole)) return whole.ToString(Inv);
        if (double.TryParse(text, NumberStyles.Float, Inv, out var real) && Math.Abs(real) < 1e6) return ((int)Math.Round(real)).ToString(Inv);
        return null;
    }

    private static void Overlay(CompatP target, OpenXmlElement? pPr)
    {
        if (pPr == null) return;
        var jc = pPr.GetFirstChild<W.Justification>()?.Val?.Value;
        if (jc != null) target.Jc = jc;
        if (pPr.GetFirstChild<W.SpacingBetweenLines>() is { } spacing)
        {
            if (spacing.Before != null) { target.Before = CompatInt(spacing.Before.Value); target.BeforeLines = null; }
            else if (spacing.BeforeLines?.Value is int bl) { target.BeforeLines = bl; target.Before = null; }
            if (spacing.After != null) { target.After = CompatInt(spacing.After.Value); target.AfterLines = null; }
            else if (spacing.AfterLines?.Value is int al) { target.AfterLines = al; target.After = null; }
            if (spacing.Line != null) { target.Line = CompatInt(spacing.Line.Value); target.Rule = spacing.LineRule?.Value ?? W.LineSpacingRuleValues.Auto; }
        }
        if (pPr.GetFirstChild<W.Indentation>() is { } indent)
        {
            if (indent.Left != null || indent.Start != null) { target.Left = CompatInt(indent.Left?.Value ?? indent.Start?.Value); target.LeftChars = null; }
            else if (indent.LeftChars?.Value is int lc) { target.LeftChars = lc; target.Left = null; }
            if (indent.Right != null || indent.End != null) { target.Right = CompatInt(indent.Right?.Value ?? indent.End?.Value); target.RightChars = null; }
            else if (indent.RightChars?.Value is int rc) { target.RightChars = rc; target.Right = null; }
            if (indent.FirstLine != null) { target.FirstLine = CompatInt(indent.FirstLine.Value); target.FirstLineChars = null; target.Hanging = null; target.HangingChars = null; }
            else if (indent.FirstLineChars?.Value is int fc) { target.FirstLineChars = fc; target.FirstLine = null; target.Hanging = null; target.HangingChars = null; }
            if (indent.Hanging != null) { target.Hanging = CompatInt(indent.Hanging.Value); target.HangingChars = null; target.FirstLine = null; target.FirstLineChars = null; }
            else if (indent.HangingChars?.Value is int hc) { target.HangingChars = hc; target.Hanging = null; target.FirstLine = null; target.FirstLineChars = null; }
        }
        if (pPr.GetFirstChild<W.NumberingProperties>() is { } num) target.Num = num;
    }

    private static void Overlay(CompatR target, OpenXmlElement? rPr, ThemeFonts theme)
    {
        if (rPr == null) return;
        if (rPr.GetFirstChild<W.Bold>() is { } b) target.B = b.Val == null || b.Val.Value;
        if (rPr.GetFirstChild<W.Italic>() is { } i) target.I = i.Val == null || i.Val.Value;
        if (rPr.GetFirstChild<W.Strike>() is { } st) target.Strike = st.Val == null || st.Val.Value;
        if (rPr.GetFirstChild<W.Underline>() is { } u) target.U = u.Val == null || u.Val.Value != W.UnderlineValues.None;
        if (rPr.GetFirstChild<W.Color>()?.Val?.Value is { } col)
        {
            if (col.Equals("auto", StringComparison.OrdinalIgnoreCase) || col.Equals("000000", StringComparison.OrdinalIgnoreCase)) target.Color = null;
            else if (col.Length == 6 && col.All(Uri.IsHexDigit)) target.Color = col.ToUpperInvariant();
        }
        if (rPr.GetFirstChild<W.FontSize>()?.Val?.Value is { } sz) target.Sz = sz;
        if (rPr.GetFirstChild<W.RunFonts>() is { } fonts)
        {
            var ascii = !string.IsNullOrEmpty(fonts.Ascii?.Value) ? fonts.Ascii!.Value : ResolveThemeFont(fonts.AsciiTheme?.Value, theme);
            var hAnsi = !string.IsNullOrEmpty(fonts.HighAnsi?.Value) ? fonts.HighAnsi!.Value : ResolveThemeFont(fonts.HighAnsiTheme?.Value, theme);
            var east = !string.IsNullOrEmpty(fonts.EastAsia?.Value) ? fonts.EastAsia!.Value : ResolveThemeFont(fonts.EastAsiaTheme?.Value, theme);
            if (ascii != null) target.Ascii = ascii;
            if (hAnsi != null) target.HAnsi = hAnsi;
            if (east != null) target.East = east;
        }
    }

    private static List<W.Style> StyleChain(Dictionary<string, W.Style> map, string? id)
    {
        var chain = new List<W.Style>(); var seen = new HashSet<string>();
        while (id != null && map.TryGetValue(id, out var style) && seen.Add(id)) { chain.Insert(0, style); id = style.BasedOn?.Val?.Value; }
        return chain;
    }

    private static bool IsPageBreak(W.Break b) => b.Type?.Value == W.BreakValues.Page || b.Type?.Value == W.BreakValues.Column;

    // Drop non-hyperlink (or unclosed) field machinery (TOC, PAGE, PAGEREF...) while keeping result text runs.
    private static void FlattenFields(OpenXmlElement container, CompatStats stats)
    {
        var kids = container.ChildElements.ToList();
        var stack = new Stack<bool>();
        bool IsClosedHyperlink(int start)
        {
            var text = new System.Text.StringBuilder(); var depth = 0; var separated = false;
            for (var j = start; j < kids.Count; j++)
            {
                if (kids[j] is not W.Run run) continue;
                foreach (var child in run.ChildElements)
                {
                    if (child is W.FieldChar fc)
                    {
                        var type = fc.FieldCharType?.Value;
                        if (type == W.FieldCharValues.Begin) depth++;
                        else if (type == W.FieldCharValues.Separate && depth == 1) separated = true;
                        else if (type == W.FieldCharValues.End && --depth == 0)
                            return text.ToString().TrimStart().StartsWith("HYPERLINK", StringComparison.OrdinalIgnoreCase);
                    }
                    else if (child is W.FieldCode code && depth == 1 && !separated) text.Append(code.Text);
                }
            }
            return false;
        }
        for (var i = 0; i < kids.Count; i++)
        {
            if (kids[i] is not W.Run run) continue;
            foreach (var child in run.ChildElements.ToList())
            {
                if (child is W.FieldChar fc)
                {
                    var type = fc.FieldCharType?.Value;
                    if (type == W.FieldCharValues.Begin) stack.Push(IsClosedHyperlink(i));
                    var link = stack.Count > 0 && stack.Peek();
                    if (!link) { child.Remove(); stats.Fields = true; }
                    if (type == W.FieldCharValues.End && stack.Count > 0) stack.Pop();
                }
                else if (child is W.FieldCode && !(stack.Count > 0 && stack.Peek())) { child.Remove(); stats.Fields = true; }
            }
        }
    }

    private static void UnwrapOrRemove(W.Paragraph p, CompatStats stats)
    {
        for (var pass = 0; pass < 8; pass++)
        {
            var changed = false;
            foreach (var c in p.ChildElements.ToList())
            {
                if (c is W.ParagraphProperties or W.Run or W.Hyperlink or W.BookmarkStart or W.BookmarkEnd or W.ProofError or DocumentFormat.OpenXml.Math.OfficeMath) continue;
                if (c is W.SimpleField sf && (sf.Instruction?.Value ?? "").TrimStart().StartsWith("HYPERLINK", StringComparison.OrdinalIgnoreCase)) continue;
                if (c is W.DeletedRun or W.MoveFromRun) { c.Remove(); continue; }
                IEnumerable<OpenXmlElement>? inner = c switch
                {
                    W.SimpleField => c.ChildElements,
                    W.InsertedRun or W.MoveToRun or W.CustomXmlRun => c.ChildElements.Where(e => e is W.Run or W.Hyperlink or W.BookmarkStart or W.BookmarkEnd or W.InsertedRun or W.SdtRun or W.SimpleField),
                    W.SdtRun sdt => sdt.SdtContentRun?.ChildElements,
                    _ => null
                };
                if (inner != null) { foreach (var e in inner.ToList()) c.InsertBeforeSelf(e.CloneNode(true)); stats.Fields |= c is W.SimpleField; changed = true; }
                c.Remove();
            }
            if (!changed) break;
        }
    }

    public static TextDocument LoadLenient(string path)
    {
        using var stream = new MemoryStream();
        using (var source = File.OpenRead(path)) source.CopyTo(stream);
        using var package = WordprocessingDocument.Open(stream, true, new OpenSettings { AutoSave = false });
        var main = package.MainDocumentPart ?? throw new InvalidDataException("DOCX 缺少正文。");
        var body = main.Document?.Body ?? throw new InvalidDataException("DOCX 缺少正文。");
        var stats = new CompatStats();
        var page = ChooseCompatPage(body, stats);
        var theme = ReadThemeFonts(main);

        // 0. Unwrap mc:AlternateContent (prefer Choice over VML Fallback to avoid duplicating text boxes).
        for (var pass = 0; pass < 4; pass++)
        {
            var alts = body.Descendants<AlternateContent>().ToList();
            if (alts.Count == 0) break;
            foreach (var ac in alts)
            {
                if (ac.Parent == null) continue;
                var choice = ac.GetFirstChild<AlternateContentChoice>();
                var chosen = choice is { HasChildren: true } ? choice.ChildElements : ac.GetFirstChild<AlternateContentFallback>()?.ChildElements;
                foreach (var e in (chosen ?? Enumerable.Empty<OpenXmlElement>()).ToList()) ac.InsertBeforeSelf(e.CloneNode(true));
                ac.Remove();
            }
        }

        // 1. Flatten block wrappers (content controls) and extract body text boxes into plain body blocks.
        for (var pass = 0; pass < 4; pass++)
        {
            foreach (var wrapper in body.ChildElements.Where(e => e is W.SdtBlock or W.CustomXmlBlock).ToList())
            {
                var content = wrapper is W.SdtBlock sdt ? sdt.SdtContentBlock?.ChildElements : wrapper.ChildElements.Where(e => e is W.Paragraph or W.Table);
                foreach (var e in (content ?? Enumerable.Empty<OpenXmlElement>()).ToList()) wrapper.InsertBeforeSelf(e.CloneNode(true));
                wrapper.Remove();
            }
            foreach (var sdtRow in body.Descendants<W.SdtRow>().ToList())
            {
                if (sdtRow.Parent == null) continue;
                foreach (var e in (sdtRow.SdtContentRow?.ChildElements ?? Enumerable.Empty<OpenXmlElement>()).ToList()) sdtRow.InsertBeforeSelf(e.CloneNode(true));
                sdtRow.Remove();
            }
            foreach (var sdtCell in body.Descendants<W.SdtCell>().ToList())
            {
                if (sdtCell.Parent == null) continue;
                foreach (var e in (sdtCell.SdtContentCell?.ChildElements ?? Enumerable.Empty<OpenXmlElement>()).ToList()) sdtCell.InsertBeforeSelf(e.CloneNode(true));
                sdtCell.Remove();
            }
        }
        ExtractTextBoxes(body, stats);
        var paragraphs = body.Descendants<W.Paragraph>().Where(p => !p.Ancestors().Any(a => a.LocalName == "txbxContent")).ToList();
        foreach (var p in paragraphs)
        {
            UnwrapOrRemove(p, stats);
            FlattenFields(p, stats);
            foreach (var link in p.Elements<W.Hyperlink>().ToList()) FlattenFields(link, stats);
        }

        // Collect footnotes/endnotes so inline references become [1], [2]... and note bodies append at document end.
        var noteTexts = new List<string>();
        var footnoteNumbers = new Dictionary<long, int>();
        var endnoteNumbers = new Dictionary<long, int>();
        static string NoteBodyText(OpenXmlElement note) =>
            string.Join(" ", note.Elements<W.Paragraph>()
                .Select(np => string.Concat(np.Descendants<W.Text>().Select(t => t.Text)).Trim())
                .Where(s => s.Length > 0));
        if (main.FootnotesPart?.Footnotes is { } fnPart)
        {
            foreach (var fn in fnPart.Elements<W.Footnote>())
            {
                if (fn.Type?.Value is { } t && t != W.FootnoteEndnoteValues.Normal) continue;
                if (fn.Id?.Value is not long id || id <= 0) continue;
                var text = NoteBodyText(fn);
                if (text.Length == 0) continue;
                footnoteNumbers[id] = noteTexts.Count + 1;
                noteTexts.Add(text);
            }
        }
        if (main.EndnotesPart?.Endnotes is { } enPart)
        {
            foreach (var en in enPart.Elements<W.Endnote>())
            {
                if (en.Type?.Value is { } t && t != W.FootnoteEndnoteValues.Normal) continue;
                if (en.Id?.Value is not long id || id <= 0) continue;
                var text = NoteBodyText(en);
                if (text.Length == 0) continue;
                endnoteNumbers[id] = noteTexts.Count + 1;
                noteTexts.Add(text);
            }
        }

        // 2. Runs: keep only what the model reads; drop objects it cannot hold.
        foreach (var run in body.Descendants<W.Run>().ToList())
            foreach (var child in run.ChildElements.ToList())
            {
                if (child is W.NoBreakHyphen) { child.InsertBeforeSelf(new W.Text("-")); child.Remove(); continue; }
                if (child is W.FootnoteReference fref && fref.Id?.Value is long fid && footnoteNumbers.TryGetValue(fid, out var fnNum))
                { child.InsertBeforeSelf(new W.Text($"[{fnNum}]")); child.Remove(); continue; }
                if (child is W.EndnoteReference eref && eref.Id?.Value is long eid && endnoteNumbers.TryGetValue(eid, out var enNum))
                { child.InsertBeforeSelf(new W.Text($"[{enNum}]")); child.Remove(); continue; }
                var keep = child is W.RunProperties or W.Text or W.TabChar or W.CarriageReturn or W.LastRenderedPageBreak or W.Drawing or W.FieldChar or W.FieldCode
                    || child is W.Break line && (line.Type == null || line.Type.Value == W.BreakValues.TextWrapping || IsPageBreak(line));
                if (!keep) child.Remove();
            }
        foreach (var drawing in body.Descendants<W.Drawing>().ToList())
        {
            try
            {
                if (drawing.Ancestors<W.Hyperlink>().Any()) throw new NotSupportedException();
                NormalizeDrawing(main, drawing);
                ReadPicture(main, drawing);
            }
            catch (Exception) { drawing.Remove(); stats.Drawings++; }
        }
        foreach (var math in body.Descendants<DocumentFormat.OpenXml.Math.OfficeMath>().ToList())
        {
            try { ReadEquation(math); }
            catch (Exception)
            {
                var fallback = math.InnerText;
                if (!string.IsNullOrEmpty(fallback)) math.InsertBeforeSelf(new W.Run(new W.Text(fallback)));
                math.Remove();
            }
        }

        // 3. Page and section breaks become paragraph page-break-before.
        var breakBefore = new HashSet<W.Paragraph>(); var carry = false;
        foreach (var element in body.ChildElements.ToList())
        {
            if (element is not W.Paragraph p) continue;
            if (carry) { breakBefore.Add(p); carry = false; }
            var before = false; var after = false; var seen = false;
            foreach (var d in p.Descendants())
            {
                if (d is W.Break b && IsPageBreak(b)) { seen = true; after = false; }
                else if (d is W.Text t && !string.IsNullOrWhiteSpace(t.Text) || d is W.Drawing) { if (seen) after = true; else before = true; }
            }
            if (seen)
            {
                foreach (var b in p.Descendants<W.Break>().Where(IsPageBreak).ToList()) b.Remove();
                if (!before && !after) { var held = breakBefore.Remove(p); p.Remove(); carry = true; continue; }
                if (!before) breakBefore.Add(p); else if (!after) carry = true;
            }
            var section = p.ParagraphProperties?.SectionProperties;
            if (section != null && section.GetFirstChild<W.SectionType>()?.Val?.Value != W.SectionMarkValues.Continuous) carry = true;
        }
        foreach (var b in body.Descendants<W.Break>().Where(IsPageBreak).ToList()) b.Remove();

        // 4. Resolve styles into direct formatting and rewrite paragraph/run properties to the supported subset.
        var styles = main.StyleDefinitionsPart?.Styles;
        var map = new Dictionary<string, W.Style>();
        foreach (var s in styles?.Elements<W.Style>() ?? Enumerable.Empty<W.Style>()) if (s.StyleId?.Value is { } sid) map.TryAdd(sid, s);
        var defaultParagraph = styles?.Elements<W.Style>().FirstOrDefault(s => s.Type?.Value == W.StyleValues.Paragraph && s.Default?.Value == true)?.StyleId?.Value;
        var docP = styles?.DocDefaults?.ParagraphPropertiesDefault?.ParagraphPropertiesBaseStyle;
        var docR = styles?.DocDefaults?.RunPropertiesDefault?.RunPropertiesBaseStyle;
        var listProps = new Dictionary<W.Paragraph, W.NumberingProperties>();
        foreach (var p in body.Descendants<W.Paragraph>().Where(p => !p.Ancestors().Any(a => a.LocalName == "txbxContent")).ToList())
        {
            var pp = new CompatP(); var baseRun = new CompatR();
            Overlay(pp, docP); Overlay(baseRun, docR, theme);
            foreach (var st in StyleChain(map, p.ParagraphProperties?.ParagraphStyleId?.Val?.Value ?? defaultParagraph))
            { Overlay(pp, st.StyleParagraphProperties); Overlay(baseRun, st.StyleRunProperties, theme); }
            var direct = p.ParagraphProperties;
            Overlay(pp, direct);
            if (pp.Num != null) listProps[p] = (W.NumberingProperties)pp.Num.CloneNode(true);
            foreach (var run in p.Descendants<W.Run>().ToList())
            {
                var rp = baseRun.Copy();
                foreach (var st in StyleChain(map, run.RunProperties?.RunStyle?.Val?.Value)) Overlay(rp, st.StyleRunProperties, theme);
                Overlay(rp, run.RunProperties, theme);
                var props = new W.RunProperties();
                if (rp.Ascii != null || rp.HAnsi != null || rp.East != null)
                {
                    var rf = new W.RunFonts();
                    if (rp.Ascii != null) rf.Ascii = rp.Ascii;
                    if (rp.HAnsi != null) rf.HighAnsi = rp.HAnsi;
                    if (rp.East != null) rf.EastAsia = rp.East;
                    props.Append(rf);
                }
                if (rp.B != null) props.Append(rp.B.Value ? new W.Bold() : new W.Bold { Val = false });
                if (rp.I != null) props.Append(rp.I.Value ? new W.Italic() : new W.Italic { Val = false });
                if (rp.Strike == true) props.Append(new W.Strike());
                if (rp.Color != null) props.Append(new W.Color { Val = rp.Color });
                if (int.TryParse(rp.Sz, NumberStyles.None, Inv, out var half) && half >= 2 && half <= 800) props.Append(new W.FontSize { Val = rp.Sz });
                if (rp.U != null) props.Append(new W.Underline { Val = rp.U.Value ? W.UnderlineValues.Single : W.UnderlineValues.None });
                run.RunProperties?.Remove();
                if (props.HasChildren) run.PrependChild(props);
            }
            var np = new W.ParagraphProperties();
            if (breakBefore.Contains(p) || direct?.PageBreakBefore is { } pb && (pb.Val == null || pb.Val.Value)) np.Append(new W.PageBreakBefore());
            var fontPt = int.TryParse(baseRun.Sz, NumberStyles.None, Inv, out var bHalf) && bHalf >= 2 && bHalf <= 800 ? bHalf / 2.0 : 10.5;
            static int? ClampTwips(string? text, int min, int max) => int.TryParse(text, NumberStyles.Integer, Inv, out var v) ? Math.Clamp(v, min, max) : null;
            int? ScaleHundredths(int? hundredths, int min, int max) => hundredths is > 0 ? Math.Clamp((int)Math.Round(hundredths.Value / 100.0 * fontPt * 20.0), min, max) : null;
            var beforeTwips = ClampTwips(pp.Before, 0, 4000) ?? ScaleHundredths(pp.BeforeLines, 0, 4000);
            var afterTwips = ClampTwips(pp.After, 0, 4000) ?? ScaleHundredths(pp.AfterLines, 0, 4000);
            var exactTwips = pp.Rule == W.LineSpacingRuleValues.Exact ? ClampTwips(pp.Line, 20, 8000) : null;
            if (beforeTwips != null || afterTwips != null || exactTwips != null)
            {
                var spacing = new W.SpacingBetweenLines();
                if (beforeTwips != null) spacing.Before = beforeTwips.Value.ToString(Inv);
                if (afterTwips != null) spacing.After = afterTwips.Value.ToString(Inv);
                if (exactTwips != null) { spacing.Line = exactTwips.Value.ToString(Inv); spacing.LineRule = W.LineSpacingRuleValues.Exact; }
                np.Append(spacing);
            }
            var leftTwips = ClampTwips(pp.Left, 0, 6000) ?? ScaleHundredths(pp.LeftChars, 0, 6000);
            var rightTwips = ClampTwips(pp.Right, 0, 6000) ?? ScaleHundredths(pp.RightChars, 0, 6000);
            var firstTwips = ClampTwips(pp.FirstLine, 0, 6000) ?? ScaleHundredths(pp.FirstLineChars, 0, 6000);
            var hangingMax = Math.Min(6000, leftTwips ?? 0);
            var hangingTwips = firstTwips == null ? ClampTwips(pp.Hanging, 0, hangingMax) ?? ScaleHundredths(pp.HangingChars, 0, hangingMax) : null;
            if (leftTwips != null || rightTwips != null || firstTwips != null || hangingTwips != null)
            {
                var indent = new W.Indentation();
                if (leftTwips != null) indent.Left = leftTwips.Value.ToString(Inv);
                if (rightTwips != null) indent.Right = rightTwips.Value.ToString(Inv);
                if (firstTwips != null) indent.FirstLine = firstTwips.Value.ToString(Inv);
                else if (hangingTwips != null) indent.Hanging = hangingTwips.Value.ToString(Inv);
                np.Append(indent);
            }
            var jc = pp.Jc == W.JustificationValues.Center ? W.JustificationValues.Center : pp.Jc == W.JustificationValues.Right ? W.JustificationValues.Right
                : pp.Jc == W.JustificationValues.Both ? W.JustificationValues.Both : (W.JustificationValues?)null;
            if (jc != null) np.Append(new W.Justification { Val = jc.Value });
            direct?.Remove();
            p.PrependChild(np);
        }

        // 5. Read block by block; anything still unsupported degrades to plain text instead of blocking the open.
        var blocks = new List<DocumentBlock>();
        var numbering = new NumberingReader(main);
        var compatNumbering = new CompatNumbering(main, map);
        foreach (var element in body.ChildElements)
        {
            if (element is W.Paragraph paragraph)
            {
                var para = ReadParagraphLenient(main, paragraph, numbering, stats);
                if (listProps.TryGetValue(paragraph, out var numPr))
                {
                    var (kind, id, start, ilvl) = compatNumbering.Read(numPr);
                    if (kind != ListKind.None)
                    {
                        var extraLeft = Math.Round(Math.Min(300.0, para.LeftIndent + Math.Min(ilvl, 6) * 18.0) * 20) / 20.0;
                        var first = para.FirstLineIndent < 0 && extraLeft + para.FirstLineIndent < 0 ? -extraLeft : para.FirstLineIndent;
                        var withList = para with { ListKind = kind, ListId = id, ListStart = start, LeftIndent = extraLeft, FirstLineIndent = first };
                        try { ParagraphLayout.Validate(withList); para = withList; } catch (InvalidDataException) { compatNumbering.Reset(); }
                    }
                }
                else compatNumbering.Reset();
                blocks.Add(para);
            }
            else if (element is W.Table table)
            {
                numbering.Read(null); compatNumbering.Reset();
                try { blocks.Add(ReadTableLenient(main, table, page)); }
                catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
                {
                    stats.Tables++;
                    foreach (var cell in table.Descendants<W.Paragraph>().ToList()) blocks.Add(ReadParagraphLenient(main, cell, numbering, null));
                }
            }
        }
        if (noteTexts.Count > 0)
        {
            stats.Notes = noteTexts.Count;
            blocks.Add(new TextParagraph(ParagraphAlignment.Left, new() { new("附注（原脚注/尾注）", true, FontSizePoints: 12) }, SpaceBefore: 12, SpaceAfter: 4));
            for (var ni = 0; ni < noteTexts.Count; ni++)
                blocks.Add(new TextParagraph(ParagraphAlignment.Left, new() { new($"[{ni + 1}] {noteTexts[ni]}", false, FontSizePoints: 10.5) }, SpaceAfter: 2));
        }
        var notes = new List<string>();
        if (stats.Sections) notes.Add("分节已统一为一种纸张");
        if (stats.TextBoxes > 0) notes.Add($"{stats.TextBoxes} 个文本框文字已提取为段落");
        if (stats.Notes > 0) notes.Add($"已将 {stats.Notes} 条脚注/尾注附于文末");
        if (stats.Tables > 0) notes.Add($"{stats.Tables} 个复杂表格已转为文字");
        if (stats.Paragraphs > 0) notes.Add($"{stats.Paragraphs} 段格式已简化为纯文字");
        if (stats.Drawings > 0) notes.Add($"{stats.Drawings} 个浮动图形/对象未载入");
        if (stats.Fields) notes.Add("目录/页码等域已转为普通文字");
        var notice = "兼容模式打开：样式已转为直接格式" + (notes.Count > 0 ? "，" + string.Join("，", notes) : "");
        var unmodeled = new List<string>();
        if (main.HeaderParts.Any(h => HasStory(h.Header)) || main.FooterParts.Any(f => HasStory(f.Footer))) unmodeled.Add("页眉页脚");
        if (main.WordprocessingCommentsPart?.Comments?.Elements<W.Comment>().Any() == true) unmodeled.Add("批注");
        var parts = unmodeled.Count == 0 ? null : "未载入" + string.Join("、", unmodeled) + "，保存副本时不会写入";
        return TextDocument.FromBlocks(blocks) with { Page = page, ImportNotice = parts == null ? notice : notice + "；" + parts };
    }

    private static void ExtractTextBoxes(W.Body body, CompatStats stats)
    {
        foreach (var p in body.Elements<W.Paragraph>().ToList())
        {
            var boxes = p.Descendants().Where(el => el.LocalName == "txbxContent" && !el.Ancestors().Any(a => a.LocalName == "txbxContent")).ToList();
            if (boxes.Count == 0) continue;
            var extracted = new List<W.Paragraph>();
            foreach (var box in boxes)
            {
                var boxParas = new List<W.Paragraph>();
                foreach (var child in box.ChildElements.Where(c => c.LocalName == "p"))
                {
                    var typed = child is W.Paragraph wp ? (W.Paragraph)wp.CloneNode(true) : new W.Paragraph(child.OuterXml);
                    if (typed.Descendants<W.Text>().Any(t => !string.IsNullOrWhiteSpace(t.Text)) || typed.Descendants<PIC.Picture>().Any())
                        boxParas.Add(typed);
                }
                if (boxParas.Count > 0)
                {
                    stats.TextBoxes++;
                    extracted.AddRange(boxParas);
                }
                OpenXmlElement? host = box.Ancestors<W.Drawing>().FirstOrDefault();
                host ??= box.Ancestors<W.Picture>().FirstOrDefault();
                if (host != null && !host.Descendants<PIC.Picture>().Any()) host.Remove();
                else box.Remove();
            }
            if (extracted.Count == 0) continue;
            OpenXmlElement anchor = p;
            foreach (var ep in extracted) { anchor.InsertAfterSelf(ep); anchor = ep; }
            var hasBodyContent = p.Descendants<W.Text>().Any(t => !string.IsNullOrWhiteSpace(t.Text))
                || p.Descendants<PIC.Picture>().Any()
                || p.Descendants<DocumentFormat.OpenXml.Math.OfficeMath>().Any();
            if (!hasBodyContent) p.Remove();
        }
    }

    // Maps real-world multi-level Word/WPS numbering.xml definitions onto this editor's single-level list model.
    private sealed class CompatNumbering
    {
        private readonly W.Numbering? root;
        private readonly Dictionary<string, W.Style> styles;
        private readonly Dictionary<(int NumId, int Level), int> used = new();
        private int group, currentNumId, currentLevel, currentStart;
        private ListKind currentKind;

        internal CompatNumbering(MainDocumentPart main, Dictionary<string, W.Style> styles)
        {
            root = main.NumberingDefinitionsPart?.Numbering;
            this.styles = styles;
        }

        internal void Reset() { currentNumId = 0; }

        internal (ListKind Kind, int Id, int Start, int Level) Read(W.NumberingProperties props)
        {
            var numId = props.NumberingId?.Val?.Value ?? 0;
            if (numId == 0 || root == null) { Reset(); return (ListKind.None, 0, 1, 0); }
            var ilvl = Math.Max(0, props.NumberingLevelReference?.Val?.Value ?? 0);
            var instance = root.Elements<W.NumberingInstance>().FirstOrDefault(n => n.NumberID?.Value == numId);
            if (instance?.AbstractNumId?.Val?.Value is not int abstractId) { Reset(); return (ListKind.None, 0, 1, 0); }
            var abstractNum = ResolveAbstract(abstractId);
            if (abstractNum == null) { Reset(); return (ListKind.None, 0, 1, 0); }
            var over = instance.Elements<W.LevelOverride>().FirstOrDefault(o => o.LevelIndex?.Value == ilvl);
            var level = over?.Level ?? abstractNum.Elements<W.Level>().FirstOrDefault(l => l.LevelIndex?.Value == ilvl)
                ?? abstractNum.Elements<W.Level>().FirstOrDefault();
            var fmt = level?.NumberingFormat?.Val?.Value;
            if (fmt == null || fmt == W.NumberFormatValues.None) { Reset(); return (ListKind.None, 0, 1, 0); }
            var kind = fmt == W.NumberFormatValues.Bullet ? ListKind.Bullet : ListKind.Decimal;
            var baseStart = Math.Clamp(over?.StartOverrideNumberingValue?.Val?.Value ?? level?.StartNumberingValue?.Val?.Value ?? 1, 1, 1000000);
            if (currentNumId != numId || currentLevel != ilvl || currentKind != kind)
            {
                group++;
                currentNumId = numId; currentLevel = ilvl; currentKind = kind;
                currentStart = kind == ListKind.Bullet ? 1 : Math.Clamp(baseStart + used.GetValueOrDefault((numId, ilvl)), 1, 1000000);
            }
            used[(numId, ilvl)] = used.GetValueOrDefault((numId, ilvl)) + 1;
            return (kind, group, currentStart, ilvl);
        }

        private W.AbstractNum? ResolveAbstract(int abstractId)
        {
            var abs = root?.Elements<W.AbstractNum>().FirstOrDefault(a => a.AbstractNumberId?.Value == abstractId);
            var link = abs?.GetFirstChild<W.NumberingStyleLink>()?.Val?.Value;
            if (link != null && styles.TryGetValue(link, out var style) &&
                style.StyleParagraphProperties?.NumberingProperties?.NumberingId?.Val?.Value is int linkedNumId &&
                root?.Elements<W.NumberingInstance>().FirstOrDefault(n => n.NumberID?.Value == linkedNumId)?.AbstractNumId?.Val?.Value is int linkedAbsId)
            {
                abs = root.Elements<W.AbstractNum>().FirstOrDefault(a => a.AbstractNumberId?.Value == linkedAbsId) ?? abs;
            }
            return abs;
        }
    }

    private static string ReadDecodedText(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("找不到文件。", path);
        if (info.Length > 8 * 1024 * 1024) throw new InvalidDataException("文本文件超过 8 MB，暂不支持直接打开。");
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding("GB18030").GetString(bytes);
        }
    }

    public static TextDocument LoadText(string path)
    {
        var lines = ReadDecodedText(path).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var blocks = lines.Select(line => (DocumentBlock)new TextParagraph(ParagraphAlignment.Left,
            line.Length == 0 ? new List<TextSegment>() : new List<TextSegment> { new(line, false) })).ToList();
        return TextDocument.FromBlocks(blocks) with { ImportNotice = "已从纯文本导入，保存时将创建 DOCX 副本" };
    }

    // Minimal Markdown -> DOCX subset: headings, pipe tables, bullet/numbered lists, quotes, code fences, bold/italic/code/links.
    public static TextDocument LoadMarkdown(string path)
    {
        var lines = ReadDecodedText(path).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var blocks = new List<DocumentBlock>();
        bool inFence = false, lastWasHeading = false;
        int listGroup = 0, currentListLevel = -1, currentListStart = 1;
        var currentListKind = ListKind.None;
        void ResetList() { currentListKind = ListKind.None; currentListLevel = -1; currentListStart = 1; }
        for (var li = 0; li < lines.Length; li++)
        {
            var rawLine = lines[li];
            var trimmed = rawLine.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal)) { inFence = !inFence; ResetList(); lastWasHeading = false; continue; }
            if (inFence)
            {
                blocks.Add(new TextParagraph(ParagraphAlignment.Left,
                    rawLine.Length == 0 ? new List<TextSegment>() : new List<TextSegment> { new(rawLine, false, FontFamily: "Consolas", FontSizePoints: 10.5) },
                    LeftIndent: 12));
                continue;
            }
            if (trimmed.Length == 0)
            {
                ResetList();
                if (!lastWasHeading && blocks.Count > 0) blocks.Add(new TextParagraph(ParagraphAlignment.Left, new()));
                lastWasHeading = false;
                continue;
            }
            lastWasHeading = false;
            if (li + 1 < lines.Length && trimmed.Contains('|') && IsMarkdownTableSeparator(lines[li + 1], out var sepCols))
            {
                var headerCells = SplitPipeRow(trimmed);
                var cols = Math.Max(headerCells.Count, sepCols);
                var tableRows = new List<List<string>> { headerCells };
                var endIdx = li + 1;
                while (endIdx + 1 < lines.Length && lines[endIdx + 1].Trim().Contains('|'))
                {
                    endIdx++;
                    tableRows.Add(SplitPipeRow(lines[endIdx].Trim()));
                }
                if (cols >= 1 && cols <= TableBridge.MaxColumns && tableRows.Count <= TableBridge.MaxRows && tableRows.Count * cols <= TableBridge.MaxCells)
                {
                    ResetList();
                    var bodyWidth = TableBridge.BodyWidthPoints(PageLayout.Default);
                    var table = TableBridge.Create(tableRows.Count, cols, bodyWidth);
                    for (var r = 0; r < tableRows.Count; r++)
                        for (var c = 0; c < cols; c++)
                        {
                            var cellText = c < tableRows[r].Count ? tableRows[r][c] : "";
                            var segs = cellText.Length == 0 ? new List<TextSegment>() : ParseMarkdownInlines(cellText, r == 0, 12);
                            table.Rows[r].Cells[c] = new DocumentCell(new() { new TextParagraph(ParagraphAlignment.Left, segs) });
                        }
                    TableBridge.Validate(table);
                    blocks.Add(table);
                    li = endIdx;
                    continue;
                }
            }
            var hashes = 0;
            while (hashes < 6 && hashes < trimmed.Length && trimmed[hashes] == '#') hashes++;
            if (hashes > 0 && hashes < trimmed.Length && trimmed[hashes] == ' ')
            {
                ResetList();
                var (size, before, after) = hashes switch { 1 => (22.0, 12.0, 6.0), 2 => (18.0, 10.0, 4.0), 3 => (15.0, 8.0, 4.0), _ => (13.5, 6.0, 2.0) };
                blocks.Add(new TextParagraph(ParagraphAlignment.Left, ParseMarkdownInlines(trimmed[(hashes + 1)..].Trim(), true, size), SpaceBefore: before, SpaceAfter: after));
                lastWasHeading = true;
                continue;
            }
            var leadingSpaces = 0;
            while (leadingSpaces < rawLine.Length && rawLine[leadingSpaces] == ' ') leadingSpaces++;
            var rest = rawLine[leadingSpaces..];
            if (rest.Length >= 2 && rest[0] is '-' or '*' or '+' && rest[1] == ' ')
            {
                var level = Math.Min(leadingSpaces / 2, 6);
                if (currentListKind != ListKind.Bullet || currentListLevel != level) { listGroup++; currentListKind = ListKind.Bullet; currentListLevel = level; }
                blocks.Add(new TextParagraph(ParagraphAlignment.Left, ParseMarkdownInlines(rest[2..], false, 13.5),
                    LeftIndent: level * 18.0, ListKind: ListKind.Bullet, ListId: listGroup, ListStart: 1));
                continue;
            }
            var digits = 0;
            while (digits < rest.Length && char.IsAsciiDigit(rest[digits])) digits++;
            if (digits > 0 && digits + 1 < rest.Length && rest[digits] is '.' or ')' && rest[digits + 1] == ' ' &&
                int.TryParse(rest[..digits], NumberStyles.None, Inv, out var startNum))
            {
                var level = Math.Min(leadingSpaces / 2, 6);
                if (currentListKind != ListKind.Decimal || currentListLevel != level)
                { listGroup++; currentListKind = ListKind.Decimal; currentListLevel = level; currentListStart = Math.Clamp(startNum, 1, 1000000); }
                blocks.Add(new TextParagraph(ParagraphAlignment.Left, ParseMarkdownInlines(rest[(digits + 2)..], false, 13.5),
                    LeftIndent: level * 18.0, ListKind: ListKind.Decimal, ListId: listGroup, ListStart: currentListStart));
                continue;
            }
            ResetList();
            if (rest.StartsWith("> ", StringComparison.Ordinal))
            {
                blocks.Add(new TextParagraph(ParagraphAlignment.Left, ParseMarkdownInlines(rest[2..], false, 13.5), LeftIndent: 18));
                continue;
            }
            blocks.Add(new TextParagraph(ParagraphAlignment.Left, ParseMarkdownInlines(rawLine, false, 13.5)));
        }
        if (blocks.Count == 0) blocks.Add(new TextParagraph(ParagraphAlignment.Left, new()));
        return TextDocument.FromBlocks(blocks) with { ImportNotice = "已从 Markdown 导入，保存时将创建 DOCX 副本" };
    }

    private static List<string> SplitPipeRow(string line)
    {
        var s = line.Trim();
        if (s.StartsWith('|')) s = s[1..];
        if (s.EndsWith('|') && !s.EndsWith("\\|", StringComparison.Ordinal)) s = s[..^1];
        var cells = new List<string>();
        var current = new StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == '|') { current.Append('|'); i++; continue; }
            if (s[i] == '|') { cells.Add(current.ToString().Trim()); current.Clear(); continue; }
            current.Append(s[i]);
        }
        cells.Add(current.ToString().Trim());
        return cells;
    }

    private static bool IsMarkdownTableSeparator(string line, out int columns)
    {
        columns = 0;
        var trimmed = line.Trim();
        if (!trimmed.Contains('|') || !trimmed.Contains('-')) return false;
        var cells = SplitPipeRow(trimmed);
        if (cells.Count == 0) return false;
        foreach (var cell in cells)
        {
            var c = cell.Trim();
            if (c.Length == 0) return false;
            var stripped = c.Trim(':');
            if (stripped.Length == 0 || stripped.Any(ch => ch != '-')) return false;
        }
        columns = cells.Count;
        return true;
    }

    public static void SaveMarkdown(string path, TextDocument document) =>
        WriteTextAtomically(path, RenderMarkdown(document));

    public static void SaveText(string path, TextDocument document) =>
        WriteTextAtomically(path, RenderPlainText(document));

    private static void WriteTextAtomically(string path, string content)
    {
        var full = Path.GetFullPath(path);
        var temp = full + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, content, new UTF8Encoding(false));
            File.Move(temp, full, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private static string FormatEquationText(InlineEquation eq) => eq.Kind switch
    {
        EquationKind.Fraction => $"{eq.Base}/{eq.Argument}",
        EquationKind.Superscript => $"{eq.Base}^{eq.Argument}",
        EquationKind.Subscript => $"{eq.Base}_{eq.Argument}",
        EquationKind.SquareRoot => $"√({eq.Base})",
        _ => eq.Base
    };

    private static string RenderMarkdown(TextDocument document)
    {
        var sb = new StringBuilder();
        var listCounters = new Dictionary<int, int>();
        string RenderSegments(List<TextSegment> segs, bool suppressBold)
        {
            var line = new StringBuilder();
            foreach (var s in segs)
            {
                if (s.Picture != null) { line.Append($"![{(string.IsNullOrWhiteSpace(s.Picture.AltText) ? "图片" : s.Picture.AltText)}](image)"); continue; }
                if (s.Equation != null) { line.Append($"`{FormatEquationText(s.Equation)}`"); continue; }
                var t = s.Text;
                if (t.Length == 0) continue;
                if (s.Link is { } link)
                {
                    var target = link.Kind == HyperlinkKind.Internal ? "#" + (link.Anchor ?? link.Target) : link.Target;
                    line.Append($"[{t}]({target})");
                    continue;
                }
                if (string.Equals(s.FontFamily, "Consolas", StringComparison.OrdinalIgnoreCase)) line.Append($"`{t}`");
                else
                {
                    var piece = s.Bold && !suppressBold && s.Italic ? $"***{t}***" : s.Bold && !suppressBold ? $"**{t}**" : s.Italic ? $"*{t}*" : t;
                    if (s.Strikethrough) piece = $"~~{piece}~~";
                    line.Append(piece);
                }
            }
            return line.ToString();
        }
        foreach (var block in document.Blocks)
        {
            if (block is TextParagraph p)
            {
                var nonEmptyText = p.Segments.Where(s => s.Picture == null && s.Equation == null && !string.IsNullOrWhiteSpace(s.Text)).ToList();
                var isHeading = p.ListKind == ListKind.None && nonEmptyText.Count > 0 &&
                    p.Segments.All(s => s.Picture == null && s.Equation == null) &&
                    nonEmptyText.All(s => s.Bold && s.FontSizePoints >= 15.0);
                if (isHeading)
                {
                    var sz = nonEmptyText.Max(s => s.FontSizePoints);
                    var prefix = sz >= 20 ? "# " : sz >= 17 ? "## " : "### ";
                    sb.AppendLine(prefix + RenderSegments(p.Segments, suppressBold: true));
                }
                else if (p.ListKind != ListKind.None)
                {
                    var indent = new string(' ', Math.Clamp((int)Math.Round(p.LeftIndent / 18.0), 0, 6) * 2);
                    if (p.ListKind == ListKind.Bullet) sb.AppendLine($"{indent}- {RenderSegments(p.Segments, false)}");
                    else
                    {
                        var num = listCounters.TryGetValue(p.ListId, out var next) ? next : p.ListStart;
                        listCounters[p.ListId] = num + 1;
                        sb.AppendLine($"{indent}{num}. {RenderSegments(p.Segments, false)}");
                    }
                }
                else sb.AppendLine(RenderSegments(p.Segments, false));
            }
            else if (block is DocumentTable table)
            {
                var cols = table.ColumnWidths.Count;
                for (var r = 0; r < table.Rows.Count; r++)
                {
                    var cells = new List<string>();
                    foreach (var cell in table.Rows[r].Cells)
                    {
                        var text = string.Join("<br>", cell.Paragraphs.Select(cp => RenderSegments(cp.Segments, r == 0))).Replace("|", "\\|");
                        cells.Add(text);
                        for (var sp = 1; sp < cell.ColumnSpan; sp++) cells.Add("");
                    }
                    while (cells.Count < cols) cells.Add("");
                    sb.AppendLine("| " + string.Join(" | ", cells.Take(cols)) + " |");
                    if (r == 0) sb.AppendLine("| " + string.Join(" | ", Enumerable.Repeat("---", cols)) + " |");
                }
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    private static string RenderPlainText(TextDocument document)
    {
        var sb = new StringBuilder();
        var listCounters = new Dictionary<int, int>();
        string PlainPara(TextParagraph p) => string.Concat(p.Segments.Select(s =>
            s.Equation != null ? FormatEquationText(s.Equation) : s.Picture != null ? "" : s.Text));
        foreach (var block in document.Blocks)
        {
            if (block is TextParagraph p)
            {
                var prefix = "";
                if (p.ListKind == ListKind.Bullet) prefix = "• ";
                else if (p.ListKind == ListKind.Decimal)
                {
                    var num = listCounters.TryGetValue(p.ListId, out var next) ? next : p.ListStart;
                    listCounters[p.ListId] = num + 1;
                    prefix = $"{num}. ";
                }
                sb.AppendLine(prefix + PlainPara(p));
            }
            else if (block is DocumentTable table)
            {
                foreach (var row in table.Rows)
                    sb.AppendLine(string.Join("\t", row.Cells.Select(c => string.Join(" ", c.Paragraphs.Select(PlainPara)))));
            }
        }
        return sb.ToString();
    }

    private static List<TextSegment> ParseMarkdownInlines(string text, bool baseBold, double fontSize)
    {
        var segments = new List<TextSegment>();
        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length == 0) return;
            segments.Add(new TextSegment(plain.ToString(), baseBold, FontSizePoints: fontSize));
            plain.Clear();
        }
        for (var i = 0; i < text.Length;)
        {
            if (text[i] == '[')
            {
                var closeBracket = text.IndexOf(']', i + 1);
                if (closeBracket > i + 1 && closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
                {
                    var closeParen = text.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket + 2)
                    {
                        var label = text[(i + 1)..closeBracket];
                        var target = text[(closeBracket + 2)..closeParen].Trim();
                        try
                        {
                            var link = Hyperlinks.ParseTarget(target, null);
                            Hyperlinks.Validate(link, label, false);
                            Flush();
                            segments.Add(new TextSegment(label, baseBold, Underline: true, FontSizePoints: fontSize, Link: link));
                            i = closeParen + 1;
                            continue;
                        }
                        catch (Exception ex) when (ex is InvalidDataException or NotSupportedException) { }
                    }
                }
            }
            if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '*')
            {
                var close = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    Flush();
                    segments.Add(new TextSegment(text[(i + 2)..close], true, FontSizePoints: fontSize));
                    i = close + 2;
                    continue;
                }
            }
            if (text[i] == '*' && (i + 1 >= text.Length || text[i + 1] != '*'))
            {
                var close = text.IndexOf('*', i + 1);
                if (close > i + 1)
                {
                    Flush();
                    segments.Add(new TextSegment(text[(i + 1)..close], baseBold, Italic: true, FontSizePoints: fontSize));
                    i = close + 1;
                    continue;
                }
            }
            if (i + 1 < text.Length && text[i] == '~' && text[i + 1] == '~')
            {
                var close = text.IndexOf("~~", i + 2, StringComparison.Ordinal);
                if (close > i + 2)
                {
                    Flush();
                    segments.Add(new TextSegment(text[(i + 2)..close], baseBold, FontSizePoints: fontSize, Strikethrough: true));
                    i = close + 2;
                    continue;
                }
            }
            if (text[i] == '`')
            {
                var close = text.IndexOf('`', i + 1);
                if (close > i + 1)
                {
                    Flush();
                    segments.Add(new TextSegment(text[(i + 1)..close], baseBold, FontFamily: "Consolas", FontSizePoints: fontSize));
                    i = close + 1;
                    continue;
                }
            }
            plain.Append(text[i++]);
        }
        Flush();
        return segments;
    }

    private static void NormalizeDrawing(MainDocumentPart main, W.Drawing drawing)
    {
        if (drawing.GetFirstChild<DW.Inline>() == null && drawing.GetFirstChild<DW.Anchor>() is { } anchor)
        {
            var extent = anchor.GetFirstChild<DW.Extent>()?.CloneNode(true);
            var docProps = anchor.GetFirstChild<DW.DocProperties>()?.CloneNode(true);
            var graphic = anchor.GetFirstChild<A.Graphic>()?.CloneNode(true);
            if (extent != null && graphic != null)
            {
                var inline = new DW.Inline(extent);
                if (docProps != null) inline.Append(docProps);
                inline.Append(graphic);
                drawing.RemoveAllChildren();
                drawing.Append(inline);
            }
        }
        var inlineNode = drawing.GetFirstChild<DW.Inline>();
        var pic = inlineNode?.Descendants<PIC.Picture>().FirstOrDefault();
        if (inlineNode == null || pic == null) return;
        pic.BlipFill?.SourceRectangle?.Remove();
        if (pic.ShapeProperties?.Transform2D is { } xfrm) { xfrm.Rotation = null; xfrm.HorizontalFlip = null; xfrm.VerticalFlip = null; }
        pic.ShapeProperties?.GetFirstChild<A.EffectList>()?.Remove();
        var blip = inlineNode.Descendants<A.Blip>().FirstOrDefault();
        foreach (var b in inlineNode.Descendants<A.Blip>()) b.RemoveAllChildren();
        int pixelW = 0, pixelH = 0;
        if (blip?.Embed?.Value is { } relId && main.TryGetPartById(relId, out var part) && part is ImagePart imagePart)
        {
            using var raw = new MemoryStream();
            using (var s = imagePart.GetStream(FileMode.Open, FileAccess.Read))
            {
                var buf = new byte[8192]; int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    if (raw.Length + n > PictureCodec.MaxBytes) throw new InvalidDataException("图片超过 16 MB。");
                    raw.Write(buf, 0, n);
                }
            }
            var bytes = raw.ToArray();
            var compatible = false;
            if (imagePart.ContentType is "image/png" or "image/jpeg")
            {
                try { compatible = PictureCodec.FromBytes(bytes).ContentType == imagePart.ContentType; }
                catch (Exception) { compatible = false; }
            }
            if (!compatible)
            {
                using var ms = new MemoryStream(bytes);
                var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                BitmapSource frame = decoder.Frames[0];
                if ((long)frame.PixelWidth * frame.PixelHeight > 16000000)
                {
                    var ratio = Math.Sqrt(15000000.0 / ((double)frame.PixelWidth * frame.PixelHeight));
                    frame = new TransformedBitmap(frame, new ScaleTransform(ratio, ratio));
                }
                pixelW = frame.PixelWidth; pixelH = frame.PixelHeight;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(frame));
                using var png = new MemoryStream();
                encoder.Save(png);
                var pngPart = main.AddImagePart(ImagePartType.Png);
                png.Position = 0;
                pngPart.FeedData(png);
                blip.Embed = main.GetIdOfPart(pngPart);
            }
        }
        var ext = inlineNode.Extent;
        if (ext == null) { ext = new DW.Extent(); inlineNode.PrependChild(ext); }
        double wPt = ext.Cx?.Value is long cx && cx > 0 ? cx / 12700.0 : pixelW > 0 ? pixelW * 0.75 : 144.0;
        double hPt = ext.Cy?.Value is long cy && cy > 0 ? cy / 12700.0 : pixelH > 0 ? pixelH * 0.75 : 144.0;
        if (wPt > 720 || hPt > 720)
        {
            var scale = 720.0 / Math.Max(wPt, hPt);
            wPt *= scale; hPt *= scale;
        }
        wPt = Math.Clamp(wPt, 1.0, 720.0); hPt = Math.Clamp(hPt, 1.0, 720.0);
        ext.Cx = (long)Math.Round(wPt * 12700.0);
        ext.Cy = (long)Math.Round(hPt * 12700.0);
    }

    private static DocumentTable ReadTableLenient(MainDocumentPart main, W.Table table, PageLayout page)
    {
        try { return ReadTable(main, table); }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException) { }
        if (table.Descendants<W.Table>().Any()) throw new NotSupportedException("嵌套表格。");
        var rawRows = table.Elements<W.TableRow>().ToList();
        if (rawRows.Count < 1 || rawRows.Count > TableBridge.MaxRows) throw new InvalidDataException("表格行数超出范围。");
        var gridWidths = table.GetFirstChild<W.TableGrid>()?.Elements<W.GridColumn>()
            .Select(c => int.TryParse(c.Width?.Value, NumberStyles.Integer, Inv, out var w) && w > 0 ? w / 20.0 : 0.0)
            .Where(w => w > 0).ToList() ?? new List<double>();
        var maxCols = Math.Max(gridWidths.Count, rawRows.Max(r => r.Elements<W.TableCell>().Sum(c => Math.Max(1, c.GetFirstChild<W.TableCellProperties>()?.GridSpan?.Val?.Value ?? 1))));
        if (maxCols < 1 || maxCols > TableBridge.MaxColumns || rawRows.Count * maxCols > TableBridge.MaxCells)
            throw new InvalidDataException("表格尺寸超出范围。");
        if (gridWidths.Count != maxCols)
        {
            var firstCells = rawRows[0].Elements<W.TableCell>().ToList();
            if (firstCells.Count == maxCols && firstCells.All(c => (c.GetFirstChild<W.TableCellProperties>()?.GridSpan?.Val?.Value ?? 1) == 1))
            {
                var cellWidths = firstCells.Select(c =>
                {
                    var tcW = c.GetFirstChild<W.TableCellProperties>()?.TableCellWidth;
                    return tcW?.Type?.Value == W.TableWidthUnitValues.Dxa && int.TryParse(tcW.Width?.Value, NumberStyles.Integer, Inv, out var tw) && tw > 0 ? tw / 20.0 : 0.0;
                }).ToList();
                if (cellWidths.All(w => w > 0)) gridWidths = cellWidths;
            }
        }
        var bodyWidth = Math.Max(maxCols * 18.0, TableBridge.BodyWidthPoints(page));
        List<double> widths;
        if (gridWidths.Count == maxCols)
        {
            widths = gridWidths.Select(w => Math.Round(Math.Clamp(w, 18.0, TableBridge.MaxWidthPoints) * 20) / 20.0).ToList();
            var sum = widths.Sum();
            if (sum > TableBridge.MaxWidthPoints)
                widths = widths.Select(w => Math.Round(Math.Max(18.0, w * (bodyWidth / sum)) * 20) / 20.0).ToList();
        }
        else
        {
            var colTwips = Math.Max(360, (int)Math.Floor(bodyWidth * 20 / maxCols));
            widths = Enumerable.Repeat(colTwips / 20.0, maxCols).ToList();
        }
        var rows = new List<DocumentRow>();
        foreach (var rawRow in rawRows)
        {
            var cells = new List<DocumentCell>();
            var used = 0;
            foreach (var rawCell in rawRow.Elements<W.TableCell>())
            {
                if (used >= maxCols) break;
                var span = Math.Clamp(rawCell.GetFirstChild<W.TableCellProperties>()?.GridSpan?.Val?.Value ?? 1, 1, maxCols - used);
                var cellNumbering = new NumberingReader(main);
                var cellParas = rawCell.Descendants<W.Paragraph>().Where(p => !p.Ancestors<W.TextBoxContent>().Any())
                    .Select(p => ReadParagraphLenient(main, p, cellNumbering, null) with { ListKind = ListKind.None, ListId = 0, ListStart = 1 })
                    .ToList();
                if (cellParas.Count == 0) cellParas.Add(new TextParagraph(ParagraphAlignment.Left, new()));
                cells.Add(new DocumentCell(cellParas, span));
                used += span;
            }
            while (used < maxCols) { cells.Add(new DocumentCell(new() { new TextParagraph(ParagraphAlignment.Left, new()) }, 1)); used++; }
            rows.Add(new DocumentRow(cells));
        }
        var jc = table.GetFirstChild<W.TableProperties>()?.TableJustification?.Val?.Value;
        var align = jc == W.TableRowAlignmentValues.Center ? TableAlignment.Center : jc == W.TableRowAlignmentValues.Right ? TableAlignment.Right : TableAlignment.Left;
        var model = new DocumentTable(widths, rows, null, align);
        TableBridge.Validate(model);
        return model;
    }

    private static TextParagraph ReadParagraphLenient(MainDocumentPart main, W.Paragraph p, NumberingReader numbering, CompatStats? stats)
    {
        try { return ReadParagraph(main, p, numbering); }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException) { }
        try { p.ParagraphProperties?.NumberingProperties?.Remove(); return ReadParagraph(main, p, numbering); }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException) { }
        if (stats != null) stats.Paragraphs++;
        var text = string.Concat(p.Descendants<W.Text>().Select(t => t.Text));
        var jc = p.ParagraphProperties?.Justification?.Val?.Value;
        var alignment = jc == W.JustificationValues.Center ? ParagraphAlignment.Center : jc == W.JustificationValues.Right ? ParagraphAlignment.Right
            : jc == W.JustificationValues.Both ? ParagraphAlignment.Justify : ParagraphAlignment.Left;
        return new TextParagraph(alignment, text.Length == 0 ? new List<TextSegment>() : new List<TextSegment> { new(text, false) });
    }

    // Use the section that covers the most body blocks; margins/columns/gutter are read leniently.
    private static PageLayout ChooseCompatPage(W.Body body, CompatStats stats)
    {
        var sections = new List<(W.SectionProperties Section, int Count)>(); var count = 0;
        foreach (var element in body.ChildElements)
        {
            if (element is W.Paragraph p) { count++; if (p.ParagraphProperties?.SectionProperties is { } s) { sections.Add((s, count)); count = 0; } }
            else if (element is W.Table) count++;
            else if (element is W.SectionProperties last) { sections.Add((last, count)); count = 0; }
        }
        if (sections.Count == 0) return PageLayout.Default;
        string Signature(W.SectionProperties s) => s.GetFirstChild<W.PageSize>()?.OuterXml + s.GetFirstChild<W.PageMargin>()?.OuterXml;
        stats.Sections = sections.Select(s => Signature(s.Section)).Distinct().Count() > 1;
        var chosen = sections.OrderByDescending(s => s.Count).First().Section;
        try { return ReadSectionPage(chosen, true); }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or ArgumentException) { stats.Sections = true; return PageLayout.Default; }
    }
}
