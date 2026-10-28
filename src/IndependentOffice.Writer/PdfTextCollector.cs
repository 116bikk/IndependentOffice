using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;

namespace IndependentOffice.Writer;

// Collect the actual paginated glyphs rather than repaginating plain text.
// This keeps table cells and wrapped paragraphs on their rendered pages.
internal static class PdfTextCollector
{
    internal sealed record Fragment(string Text, Rect Bounds);
    internal static List<Fragment> Collect(Visual page)
    {
        var result=new List<Fragment>();
        void Drawing(Drawing? drawing, Matrix matrix)
        {
            if(drawing is DrawingGroup group)
            {
                var next=group.Transform?.Value ?? Matrix.Identity; next.Append(matrix);
                foreach(var child in group.Children) Drawing(child,next);
            }
            else if(drawing is GlyphRunDrawing glyph && glyph.GlyphRun.Characters is {Count:>0} characters)
            {
                var text=new string(System.Linq.Enumerable.ToArray(characters));
                var bounds=Rect.Transform(glyph.Bounds,matrix);
                if(!bounds.IsEmpty && !string.IsNullOrWhiteSpace(text)) result.Add(new(text,bounds));
            }
        }
        void Visit(Visual visual)
        {
            Matrix matrix=Matrix.Identity;
            if(visual!=page && visual.TransformToAncestor(page) is MatrixTransform transform) matrix=transform.Matrix;
            else if(visual!=page)
            {
                var general=visual.TransformToAncestor(page);
                var origin=general.Transform(new Point()); var x=general.Transform(new Point(1,0)); var y=general.Transform(new Point(0,1));
                matrix=new Matrix(x.X-origin.X,x.Y-origin.Y,y.X-origin.X,y.Y-origin.Y,origin.X,origin.Y);
            }
            Drawing(VisualTreeHelper.GetDrawing(visual),matrix);
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(visual);i++)
                if(VisualTreeHelper.GetChild(visual,i) is Visual child) Visit(child);
        }
        Visit(page); return result;
    }
}
