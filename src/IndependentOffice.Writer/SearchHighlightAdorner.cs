using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace IndependentOffice.Writer;

// A visual-only highlight stays visible while a search input owns keyboard
// focus. It never writes character backgrounds or changes the undo history.
internal sealed class SearchHighlightAdorner : Adorner
{
    private SearchMatch? match;
    private static readonly Brush Highlight = new SolidColorBrush(Color.FromArgb(95, 255, 196, 66));
    internal SearchHighlightAdorner(RichTextBox editor) : base(editor)
    {
        IsHitTestVisible = false;
        editor.SizeChanged += (_, _) => { if (match != null) InvalidateVisual(); };
    }
    internal void SetMatch(SearchMatch? value) { match = value; InvalidateVisual(); }
    protected override void OnRender(DrawingContext context)
    {
        if (match == null || !match.Start.HasValidLayout || !match.End.HasValidLayout) return;
        var cursor = match.Start;
        var line = Rect.Empty;
        while (cursor.CompareTo(match.End) < 0)
        {
            var next = cursor.GetNextInsertionPosition(LogicalDirection.Forward);
            if (next == null || next.CompareTo(cursor) <= 0) break;
            if (next.CompareTo(match.End) > 0) next = match.End;
            var start = cursor.GetCharacterRect(LogicalDirection.Forward);
            var end = next.GetCharacterRect(LogicalDirection.Backward);
            if (!start.IsEmpty && !end.IsEmpty)
            {
                var rect = new Rect(Math.Min(start.X,end.X),start.Y,Math.Abs(end.X-start.X),start.Height);
                if (!line.IsEmpty && Math.Abs(rect.Y-line.Y)>1)
                { context.DrawRectangle(Highlight,null,line); line=Rect.Empty; }
                if (line.IsEmpty) line=rect; else line.Union(rect);
            }
            cursor=next;
        }
        if (!line.IsEmpty) context.DrawRectangle(Highlight,null,line);
    }
}
