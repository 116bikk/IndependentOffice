using System;
using System.Globalization;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace IndependentOffice.Writer;
public static partial class DocxStore
{
    private static string TableTwips(double points) => Math.Round(points * 20).ToString(CultureInfo.InvariantCulture);
    private static W.TableProperties TableProperties(DocumentTable table) => new(
        new W.TableWidth { Type = W.TableWidthUnitValues.Dxa, Width = TableTwips(table.ColumnWidths.Sum()) },
        new W.TableJustification { Val = W.TableRowAlignmentValues.Left },
        new W.TableBorders(
            new W.TopBorder { Val = W.BorderValues.Single, Size = 4, Color = TableBridge.BorderColor },
            new W.LeftBorder { Val = W.BorderValues.Single, Size = 4, Color = TableBridge.BorderColor },
            new W.BottomBorder { Val = W.BorderValues.Single, Size = 4, Color = TableBridge.BorderColor },
            new W.RightBorder { Val = W.BorderValues.Single, Size = 4, Color = TableBridge.BorderColor },
            new W.InsideHorizontalBorder { Val = W.BorderValues.Single, Size = 4, Color = TableBridge.BorderColor },
            new W.InsideVerticalBorder { Val = W.BorderValues.Single, Size = 4, Color = TableBridge.BorderColor }),
        new W.TableLayout { Type = W.TableLayoutValues.Fixed },
        new W.TableCellMarginDefault(
            new W.TopMargin { Type = W.TableWidthUnitValues.Dxa, Width = "80" },
            new W.TableCellLeftMargin { Type = W.TableWidthValues.Dxa, Width = 80 },
            new W.BottomMargin { Type = W.TableWidthUnitValues.Dxa, Width = "80" },
            new W.TableCellRightMargin { Type = W.TableWidthValues.Dxa, Width = 80 }));
    private static W.TableCellProperties CellProperties(double width) => new(
        new W.TableCellWidth { Type = W.TableWidthUnitValues.Dxa, Width = TableTwips(width) });
    private static W.Table WriteTable(MainDocumentPart part, DocumentTable model, ref uint pictureId)
    {
        TableBridge.Validate(model);
        var table = new W.Table(TableProperties(model), new W.TableGrid(model.ColumnWidths.Select(width => new W.GridColumn { Width = TableTwips(width) })));
        foreach (var row in model.Rows)
        {
            var tr = new W.TableRow();
            for (var i = 0; i < row.Cells.Count; i++)
            {
                var tc = new W.TableCell(CellProperties(model.ColumnWidths[i]));
                foreach (var paragraph in row.Cells[i].Paragraphs) tc.Append(WriteParagraph(part, paragraph, ref pictureId));
                tr.Append(tc);
            }
            table.Append(tr);
        }
        return table;
    }
    // Compare expanded names/attributes rather than namespace prefixes. Import is
    // intentionally strict until other border/layout/style variants are modeled.
    private static string Signature(OpenXmlElement element) => element.NamespaceUri + ":" + element.LocalName + "[" +
        string.Join(";", element.GetAttributes().OrderBy(a => a.NamespaceUri).ThenBy(a => a.LocalName).Select(a => a.NamespaceUri + ":" + a.LocalName + "=" + a.Value)) + "](" +
        string.Join("", element.ChildElements.Select(Signature)) + ")";
    private static DocumentTable ReadTable(MainDocumentPart part, W.Table table)
    {
        if (table.ChildElements.Any(e => e is not W.TableProperties and not W.TableGrid and not W.TableRow) ||
            table.Elements<W.TableGrid>().Count() != 1 || table.Elements<W.TableProperties>().Count() != 1)
            throw new NotSupportedException("当前仅支持带固定网格和基础边框的矩形表格。");
        var grid = table.GetFirstChild<W.TableGrid>()!;
        if (grid.ChildElements.Count < 1 || grid.ChildElements.Count > TableBridge.MaxColumns ||
            table.Elements<W.TableRow>().Count() < 1 || table.Elements<W.TableRow>().Count() > TableBridge.MaxRows ||
            table.Elements<W.TableRow>().Sum(r => r.Elements<W.TableCell>().Count()) > TableBridge.MaxCells)
            throw new InvalidDataException("表格尺寸超出当前支持范围。");
        if (grid.ChildElements.Any(e => e is not W.GridColumn)) throw new NotSupportedException("不支持表格网格修订。");
        var widths = grid.Elements<W.GridColumn>().Select(c => {
            if (!int.TryParse(c.Width?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) throw new InvalidDataException("表格列宽无效。");
            return value / 20.0;
        }).ToList();
        var rows = new System.Collections.Generic.List<DocumentRow>();
        foreach (var row in table.Elements<W.TableRow>())
        {
            if (row.ChildElements.Any(e => e is not W.TableCell)) throw new NotSupportedException("暂不支持表格行高、行属性与修订。");
            var cells = new System.Collections.Generic.List<DocumentCell>();
            foreach (var cell in row.Elements<W.TableCell>())
            {
                var column = cells.Count;
                if (column >= widths.Count || cell.Elements<W.TableCellProperties>().Count() != 1 ||
                    Signature(cell.GetFirstChild<W.TableCellProperties>()!) != Signature(CellProperties(widths[column])) ||
                    cell.ChildElements.Any(e => e is not W.TableCellProperties and not W.Paragraph))
                    throw new NotSupportedException("暂不支持合并、嵌套、单元格样式或不同列宽的表格。");
                var paragraphs = cell.Elements<W.Paragraph>().Select(p => ReadParagraph(part, p, new NumberingReader(part))).ToList();
                cells.Add(new(paragraphs));
            }
            rows.Add(new(cells));
        }
        var model = new DocumentTable(widths, rows); TableBridge.Validate(model);
        if (Signature(table.GetFirstChild<W.TableProperties>()!) != Signature(TableProperties(model)))
            throw new NotSupportedException("表格包含尚未支持的样式、边框、边距或布局。当前仅接受基础固定网格表格。");
        return model;
    }
}
