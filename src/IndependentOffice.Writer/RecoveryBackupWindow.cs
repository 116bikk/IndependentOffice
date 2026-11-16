using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace IndependentOffice.Writer;

internal static class RecoveryBackupWindow
{
    internal static void Show(Window owner, string root, string? protectedSession)
    {
        var window = new Window
        {
            Title = "恢复备份管理",
            Width = 720,
            Height = 520,
            MinWidth = 560,
            MinHeight = 380,
            Owner = owner,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = new SolidColorBrush(Color.FromRgb(33, 42, 56)),
            Foreground = Brushes.WhiteSmoke,
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI"),
            FontSize = 13
        };
        var panel = new DockPanel { Margin = new Thickness(24) };
        window.Content = panel;
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0), Foreground = new SolidColorBrush(Color.FromRgb(232, 196, 140)) };
        DockPanel.SetDock(status, Dock.Bottom);
        panel.Children.Add(status);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        var delete = new Button { Content = "删除所选", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 8, 8, 0), IsEnabled = false, ToolTip = "永久删除所选副本。使用中的副本不能删除。" };
        var cleanup = new Button { Content = "清理已恢复备份", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 8, 8, 0), ToolTip = "只删除已恢复备份。尚未选择的副本和使用中的工作区会保留。" };
        var offer = new Button { Content = "下次启动时恢复所选", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 8, 8, 0), IsEnabled = false, ToolTip = "把已恢复备份移回，下次启动时可以恢复。不会关闭或覆盖当前文档。" };
        var close = new Button { Content = "关闭", Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 8, 0, 0), IsCancel = true };
        buttons.Children.Add(delete);
        buttons.Children.Add(cleanup);
        buttons.Children.Add(offer);
        buttons.Children.Add(close);
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(header, Dock.Top);
        panel.Children.Add(header);
        header.Children.Add(new TextBlock { Text = "恢复备份管理", FontSize = 22, Margin = new Thickness(0, 0, 0, 10) });
        header.Children.Add(new TextBlock
        {
            Text = "这些副本只在本机。删除前会再次确认，确认后不可恢复，也不会把文件发送到别处。列表只显示时间、文档名称和数量，不显示正文。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });
        header.Children.Add(new TextBlock
        {
            Text = "启动时的恢复列表只包含尚未恢复的副本。已恢复备份要用“下次启动时恢复所选”移回后，才会在下次启动时出现。该操作不关闭、不覆盖当前文档。使用中的副本不能删除。",
            TextWrapping = TextWrapping.Wrap
        });
        var list = new ListBox
        {
            Background = new SolidColorBrush(Color.FromRgb(42, 53, 70)),
            Foreground = Brushes.WhiteSmoke,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(4),
            HorizontalContentAlignment = HorizontalAlignment.Stretch
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(list, ScrollBarVisibility.Auto);
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding(nameof(RecoveryBackupItem.DisplayText)));
        text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
        text.SetValue(TextBlock.MarginProperty, new Thickness(2, 5, 2, 5));
        list.ItemTemplate = new DataTemplate { VisualTree = text };
        panel.Children.Add(list);

        static string ListingNote(RecoveryBackupListing listing)
        {
            if (listing.RootUnreadable) return "恢复目录暂时无法读取，原文件已保留。";
            if (listing.Items.Count == 0 && listing.Skipped == 0) return "还没有可管理的恢复副本。";
            var note = listing.Skipped > 0 ? $"有 {listing.Skipped} 份副本无法读取，原文件已保留。" : "";
            if (listing.Truncated) note += "只显示最近的副本。清理已恢复备份仍会删除全部已恢复文件。";
            return note;
        }
        void Reload(string? action = null)
        {
            try
            {
                var listing = RecoveryBackups.List(root, protectedSession);
                list.ItemsSource = listing.Items;
                var note = ListingNote(listing);
                status.Text = string.IsNullOrEmpty(action) ? note : string.IsNullOrEmpty(note) ? action : action + Environment.NewLine + note;
                UpdateButtons();
            }
            catch (Exception)
            {
                list.ItemsSource = Array.Empty<RecoveryBackupItem>();
                status.Text = string.IsNullOrEmpty(action) ? "恢复副本暂时无法列出，原文件已保留。" : action;
                delete.IsEnabled = false;
                offer.IsEnabled = false;
            }
        }
        void UpdateButtons()
        {
            var item = list.SelectedItem as RecoveryBackupItem;
            delete.IsEnabled = item is { Deletable: true };
            offer.IsEnabled = item is { CanOffer: true };
        }
        list.SelectionChanged += (_, _) => UpdateButtons();
        delete.Click += (_, _) =>
        {
            if (list.SelectedItem is not RecoveryBackupItem item) { status.Text = "请先选择一份副本。"; return; }
            if (!item.Deletable) { status.Text = "这份副本正在使用，不能删除。"; return; }
            if (MessageBox.Show(window, "删除所选恢复副本？删除后不可恢复，文件不会离开这台电脑。", "恢复备份管理", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            string action;
            try
            {
                RecoveryBackups.Delete(root, item.File, protectedSession);
                action = "已删除所选副本。";
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                action = ex.Message;
            }
            catch (Exception)
            {
                action = "未能删除所选副本，原文件已保留。";
            }
            Reload(action);
        };
        cleanup.Click += (_, _) =>
        {
            int pending;
            try { pending = RecoveryBackups.CountArchived(root); }
            catch (Exception) { status.Text = "已恢复备份暂时无法清理，原文件已保留。"; return; }
            if (pending == 0) { status.Text = "没有已恢复备份需要清理。"; return; }
            if (MessageBox.Show(window, $"清理 {pending} 份已恢复备份？尚未选择的恢复副本和使用中的工作区会保留。删除后不可恢复。", "恢复备份管理", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            string action;
            try
            {
                var result = RecoveryBackups.CleanupArchived(root, protectedSession);
                action = result.Failed == 0
                    ? $"已清理 {result.Deleted} 份已恢复备份。尚未选择的副本和使用中的工作区仍保留。"
                    : $"已清理 {result.Deleted} 份已恢复备份。另有 {result.Failed} 份未能删除，原文件已保留。";
            }
            catch (Exception)
            {
                action = "已恢复备份未能全部清理，未删除的文件已保留。";
            }
            Reload(action);
        };
        offer.Click += (_, _) =>
        {
            if (list.SelectedItem is not RecoveryBackupItem item) { status.Text = "请先选择一份已恢复备份。"; return; }
            if (!item.CanOffer)
            {
                status.Text = item.Kind == RecoveryBackupKind.InUse
                    ? "这份副本正在使用。请先使用“保留工作区并退出”。当前文档不会被关闭或覆盖。"
                    : item.ArchivedFile
                        ? "这份备份现在不能移回，原文件已保留。当前文档保持打开。"
                        : "这份副本下次启动时已经可以选择。当前文档保持打开。";
                return;
            }
            if (MessageBox.Show(window, "将所选已恢复备份留到下次启动时恢复？当前打开的文档不会关闭，也不会被覆盖。", "恢复备份管理", MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
                return;
            string action;
            try
            {
                RecoveryBackups.OfferAtNextStartup(root, item.File, protectedSession);
                action = "已留到下次启动时恢复。当前打开的文档未关闭，也未被覆盖。";
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or InvalidDataException)
            {
                action = ex.Message;
            }
            catch (Exception)
            {
                action = "暂时无法移回这份备份，原文件已保留。当前文档保持打开。";
            }
            Reload(action);
        };
        Reload();
        window.ShowDialog();
    }
}
