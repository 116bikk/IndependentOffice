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
        var replacement = candidate == null ? null : TableBridge.ToFlow(candidate, TableBridge.BodyWidthPoints(DocumentPage.Get(Editor.Document)));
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
        var cell = CellAt(Editor.Selection.Start);
        var inTable = cell != null;
        var editing = inTable && Editor.Selection.IsEmpty;
        var canMergeRight = editing && cell?.Parent is TableRow row && row.Cells.IndexOf(cell) + 1 < row.Cells.Count;
        var canSplit = editing && cell != null && cell.ColumnSpan > 1;
        foreach (var item in TableActionsButton.ContextMenu.Items.OfType<MenuItem>())
        {
            if (item.Tag is TableEdit edit)
                item.IsEnabled = edit == TableEdit.MergeRight ? canMergeRight : edit == TableEdit.SplitCell ? canSplit : editing;
            else if (item.Tag is TableAlignment || item.Tag as string == "fit") item.IsEnabled = inTable;
        }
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
    private void EditorContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        TextPointer? pointer = null;
        if (!double.IsNaN(e.CursorLeft) && !double.IsNaN(e.CursorTop))
        {
            try
            {
                var point = Editor.PointFromScreen(new Point(e.CursorLeft, e.CursorTop));
                pointer = Editor.GetPositionFromPoint(point, true);
            }
            catch (InvalidOperationException) { }
        }
        pointer ??= Editor.Selection.Start;
        var link = HyperlinkAt(pointer);
        var inTable = CellAt(pointer) != null;
        if (link == null && !inTable)
        {
            Editor.ContextMenu = null;
            e.Handled = true;
            return;
        }
        bool insideSelection = !Editor.Selection.IsEmpty && pointer.CompareTo(Editor.Selection.Start) >= 0 && pointer.CompareTo(Editor.Selection.End) <= 0;
        if (!insideSelection) Editor.CaretPosition = pointer.GetInsertionPosition(LogicalDirection.Forward) ?? pointer;
        Editor.ContextMenu = CreateEditorContextMenu(link, inTable);
    }
    internal ContextMenu CreateTableContextMenu()
    {
        var menu = new ContextMenu();
        void Command(string header, TableEdit edit)
        {
            var item = new MenuItem { Header = header, Tag = edit };
            item.Click += (_, _) => { try { RunTableCommand(edit); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "表格操作未完成"); } };
            menu.Items.Add(item);
        }
        Command("在上方插入行", TableEdit.RowBefore);
        Command("在下方插入行", TableEdit.RowAfter);
        Command("删除当前行", TableEdit.DeleteRow);
        menu.Items.Add(new Separator());
        var cell = CellAt(Editor.Selection.Start);
        void MergeCommand(string header, TableEdit edit, bool enabled)
        {
            var item = new MenuItem { Header = header, Tag = edit, IsEnabled = enabled };
            item.Click += (_, _) => { try { RunTableCommand(edit); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "表格操作未完成"); } };
            menu.Items.Add(item);
        }
        MergeCommand("向右合并单元格", TableEdit.MergeRight, cell?.Parent is TableRow row && row.Cells.IndexOf(cell) + 1 < row.Cells.Count);
        MergeCommand("拆分当前单元格", TableEdit.SplitCell, cell != null && cell.ColumnSpan > 1);
        menu.Items.Add(new Separator());
        var fit = new MenuItem { Header = "表格与正文同宽", Tag = "fit" };
        fit.Click += (_, _) => { try { FitTableToBody(); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "表格操作未完成"); } };
        menu.Items.Add(fit);
        void Align(string header, TableAlignment alignment)
        {
            var item = new MenuItem { Header = header, Tag = alignment };
            item.Click += (_, _) => { try { AlignTable(alignment); } catch (Exception ex) { MessageBox.Show(this, ex.Message, "表格操作未完成"); } };
            menu.Items.Add(item);
        }
        Align("表格左对齐", TableAlignment.Left);
        Align("表格居中", TableAlignment.Center);
        Align("表格右对齐", TableAlignment.Right);
        return menu;
    }
    internal void RunTableCommand(TableEdit edit)
    {
        if (!Editor.Selection.IsEmpty)
        {
            if (CellAt(Editor.Selection.Start) == null)
                throw new InvalidOperationException("请将光标放在表格单元格内，再执行表格操作。");
            Editor.CaretPosition = Editor.Selection.Start;
        }
        EditTable(edit);
    }
    internal void AlignTable(TableAlignment alignment)
    {
        var cell = CellAt(Editor.Selection.Start);
        if (cell?.Parent is not TableRow row || row.Parent is not TableRowGroup group || group.Parent is not Table table || table.Parent is not FlowDocument)
            throw new InvalidOperationException("请将光标放在表格内，再设置表格对齐。");
        var model = TableBridge.FromFlow(table);
        if (model.Alignment == alignment) return;
        int rowIndex = group.Rows.IndexOf(row), columnIndex = row.Cells.IndexOf(cell);
        var replacement = TableBridge.ToFlow(model with { Alignment = alignment }, TableBridge.BodyWidthPoints(DocumentPage.Get(Editor.Document)));
        Editor.BeginChange();
        try
        {
            Editor.Document.Blocks.InsertBefore(table, replacement);
            Editor.Document.Blocks.Remove(table);
            var targetRow = replacement.RowGroups[0].Rows[Math.Min(rowIndex, replacement.RowGroups[0].Rows.Count - 1)];
            var target = targetRow.Cells[Math.Min(columnIndex, targetRow.Cells.Count - 1)];
            Editor.CaretPosition = target.Blocks.FirstBlock.ContentStart;
        }
        finally { Editor.EndChange(); }
        Editor.Focus();
    }
    internal void FitTableToBody()
    {
        var cell = CellAt(Editor.Selection.Start);
        if (cell?.Parent is not TableRow row || row.Parent is not TableRowGroup group || group.Parent is not Table table || table.Parent is not FlowDocument)
            throw new InvalidOperationException("请将光标放在表格内，再调整表格宽度。");
        var model = TableBridge.FromFlow(table);
        double body = TableBridge.BodyWidthPoints(DocumentPage.Get(Editor.Document));
        if (Math.Abs(model.ColumnWidths.Sum() - body) < .001) return;
        var widths = TableBridge.FitWidths(model.ColumnWidths, body);
        if (widths.SequenceEqual(model.ColumnWidths)) return;
        int rowIndex = group.Rows.IndexOf(row), columnIndex = row.Cells.IndexOf(cell);
        var replacement = TableBridge.ToFlow(model with { ColumnWidths = widths }, body);
        Editor.BeginChange();
        try
        {
            Editor.Document.Blocks.InsertBefore(table, replacement);
            Editor.Document.Blocks.Remove(table);
            var targetRow = replacement.RowGroups[0].Rows[Math.Min(rowIndex, replacement.RowGroups[0].Rows.Count - 1)];
            var target = targetRow.Cells[Math.Min(columnIndex, targetRow.Cells.Count - 1)];
            Editor.CaretPosition = target.Blocks.FirstBlock.ContentStart;
        }
        finally { Editor.EndChange(); }
        Editor.Focus();
    }
    private void TableAlignClick(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: TableAlignment alignment }) return;
        try { AlignTable(alignment); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "表格操作未完成"); }
    }
    private void FitTableClick(object sender, RoutedEventArgs e)
    {
        try { FitTableToBody(); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "表格操作未完成"); }
    }
}
