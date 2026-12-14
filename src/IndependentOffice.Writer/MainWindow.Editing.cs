using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IndependentOffice.Writer;

public partial class MainWindow
{
    private List<SearchMatch> searchMatches = new();
    private string savedContent = "";
    private bool replacing;
    private SearchHighlightAdorner? searchHighlight;

    private const string InternalClipboardFormat = "IndependentOffice.Writer.InternalClipboard";
    private bool hyperlinkNavigateHooked;
    private bool clipboardHooked;
    private bool forcePlainPaste;
    private void EditorLoaded(object sender, RoutedEventArgs e)
    {
        if (!hyperlinkNavigateHooked)
        {
            hyperlinkNavigateHooked = true;
            Editor.AddHandler(Hyperlink.RequestNavigateEvent, new System.Windows.Navigation.RequestNavigateEventHandler(OnHyperlinkNavigate));
        }
        if (!clipboardHooked)
        {
            clipboardHooked = true;
            DataObject.AddCopyingHandler(Editor, OnEditorCopying);
            DataObject.AddPastingHandler(Editor, OnEditorPasting);
        }
        EnsureResizeOverlay();
        if (searchHighlight != null) return;
        var layer = AdornerLayer.GetAdornerLayer(Editor);
        if (layer == null) return;
        searchHighlight = new SearchHighlightAdorner(Editor); layer.Add(searchHighlight);
    }
    private void OnEditorCopying(object sender, DataObjectCopyingEventArgs e)
    {
        if (e.IsDragDrop) return;
        try { e.DataObject.SetData(InternalClipboardFormat, "1"); }
        catch (Exception) { }
    }
    private void OnEditorPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.IsDragDrop) return;
        var plainOnly = forcePlainPaste;
        forcePlainPaste = false;
        if (!plainOnly && e.DataObject.GetDataPresent(InternalClipboardFormat)) return;
        e.CancelCommand();
        e.Handled = true;
        try { PasteDataObject(e.DataObject, plainOnly); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "粘贴未完成"); }
    }
    internal bool PastePlainTextCommand()
    {
        forcePlainPaste = true;
        try { Editor.Paste(); return true; }
        finally { forcePlainPaste = false; }
    }
    // External pastes from Word/WPS/browsers carry raw RTF/XAML that breaks FlowDocument serialization.
    // Sanitize text pastes to clean Unicode text and transcode image-only pastes (screenshots) into valid InlinePicture PNGs.
    internal bool PasteDataObject(IDataObject data, bool plainTextOnly = false)
    {
        var hasText = data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Text);
        if (!plainTextOnly && !hasText && data.GetDataPresent(DataFormats.Bitmap))
        {
            var source = data.GetData(DataFormats.Bitmap) as BitmapSource;
            if (source == null) return false;
            return PasteBitmap(source);
        }
        if (!hasText) return false;
        var raw = (data.GetDataPresent(DataFormats.UnicodeText) ? data.GetData(DataFormats.UnicodeText) : data.GetData(DataFormats.Text)) as string;
        if (string.IsNullOrEmpty(raw)) return false;
        var normalized = raw.Replace("\r\n", "\n").Replace('\r', '\n');
        if (SelectedHyperlink() != null) normalized = normalized.Replace('\n', ' ');
        Editor.BeginChange();
        try
        {
            Editor.Selection.Text = normalized.Replace("\n", Environment.NewLine);
            Editor.CaretPosition = Editor.Selection.End;
        }
        finally { Editor.EndChange(); }
        Editor.Focus();
        return true;
    }
    internal bool PasteBitmap(BitmapSource source)
    {
        BitmapSource frame = source;
        if ((long)frame.PixelWidth * frame.PixelHeight > 16000000)
        {
            var ratio = Math.Sqrt(15000000.0 / ((double)frame.PixelWidth * frame.PixelHeight));
            frame = new TransformedBitmap(frame, new ScaleTransform(ratio, ratio));
        }
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(frame));
        using var ms = new MemoryStream();
        encoder.Save(ms);
        var picture = PictureCodec.FromBytes(ms.ToArray());
        InsertPicture(picture);
        return true;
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
