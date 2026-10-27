using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Documents;

namespace IndependentOffice.Writer;

public partial class MainWindow
{
    internal List<Paragraph> SelectedParagraphs() => DocumentBridge.Paragraphs(Editor.Document).Where(p =>
        p.ContentEnd.CompareTo(Editor.Selection.Start) >= 0 &&
        (p.ContentStart.GetInsertionPosition(LogicalDirection.Forward).CompareTo(Editor.Selection.End) < 0 ||
            Editor.Selection.IsEmpty && p == Editor.Selection.Start.Paragraph)).ToList();

    internal bool ApplyParagraphLayout(double? before, double? after, double? left, double? right, double? first, double? line, out string error)
    {
        var paragraphs = SelectedParagraphs();
        var models = DocumentBridge.FromFlow(Editor.Document).Paragraphs;
        var all = DocumentBridge.Paragraphs(Editor.Document).ToList();
        var changes = paragraphs.Select(p => (Paragraph: p, Model: models[all.IndexOf(p)] with {
            SpaceBefore = before ?? models[all.IndexOf(p)].SpaceBefore, SpaceAfter = after ?? models[all.IndexOf(p)].SpaceAfter,
            LeftIndent = left ?? models[all.IndexOf(p)].LeftIndent, RightIndent = right ?? models[all.IndexOf(p)].RightIndent,
            FirstLineIndent = first ?? models[all.IndexOf(p)].FirstLineIndent, ExactLineHeight = line ?? models[all.IndexOf(p)].ExactLineHeight })).ToList();
        try { foreach (var change in changes) ParagraphLayout.Validate(change.Model); }
        catch (System.IO.InvalidDataException ex) { error = ex.Message; return false; }
        Editor.BeginChange();
        try
        {
            foreach (var (p, m) in changes)
            {
                var range = new TextRange(p.ContentStart, p.ContentEnd);
                range.ApplyPropertyValue(Block.MarginProperty, new Thickness(m.LeftIndent * 4 / 3, m.SpaceBefore * 4 / 3, m.RightIndent * 4 / 3, m.SpaceAfter * 4 / 3));
                range.ApplyPropertyValue(Paragraph.TextIndentProperty, m.FirstLineIndent * 4 / 3);
                range.ApplyPropertyValue(Block.LineHeightProperty, m.ExactLineHeight == 0 ? double.NaN : m.ExactLineHeight * 4 / 3);
                p.LineStackingStrategy = m.ExactLineHeight == 0 ? LineStackingStrategy.MaxHeight : LineStackingStrategy.BlockLineHeight;
            }
        }
        finally { Editor.EndChange(); }
        error = ""; Editor.Focus(); return true;
    }
    private void ParagraphClick(object sender, RoutedEventArgs e)
    {
        var all = DocumentBridge.Paragraphs(Editor.Document).ToList();
        var models = DocumentBridge.FromFlow(Editor.Document).Paragraphs;
        var selected = SelectedParagraphs().Select(p => models[all.IndexOf(p)]).ToList();
        if (selected.Count == 0) return;
        new ParagraphDialog(this, selected) { Owner = this }.ShowDialog();
        Editor.Focus();
    }
}
