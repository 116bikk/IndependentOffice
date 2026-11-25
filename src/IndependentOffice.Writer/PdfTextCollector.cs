using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace IndependentOffice.Writer;

// Collect the actual paginated glyphs rather than repaginating plain text.
// This keeps table cells and wrapped paragraphs on their rendered pages.
// A slice page is a viewboxed brush of the continuous document; glyphs inside
// that brush are mapped onto the paper and kept only when they belong to the slice.
internal static class PdfTextCollector
{
    internal sealed record Fragment(string Text, Rect Bounds);
    internal static List<Fragment> Collect(Visual page)
    {
        var result = new List<Fragment>();
        var seen = new HashSet<Visual>();
        void Drawing(Drawing? drawing, Matrix matrix, Rect? clip)
        {
            if (drawing is DrawingGroup group)
            {
                var next = group.Transform?.Value ?? Matrix.Identity;
                next.Append(matrix);
                foreach (var child in group.Children) Drawing(child, next, clip);
            }
            else if (drawing is GlyphRunDrawing glyph && glyph.GlyphRun.Characters is { Count: > 0 } characters)
            {
                var text = new string(System.Linq.Enumerable.ToArray(characters));
                var bounds = Rect.Transform(glyph.Bounds, matrix);
                if (bounds.IsEmpty || string.IsNullOrWhiteSpace(text)) return;
                if (clip is Rect limit && (bounds.Top < limit.Top - .5 || bounds.Top >= limit.Bottom - .5)) return;
                result.Add(new(text, bounds));
            }
            else if (drawing is GeometryDrawing geometry && geometry.Brush is VisualBrush brush && brush.Visual is Visual painted)
            {
                var dest = Rect.Transform(geometry.Bounds, matrix);
                if (dest.IsEmpty || dest.Width <= 0 || dest.Height <= 0) return;
                Paint(painted, BrushMatrix(brush, painted, dest), dest);
            }
        }
        void Visit(Visual visual)
        {
            if (!seen.Add(visual)) return;
            Matrix matrix = Matrix.Identity;
            if (visual != page && visual.TransformToAncestor(page) is MatrixTransform transform) matrix = transform.Matrix;
            else if (visual != page)
            {
                var general = visual.TransformToAncestor(page);
                var origin = general.Transform(new Point());
                var x = general.Transform(new Point(1, 0));
                var y = general.Transform(new Point(0, 1));
                matrix = new Matrix(x.X - origin.X, x.Y - origin.Y, y.X - origin.X, y.Y - origin.Y, origin.X, origin.Y);
            }
            Drawing(VisualTreeHelper.GetDrawing(visual), matrix, null);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
                if (VisualTreeHelper.GetChild(visual, i) is Visual child) Visit(child);
        }
        void Paint(Visual visual, Matrix visualToPage, Rect clip)
        {
            if (!seen.Add(visual) || clip.IsEmpty) return;
            Drawing(VisualTreeHelper.GetDrawing(visual), visualToPage, clip);
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(visual); i++)
            {
                if (VisualTreeHelper.GetChild(visual, i) is not Visual child) continue;
                var childToPage = ToMatrix(child.TransformToAncestor(visual));
                childToPage.Append(visualToPage);
                Paint(child, childToPage, clip);
            }
        }
        Visit(page);
        return result;
    }

    private static Matrix BrushMatrix(VisualBrush brush, Visual painted, Rect dest)
    {
        var view = brush.Viewbox;
        if (brush.ViewboxUnits == BrushMappingMode.RelativeToBoundingBox)
        {
            var content = VisualTreeHelper.GetDescendantBounds(painted);
            if (content.IsEmpty || content.Width <= 0 || content.Height <= 0) return Matrix.Identity;
            view = new Rect(content.X + view.X * content.Width, content.Y + view.Y * content.Height, view.Width * content.Width, view.Height * content.Height);
        }
        if (view.Width <= 0 || view.Height <= 0) return Matrix.Identity;
        double sx = dest.Width / view.Width;
        double sy = dest.Height / view.Height;
        return new Matrix(sx, 0, 0, sy, dest.X - view.X * sx, dest.Y - view.Y * sy);
    }

    private static Matrix ToMatrix(GeneralTransform transform)
    {
        if (transform is MatrixTransform matrix) return matrix.Matrix;
        var origin = transform.Transform(new Point());
        var x = transform.Transform(new Point(1, 0));
        var y = transform.Transform(new Point(0, 1));
        return new Matrix(x.X - origin.X, x.Y - origin.Y, y.X - origin.X, y.Y - origin.Y, origin.X, origin.Y);
    }
}
