using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Navigation;

namespace IndependentOffice.Writer;

public partial class MainWindow
{
    private void OnHyperlinkNavigate(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if ((e.OriginalSource as Hyperlink ?? e.Source as Hyperlink) is not { } link) return;
        try
        {
            var data = Hyperlinks.Read(link);
            if (data.Kind == HyperlinkKind.Internal)
            {
                var label = DocumentBridge.Text(link.ContentStart, link.ContentEnd);
                if (!TryJumpToAnchor(data.Anchor ?? data.Target, label, link.ContentStart.Paragraph))
                    MessageBox.Show(this, $"未在文档中找到与“#{data.Anchor ?? data.Target}”匹配的标题或段落。", "超链接");
                return;
            }
            Hyperlinks.Open(link);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "超链接"); }
    }

    internal bool TryJumpToAnchor(string? anchor, string? displayText = null, Paragraph? sourceParagraph = null)
    {
        var candidates = new System.Collections.Generic.List<string>();
        var a = anchor?.TrimStart('#').Trim();
        if (!string.IsNullOrWhiteSpace(a)) candidates.Add(a);
        var label = displayText?.Split('\t')[0].Trim();
        if (!string.IsNullOrWhiteSpace(label) && !candidates.Contains(label, StringComparer.OrdinalIgnoreCase)) candidates.Add(label);
        if (candidates.Count == 0) return false;
        Paragraph? prefixMatch = null;
        foreach (var p in DocumentBridge.Paragraphs(Editor.Document))
        {
            if (ReferenceEquals(p, sourceParagraph)) continue;
            var text = DocumentBridge.Text(p.ContentStart, p.ContentEnd).Trim();
            if (text.Length == 0) continue;
            if (candidates.Any(c => string.Equals(text, c, StringComparison.OrdinalIgnoreCase)))
            {
                Editor.CaretPosition = p.ContentStart; p.BringIntoView(); Editor.Focus();
                return true;
            }
            prefixMatch ??= candidates.Any(c => text.StartsWith(c, StringComparison.OrdinalIgnoreCase)) ? p : null;
        }
        if (prefixMatch == null) return false;
        Editor.CaretPosition = prefixMatch.ContentStart; prefixMatch.BringIntoView(); Editor.Focus();
        return true;
    }

    internal Hyperlink? HyperlinkAt(TextPointer pointer) => Hyperlinks.At(Editor.Document, pointer);

    internal Hyperlink? SelectedHyperlink()
    {
        if (Editor.Selection.IsEmpty)
            return HyperlinkAt(Editor.CaretPosition) ?? (Editor.Selection.Start.CompareTo(Editor.CaretPosition) == 0 ? null : HyperlinkAt(Editor.Selection.Start));
        var start = Hyperlinks.Containing(Editor.Selection.Start) ?? Hyperlinks.Covering(Editor.Document, Editor.Selection.Start);
        if (start == null) return null;
        var end = Hyperlinks.Containing(Editor.Selection.End) ?? Hyperlinks.Covering(Editor.Document, Editor.Selection.End);
        if (end == null && Editor.Selection.End.GetPointerContext(LogicalDirection.Backward) == TextPointerContext.ElementEnd &&
            Editor.Selection.End.GetAdjacentElement(LogicalDirection.Backward) is Hyperlink adjacent)
            end = adjacent;
        end ??= Hyperlinks.Containing(Editor.Selection.End.GetPositionAtOffset(-1) ?? Editor.Selection.End);
        return ReferenceEquals(start, end) ? start : null;
    }

    internal void ApplyHyperlink(string display, string target, string? tooltip = null, Hyperlink? replace = null)
    {
        display = display.Replace("\r\n", "\n").Replace('\r', '\n');
        var data = Hyperlinks.ParseTarget(target, tooltip);
        Hyperlinks.Validate(data, display, true);
        var existing = replace ?? SelectedHyperlink();
        if (existing == null && SelectionCrossesHyperlink())
            throw new InvalidOperationException("选区跨越了超链接。请把光标放在链接内编辑，或只选择普通文字。");
        if (existing == null && SelectionContainsObject())
            throw new InvalidOperationException("超链接不能包含图片或公式。");
        var style = (existing == null ? StyleAt(Editor.Selection.Start) : StyleOf(existing)) with { Underline = true };
        Editor.BeginChange();
        try
        {
            Hyperlink created;
            if (existing != null)
            {
                // GetPositionAtOffset(1) is inside the link text, so SelectedHyperlink
                // already finds it. Removing that Hyperlink while the caret is inside
                // makes WPF split the element and leave the other half linked.
                var start = existing.ElementStart;
                var end = existing.ElementEnd;
                var outside = start.GetInsertionPosition(LogicalDirection.Backward) ?? start;
                Editor.Selection.Select(outside, outside);
                new TextRange(start, end).Text = "";
                if (existing.Parent != null)
                    (existing.SiblingInlines ?? throw new InvalidOperationException("找不到这段超链接。")).Remove(existing);
                var position = Editor.Selection.Start.GetInsertionPosition(LogicalDirection.Forward) ?? Editor.Selection.Start;
                created = Hyperlinks.Insert(display, data, style, position);
            }
            else
            {
                Editor.Selection.Text = "";
                var position = Editor.Selection.Start.GetInsertionPosition(LogicalDirection.Forward) ?? Editor.Selection.Start;
                created = Hyperlinks.Insert(display, data, style, position);
            }
            Editor.Selection.Select(created.ContentStart, created.ContentEnd);
        }
        finally { Editor.EndChange(); }
        Editor.Focus();
    }

    internal void RemoveHyperlink(Hyperlink link)
    {
        var parent = link.SiblingInlines ?? throw new InvalidOperationException("找不到这段超链接。");
        Editor.BeginChange();
        try
        {
            foreach (var child in link.Inlines.ToList())
            {
                link.Inlines.Remove(child);
                parent.InsertBefore(link, child);
            }
            parent.Remove(link);
        }
        finally { Editor.EndChange(); }
        Editor.Focus();
    }

    internal ContextMenu CreateEditorContextMenu(Hyperlink? link, bool inTable)
    {
        var menu = inTable ? CreateTableContextMenu() : new ContextMenu();
        if (link == null) return menu;
        var edit = new MenuItem { Header = "编辑超链接…" };
        edit.Click += (_, _) => { try { ShowHyperlinkDialog(link); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "超链接"); } };
        var remove = new MenuItem { Header = "删除超链接" };
        remove.Click += (_, _) => { try { RemoveHyperlink(link); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "超链接"); } };
        if (menu.Items.Count > 0) menu.Items.Insert(0, new Separator());
        menu.Items.Insert(0, remove);
        menu.Items.Insert(0, edit);
        return menu;
    }

    private void InsertHyperlinkClick(object sender, RoutedEventArgs e) => ShowHyperlinkDialog(SelectedHyperlink());

    private void ShowHyperlinkDialog(Hyperlink? link)
    {
        HyperlinkData? current = null;
        if (link != null)
        {
            try { current = Hyperlinks.Read(link); }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or System.Text.Json.JsonException) { current = null; }
        }
        var dialog = new Window
        {
            Owner = this, Title = link == null ? "插入超链接" : "编辑超链接", Width = 460, Height = current?.Kind == HyperlinkKind.Preserved ? 530 : 490,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = System.Windows.Media.Brushes.WhiteSmoke
        };
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = "显示文字、链接目标会写入 DOCX，关闭后重新打开仍然保留。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        TextBox Field(string label, string value, bool multiline)
        {
            panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 4) });
            var box = new TextBox { Text = value, Padding = new Thickness(7), AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multiline ? 56 : 0, MaxLength = multiline ? 2000 : label.StartsWith("屏幕", StringComparison.Ordinal) ? 512 : 2048 };
            System.Windows.Automation.AutomationProperties.SetName(box, label);
            panel.Children.Add(box);
            return box;
        }
        var display = Field("显示文字", link == null ? DocumentBridge.Text(Editor.Selection.Start, Editor.Selection.End).Replace("\r", "") : DocumentBridge.Text(link.ContentStart, link.ContentEnd), true);
        var target = Field("链接目标", current == null ? "" : Hyperlinks.EditTarget(current), false);
        panel.Children.Add(new TextBlock { Text = "http(s) 网址、mailto:、文件路径，或 #文档内位置", FontSize = 11, Foreground = System.Windows.Media.Brushes.DimGray });
        var tooltip = Field("屏幕提示（可留空）", current?.Tooltip ?? "", false);
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), FontSize = 11, Foreground = System.Windows.Media.Brushes.DimGray,
            Text = current?.Kind == HyperlinkKind.Preserved
                ? "这是尚未完整支持的链接。不改显示文字就保存时，会保留原来的标记。在这里改写目标后，会按普通超链接保存。Ctrl+单击只打开 http(s) 和 mailto。"
                : "Ctrl+单击打开 http(s) 和 mailto。文件路径和文档内位置只保存在文档中，不会从这里打开。" };
        panel.Children.Add(note);
        var error = new TextBlock { Foreground = System.Windows.Media.Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, MinHeight = 32, Margin = new Thickness(0, 8, 0, 0) };
        panel.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        if (link != null)
        {
            var remove = new Button { Content = "删除超链接", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 10, 0) };
            remove.Click += (_, _) => { try { RemoveHyperlink(link); dialog.DialogResult = true; } catch (Exception ex) { error.Text = ex.Message; } };
            buttons.Children.Add(remove);
        }
        buttons.Children.Add(new Button { Content = "取消", IsCancel = true, Padding = new Thickness(14, 6, 14, 6) });
        var apply = new Button { Content = link == null ? "插入" : "应用", IsDefault = true, Padding = new Thickness(14, 6, 14, 6), Margin = new Thickness(10, 0, 0, 0) };
        apply.Click += (_, _) =>
        {
            try
            {
                ApplyHyperlink(display.Text, target.Text, tooltip.Text, link);
                dialog.DialogResult = true;
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or NotSupportedException) { error.Text = ex.Message; }
        };
        buttons.Children.Add(apply);
        panel.Children.Add(buttons);
        dialog.Content = panel;
        dialog.Loaded += (_, _) => { target.Focus(); target.SelectAll(); };
        dialog.ShowDialog();
        Editor.Focus();
    }

    private static TextSegment StyleAt(TextPointer pointer)
    {
        var inline = pointer.Parent as Inline ?? pointer.GetAdjacentElement(LogicalDirection.Backward) as Inline ?? pointer.GetAdjacentElement(LogicalDirection.Forward) as Inline;
        if (inline is Hyperlink or null) return new TextSegment("", false, Underline: true);
        var points = inline.FontSize > 0 && !double.IsNaN(inline.FontSize) ? Math.Round(inline.FontSize * 0.75 * 2, MidpointRounding.AwayFromZero) / 2 : 13.5;
        return new TextSegment("", inline.FontWeight.ToOpenTypeWeight() >= 700, inline.FontStyle == FontStyles.Italic || inline.FontStyle == FontStyles.Oblique,
            true, inline.FontFamily?.Source ?? "Microsoft YaHei", points < 1 ? 13.5 : points);
    }

    private static TextSegment StyleOf(Hyperlink link)
    {
        var inline = link.Inlines.OfType<Run>().FirstOrDefault() as Inline ?? link.Inlines.FirstOrDefault() ?? link;
        var points = inline.FontSize > 0 && !double.IsNaN(inline.FontSize) ? Math.Round(inline.FontSize * 0.75 * 2, MidpointRounding.AwayFromZero) / 2 : 13.5;
        return new TextSegment("", inline.FontWeight.ToOpenTypeWeight() >= 700, inline.FontStyle == FontStyles.Italic || inline.FontStyle == FontStyles.Oblique,
            true, inline.FontFamily?.Source ?? "Microsoft YaHei", points < 1 ? 13.5 : points);
    }

    private bool SelectionContainsObject()
    {
        if (Editor.Selection.IsEmpty) return false;
        bool Hit(TextElement element) => element.ContentStart.CompareTo(Editor.Selection.End) < 0 && element.ContentEnd.CompareTo(Editor.Selection.Start) > 0;
        return DocumentBridge.Paragraphs(Editor.Document).Any(paragraph => Pictures(paragraph.Inlines).Any(Hit) || Equations(paragraph.Inlines).Any(Hit));
    }

    private bool SelectionCrossesHyperlink()
    {
        if (Editor.Selection.IsEmpty || SelectedHyperlink() != null) return false;
        return DocumentBridge.Paragraphs(Editor.Document).SelectMany(paragraph => Hyperlinks.Walk(paragraph.Inlines))
            .Any(link => link.ContentStart.CompareTo(Editor.Selection.End) < 0 && link.ContentEnd.CompareTo(Editor.Selection.Start) > 0);
    }
}
