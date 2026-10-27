using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace IndependentOffice.Writer;
public partial class ParagraphDialog : Window
{
    private readonly MainWindow editor;
    public ParagraphDialog(MainWindow editor, List<TextParagraph> paragraphs)
    {
        InitializeComponent(); this.editor = editor;
        Scope.Text = $"应用于 {paragraphs.Count} 个段落。空白字段保持各段原值；单位为磅。固定行距过小可能遮挡文字。";
        void Fill(TextBox box, Func<TextParagraph, double> get) {
            var values = paragraphs.Select(get).Distinct().ToList();
            box.Text = values.Count == 1 ? values[0].ToString("0.##", CultureInfo.InvariantCulture) : "";
        }
        Fill(Before, p => p.SpaceBefore); Fill(After, p => p.SpaceAfter); Fill(LeftValue, p => p.LeftIndent);
        Fill(Right, p => p.RightIndent); Fill(First, p => p.FirstLineIndent); Fill(Line, p => p.ExactLineHeight);
        Loaded += (_, _) => { Before.Focus(); Before.SelectAll(); };
    }
    private void ApplyClick(object sender, RoutedEventArgs e)
    {
        var boxes = new[] { Before, After, LeftValue, Right, First, Line };
        var values = new double?[boxes.Length];
        for (int i = 0; i < boxes.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(boxes[i].Text)) continue;
            if (!double.TryParse(boxes[i].Text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            { Error.Text = "请输入数字或留空保持原值，例如 12、10.5、-18。"; boxes[i].Focus(); return; }
            values[i] = value;
        }
        if (!editor.ApplyParagraphLayout(values[0], values[1], values[2], values[3], values[4], values[5], out var error)) { Error.Text = error; return; }
        DialogResult = true;
    }
}

