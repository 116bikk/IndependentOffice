using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IndependentOffice.Writer;
public enum TableEdit { RowBefore, RowAfter, ColumnBefore, ColumnAfter, DeleteRow, DeleteColumn, DeleteTable, MergeRight, SplitCell }

public static class TableEditing
{
    // Build and validate a candidate before touching the live document.
    public static DocumentTable? Apply(DocumentTable source, int row, int column, TableEdit edit)
    {
        TableBridge.Validate(source);
        if (row < 0 || row >= source.Rows.Count || column < 0 || column >= source.Rows[row].Cells.Count)
            throw new InvalidDataException("当前单元格位置无效。");
        if (!Enum.IsDefined(edit)) throw new ArgumentOutOfRangeException(nameof(edit));
        // Existing cell commands use a physical-cell index, not a grid index.
        // Do not let them split or remove a different cell in imported spans.
        if(source.Rows.Any(r=>r.Cells.Any(c=>c.ColumnSpan!=1)) &&
            edit is TableEdit.ColumnBefore or TableEdit.ColumnAfter or TableEdit.DeleteColumn)
            throw new NotSupportedException("合并表格暂不支持增删列；可继续编辑单元格文字。");
        if (edit == TableEdit.DeleteTable || edit == TableEdit.DeleteRow && source.Rows.Count == 1 ||
            edit == TableEdit.DeleteColumn && source.ColumnWidths.Count == 1) return null;
        var rows = source.Rows.Select(r => new DocumentRow(r.Cells.ToList())).ToList();
        var widths = source.ColumnWidths.ToList();
        static DocumentCell EmptyCell() => new(new() { new(ParagraphAlignment.Left, new()) });
        switch (edit)
        {
            case TableEdit.RowBefore:
            case TableEdit.RowAfter:
                rows.Insert(row + (edit == TableEdit.RowAfter ? 1 : 0), new(Enumerable.Range(0,widths.Count).Select(_ => EmptyCell()).ToList()));
                break;
            case TableEdit.DeleteRow: rows.RemoveAt(row); break;
            case TableEdit.ColumnBefore:
            case TableEdit.ColumnAfter:
                foreach (var r in rows) r.Cells.Insert(column + (edit == TableEdit.ColumnAfter ? 1 : 0), EmptyCell());
                widths = EqualWidths(source.ColumnWidths.Sum(), widths.Count + 1);
                break;
            case TableEdit.DeleteColumn:
                foreach (var r in rows) r.Cells.RemoveAt(column);
                widths = EqualWidths(source.ColumnWidths.Sum(), widths.Count - 1);
                break;
            case TableEdit.MergeRight:
            {
                var targetRow = rows[row];
                if (column + 1 >= targetRow.Cells.Count) throw new InvalidOperationException("右侧没有可合并的单元格。");
                var left = targetRow.Cells[column];
                var right = targetRow.Cells[column + 1];
                static bool IsBlank(DocumentCell c) => c.Paragraphs.Count == 1 && c.Paragraphs[0].Segments.All(s => string.IsNullOrEmpty(s.Text) && s.Picture == null && s.Equation == null);
                var merged = IsBlank(left) && !IsBlank(right) ? right.Paragraphs.ToList()
                    : IsBlank(right) ? left.Paragraphs.ToList()
                    : left.Paragraphs.Concat(right.Paragraphs).ToList();
                targetRow.Cells[column] = new DocumentCell(merged, left.ColumnSpan + right.ColumnSpan);
                targetRow.Cells.RemoveAt(column + 1);
                break;
            }
            case TableEdit.SplitCell:
            {
                var targetRow = rows[row];
                var cell = targetRow.Cells[column];
                if (cell.ColumnSpan <= 1) throw new InvalidOperationException("当前单元格未合并，无法拆分。");
                var extra = cell.ColumnSpan - 1;
                targetRow.Cells[column] = cell with { ColumnSpan = 1 };
                for (var i = 0; i < extra; i++) targetRow.Cells.Insert(column + 1 + i, EmptyCell());
                break;
            }
        }
        var candidate = source with {ColumnWidths=widths,Rows=rows}; TableBridge.Validate(candidate); return candidate;
    }
    private static List<double> EqualWidths(double totalPoints, int columns)
    {
        var twips = (int)Math.Round(totalPoints * 20);
        if (twips < columns * 360) throw new InvalidDataException("原表格总宽不足以增加一列；每列至少需要 18 磅。");
        // Share remaining twips from the left so total width remains exact.
        return Enumerable.Range(0, columns).Select(i => (twips / columns + (i < twips % columns ? 1 : 0)) / 20.0).ToList();
    }
}
