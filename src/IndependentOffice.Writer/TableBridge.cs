using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace IndependentOffice.Writer;

public static class TableBridge
{
    public const int MaxRows = 50, MaxColumns = 12, MaxCells = 300;
    public const double BorderPoints = .5, PaddingPoints = 4;
    public const string BorderColor = "A8B3C4";
    private static Thickness CellBorder(int row, int column, TableAppearance appearance) => new(column == 0 ? appearance.BorderPoints * 4 / 3 : 0,
        row == 0 ? appearance.BorderPoints * 4 / 3 : 0, appearance.BorderPoints * 4 / 3, appearance.BorderPoints * 4 / 3);
    private static Thickness Padding(TableAppearance a)=>new(a.PaddingLeft*4/3,a.PaddingTop*4/3,a.PaddingRight*4/3,a.PaddingBottom*4/3);
    public static void Validate(DocumentTable table)
    {
        var a=table.Appearance ?? new();
        if(new[]{a.BorderPoints,a.PaddingTop,a.PaddingRight,a.PaddingBottom,a.PaddingLeft}.Any(v=>!double.IsFinite(v)||v<0||v>72) ||
            a.BorderColor.Length!=6 || !a.BorderColor.All(Uri.IsHexDigit))throw new InvalidDataException("表格边框或内边距无效。");
        if(Math.Abs(a.BorderPoints*8-Math.Round(a.BorderPoints*8))>.00001 ||
            new[]{a.PaddingTop,a.PaddingRight,a.PaddingBottom,a.PaddingLeft}.Any(v=>Math.Abs(v*20-Math.Round(v*20))>.00001))
            throw new InvalidDataException("表格边框须按 0.125 磅、内边距按 0.05 磅设置。");
        if (table.Rows.Count < 1 || table.Rows.Count > MaxRows || table.ColumnWidths.Count < 1 || table.ColumnWidths.Count > MaxColumns ||
            table.Rows.Count * table.ColumnWidths.Count > MaxCells)
            throw new InvalidDataException("表格须为 1–50 行、1–12 列，且不超过 300 个单元格。");
        if (table.ColumnWidths.Any(w => !double.IsFinite(w) || w < 18 || w > 432 || Math.Abs(w * 20 - Math.Round(w * 20)) > .00001) || table.ColumnWidths.Sum() > 432.001)
            throw new InvalidDataException("列宽须为 18–432 磅、步长 0.05 磅，表格总宽不超过 432 磅。");
        foreach (var row in table.Rows)
        {
            if (row.Cells.Any(c => c.ColumnSpan < 1 || c.ColumnSpan > MaxColumns) || row.Cells.Sum(c => c.ColumnSpan) != table.ColumnWidths.Count) throw new InvalidDataException("当前仅支持每行列数一致的矩形表格。");
            foreach (var cell in row.Cells)
            {
                if (cell.Paragraphs.Count == 0) throw new InvalidDataException("单元格须至少有一个段落。");
                if (cell.Paragraphs.Any(p => p.ListKind != ListKind.None || p.ListId != 0 || p.ListStart != 1))
                    throw new NotSupportedException("首版表格单元格暂不支持列表。");
            }
        }
    }
    public static DocumentTable Create(int rows, int columns)
    {
        if (rows < 1 || rows > MaxRows || columns < 1 || columns > MaxColumns || rows * columns > MaxCells)
            throw new InvalidDataException("请输入 1–50 行、1–12 列，最多 300 个单元格。");
        var width = Math.Floor(432.0 / columns * 20) / 20;
        return new(Enumerable.Repeat(width, columns).ToList(), Enumerable.Range(0, rows).Select(_ => new DocumentRow(
            Enumerable.Range(0, columns).Select(_ => new DocumentCell(new() { new(ParagraphAlignment.Left, new()) })).ToList())).ToList());
    }
    internal static Table ToFlow(DocumentTable model)
    {
        Validate(model);
        var appearance=model.Appearance ?? new();
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0) };
        foreach (var width in model.ColumnWidths) table.Columns.Add(new TableColumn { Width = new GridLength(width * 4 / 3) });
        var group = new TableRowGroup(); table.RowGroups.Add(group);
        for (var rowIndex = 0; rowIndex < model.Rows.Count; rowIndex++)
        {
            var row = model.Rows[rowIndex];
            var flowRow = new TableRow(); group.Rows.Add(flowRow);
            for (var columnIndex = 0; columnIndex < row.Cells.Count; columnIndex++)
            {
                var cell = row.Cells[columnIndex];
                var flowCell = new TableCell { ColumnSpan = cell.ColumnSpan, BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + appearance.BorderColor)),
                    BorderThickness = CellBorder(rowIndex, columnIndex,appearance), Padding = Padding(appearance) };
                var content = DocumentBridge.ToFlow(new(cell.Paragraphs));
                foreach (var block in content.Blocks.ToArray()) { content.Blocks.Remove(block); flowCell.Blocks.Add(block); }
                flowRow.Cells.Add(flowCell);
            }
        }
        return table;
    }
    internal static DocumentTable FromFlow(Table table)
    {
        if (table.RowGroups.Count != 1 || table.CellSpacing != 0 || table.Margin != new Thickness(0)) throw new NotSupportedException("仅支持单行组、无单元格间隙的基础表格。");
        var first=table.RowGroups[0].Rows.FirstOrDefault()?.Cells.FirstOrDefault();
        if(first==null || first.BorderBrush is not SolidColorBrush firstBrush)throw new InvalidDataException("表格缺少有效单元格。");
        var appearance=new TableAppearance(first.BorderThickness.Right*.75,firstBrush.Color.ToString().Substring(3),
            first.Padding.Top*.75,first.Padding.Right*.75,first.Padding.Bottom*.75,first.Padding.Left*.75);
        var rows = table.RowGroups[0].Rows.Select((row, rowIndex) => new DocumentRow(row.Cells.Select((cell, columnIndex) => {
            if (cell.RowSpan != 1 || cell.Blocks.Any(b => b is not Paragraph))
                throw new NotSupportedException("暂不支持合并单元格、嵌套表格或单元格列表。");
            if (cell.BorderThickness != CellBorder(rowIndex, columnIndex,appearance) || cell.Padding != Padding(appearance) ||
                cell.BorderBrush is not SolidColorBrush brush || brush.Color != firstBrush.Color || cell.Background != null)
                throw new NotSupportedException("暂不支持自定义单元格边框、底色或边距。");
            return new DocumentCell(DocumentBridge.FromBlocks(cell.Blocks).Paragraphs, cell.ColumnSpan);
        }).ToList())).ToList();
        if (table.Columns.Any(c => !c.Width.IsAbsolute)) throw new NotSupportedException("当前表格只支持固定磅数列宽。");
        var model = new DocumentTable(table.Columns.Select(c => Math.Round(c.Width.Value * .75 * 20) / 20).ToList(), rows, appearance==new TableAppearance()?null:appearance);
        Validate(model); return model;
    }
}
