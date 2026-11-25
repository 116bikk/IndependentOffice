using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace IndependentOffice.Writer;

public static class TableBridge
{
    public const int MaxRows = 50, MaxColumns = 12, MaxCells = 300;
    // 22 inches, the same ceiling as page width, so a table can fill the body column.
    public const double MaxWidthPoints = 1584;
    public const double BorderPoints = .5, PaddingPoints = 4;
    private static readonly DependencyProperty AlignmentProperty = DependencyProperty.RegisterAttached(
        "Alignment", typeof(TableAlignment), typeof(TableBridge), new FrameworkPropertyMetadata(TableAlignment.Left));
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
        if (table.ColumnWidths.Any(w => !double.IsFinite(w) || w < 18 || w > MaxWidthPoints || Math.Abs(w * 20 - Math.Round(w * 20)) > .00001) || table.ColumnWidths.Sum() > MaxWidthPoints + .001)
            throw new InvalidDataException("列宽须为 18–1584 磅、步长 0.05 磅，表格总宽不超过 1584 磅。");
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
    public static double BodyWidthPoints(PageLayout page)
    {
        PageLayout.Validate(page);
        return (page.WidthTwips - page.LeftTwips - page.RightTwips) / 20.0;
    }
    public static DocumentTable Create(int rows, int columns) => Create(rows, columns, 432);
    public static DocumentTable Create(int rows, int columns, double totalPoints)
    {
        if (rows < 1 || rows > MaxRows || columns < 1 || columns > MaxColumns || rows * columns > MaxCells)
            throw new InvalidDataException("请输入 1–50 行、1–12 列，最多 300 个单元格。");
        if (!double.IsFinite(totalPoints)) throw new InvalidDataException("表格总宽无效。");
        var twips = (int)Math.Round(totalPoints * 20);
        if (twips < columns * 360) throw new InvalidDataException("正文宽度不足以按每列 18 磅放下这些列。");
        var widths = Enumerable.Range(0, columns).Select(i => (twips / columns + (i < twips % columns ? 1 : 0)) / 20.0).ToList();
        var table = new DocumentTable(widths, Enumerable.Range(0, rows).Select(_ => new DocumentRow(
            Enumerable.Range(0, columns).Select(_ => new DocumentCell(new() { new(ParagraphAlignment.Left, new()) })).ToList())).ToList());
        Validate(table); return table;
    }
    internal static void Place(Table table, double contentWidthPoints)
    {
        var alignment = (TableAlignment)table.GetValue(AlignmentProperty);
        double slack = Math.Max(0, contentWidthPoints * 4 / 3 - table.Columns.Sum(column => column.Width.IsAbsolute ? column.Width.Value : 0));
        double left = alignment switch { TableAlignment.Center => slack / 2, TableAlignment.Right => slack, _ => 0 };
        var margin = new Thickness(left, 0, 0, 0);
        if (table.Margin != margin) table.Margin = margin;
    }
    public static List<double> FitWidths(IReadOnlyList<double> widths, double totalPoints)
    {
        if (widths.Count == 0 || !double.IsFinite(totalPoints)) throw new InvalidDataException("表格总宽无效。");
        var old = widths.Select(width => (int)Math.Round(width * 20)).ToArray();
        int oldSum = old.Sum();
        int target = (int)Math.Round(totalPoints * 20);
        if (oldSum <= 0 || target < widths.Count * 360) throw new InvalidDataException("正文宽度不足以按每列 18 磅放下这些列。");
        var assigned = old.Select(width => (int)((long)width * target / oldSum)).ToArray();
        for (int remain = target - assigned.Sum(), i = 0; remain > 0; remain--, i++) assigned[i % assigned.Length]++;
        if (assigned.Any(width => width < 360 || width > MaxWidthPoints * 20)) throw new InvalidDataException("调整后的列宽超出支持范围。");
        return assigned.Select(width => width / 20.0).ToList();
    }
    internal static Table ToFlow(DocumentTable model, double? contentWidthPoints = null)
    {
        Validate(model);
        if (!Enum.IsDefined(model.Alignment)) throw new InvalidDataException("表格对齐方式无效。");
        var appearance=model.Appearance ?? new();
        var table = new Table { CellSpacing = 0, Margin = new Thickness(0) };
        table.SetValue(AlignmentProperty, model.Alignment);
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
        if (contentWidthPoints is double textColumnPoints) Place(table, textColumnPoints);
        return table;
    }
    internal static DocumentTable FromFlow(Table table)
    {
        if (table.RowGroups.Count != 1 || table.CellSpacing != 0 || table.Margin.Top != 0 || table.Margin.Right != 0 || table.Margin.Bottom != 0 || table.Margin.Left < -0.01)
            throw new NotSupportedException("仅支持单行组、无单元格间隙的基础表格。");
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
        var alignment = (TableAlignment)table.GetValue(AlignmentProperty);
        var model = new DocumentTable(table.Columns.Select(c => Math.Round(c.Width.Value * .75 * 20) / 20).ToList(), rows, appearance==new TableAppearance()?null:appearance, alignment);
        Validate(model); return model;
    }
}
