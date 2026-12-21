using System;
using System.Globalization;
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
    private bool? sidebarRequested;
    private bool? inspectorRequested;
    private bool updatingInspector;
    private double inspectorWidth=440;
    private void AssistantResizeCompleted(object sender,DragCompletedEventArgs e)
    {
        // With a preview splitter, the column's new Width is committed before
        // layout updates ActualWidth. Reading ActualWidth here would snap back.
        inspectorWidth=Math.Clamp(InspectorColumn.Width.IsAbsolute?InspectorColumn.Width.Value:InspectorColumn.ActualWidth,360,600);
        UpdateShellLayout();
    }

    private void ShellContentRendered(object? sender, EventArgs e) => Editor.Focus();

    private void ShellSizeChanged(object sender, SizeChangedEventArgs e) => UpdateShellLayout();
    private void UpdateShellLayout()
    {
        if (Sidebar == null || Inspector == null || CommandBar == null) return;
        if (SaveState != null) SaveState.Visibility = ActualWidth < 1200 ? Visibility.Collapsed : Visibility.Visible;
        bool left = !focusMode && (sidebarRequested ?? ActualWidth >= 1380 && ActualWidth-214-inspectorWidth>=960);
        bool right = !focusMode && (inspectorRequested ?? ActualWidth >= 1100);
        Sidebar.Visibility = left ? Visibility.Visible : Visibility.Collapsed;
        SidebarColumn.Width = new GridLength(left ? 214 : 0);
        Inspector.Visibility = right ? Visibility.Visible : Visibility.Collapsed;
        InspectorColumn.Width = new GridLength(right ? Math.Clamp(inspectorWidth,360,Math.Max(360,Math.Min(600,ActualWidth-(left?214:0)-600))) : 0);
        CommandBar.Visibility = focusMode ? Visibility.Collapsed : Visibility.Visible;
        CommandRow.Height = new GridLength(focusMode ? 0 : 78);
    }
    private void ToggleSidebarClick(object sender, RoutedEventArgs e)
    {
        sidebarRequested = Sidebar.Visibility != Visibility.Visible;
        if (focusMode) FocusClick(sender, e);
        UpdateShellLayout();
    }
    private void ToggleInspectorClick(object sender, RoutedEventArgs e)
    {
        inspectorRequested = Inspector.Visibility != Visibility.Visible;
        if (focusMode) FocusClick(sender, e);
        UpdateShellLayout();
    }
    private void OpenInsertMenu(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }
    }
    private void SmallerFontClick(object sender, RoutedEventArgs e) => StepFont(-0.5);
    private void LargerFontClick(object sender, RoutedEventArgs e) => StepFont(0.5);
    private void StepFont(double delta)
    {
        if (ChineseTypography.TryParse(SizeChoice.Text, out var points))
            ApplyFontSize(Math.Clamp(points + delta, 1, 400));
        else TypographyStatus.Text = "选区字号不一致，请先指定字号";
    }
    private void UpdateInspectorState()
    {
        if (BeforeSpacing == null || AfterSpacing == null || LineSpacingChoice == null || Editor == null) return;
        updatingInspector = true;
        try
        {
            var paragraphs = SelectedParagraphs();
            string Uniform(Func<Paragraph, double> value)
            {
                var values = paragraphs.Select(value).Distinct().ToArray();
                return values.Length == 1 ? values[0].ToString("0.##", CultureInfo.InvariantCulture) : "";
            }
            BeforeSpacing.Text = Uniform(p => p.Margin.Top * 0.75);
            AfterSpacing.Text = Uniform(p => p.Margin.Bottom * 0.75);
            var line = Uniform(p => double.IsNaN(p.LineHeight) ? 0 : p.LineHeight * 0.75);
            LineSpacingChoice.SelectedItem = LineSpacingChoice.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == line);
            LineSpacingChoice.Text = line == "0" ? "自动" : line.Length == 0 ? "混合" : line;
        }
        finally { updatingInspector = false; }
    }
    private void InspectorSpacingKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { UpdateInspectorState(); Editor.Focus(); e.Handled = true; return; }
        if (e.Key != Key.Enter || sender is not TextBox field) return;
        e.Handled = true;
        ApplyInspectorSpacing(field);
    }
    internal bool ApplyInspectorSpacing(TextBox field)
    {
        if (!double.TryParse(field.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        { InspectorStatus.Text = "请输入有效间距（磅），按 Enter 应用"; return false; }
        if (!ApplyParagraphLayout(field == BeforeSpacing ? value : null, field == AfterSpacing ? value : null, null, null, null, null, out var error))
        { InspectorStatus.Text = error; return false; }
        InspectorStatus.Text = "";
        UpdateInspectorState();
        return true;
    }
    private void InspectorLineChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updatingInspector || Editor == null || !LineSpacingChoice.IsKeyboardFocusWithin ||
            LineSpacingChoice.SelectedItem is not ComboBoxItem item) return;
        var value = double.Parse((string)item.Tag, CultureInfo.InvariantCulture);
        ApplyParagraphLayout(null, null, null, null, null, value, out var error);
        InspectorStatus.Text = error;
        UpdateInspectorState();
    }
    private void UpdateNavigation()
    {
        if (DocumentItems == null) return;
        DocumentItems.Children.Clear();
        var windows = workspace?.Documents.Select(d => d.Window).ToArray() ?? new[] { this };
        foreach (var window in windows)
        {
            var text = window.DocumentName.Text + (window.WorkspaceDirty ? " •" : "");
            var button = new Button
            {
                Style = (Style)FindResource("Action"), Tag = window,
                HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 14, 6, 14),
                Margin = new Thickness(0, 3, 0, 3), ToolTip = window.WorkspaceFile ?? text,
                Content = new TextBlock { Text = "▱  " + text, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 148 }
            };
            if (window == this) button.SetResourceReference(BackgroundProperty, "BrushDDEAFF");
            ((TextBlock)button.Content).SetResourceReference(TextBlock.ForegroundProperty, "Brush536178");
            button.Click += (_, _) =>
            {
                if (workspace != null) workspace.Activate(window);
                else Editor.Focus();
            };
            DocumentItems.Children.Add(button);
        }
        UpdateOutline();
    }
    internal void UpdateOutline()
    {
        if (OutlinePanel == null || OutlineItems == null || Editor?.Document == null) return;
        OutlineItems.Children.Clear();
        var headings = new System.Collections.Generic.List<(Paragraph Paragraph, string Title, int Level)>();
        foreach (var block in Editor.Document.Blocks)
        {
            if (block is not Paragraph p) continue;
            var text = DocumentBridge.Text(p.ContentStart, p.ContentEnd).Trim();
            if (text.Length == 0) continue;
            var runs = p.Inlines.OfType<Run>().Where(r => !string.IsNullOrWhiteSpace(r.Text)).ToList();
            if (runs.Count == 0 || !runs.All(r => r.FontWeight.ToOpenTypeWeight() >= 700)) continue;
            var maxPt = runs.Max(r => Math.Round(r.FontSize * 0.75 * 2, MidpointRounding.AwayFromZero) / 2);
            if (maxPt < 15.0) continue;
            var level = maxPt >= 20.0 ? 1 : maxPt >= 17.0 ? 2 : 3;
            headings.Add((p, text.Replace("\r", " ").Replace("\n", " "), level));
        }
        OutlinePanel.Visibility = headings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (paragraph, title, level) in headings)
        {
            var button = new Button
            {
                Style = (Style)FindResource("Action"),
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8 + (level - 1) * 10, 6, 6, 6),
                Margin = new Thickness(0, 1, 0, 1),
                ToolTip = title,
                Content = new TextBlock { Text = title, FontSize = level == 1 ? 12.5 : 11.5, FontWeight = level == 1 ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 156 - (level - 1) * 10 }
            };
            ((TextBlock)button.Content).SetResourceReference(TextBlock.ForegroundProperty, "Brush536178");
            button.Click += (_, _) => { Editor.CaretPosition = paragraph.ContentStart; paragraph.BringIntoView(); Editor.Focus(); };
            OutlineItems.Children.Add(button);
        }
    }
}
