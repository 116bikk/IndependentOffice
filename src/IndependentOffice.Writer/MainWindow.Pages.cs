using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace IndependentOffice.Writer;

public partial class MainWindow
{
    private bool updatingPage;
    internal void RefreshPaperMenu()
    {
        var menu=PaperToolbarButton.ContextMenu;
        menu.Items.Clear(); var page=DocumentPage.Get(Editor.Document);
        foreach(var preset in PaperPreset.All)
        {
            var item=new MenuItem { Header=preset.Label, Tag=preset,
                IsChecked=Math.Abs(preset.WidthTwips-Math.Min(page.WidthTwips,page.HeightTwips))<=1 &&
                    Math.Abs(preset.HeightTwips-Math.Max(page.WidthTwips,page.HeightTwips))<=1 };
            item.Click += (_,_) => {
                var current=DocumentPage.Get(Editor.Document); bool horizontal=current.WidthTwips>current.HeightTwips;
                if(!ApplyPageLayout(current with { WidthTwips=horizontal?preset.HeightTwips:preset.WidthTwips,
                    HeightTwips=horizontal?preset.WidthTwips:preset.HeightTwips })) SelectionInfo.Text=PaperStatus.Text;
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        foreach(bool horizontal in new[]{false,true})
        {
            var item=new MenuItem {Header=horizontal?"横向":"纵向", Tag=horizontal, IsChecked=(page.WidthTwips>page.HeightTwips)==horizontal};
            item.Click += (_,_) => {
                var current=DocumentPage.Get(Editor.Document); int shortSide=Math.Min(current.WidthTwips,current.HeightTwips),longSide=Math.Max(current.WidthTwips,current.HeightTwips);
                if(!ApplyPageLayout(current with {WidthTwips=horizontal?longSide:shortSide,HeightTwips=horizontal?shortSide:longSide})) SelectionInfo.Text=PaperStatus.Text;
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var more=new MenuItem {Header="更多排版与对象工具…"};
        var paragraph=Editor.CaretPosition.Paragraph;
        var breakBefore=new MenuItem {Header="当前段落从新页开始",IsCheckable=true,IsChecked=paragraph?.BreakPageBefore==true,
            IsEnabled=paragraph?.Parent is System.Windows.Documents.FlowDocument,ToolTip="适用于正文普通段落，可在分页预览与导出中查看"};
        breakBefore.Click+=(_,_)=> {
            if(paragraph==null)return;
            Editor.BeginChange();
            try {paragraph.BreakPageBefore=breakBefore.IsChecked;} finally {Editor.EndChange();}
            RefreshDirtyState(); UpdateTitle(); UpdatePagePresentation();
            PaperStatus.Text="已更新段前分页 · 可在分页预览中查看";
        };
        menu.Items.Add(breakBefore);
        more.Click+=(_,_)=>ShowPageTools();menu.Items.Add(more);
        var preview=new MenuItem {Header="分页预览与打印…",InputGestureText="Ctrl+P"};
        preview.Click+=(_,_)=>OpenPrintPreview(); menu.Items.Add(preview);
    }
    internal bool InsertPageBreak()
    {
        var current = Editor.CaretPosition.Paragraph;
        if (current == null || current.Parent is not FlowDocument)
        {
            PaperStatus.Text = "请在正文普通段落中插入分页符";
            return false;
        }
        Editor.BeginChange();
        try
        {
            if (!Editor.Selection.IsEmpty) Editor.Selection.Text = "";
            var insertion = Editor.CaretPosition.GetInsertionPosition(LogicalDirection.Forward) ?? Editor.CaretPosition;
            var nextStart = insertion.InsertParagraphBreak();
            var next = nextStart.Paragraph;
            if (next != null && next.Parent is FlowDocument)
            {
                if (double.IsNaN(next.Margin.Left) || double.IsNaN(next.Margin.Top)) next.Margin = new Thickness(0);
                next.BreakPageBefore = true;
            }
            Editor.CaretPosition = nextStart;
        }
        finally { Editor.EndChange(); }
        RefreshDirtyState(); UpdateTitle(); UpdatePagePresentation(); Editor.Focus();
        PaperStatus.Text = "已插入分页符 · 新段落从下一页开始";
        return true;
    }
    private void InsertPageBreakClick(object sender, RoutedEventArgs e)
    {
        if (!InsertPageBreak()) MessageBox.Show(this, "请在正文普通段落中插入分页符（表格或列表内暂不支持）。", "插入分页符");
    }
    private void OpenPrintPreview()
    {
        try {new PrintPreviewWindow(this,DocumentBridge.FromFlow(Editor.Document)).ShowDialog();}
        catch(Exception) {MessageBox.Show(this,"分页预览未能打开，请检查文档内容与纸张设置。","分页预览");}
    }
    private void PaperToolbarClick(object sender,RoutedEventArgs e)
    {
        RefreshPaperMenu(); var menu=PaperToolbarButton.ContextMenu;
        menu.PlacementTarget=PaperToolbarButton; menu.Placement=PlacementMode.Bottom; menu.IsOpen=true;
    }
    private void InitializePageControls()
    {
        updatingPage = true;
        PaperSizeChoice.ItemsSource = PaperPreset.All;
        updatingPage = false;
        UpdatePagePresentation();
    }
    internal bool ApplyPageLayout(PageLayout page)
    {
        try
        {
            PageLayout.Validate(page);
            double available = (page.WidthTwips - page.LeftTwips - page.RightTwips) / 20.0;
            var model = DocumentBridge.FromFlow(Editor.Document);
            if (model.Blocks.OfType<DocumentTable>().Any(t => t.ColumnWidths.Sum() > available + 0.05) ||
                model.Paragraphs.SelectMany(p => p.Segments).Any(s => s.Picture?.WidthPoints > available + 0.05))
                throw new InvalidDataException("当前表格或图片宽于所选纸张的可用宽度，请先缩小对象再切换。");
        }
        catch (InvalidDataException ex)
        { PaperStatus.Text = ex.Message; UpdatePagePresentation(); return false; }
        DocumentPage.Set(Editor.Document, page);
        RefreshDirtyState(); UpdateTitle(); UpdatePagePresentation(); RefreshResizeOverlay();
        PaperStatus.Text = "已应用纸张设置 · 自动分页";
        return true;
    }
    private void UpdatePagePresentation()
    {
        if (PaperSizeChoice == null || PaperDirectionChoice == null || Editor == null || Paper == null || EmptyHint == null) return;
        updatingPage = true;
        try
        {
            var page = DocumentPage.Get(Editor.Document);
            Paper.Width = page.WidthDip; Paper.MinHeight = page.HeightDip; Editor.MinHeight = 0; PagePresenter?.SetPage(page);
            Editor.Padding = page.Padding;
            EmptyHint.Margin = new Thickness(page.Padding.Left, page.Padding.Top + 2, page.Padding.Right, 0);
            bool landscape = page.WidthTwips > page.HeightTwips;
            PaperSizeChoice.SelectedItem = PaperPreset.All.FirstOrDefault(p =>
                Math.Abs(p.WidthTwips - Math.Min(page.WidthTwips,page.HeightTwips)) <= 1 &&
                Math.Abs(p.HeightTwips - Math.Max(page.WidthTwips,page.HeightTwips)) <= 1);
            PaperSizeChoice.Text = PaperSizeChoice.SelectedItem is PaperPreset preset ? preset.Label : "自定义纸张";
            PaperDirectionChoice.SelectedIndex = landscape ? 1 : 0;
            PaperDimensions.Text = $"{page.WidthTwips * 25.4 / 1440:0.#} × {page.HeightTwips * 25.4 / 1440:0.#} mm";
            double body = TableBridge.BodyWidthPoints(page);
            foreach (var table in Editor.Document.Blocks.OfType<Table>()) TableBridge.Place(table, body);
        }
        finally { updatingPage = false; }
    }
    private void PaperChoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingPage || Editor == null || sender is not ComboBox combo || !combo.IsKeyboardFocusWithin) return;
        var current = DocumentPage.Get(Editor.Document);
        bool landscape = PaperDirectionChoice.SelectedIndex == 1;
        int shortSide = Math.Min(current.WidthTwips,current.HeightTwips), longSide = Math.Max(current.WidthTwips,current.HeightTwips);
        if (combo == PaperSizeChoice && combo.SelectedItem is PaperPreset preset) { shortSide = preset.WidthTwips; longSide = preset.HeightTwips; }
        ApplyPageLayout(current with { WidthTwips = landscape ? longSide : shortSide, HeightTwips = landscape ? shortSide : longSide });
    }
}
