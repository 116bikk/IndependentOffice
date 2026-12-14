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
    private static W.TableProperties DefaultTableProperties(DocumentTable table) => new(
        new W.TableWidth { Type = W.TableWidthUnitValues.Dxa, Width = TableTwips(table.ColumnWidths.Sum()) },
        new W.TableJustification { Val = Justification(table.Alignment) },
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
    private static W.TableProperties TableProperties(DocumentTable table)
    {
        var properties=DefaultTableProperties(table);
        if(table.Appearance is not {} a)return properties;
        foreach(var border in properties.TableBorders!.ChildElements.Cast<W.BorderType>())
        {border.Size=(uint)Math.Round(a.BorderPoints*8);border.Color=a.BorderColor;}
        var margins=properties.TableCellMarginDefault!;
        margins.TopMargin!.Width=TableTwips(a.PaddingTop);margins.BottomMargin!.Width=TableTwips(a.PaddingBottom);
        margins.TableCellLeftMargin!.Width=(short)Math.Round(a.PaddingLeft*20);
        margins.TableCellRightMargin!.Width=(short)Math.Round(a.PaddingRight*20);
        return properties;
    }
    private static W.TableRowAlignmentValues Justification(TableAlignment alignment) => alignment switch
    {
        TableAlignment.Center => W.TableRowAlignmentValues.Center,
        TableAlignment.Right => W.TableRowAlignmentValues.Right,
        _ => W.TableRowAlignmentValues.Left
    };
    private static TableAlignment ReadAlignment(W.TableProperties properties)
    {
        var value = properties.TableJustification?.Val?.Value;
        if (value is null || value == W.TableRowAlignmentValues.Left) return TableAlignment.Left;
        if (value == W.TableRowAlignmentValues.Center) return TableAlignment.Center;
        if (value == W.TableRowAlignmentValues.Right) return TableAlignment.Right;
        throw new NotSupportedException("暂不支持该表格对齐方式。");
    }
    private static TableAppearance? ReadTableAppearance(W.TableProperties properties)
    {
        var border=properties.TableBorders?.TopBorder;
        var margins=properties.TableCellMarginDefault;
        double Width(string? value)=>value==null?TableBridge.PaddingPoints:
            double.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var twips)?twips/20:
            throw new InvalidDataException("表格内边距无效。");
        var appearance=new TableAppearance((border?.Size?.Value ?? 4)/8.0,border?.Color?.Value ?? TableBridge.BorderColor,
            Width(margins?.TopMargin?.Width?.Value),Width(margins?.TableCellRightMargin?.Width?.Value.ToString(CultureInfo.InvariantCulture)),
            Width(margins?.BottomMargin?.Width?.Value),Width(margins?.TableCellLeftMargin?.Width?.Value.ToString(CultureInfo.InvariantCulture)));
        return appearance==new TableAppearance()?null:appearance;
    }
    private static W.TableCellProperties CellProperties(double width) => new(
        new W.TableCellWidth { Type = W.TableWidthUnitValues.Dxa, Width = TableTwips(width) });
    private static W.Table WriteTable(MainDocumentPart part, DocumentTable model, ref uint pictureId)
    {
        TableBridge.Validate(model);
        var table = new W.Table(TableProperties(model), new W.TableGrid(model.ColumnWidths.Select(width => new W.GridColumn { Width = TableTwips(width) })));
        foreach (var row in model.Rows)
        {
            var tr = new W.TableRow();
            int column=0;
            for (var i = 0; i < row.Cells.Count; i++)
            {
                int span=row.Cells[i].ColumnSpan;
                var properties=CellProperties(model.ColumnWidths.Skip(column).Take(span).Sum());
                if(span>1)properties.Append(new W.GridSpan{Val=span});
                var tc = new W.TableCell(properties);
                column+=span;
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
    // Tables made by Word/WPS carry style, look, row-height and cell-shading markup that this editor does not model.
    // Drop that cosmetic markup (and fill default borders/margins) so real-world tables open; structure checks still reject the rest.
    private static W.Table NormalizeTable(W.Table source, System.Collections.Generic.List<double> widths)
    {
        var table = (W.Table)source.CloneNode(true);
        var props = table.GetFirstChild<W.TableProperties>()!;
        var d = DefaultTableProperties(new DocumentTable(widths, new System.Collections.Generic.List<DocumentRow>(), null, TableAlignment.Left));
        foreach (var e in props.ChildElements.Where(e => e is W.TableStyle or W.TableLook or W.TableWidth or W.TableLayout or W.TableCaption or W.TableDescription).ToList()) e.Remove();
        T Take<T>(T fallback) where T : OpenXmlElement { var e = props.GetFirstChild<T>(); e?.Remove(); return e ?? (T)fallback.CloneNode(true); }
        var jc = Take(d.TableJustification!); var borders = Take(d.TableBorders!); var margins = Take(d.TableCellMarginDefault!);
        var rest = props.ChildElements.ToList(); props.RemoveAllChildren();
        props.Append((OpenXmlElement)d.TableWidth!.CloneNode(true), jc, borders, (OpenXmlElement)d.TableLayout!.CloneNode(true), margins);
        props.Append(rest);
        foreach (var rowProps in table.Elements<W.TableRow>().SelectMany(r => r.Elements<W.TableRowProperties>()).ToList()) rowProps.Remove();
        return table;
    }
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
        table = NormalizeTable(table, widths);
        var rows = new System.Collections.Generic.List<DocumentRow>();
        foreach (var row in table.Elements<W.TableRow>())
        {
            if (row.ChildElements.Any(e => e is not W.TableCell)) throw new NotSupportedException("暂不支持表格行高、行属性与修订。");
            var cells = new System.Collections.Generic.List<DocumentCell>();
            foreach (var cell in row.Elements<W.TableCell>())
            {
                var column = cells.Sum(c=>c.ColumnSpan);
                int span=cell.GetFirstChild<W.TableCellProperties>()?.GridSpan?.Val?.Value ?? 1;
                if(span<1 || column+span>widths.Count)throw new InvalidDataException("合并单元格超出表格网格。");
                var expected=CellProperties(widths.Skip(column).Take(span).Sum());
                if(span>1)expected.Append(new W.GridSpan{Val=span});
                var original=cell.GetFirstChild<W.TableCellProperties>();
                if(original?.VerticalMerge!=null||original?.HorizontalMerge!=null)
                    throw new NotSupportedException("暂不支持合并、嵌套、单元格样式或不同列宽的表格。");
                // Word/WPS cell shading, vAlign and tcW variants are cosmetic here; they are not written to the copy.
                if(original!=null&&cell.Elements<W.TableCellProperties>().Count()==1){original.Remove();cell.PrependChild(expected.CloneNode(true));}
                if (column >= widths.Count || cell.Elements<W.TableCellProperties>().Count() != 1 ||
                    Signature(cell.GetFirstChild<W.TableCellProperties>()!) != Signature(expected) ||
                    cell.ChildElements.Any(e => e is not W.TableCellProperties and not W.Paragraph))
                    throw new NotSupportedException("暂不支持合并、嵌套、单元格样式或不同列宽的表格。");
                var paragraphs = cell.Elements<W.Paragraph>().Select(p => ReadParagraph(part, p, new NumberingReader(part))).ToList();
                cells.Add(new(paragraphs,span));
            }
            rows.Add(new(cells));
        }
        var properties = table.GetFirstChild<W.TableProperties>()!;
        var model = new DocumentTable(widths, rows, ReadTableAppearance(properties), ReadAlignment(properties)); TableBridge.Validate(model);
        if (Signature(table.GetFirstChild<W.TableProperties>()!) != Signature(TableProperties(model)))
            throw new NotSupportedException("表格包含尚未支持的样式、边框、边距或布局。当前仅接受基础固定网格表格。");
        return model;
    }
}
