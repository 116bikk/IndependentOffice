using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace IndependentOffice.Writer;
public partial class MainWindow
{
    internal void EditTable(TableEdit edit)
    {
        var cell = CellAt(Editor.Selection.Start);
        if (!Editor.Selection.IsEmpty || cell?.Parent is not TableRow row || row.Parent is not TableRowGroup group || group.Parent is not Table table || table.Parent is not FlowDocument)
            throw new InvalidOperationException("请将光标放在要操作的表格单元格内，并取消文字选区。");
        var rowIndex = group.Rows.IndexOf(row); var columnIndex = row.Cells.IndexOf(cell);
        var candidate = TableEditing.Apply(TableBridge.FromFlow(table), rowIndex, columnIndex, edit);
        var replacement = candidate == null ? null : TableBridge.ToFlow(candidate);
        Editor.BeginChange();
        try
        {
            if (replacement != null)
            {
                Editor.Document.Blocks.InsertBefore(table, replacement); Editor.Document.Blocks.Remove(table);
                var focusRow = edit == TableEdit.RowAfter ? rowIndex + 1 : rowIndex;
                var focusColumn = edit == TableEdit.ColumnAfter ? columnIndex + 1 : columnIndex;
                // Column index is the physical cell in the edited row. A horizontally
                // merged row has fewer cells than the grid, so clamp to that row.
                var targetRow = replacement.RowGroups[0].Rows[Math.Min(focusRow, candidate!.Rows.Count - 1)];
                var target = targetRow.Cells[Math.Min(focusColumn, targetRow.Cells.Count - 1)];
                Editor.CaretPosition = target.Blocks.FirstBlock.ContentStart;
            }
            else
            {
                var target = Editor.Document.Blocks.OfType<Paragraph>().FirstOrDefault(p => p.ElementStart.CompareTo(table.ElementEnd) >= 0) ??
                    Editor.Document.Blocks.OfType<Paragraph>().LastOrDefault(p => p.ElementEnd.CompareTo(table.ElementStart) <= 0);
                if (target == null) { target = new Paragraph { Margin = new Thickness(0) }; Editor.Document.Blocks.InsertAfter(table, target); }
                Editor.Document.Blocks.Remove(table); Editor.CaretPosition = target.ContentStart;
            }
        }
        finally { Editor.EndChange(); }
        Editor.Focus(); UpdateTableState();
    }
    private void UpdateTableState()
    {
        if (TableActionsButton?.ContextMenu == null || Editor == null) return;
        var enabled = Editor.Selection.IsEmpty && CellAt(Editor.Selection.Start) != null;
        foreach (var item in TableActionsButton.ContextMenu.Items.OfType<MenuItem>().Where(i => i.Tag is TableEdit)) item.IsEnabled = enabled;
    }
    private void TableMenuClick(object sender, RoutedEventArgs e)
    {
        UpdateTableState(); var menu = TableActionsButton.ContextMenu!;
        menu.PlacementTarget = TableActionsButton; menu.Placement = PlacementMode.Bottom; menu.IsOpen = true;
    }
    private void TableEditClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: TableEdit edit }) return;
        try { EditTable(edit); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "表格操作未完成"); }
    }
}
