using System;
using System.Globalization;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace IndependentOffice.Writer;

public static partial class DocxStore
{
    private static W.SectionProperties WritePage(PageLayout page) => new(
        new W.PageSize { Width = (uint)page.WidthTwips, Height = (uint)page.HeightTwips,
            Orient = page.WidthTwips > page.HeightTwips ? W.PageOrientationValues.Landscape : W.PageOrientationValues.Portrait },
        new W.PageMargin { Left = (uint)page.LeftTwips, Top = page.TopTwips, Right = (uint)page.RightTwips, Bottom = page.BottomTwips,
            Header = 0U, Footer = 0U, Gutter = 0U });

    private static PageLayout ReadPage(W.Body body)
    {
        var sections = body.Descendants<W.SectionProperties>().ToArray();
        if (sections.Length > 1 || sections.Any(s => s.Parent != body))
            throw new NotSupportedException("当前支持整篇统一纸张，尚不支持分节设置不同纸张或方向。");
        return ReadSectionPage(sections.SingleOrDefault(), false);
    }

    // lenient: ignore columns and gutter (compatibility import) instead of rejecting.
    private static PageLayout ReadSectionPage(W.SectionProperties? section, bool lenient)
    {
        if (!lenient && section?.GetFirstChild<W.Columns>() is { } columns &&
            (columns.ColumnCount?.Value > 1 || columns.Elements<W.Column>().Count() > 1))
            throw new NotSupportedException("当前尚不支持多栏页面。");
        static int Read(OpenXmlElement? node, string name, int fallback)
        {
            if (node == null) return fallback;
            var text = node.GetAttribute(name, "http://schemas.openxmlformats.org/wordprocessingml/2006/main").Value;
            if (string.IsNullOrEmpty(text)) return fallback;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                throw new InvalidDataException("纸张尺寸或页边距无效。");
            return value;
        }
        var size = section?.GetFirstChild<W.PageSize>(); var margins = section?.GetFirstChild<W.PageMargin>();
        if (!lenient && Read(margins,"gutter",0) != 0)
            throw new NotSupportedException("当前尚不支持装订线页边距。");
        var d = PageLayout.Default;
        var page = new PageLayout(Read(size,"w",d.WidthTwips), Read(size,"h",d.HeightTwips),
            Read(margins,"left",d.LeftTwips), Read(margins,"top",d.TopTwips), Read(margins,"right",d.RightTwips), Read(margins,"bottom",d.BottomTwips));
        PageLayout.Validate(page); return page;
    }
}
