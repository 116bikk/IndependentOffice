using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace IndependentOffice.Writer;

public partial class MainWindow
{
    private DocumentWorkspace? workspace;
    private WorkspaceDocument? workspaceDocument;
    private DocumentGroup? selectedWorkspaceGroup;
    private string? sourceFile;
    internal string? WorkspaceFile => path ?? sourceFile;
    internal bool WorkspaceDirty => dirty;
    internal void AttachWorkspace(DocumentWorkspace owner, WorkspaceDocument document)
    {
        workspace = owner; workspaceDocument = document; selectedWorkspaceGroup = document.Group;
        WorkspaceButton.Visibility = Visibility.Visible;
        UpdateTitle(); RefreshWorkspace();
    }
    private DocumentGroup? SelectedWorkspaceGroup => selectedWorkspaceGroup ?? workspaceDocument?.Group;
    private void WorkspaceClick(object sender, RoutedEventArgs e)
    {
        if (workspace == null) return;
        WorkspaceOverlay.Visibility = WorkspaceOverlay.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (WorkspaceOverlay.Visibility == Visibility.Visible) RefreshWorkspace();
    }
    internal void HideWorkspace() => WorkspaceOverlay.Visibility = Visibility.Collapsed;
    private void CloseWorkspaceClick(object sender, RoutedEventArgs e) { HideWorkspace(); Editor.Focus(); }
    private void WorkspaceNewClick(object sender, RoutedEventArgs e)
    {
        try { workspace?.NewDocument(SelectedWorkspaceGroup); }
        catch (InvalidOperationException ex) { WorkspaceStatus.Text = ex.Message; }
    }
    private void WorkspaceOpenClick(object sender, RoutedEventArgs e) => OpenWorkspaceFiles(SelectedWorkspaceGroup);
    private void OpenWorkspaceFiles(DocumentGroup? group)
    {
        if (workspace == null) return;
        var dialog = new OpenFileDialog { Filter = "DOCX 文档|*.docx", Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        var failures = new System.Collections.Generic.List<string>();
        foreach (var file in dialog.FileNames)
            try { workspace.OpenDocument(file, group); }
            catch (Exception ex) { failures.Add(DescribeOpenFailure(ex, file)); }
        if (failures.Count > 0) MessageBox.Show(this, string.Join(Environment.NewLine + Environment.NewLine, failures), OpenFailureTitle);
    }
    private void NewWorkspaceGroupClick(object sender, RoutedEventArgs e)
    {
        if (workspace == null) return;
        WorkspaceStatus.Text = "";
        selectedWorkspaceGroup = workspace.CreateGroup(); WorkspaceGroupName.Text = selectedWorkspaceGroup.Name; RefreshWorkspace();
        WorkspaceGroupName.Focus(); WorkspaceGroupName.SelectAll();
    }
    private void RenameWorkspaceGroupClick(object sender, RoutedEventArgs e)
    {
        if (workspace == null || SelectedWorkspaceGroup is not { } group) return;
        workspace.RenameGroup(group, WorkspaceGroupName.Text, out var error); WorkspaceStatus.Text = error;
    }
    private void EnterWorkspaceGroupClick(object sender, RoutedEventArgs e)
    {
        try { if (SelectedWorkspaceGroup is { } group) workspace?.EnterGroup(group); }
        catch (InvalidOperationException ex) { WorkspaceStatus.Text = ex.Message; }
    }
    private void TileWorkspaceGroupClick(object sender, RoutedEventArgs e)
    {
        if (workspace == null || SelectedWorkspaceGroup is not { } group) return;
        workspace.TileGroup(group, out var message); WorkspaceStatus.Text = message;
    }
    internal void RefreshWorkspace()
    {
        UpdateNavigation();
        if (workspace == null || workspaceDocument == null) return;
        WorkspaceLabel.Text = $"工作区 · {workspace.Documents.Count}";
        WorkspaceButton.ToolTip = $"{workspaceDocument.Group.Name} · 文档分组与切换 · Ctrl+Shift+O";
        if (WorkspaceOverlay.Visibility != Visibility.Visible) return;
        var selected = SelectedWorkspaceGroup!;
        WorkspaceGroupTitle.Text = selected.Name;
        if (!WorkspaceGroupName.IsKeyboardFocusWithin) WorkspaceGroupName.Text = selected.Name;
        WorkspaceGroups.Children.Clear(); WorkspaceCards.Children.Clear();
        foreach (var group in workspace.Groups)
        {
            int count = workspace.Documents.Count(d => d.Group == group);
            var button = new Button { Style = (Style)FindResource("Action"),
                Content = new TextBlock { Text = $"{group.Name}   {count}", TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 162 }, ToolTip = group.Name,
                HorizontalContentAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3, 0, 3), Padding = new Thickness(14, 12, 14, 12) };
            if (group == selected) button.SetResourceReference(BackgroundProperty, "BrushDDEAFF");
            button.Click += (_, _) => { selectedWorkspaceGroup = group; WorkspaceGroupName.Text = group.Name; WorkspaceStatus.Text = ""; RefreshWorkspace(); };
            WorkspaceGroups.Children.Add(button);
        }
        var documents = workspace.Documents.Where(d => d.Group == selected).ToArray();
        WorkspaceEmpty.Visibility = documents.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var item in documents)
        {
            var window = item.Window;
            var content = new StackPanel();
            var name = new TextBlock { Text = window.DocumentName.Text, FontWeight = FontWeights.SemiBold,
                FontSize = 15, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = window.WorkspaceFile ?? window.DocumentName.Text };
            content.Children.Add(name);
            var state = new TextBlock { Text = window.SaveState.Text, FontSize = 11, Margin = new Thickness(0, 9, 0, 0) };
            state.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); content.Children.Add(state);
            var text = DocumentBridge.Text(window.Editor.Document.ContentStart, window.Editor.Document.ContentEnd).Replace('\r', ' ').Replace('\n', ' ').Trim();
            var preview = new TextBlock { Text = text.Length == 0 ? "空白文档" : string.Concat(text.EnumerateRunes().Take(100).Select(r => r.ToString())),
                FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxHeight = 60, Margin = new Thickness(0, 20, 0, 0) };
            preview.SetResourceReference(TextBlock.ForegroundProperty, "Brush536178"); content.Children.Add(preview);
            var open = new Button { Style = (Style)FindResource("Action"), Content = content,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(18), Height = 168 };
            open.Click += (_, _) => workspace.Activate(window);
            var controls = new DockPanel { Margin = new Thickness(10, 0, 10, 8) };
            var close = new Button { Style = (Style)FindResource("Action"), Content = "关闭", Padding = new Thickness(8, 6, 8, 6) };
            DockPanel.SetDock(close, Dock.Right); close.Click += (_, _) => { workspace.Activate(window); window.Close(); }; controls.Children.Add(close);
            var move = new Button { Style = (Style)FindResource("Action"), Content = "移至文档组 ▾", Padding = new Thickness(8, 6, 8, 6) };
            var menu = new ContextMenu();
            foreach (var group in workspace.Groups)
            {
                var entry = new MenuItem { Header = group.Name, IsCheckable = true, IsChecked = group == item.Group, IsEnabled = group != item.Group };
                entry.Click += (_, _) => { menu.IsOpen = false; workspace.Move(item, group); }; menu.Items.Add(entry);
            }
            move.ContextMenu = menu; move.Click += OpenInsertMenu; controls.Children.Add(move);
            var cardContent = new StackPanel(); cardContent.Children.Add(open); cardContent.Children.Add(controls);
            var card = new Border { Width = 256, Margin = new Thickness(0, 0, 16, 16), CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1), Child = cardContent };
            card.SetResourceReference(Border.BackgroundProperty, "BrushF8FAFD");
            card.SetResourceReference(Border.BorderBrushProperty, "BrushDCE3ED"); WorkspaceCards.Children.Add(card);
        }
    }
    private bool WorkspaceKey(KeyEventArgs e)
    {
        if (workspace == null) return false;
        if (e.Key == Key.O && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        { WorkspaceClick(this, new()); return true; }
        if (e.Key == Key.Escape && WorkspaceOverlay.Visibility == Visibility.Visible)
        { HideWorkspace(); Editor.Focus(); return true; }
        if (e.Key == Key.Tab && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        { workspace.Cycle(this, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); return true; }
        return false;
    }
}
