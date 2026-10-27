using System.Linq;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;

namespace IndependentOffice.Writer;
public partial class MainWindow
{
    internal void ToggleList(ListKind kind)
    {
        if (SelectedParagraphs().Any(p => CellAt(p.ContentStart) != null)) return;
        Editor.BeginChange();
        try
        {
            (kind == ListKind.Bullet ? EditingCommands.ToggleBullets : EditingCommands.ToggleNumbering).Execute(null, Editor);
            NormalizeLists();
        }
        finally { Editor.EndChange(); }
        Editor.Focus(); UpdateListState();
    }
    private void NormalizeLists()
    {
        foreach (var list in Editor.Document.Blocks.OfType<System.Windows.Documents.List>())
        {
            list.Margin = new Thickness(0); list.Padding = new Thickness(24,0,0,0); list.MarkerOffset = 8;
            foreach (var item in list.ListItems) { item.Margin = new Thickness(0); item.Padding = new Thickness(0); }
        }
        foreach (var paragraph in DocumentBridge.Paragraphs(Editor.Document))
        {
            var m = paragraph.Margin;
            double Defined(double value) => double.IsNaN(value) ? 0 : value;
            var explicitMargin = new Thickness(Defined(m.Left),Defined(m.Top),Defined(m.Right),Defined(m.Bottom));
            if (explicitMargin != m) paragraph.Margin = explicitMargin;
        }
    }
    internal void RestartList()
    {
        var lists = SelectedParagraphs().Select(p => (p.Parent as ListItem)?.Parent).OfType<System.Windows.Documents.List>().Distinct().ToList();
        Editor.BeginChange();
        try { foreach (var list in lists.Where(l => l.MarkerStyle == TextMarkerStyle.Decimal)) list.StartIndex = 1; }
        finally { Editor.EndChange(); }
        Editor.Focus(); UpdateListState();
    }
    private void UpdateListState()
    {
        if (BulletsButton == null || NumberingButton == null || RestartListButton == null) return;
        var paragraphs = SelectedParagraphs();
        var allowed = !paragraphs.Any(p => CellAt(p.ContentStart) != null);
        BulletsButton.IsEnabled = allowed; NumberingButton.IsEnabled = allowed;
        bool All(TextMarkerStyle style) => paragraphs.Count > 0 && paragraphs.All(p => p.Parent is ListItem item && item.Parent is System.Windows.Documents.List list && list.MarkerStyle == style);
        BulletsButton.IsChecked = All(TextMarkerStyle.Disc); NumberingButton.IsChecked = All(TextMarkerStyle.Decimal);
        RestartListButton.IsEnabled = paragraphs.Any(p => p.Parent is ListItem item && item.Parent is System.Windows.Documents.List list && list.MarkerStyle == TextMarkerStyle.Decimal && list.StartIndex != 1);
    }
    private void BulletsClick(object sender, RoutedEventArgs e) => ToggleList(ListKind.Bullet);
    private void NumberingClick(object sender, RoutedEventArgs e) => ToggleList(ListKind.Decimal);
    private void RestartListClick(object sender, RoutedEventArgs e) => RestartList();
    private bool ListKey(KeyEventArgs e)
    {
        if (!Editor.IsKeyboardFocusWithin) return false;
        if (e.Key == Key.Return && Keyboard.Modifiers == ModifierKeys.None && Editor.Selection.Start.Paragraph?.Parent is ListItem)
        {
            Editor.BeginChange();
            try { EditingCommands.EnterParagraphBreak.Execute(null, Editor); NormalizeLists(); }
            finally { Editor.EndChange(); }
            return true;
        }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && (e.Key == Key.L || e.Key == Key.N))
        { ToggleList(e.Key == Key.L ? ListKind.Bullet : ListKind.Decimal); return true; }
        // Keep this release's list structure at one level. Tab inserts a literal tab;
        // indent/outdent commands must not silently create an unsupported nested list.
        if (Editor.Selection.Start.Paragraph?.Parent is ListItem && e.Key == Key.Tab)
        {
            if (Keyboard.Modifiers == ModifierKeys.None) Editor.Selection.Text = "\t";
            return true;
        }
        if (Editor.Selection.Start.Paragraph?.Parent is ListItem && e.Key == Key.M && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return true;
        return false;
    }
}
