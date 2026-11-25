using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;

namespace IndependentOffice.Writer;
public partial class MainWindow
{
    internal static TableCell? CellAt(TextPointer pointer)
    {
        for (DependencyObject? node = pointer.Parent; node != null; node = (node as FrameworkContentElement)?.Parent)
            if (node is TableCell cell) return cell;
        return null;
    }
    internal void InsertTable(int rows, int columns)
    {
        if (BlockStoryObjects("插入表格")) return;
        var width = TableBridge.BodyWidthPoints(DocumentPage.Get(Editor.Document));
        var table = TableBridge.ToFlow(TableBridge.Create(rows, columns, width), width);
        var paragraph = Editor.Selection.Start.Paragraph;
        if (!Editor.Selection.IsEmpty || paragraph?.Parent is not FlowDocument)
            throw new InvalidOperationException("请将光标放在表格和列表外的普通段落中，再插入表格。");
        Editor.BeginChange();
        try
        {
            Editor.Document.Blocks.InsertAfter(paragraph, table);
            if (table.NextBlock == null) Editor.Document.Blocks.Add(new Paragraph { Margin = new Thickness(0) });
            Editor.CaretPosition = table.RowGroups[0].Rows[0].Cells[0].Blocks.FirstBlock.ContentStart;
        }
        finally { Editor.EndChange(); }
        Editor.Focus();
    }
    private bool TableKey(KeyEventArgs e)
    {
        if (!Editor.IsKeyboardFocusWithin || e.Key != Key.Tab) return false;
        var cell = CellAt(Editor.Selection.Start); if (cell == null) return false;
        if (Keyboard.Modifiers == ModifierKeys.Control) { Editor.Selection.Text = "\t"; return true; }
        if (Keyboard.Modifiers != ModifierKeys.None && Keyboard.Modifiers != ModifierKeys.Shift) return false;
        return MoveTableCell(Keyboard.Modifiers == ModifierKeys.Shift);
    }
    internal bool MoveTableCell(bool previous)
    {
        var cell = CellAt(Editor.Selection.Start); if (cell == null) return false;
        var table = ((TableRowGroup)((TableRow)cell.Parent).Parent).Parent as Table;
        var cells = table!.RowGroups.SelectMany(g => g.Rows.SelectMany(r => r.Cells)).ToList();
        var index = cells.IndexOf(cell) + (previous ? -1 : 1);
        if (index >= 0 && index < cells.Count) Editor.CaretPosition = cells[index].Blocks.FirstBlock.ContentStart;
        else if (previous && table.PreviousBlock is Paragraph before) Editor.CaretPosition = before.ContentEnd;
        else if (!previous && table.NextBlock is Paragraph after) Editor.CaretPosition = after.ContentStart;
        return true;
    }
    private void InsertTableClick(object sender, RoutedEventArgs e)
    {
        var dialog = new Window { Owner = this, Title = "插入表格", Width = 380, Height = 320, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = System.Windows.Media.Brushes.WhiteSmoke };
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = "在当前段落后插入表格", Margin = new Thickness(0,0,0,12) });
        TextBox Field(string label, string initial)
        {
            panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0,4,0,4) });
            var box = new TextBox { Text = initial, Padding = new Thickness(6) };
            System.Windows.Automation.AutomationProperties.SetName(box, label); panel.Children.Add(box); return box;
        }
        var rows = Field("行数（1–50）", "2"); var columns = Field("列数（1–12）", "2");
        var error = new TextBlock { Foreground = System.Windows.Media.Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,8) }; panel.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消", IsCancel = true, Padding = new Thickness(14,5,14,5) };
        var apply = new Button { Content = "插入", IsDefault = true, Padding = new Thickness(14,5,14,5), Margin = new Thickness(10,0,0,0) };
        apply.Click += (_, _) => {
            if (!int.TryParse(rows.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var r) || !int.TryParse(columns.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var c))
            { error.Text = "请输入有效的整数行列数。"; return; }
            try { InsertTable(r,c); dialog.DialogResult = true; } catch (Exception ex) { error.Text = ex.Message; }
        };
        buttons.Children.Add(cancel); buttons.Children.Add(apply); panel.Children.Add(buttons); dialog.Content = panel;
        dialog.Loaded += (_, _) => { rows.Focus(); rows.SelectAll(); }; dialog.ShowDialog(); Editor.Focus();
    }
}
