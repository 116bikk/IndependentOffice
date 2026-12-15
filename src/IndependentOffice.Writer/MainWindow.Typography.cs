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
                Editor.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty, new TextDecorationCollection());
            Editor.Selection.ApplyPropertyValue(TextElement.FontFamilyProperty, new FontFamily("Microsoft YaHei"));
            Editor.Selection.ApplyPropertyValue(TextElement.FontSizeProperty, 18.0);
        }
        finally { Editor.EndChange(); }
        TypographyStatus.Text = "已清除文字格式";
        Editor.Focus(); UpdateFormattingState();
    }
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
