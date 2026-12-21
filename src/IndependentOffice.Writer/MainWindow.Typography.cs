using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace IndependentOffice.Writer;

public partial class MainWindow
{
    private bool updatingTypography;
    private void InitializeTypography()
    {
        updatingTypography = true;
        FontChoice.ItemsSource = ChineseTypography.Fonts.Concat(Fonts.SystemFontFamilies.Select(f => f.Source)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)).Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
        SizeChoice.ItemsSource = ChineseTypography.Sizes.Select(s=>$"{s.Name} · {s.Points.ToString("0.#",CultureInfo.InvariantCulture)} 磅")
            .Concat(new[] { "8", "10", "11", "13.5", "20", "28", "48", "72" }).ToArray();
        updatingTypography = false;
    }
    private void UpdateTypographyState()
    {
        if (FontChoice == null || SizeChoice == null || ItalicButton == null || UnderlineButton == null) return;
        updatingTypography = true;
        try
        {
            var selection = Editor.Selection;
            ItalicButton.IsChecked = selection.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle style && style != FontStyles.Normal;
            var decorations = selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
            UnderlineButton.IsChecked = decorations?.Any(d => d.Location == TextDecorationLocation.Underline) == true;
            if (StrikeButton != null) StrikeButton.IsChecked = decorations?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true;
            if (ColorSwatch != null)
            {
                var fg = selection.GetPropertyValue(TextElement.ForegroundProperty) as SolidColorBrush;
                ColorSwatch.Background = fg != null && SelectedHyperlink() == null ? fg : Brushes.Black;
            }
            FontChoice.Text = selection.GetPropertyValue(TextElement.FontFamilyProperty) is FontFamily font ? font.Source : "";
            SizeChoice.Text = selection.GetPropertyValue(TextElement.FontSizeProperty) is double size ?
                ChineseTypography.Format(Math.Round(size * 0.75 * 2, MidpointRounding.AwayFromZero) / 2) : "";
        }
        finally { updatingTypography = false; }
    }
    internal void ClearFormatting()
    {
        Editor.BeginChange();
        try
        {
            Editor.Selection.ApplyPropertyValue(TextElement.FontWeightProperty, FontWeights.Normal);
            Editor.Selection.ApplyPropertyValue(TextElement.FontStyleProperty, FontStyles.Normal);
            if (SelectedHyperlink() == null)
            {
                Editor.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, new TextDecorationCollection());
                Editor.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, Brushes.Black);
            }
            Editor.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily("Microsoft YaHei"));
            Editor.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, 18.0);
        }
        finally { Editor.EndChange(); }
        TypographyStatus.Text = "已清除文字格式";
        Editor.Focus(); UpdateFormattingState();
    }
    internal void ToggleStrikethrough()
    {
        var current = Editor.Selection.GetPropertyValue(Inline.TextDecorationsProperty) as TextDecorationCollection;
        var hasUnderline = current?.Any(d => d.Location == TextDecorationLocation.Underline) == true;
        var hasStrike = current?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true;
        Editor.BeginChange();
        try { Editor.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, DocumentBridge.BuildDecorations(hasUnderline, !hasStrike)); }
        finally { Editor.EndChange(); }
        Editor.Focus(); UpdateTypographyState();
    }
    private void StrikethroughClick(object sender, RoutedEventArgs e) => ToggleStrikethrough();
    internal bool ApplyTextColor(string? hex)
    {
        var brush = string.IsNullOrWhiteSpace(hex) || hex.Equals("000000", StringComparison.OrdinalIgnoreCase)
            ? Brushes.Black : DocumentBridge.ParseHexBrush(hex.Trim().TrimStart('#'));
        if (brush == null) { TypographyStatus.Text = "文字颜色无效"; return false; }
        Editor.BeginChange();
        try { Editor.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, brush); }
        finally { Editor.EndChange(); }
        TypographyStatus.Text = brush == Brushes.Black ? "已恢复默认文字颜色" : "已应用文字颜色";
        Editor.Focus(); UpdateTypographyState();
        return true;
    }
    private void TextColorClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem item) ApplyTextColor(item.Tag as string);
    }
    internal bool ApplyHeadingStyle(int level)
    {
        if (level < 0 || level > 3) return false;
        var paragraphs = SelectedParagraphs();
        if (paragraphs.Count == 0) return false;
        var (bold, size, before, after) = level switch
        {
            1 => (true, 22.0, 12.0, 6.0),
            2 => (true, 18.0, 10.0, 4.0),
            3 => (true, 15.0, 8.0, 4.0),
            _ => (false, 13.5, 0.0, 0.0)
        };
        Editor.BeginChange();
        try
        {
            foreach (var p in paragraphs)
            {
                var range = new TextRange(p.ContentStart, p.ContentEnd);
                range.ApplyPropertyValue(TextElement.FontWeightProperty, bold ? FontWeights.Bold : FontWeights.Normal);
                range.ApplyPropertyValue(TextElement.FontSizeProperty, size * 4 / 3);
                var left = double.IsNaN(p.Margin.Left) ? 0 : p.Margin.Left;
                var right = double.IsNaN(p.Margin.Right) ? 0 : p.Margin.Right;
                range.ApplyPropertyValue(Block.MarginProperty, new Thickness(left, before * 4 / 3, right, after * 4 / 3));
            }
        }
        finally { Editor.EndChange(); }
        TypographyStatus.Text = level == 0 ? "已应用正文样式" : $"已应用标题 {level} 样式";
        RefreshDirtyState(); UpdateTitle(); UpdateDocumentInfo(); UpdateFormattingState(); Editor.Focus();
        return true;
    }
    private void HeadingStyleClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Tag: string raw } && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var level))
            ApplyHeadingStyle(level);
    }
    private void ClearFormattingClick(object sender, RoutedEventArgs e) => ClearFormatting();
    internal bool ApplyFontSize(double points)
    {
        if (!double.IsFinite(points) || points < 1 || points > 400 || Math.Abs(points * 2 - Math.Round(points * 2)) > 0.00001)
        { TypographyStatus.Text = "字号需为 1–400 磅，步长 0.5"; return false; }
        Editor.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, points * 4 / 3);
        TypographyStatus.Text = "文字 · 字号单位：磅"; Editor.Focus(); UpdateTypographyState(); return true;
    }
    internal bool ApplyFontFamily(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) { TypographyStatus.Text = "请选择或输入字体名称"; return false; }
        try
        {
            Editor.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily(name.Trim()));
            TypographyStatus.Text = "文字 · 缺失字体使用系统替代"; Editor.Focus(); UpdateTypographyState(); return true;
        }
        catch (ArgumentException) { TypographyStatus.Text = "字体名称无效"; return false; }
    }
    internal void CommitTypography(ComboBox combo, string text)
    {
        if (combo == FontChoice || combo.Tag as string == "Font") ApplyFontFamily(text);
        else if (ChineseTypography.TryParse(text, out var size)) ApplyFontSize(size);
        else TypographyStatus.Text = "请输入中文字号或磅值，例如 小四、四号、12 或 10.5";
    }
    private void TypographySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!updatingTypography && sender is ComboBox combo && combo.IsDropDownOpen && combo.IsKeyboardFocusWithin && combo.SelectedItem is string value)
            CommitTypography(combo, value);
    }
    private void TypographyKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is ComboBox combo) { CommitTypography(combo, combo.Text); e.Handled = true; }
        else if (e.Key == Key.Escape) { UpdateTypographyState(); Editor.Focus(); e.Handled = true; }
    }
}
