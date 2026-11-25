using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace IndependentOffice.Writer;

public partial class MainWindow
{
    private bool storyActive, storyHeader, loadingStory, revertingStory;
    internal string StoryMessage { get; private set; } = "";
    internal bool StoryEditing => storyActive;
    private RichTextBox FormatTarget => storyActive ? PagePresenter.StoryEditor : Editor;

    private void InitializeStories()
    {
        PagePresenter.StoryInvoked += (header, page) => EditStory(header, page);
        PagePresenter.StoryEditor.TextChanged += (_, _) => CommitStory();
        PagePresenter.StoryEditor.SelectionChanged += (_, _) => { if (storyActive) UpdateFormattingState(); };
    }

    private void EditHeaderClick(object sender, RoutedEventArgs e) => EditStory(true, null);
    private void EditFooterClick(object sender, RoutedEventArgs e) => EditStory(false, null);
    private void InsertPageNumberClick(object sender, RoutedEventArgs e)
    {
        if (!storyActive || storyHeader) EditStory(false, null);
        InsertStoryField(StoryFieldKind.Page);
    }

    internal void EditStory(bool header, int? page)
    {
        var chrome = DocumentChrome.Get(Editor.Document);
        var target = page == null ? (header ? chrome?.Header : chrome?.Footer) : StoryPlacement.Pick(chrome, header, page.Value);
        if (target?.Preserved != null)
        {
            Note(header
                ? "这一页的页眉含有尚未支持的结构，已原样保留。保存时会写回，但不能在这里修改。"
                : "这一页的页脚含有尚未支持的结构，已原样保留。保存时会写回，但不能在这里修改。");
            return;
        }
        if (page != null && target == null && chrome?.DifferentFirstPage == true && page == 1)
        {
            Note("首页使用单独的页眉页脚。这一页没有可编辑的默认内容。");
            return;
        }
        if (page != null && target == null && chrome?.OddAndEven == true && page % 2 == 0)
        {
            Note("偶数页使用单独的页眉页脚。这一页没有可编辑的默认内容。");
            return;
        }
        var paragraphs = (header ? chrome?.Header : chrome?.Footer)?.Paragraphs ?? new() { new TextParagraph(ParagraphAlignment.Left, new()) };
        var pageNumber = page ?? Math.Max(1, PagePresenter.CaretPage);
        loadingStory = true;
        try
        {
            PagePresenter.ShowStory(StoryFlow.ToFlow(paragraphs, pageNumber, Math.Max(1, PagePresenter.PageCount)), header, pageNumber);
        }
        finally { loadingStory = false; }
        storyActive = true;
        storyHeader = header;
        PagePresenter.StoryEditor.ApplyTemplate();
        RetargetCommands(PagePresenter.StoryEditor);
        Note(header ? "正在编辑页眉。Esc 返回正文。页码会按域保存。" : "正在编辑页脚。Esc 返回正文。页码会按域保存。");
        PagePresenter.StoryEditor.Focus();
    }

    internal void CloseStory()
    {
        if (!storyActive && !PagePresenter.StoryOpen) return;
        storyActive = false;
        PagePresenter.HideStory();
        RetargetCommands(Editor);
        Note("");
        Editor.Focus();
    }

    internal void ReplaceStoryText(string text)
    {
        if (!storyActive) throw new InvalidOperationException("请先进入页眉或页脚。");
        var editor = PagePresenter.StoryEditor;
        editor.Selection.Select(editor.Document.ContentStart, editor.Document.ContentEnd);
        editor.BeginChange();
        try { editor.Selection.Text = text; }
        finally { editor.EndChange(); }
    }

    internal void InsertStoryField(StoryFieldKind kind)
    {
        if (!storyActive)
        {
            Note("这个页眉或页脚不能在这里修改，已有内容会原样保存。");
            return;
        }
        var editor = PagePresenter.StoryEditor;
        var page = Math.Max(1, PagePresenter.CaretPage);
        var count = Math.Max(page, PagePresenter.PageCount);
        var run = new Run(kind == StoryFieldKind.Page ? page.ToString() : count.ToString());
        ApplyStoryRun(run);
        StoryMarks.SetField(run, new StoryField(kind, kind == StoryFieldKind.Page ? " PAGE  \\* MERGEFORMAT " : " NUMPAGES  \\* MERGEFORMAT "));
        editor.BeginChange();
        try
        {
            var caret = editor.CaretPosition.GetInsertionPosition(LogicalDirection.Forward) ?? editor.CaretPosition;
            var paragraph = caret.Paragraph ?? editor.Document.Blocks.OfType<Paragraph>().LastOrDefault();
            if (paragraph == null)
            {
                paragraph = new Paragraph(run);
                editor.Document.Blocks.Add(paragraph);
            }
            else if (caret.Parent is Run host && host.Parent == paragraph)
            {
                var hostText = host.Text ?? "";
                var offset = Math.Clamp(host.ContentStart.GetOffsetToPosition(caret), 0, hostText.Length);
                if (offset <= 0) paragraph.Inlines.InsertBefore(host, run);
                else if (offset >= hostText.Length) paragraph.Inlines.InsertAfter(host, run);
                else
                {
                    var rest = new Run(hostText[offset..])
                    {
                        FontWeight = host.FontWeight, FontStyle = host.FontStyle, FontFamily = host.FontFamily, FontSize = host.FontSize, TextDecorations = host.TextDecorations
                    };
                    host.Text = hostText[..offset];
                    paragraph.Inlines.InsertAfter(host, run);
                    paragraph.Inlines.InsertAfter(run, rest);
                }
            }
            else paragraph.Inlines.Add(run);
            editor.CaretPosition = run.ContentEnd;
        }
        finally { editor.EndChange(); }
    }

    private void ApplyStoryRun(Run run)
    {
        var source = PagePresenter.StoryEditor.Selection;
        run.FontWeight = source.GetPropertyValue(TextElement.FontWeightProperty) is FontWeight weight && weight.ToOpenTypeWeight() >= 700 ? FontWeights.Bold : FontWeights.Normal;
        run.FontStyle = source.GetPropertyValue(TextElement.FontStyleProperty) is FontStyle style && style != FontStyles.Normal ? FontStyles.Italic : FontStyles.Normal;
        run.FontFamily = source.GetPropertyValue(TextElement.FontFamilyProperty) is FontFamily family ? family : new FontFamily("Microsoft YaHei");
        run.FontSize = source.GetPropertyValue(TextElement.FontSizeProperty) is double size && size > 0 ? size : 14;
    }

    private void CommitStory()
    {
        if (loadingStory || revertingStory || !storyActive) return;
        try
        {
            var paragraphs = StoryFlow.FromFlow(PagePresenter.StoryEditor.Document);
            var chrome = DocumentChrome.Get(Editor.Document) ?? SectionChrome.Create(DocumentPage.Get(Editor.Document));
            var existing = storyHeader ? chrome.Header : chrome.Footer;
            if (existing?.Preserved != null) return;
            var content = new StoryContent { Paragraphs = paragraphs };
            chrome = storyHeader ? chrome with { Header = content } : chrome with { Footer = content };
            DocumentChrome.Set(Editor.Document, chrome);
            RefreshDirtyState();
            PagePresenter.InvalidateVisual();
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
        {
            revertingStory = true;
            try { PagePresenter.StoryEditor.Undo(); }
            finally { revertingStory = false; }
            Note(ex.Message);
        }
    }

    private void RetargetCommands(IInputElement target)
    {
        foreach (var button in new ButtonBase[] { UndoButton, RedoButton, BoldButton, ItalicButton, UnderlineButton, LeftButton, CenterButton, RightButton, JustifyButton })
            button.CommandTarget = target;
    }

    private void Note(string message)
    {
        StoryMessage = message;
        if (PaperStatus != null && message.Length > 0) PaperStatus.Text = message;
    }

    internal bool BlockStoryObjects(string action)
    {
        if (!storyActive) return false;
        Note("页眉和页脚只支持文字和页码。请先返回正文再" + action + "。");
        return true;
    }
}
