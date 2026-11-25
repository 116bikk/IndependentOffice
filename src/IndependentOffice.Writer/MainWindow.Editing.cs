using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;

namespace IndependentOffice.Writer;

public partial class MainWindow
{
    private List<SearchMatch> searchMatches = new();
    private string savedContent = "";
    private bool replacing;
    private SearchHighlightAdorner? searchHighlight;

    private bool hyperlinkNavigateHooked;
    private void EditorLoaded(object sender, RoutedEventArgs e)
    {
        if (!hyperlinkNavigateHooked)
        {
            hyperlinkNavigateHooked = true;
            Editor.AddHandler(Hyperlink.RequestNavigateEvent, new System.Windows.Navigation.RequestNavigateEventHandler(OnHyperlinkNavigate));
        }
        EnsureResizeOverlay();
        if (searchHighlight != null) return;
        var layer = AdornerLayer.GetAdornerLayer(Editor);
        if (layer == null) return;
        searchHighlight = new SearchHighlightAdorner(Editor); layer.Add(searchHighlight);
    }

    private string CaptureContent() => JsonSerializer.Serialize(DocumentBridge.FromFlow(Editor.Document));
    private void MarkClean()
    {
        savedContent = CaptureContent(); dirty = false; UpdateTitle();
    }
    private void RefreshDirtyState()
    {
        try { dirty = CaptureContent() != savedContent; }
        catch (System.NotSupportedException) { dirty = true; }
        catch (System.IO.InvalidDataException) { dirty = true; }
    }
    private void ResetHistory()
    {
        Editor.IsUndoEnabled = false; Editor.IsUndoEnabled = true;
        CommandManager.InvalidateRequerySuggested();
    }
    private void ShowSearch(bool replace)
    {
        SearchPanel.Visibility = Visibility.Visible;
        ReplaceRow.Visibility = replace ? Visibility.Visible : Visibility.Collapsed;
        var selection = DocumentBridge.Text(Editor.Selection.Start, Editor.Selection.End);
        if (selection.Length > 0 && selection.IndexOfAny(new[] { '\r', '\n' }) < 0)
            SearchQuery.Text = selection;
        RefreshSearch(false);
        SearchQuery.Focus(); SearchQuery.SelectAll();
    }
    private void FindClick(object sender, RoutedEventArgs e) => ShowSearch(false);
    private void ReplaceClick(object sender, RoutedEventArgs e) => ShowSearch(true);
    private void CloseSearchClick(object sender, RoutedEventArgs e)
    {
        SearchPanel.Visibility = Visibility.Collapsed; Editor.Focus();
        searchHighlight?.SetMatch(null);
    }
    private void SearchChanged(object sender, RoutedEventArgs e) => RefreshSearch(true);
    private int SelectedMatchIndex() => searchMatches.FindIndex(m =>
        m.Start.IsInSameDocument(Editor.Selection.Start) &&
        m.Start.CompareTo(Editor.Selection.Start) == 0 && m.End.CompareTo(Editor.Selection.End) == 0);
    private void RefreshSearch(bool selectFirst)
    {
        if (replacing || SearchQuery == null || SearchStatus == null || SearchPanel == null || Editor == null) return;
        if (SearchPanel.Visibility != Visibility.Visible) return;
        searchMatches = DocumentSearch.Find(Editor.Document, SearchQuery.Text, MatchCase.IsChecked == true);
        if (selectFirst && searchMatches.Count > 0) SelectSearchMatch(0);
        UpdateSearchStatus();
    }
    private void UpdateSearchStatus()
    {
        if (SearchStatus == null || SearchQuery == null) return;
        var index = SelectedMatchIndex();
        searchHighlight?.SetMatch(SearchPanel.Visibility == Visibility.Visible && index >= 0 ? searchMatches[index] : null);
        SearchStatus.Text = SearchQuery.Text.Length == 0 ? "输入查找内容" : searchMatches.Count == 0 ? "未找到匹配内容" :
            index < 0 ? $"共 {searchMatches.Count} 处" : $"第 {index + 1} / {searchMatches.Count} 处";
    }
    private void SelectSearchMatch(int index)
    {
        var match = searchMatches[index];
        Editor.Selection.Select(match.Start, match.End);
        if (match.Start.HasValidLayout)
        {
            var rect = match.Start.GetCharacterRect(LogicalDirection.Forward);
            if (!rect.IsEmpty) { rect.Width = System.Math.Max(rect.Width, 2); Editor.BringIntoView(rect); }
        }
        else match.Start.Paragraph?.BringIntoView();
    }
    internal bool FindNextMatch(bool previous = false)
    {
        RefreshSearch(false);
        if (searchMatches.Count == 0) return false;
        var selected = SelectedMatchIndex();
        int index;
        if (selected >= 0) index = (selected + (previous ? searchMatches.Count - 1 : 1)) % searchMatches.Count;
        else if (previous)
        {
            index = searchMatches.FindLastIndex(m => m.End.CompareTo(Editor.Selection.Start) <= 0);
            if (index < 0) index = searchMatches.Count - 1;
        }
        else
        {
            index = searchMatches.FindIndex(m => m.Start.CompareTo(Editor.Selection.End) >= 0);
            if (index < 0) index = 0;
        }
        SelectSearchMatch(index); UpdateSearchStatus(); return true;
    }
    private void FindNextClick(object sender, RoutedEventArgs e) => FindNextMatch();
    private void FindPreviousClick(object sender, RoutedEventArgs e) => FindNextMatch(true);
    internal int ReplaceCurrentMatch()
    {
        RefreshSearch(false);
        var index = SelectedMatchIndex();
        if (index < 0) { FindNextMatch(); return 0; }
        replacing = true;
        Editor.BeginChange();
        try { DocumentSearch.Replace(searchMatches[index], ReplacementText.Text); }
        finally { Editor.EndChange(); replacing = false; }
        RefreshSearch(false); FindNextMatch();
        return 1;
    }
    private void ReplaceCurrentClick(object sender, RoutedEventArgs e) => ReplaceCurrentMatch();
    internal int ReplaceAllMatches()
    {
        RefreshSearch(false);
        var count = searchMatches.Count;
        if (count == 0) return 0;
        replacing = true;
        Editor.BeginChange();
        try
        {
            // Later ranges first: earlier replacements cannot invalidate later positions.
            foreach (var match in searchMatches.AsEnumerable().Reverse())
                DocumentSearch.Replace(match, ReplacementText.Text);
        }
        finally { Editor.EndChange(); replacing = false; }
        RefreshSearch(false);
        SearchStatus.Text = $"已替换 {count} 处";
        return count;
    }
    private void ReplaceAllClick(object sender, RoutedEventArgs e) => ReplaceAllMatches();
    private void SearchInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { FindNextMatch(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; }
        else if (e.Key == Key.Escape) { CloseSearchClick(sender, e); e.Handled = true; }
    }
}
