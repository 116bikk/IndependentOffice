using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Xml;

namespace IndependentOffice.Writer;

public static class Hyperlinks
{
    private const string PayloadPrefix = "io-link:";
    private static readonly Regex FileName = new(@"^[^\\/:*?""<>|\s]{1,240}\.(?:docx|doc|pdf|txt|png|jpe?g|xlsx|pptx|odt|rtf|html?|wps|wpt)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    public static HyperlinkData ParseTarget(string input, string? tooltip)
    {
        var text = input.Trim();
        tooltip = string.IsNullOrWhiteSpace(tooltip) ? null : tooltip.Trim();
        if (text.Length is < 1 or > 2048) throw new InvalidDataException("链接目标须为 1–2048 个字符。");
        if (text.Any(char.IsControl)) throw new InvalidDataException("链接目标不能包含控制字符。");
        if (tooltip is { Length: > 512 } || tooltip?.Any(char.IsControl) == true)
            throw new InvalidDataException("屏幕提示最长 512 个字符，且不能包含控制字符。");
        VerifyXml(text);
        if (tooltip != null) VerifyXml(tooltip);
        if (text[0] == '#')
        {
            var anchor = text[1..];
            if (anchor.Length is < 1 or > 255 || anchor.Any(char.IsWhiteSpace))
                throw new InvalidDataException("文档内位置须为 1–255 个不含空白的字符，例如 #概述。");
            return new HyperlinkData(HyperlinkKind.Internal, anchor, anchor, tooltip, true);
        }
        if (text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var mail) || !mail.Scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase) || text.Length <= "mailto:".Length)
                throw new InvalidDataException("请输入 mailto: 开头的邮箱链接。");
            return new HyperlinkData(HyperlinkKind.Mail, mail.AbsoluteUri, Tooltip: tooltip, History: true);
        }
        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var web) || web.Scheme is not ("http" or "https") || string.IsNullOrEmpty(web.Host))
                throw new InvalidDataException("请输入完整的 http 或 https 网址。");
            return new HyperlinkData(HyperlinkKind.Web, web.AbsoluteUri, Tooltip: tooltip, History: true);
        }
        if (IsFileTarget(text)) return new HyperlinkData(HyperlinkKind.File, text, Tooltip: tooltip, History: true);
        throw new InvalidDataException("请输入 http(s) 网址、mailto 邮箱、文件路径，或以 # 开头的文档内位置。");
    }

    public static void Validate(HyperlinkData link, string display, bool fromUser)
    {
        if (!Enum.IsDefined(link.Kind)) throw new InvalidDataException("超链接类型无效。");
        if (link.Kind == HyperlinkKind.Preserved)
        {
            if (fromUser) throw new InvalidDataException("不能新建尚未支持的超链接类型。");
            if (string.IsNullOrEmpty(link.PreservedMarkup) || link.PreservedMarkup.Length > 262144)
                throw new InvalidDataException("超链接保留数据无效。");
            CheckOptional(link);
            return;
        }
        if (link.PreservedMarkup != null || link.PreservedText != null || link.PreservedRelationshipTarget != null)
            throw new InvalidDataException("超链接保留数据无效。");
        var limit = fromUser ? 2000 : 8000;
        if (display.Length > limit || (fromUser && display.Length == 0))
            throw new InvalidDataException(fromUser ? "显示文字须为 1–2000 个字符。" : "显示文字过长。");
        if (display.Any(c => char.IsControl(c) && c is not '\n' and not '\t' and not '\r'))
            throw new InvalidDataException("显示文字含有不支持的控制字符。");
        VerifyXml(display.Replace("\r", " ").Replace("\n", " ").Replace("\t", " "));
        if (link.Target.Length is < 1 or > 2048 || link.Target.Any(char.IsControl))
            throw new InvalidDataException("超链接目标无效。");
        VerifyXml(link.Target);
        switch (link.Kind)
        {
            case HyperlinkKind.Web:
                if (!Uri.TryCreate(link.Target, UriKind.Absolute, out var web) || web.Scheme is not ("http" or "https"))
                    throw new InvalidDataException("网页链接须为 http 或 https。");
                break;
            case HyperlinkKind.Mail:
                if (!Uri.TryCreate(link.Target, UriKind.Absolute, out var mail) || !mail.Scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("邮箱链接须以 mailto: 开头。");
                break;
            case HyperlinkKind.File:
            case HyperlinkKind.External:
                break;
            case HyperlinkKind.Internal:
                if (string.IsNullOrEmpty(link.Anchor) || link.Anchor != link.Target || link.Anchor.Any(char.IsWhiteSpace) || link.Anchor.Length > 255)
                    throw new InvalidDataException("文档内位置无效。");
                break;
            default:
                throw new InvalidDataException("超链接类型无效。");
        }
        CheckOptional(link);
    }

    public static HyperlinkKind ClassifyTarget(string target)
    {
        if (Uri.TryCreate(target, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme is "http" or "https") return HyperlinkKind.Web;
            if (uri.Scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase)) return HyperlinkKind.Mail;
            if (uri.Scheme == "file") return HyperlinkKind.File;
            return HyperlinkKind.External;
        }
        return HyperlinkKind.File;
    }

    public static string EditTarget(HyperlinkData data) => data.Kind == HyperlinkKind.Internal ? "#" + data.Anchor : data.Target;

    public static Hyperlink Build(string display, HyperlinkData data, TextSegment style)
    {
        var link = new Hyperlink();
        Stamp(link, data);
        AppendText(link, style with { Text = display, Link = data });
        if (!link.Inlines.Any()) link.Inlines.Add(new Run(""));
        return link;
    }

    public static Hyperlink Insert(string display, HyperlinkData data, TextSegment style, TextPointer position)
    {
        var link = new Hyperlink(new Run(), position);
        link.Inlines.Clear();
        Stamp(link, data);
        AppendText(link, style with { Text = display, Link = data });
        if (!link.Inlines.Any()) link.Inlines.Add(new Run(""));
        return link;
    }

    public static void AppendText(Hyperlink link, TextSegment segment)
    {
        var lines = segment.Text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                var breakInline = new LineBreak();
                ApplyStyle(breakInline, segment);
                link.Inlines.Add(breakInline);
            }
            if (lines[i].Length == 0) continue;
            var run = new Run(lines[i]);
            ApplyStyle(run, segment);
            link.Inlines.Add(run);
        }
    }

    public static HyperlinkData Read(Hyperlink link)
    {
        if (link.TargetName is string payload && payload.StartsWith(PayloadPrefix, StringComparison.Ordinal))
        {
            try
            {
                var data = JsonSerializer.Deserialize<HyperlinkData>(payload[PayloadPrefix.Length..]) ?? throw new JsonException();
                Validate(data, "x", false);
                return data;
            }
            catch (JsonException ex) { throw new InvalidDataException("超链接数据无效。", ex); }
        }
        if (link.NavigateUri is { } uri)
        {
            var kind = ClassifyTarget(uri.OriginalString);
            var frame = string.IsNullOrEmpty(link.TargetName) ? null : link.TargetName;
            var data = kind == HyperlinkKind.Internal
                ? new HyperlinkData(HyperlinkKind.Internal, uri.OriginalString.TrimStart('#'), uri.OriginalString.TrimStart('#'), History: true, TargetFrame: frame)
                : new HyperlinkData(kind, uri.OriginalString, History: true, TargetFrame: frame);
            Validate(data, "x", false);
            return data;
        }
        throw new NotSupportedException("当前不支持没有目标的超链接。");
    }

    public static Hyperlink? Containing(TextPointer? pointer)
    {
        for (DependencyObject? current = pointer?.Parent; current != null; current = (current as FrameworkContentElement)?.Parent ?? (current as FrameworkElement)?.Parent)
            if (current is Hyperlink link) return link;
        return null;
    }

    // The caret at a hyperlink edge often normalizes to the position just outside it.
    // That position still belongs to the link for edit and right-click.
    public static Hyperlink? At(FlowDocument document, TextPointer pointer)
    {
        return Containing(pointer) ?? Covering(document, pointer) ?? Adjacent(pointer);
    }

    public static Hyperlink? Covering(FlowDocument document, TextPointer pointer)
    {
        foreach (var paragraph in DocumentBridge.Paragraphs(document))
            foreach (var link in Walk(paragraph.Inlines))
                if (pointer.CompareTo(link.ContentStart) >= 0 && pointer.CompareTo(link.ContentEnd) <= 0)
                    return link;
        return null;
    }

    public static Hyperlink? Adjacent(TextPointer pointer) =>
        Neighbor(pointer, LogicalDirection.Forward) ?? Neighbor(pointer, LogicalDirection.Backward);

    // The caret at the end of the run before a hyperlink reports forward context
    // ElementEnd (the run closing), not ElementStart of the hyperlink. Skip those
    // closing or opening edges, and stop at the first text so a caret inside a word
    // does not adopt a link further away.
    private static Hyperlink? Neighbor(TextPointer pointer, LogicalDirection direction)
    {
        var cursor = pointer;
        for (var step = 0; step < 8 && cursor != null; step++)
        {
            var context = cursor.GetPointerContext(direction);
            if (context == TextPointerContext.Text || context == TextPointerContext.None) return null;
            var entering = direction == LogicalDirection.Forward
                ? context == TextPointerContext.ElementStart
                : context == TextPointerContext.ElementEnd;
            if (entering)
                return cursor.GetAdjacentElement(direction) as Hyperlink;
            var next = cursor.GetNextContextPosition(direction);
            if (next == null || next.CompareTo(cursor) == 0) return null;
            cursor = next;
        }
        return null;
    }

    public static IEnumerable<Hyperlink> Walk(InlineCollection inlines)
    {
        foreach (var inline in inlines)
        {
            if (inline is Hyperlink link) yield return link;
            else if (inline is Span span)
                foreach (var nested in Walk(span.Inlines)) yield return nested;
        }
    }

    public static void Open(Hyperlink link)
    {
        var data = Read(link);
        var kind = data.Kind == HyperlinkKind.Preserved ? ClassifyTarget(data.Target) : data.Kind;
        if (kind is not (HyperlinkKind.Web or HyperlinkKind.Mail))
            throw new InvalidOperationException("文件路径、文档内位置和尚未支持的链接只保存在文档中，不会从这里打开。");
        if (!Uri.TryCreate(data.Target, UriKind.Absolute, out var uri))
            throw new InvalidOperationException("这个链接没有可打开的地址。");
        if (kind == HyperlinkKind.Web && uri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("只能打开 http 或 https 链接。");
        if (kind == HyperlinkKind.Mail && !uri.Scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("只能打开 mailto 链接。");
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    internal static void Stamp(Hyperlink link, HyperlinkData data)
    {
        Validate(data, "x", false);
        link.TargetName = PayloadPrefix + JsonSerializer.Serialize(data);
        var tip = !string.IsNullOrEmpty(data.Tooltip) ? data.Tooltip
            : data.Kind == HyperlinkKind.Internal ? "文档内位置：" + data.Anchor
            : data.Kind == HyperlinkKind.Preserved ? (string.IsNullOrEmpty(data.Target) ? "尚未支持的超链接，保存时保留原标记" : data.Target)
            : data.Target;
        link.ToolTip = tip;
        AutomationProperties.SetName(link, "超链接");
        link.Foreground = new SolidColorBrush(Color.FromRgb(0x05, 0x63, 0xC1));
        link.TextDecorations = TextDecorations.Underline;
        link.Cursor = Cursors.Hand;
        if (data.Kind != HyperlinkKind.Preserved && data.Kind != HyperlinkKind.Internal &&
            Uri.TryCreate(data.Target, UriKind.Absolute, out var uri))
            link.NavigateUri = uri;
        else if (data.Kind == HyperlinkKind.Internal && Uri.TryCreate("#" + data.Anchor, UriKind.Relative, out var anchor))
            link.NavigateUri = anchor;
    }

    private static void ApplyStyle(Inline inline, TextSegment segment)
    {
        inline.FontWeight = segment.Bold ? FontWeights.Bold : FontWeights.Normal;
        inline.FontStyle = segment.Italic ? FontStyles.Italic : FontStyles.Normal;
        inline.TextDecorations = segment.Underline ? TextDecorations.Underline : new TextDecorationCollection();
        inline.FontFamily = new FontFamily(string.IsNullOrWhiteSpace(segment.FontFamily) ? "Microsoft YaHei" : segment.FontFamily);
        inline.FontSize = (segment.FontSizePoints < 1 ? 13.5 : segment.FontSizePoints) * 4 / 3;
    }

    private static void CheckOptional(HyperlinkData link)
    {
        if (link.Tooltip is { Length: > 512 } || link.Anchor is { Length: > 255 } || link.TargetFrame is { Length: > 64 } || link.DocLocation is { Length: > 255 })
            throw new InvalidDataException("超链接附加信息超出支持长度。");
        if (link.Tooltip?.Any(char.IsControl) == true || link.Anchor?.Any(char.IsControl) == true || link.TargetFrame?.Any(char.IsControl) == true || link.DocLocation?.Any(char.IsControl) == true)
            throw new InvalidDataException("超链接附加信息含有控制字符。");
        if (link.Tooltip != null) VerifyXml(link.Tooltip);
        if (link.Anchor != null) VerifyXml(link.Anchor);
        if (link.TargetFrame != null) VerifyXml(link.TargetFrame);
        if (link.DocLocation != null) VerifyXml(link.DocLocation);
        if (link.PreservedRelationshipTarget is { Length: > 2048 }) throw new InvalidDataException("超链接目标无效。");
    }

    private static bool IsFileTarget(string text)
    {
        if (text.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == "file";
        if (text.StartsWith(@"\\", StringComparison.Ordinal)) return true;
        if (text.Length >= 3 && char.IsLetter(text[0]) && text[1] == ':' && (text[2] == '\\' || text[2] == '/')) return true;
        if (text.StartsWith("./", StringComparison.Ordinal) || text.StartsWith("../", StringComparison.Ordinal) ||
            text.StartsWith(@".\", StringComparison.Ordinal) || text.StartsWith(@"..\", StringComparison.Ordinal)) return true;
        if ((text.Contains('/') || text.Contains('\\')) && !text.Contains(':')) return true;
        return FileName.IsMatch(text);
    }

    private static void VerifyXml(string text)
    {
        try { XmlConvert.VerifyXmlChars(text); }
        catch (XmlException ex) { throw new InvalidDataException("超链接含有无效字符。", ex); }
    }
}
