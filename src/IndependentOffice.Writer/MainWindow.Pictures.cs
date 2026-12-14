using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Microsoft.Win32;

namespace IndependentOffice.Writer;
public partial class MainWindow
{
    internal static IEnumerable<InlineUIContainer> Pictures(InlineCollection inlines)
    {
        foreach (var inline in inlines)
        {
            if (inline is InlineUIContainer picture && !EquationCodec.IsEquation(picture)) yield return picture;
            else if (inline is Span span) foreach (var nested in Pictures(span.Inlines)) yield return nested;
        }
    }
    internal InlineUIContainer? SelectedPicture()
    {
        if (DocumentBridge.Text(Editor.Selection.Start, Editor.Selection.End).Trim().Length != 0) return null;
        var matches = DocumentBridge.Paragraphs(Editor.Document).SelectMany(p => Pictures(p.Inlines)).Where(p =>
            Editor.Selection.Start.CompareTo(p.ElementStart) <= 0 && Editor.Selection.End.CompareTo(p.ElementEnd) >= 0).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }
    internal void SelectPicture(InlineUIContainer picture)
    {
        Editor.Focus(); Editor.Selection.Select(picture.ElementStart, picture.ElementEnd); UpdatePictureState();
    }
    internal void InsertPicture(string fileName) => InsertPicture(PictureCodec.Load(fileName));
    internal void InsertPicture(InlinePicture picture)
    {
        if (SelectedHyperlink() != null) throw new InvalidOperationException("超链接内暂不支持插入图片。");
        PictureCodec.Validate(picture); // Validate fully before touching selection.
        Editor.BeginChange();
        try { Editor.Selection.Text = "";
            var position = Editor.Selection.Start.GetInsertionPosition(LogicalDirection.Forward);
            SelectPicture(PictureCodec.ToInline(picture, position));
        }
        finally { Editor.EndChange(); }
    }
    internal void ResizePicture(double width)
    {
        var selected = SelectedPicture() ?? throw new InvalidOperationException("请先单击选中一张图片。");
        var old = PictureCodec.FromInline(selected);
        var resized = old with { WidthPoints = Math.Round(width, 4), HeightPoints = Math.Round(old.HeightPoints * width / old.WidthPoints, 4) };
        PictureCodec.Validate(resized);
        ReplacePicture(selected, resized);
    }
    private void ReplacePicture(InlineUIContainer selected, InlinePicture picture)
    {
        var replacement = PictureCodec.ToInline(picture);
        Editor.BeginChange();
        try
        {
            selected.SiblingInlines.InsertBefore(selected, replacement);
            selected.SiblingInlines.Remove(selected); SelectPicture(replacement);
        }
        finally { Editor.EndChange(); }
    }
    internal void DeletePicture()
    {
        var selected = SelectedPicture(); if (selected == null) return;
        Editor.BeginChange();
        try { selected.SiblingInlines.Remove(selected); }
        finally { Editor.EndChange(); }
        Editor.Focus(); UpdatePictureState();
    }
    private void UpdatePictureState()
    {
        if (ResizePictureButton == null || DeletePictureButton == null) return;
        var selected = SelectedPicture() != null;
        ResizePictureButton.IsEnabled = selected; DeletePictureButton.IsEnabled = selected;
    }
    private void InsertPictureClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "插入图片", Filter = "PNG/JPEG 图片|*.png;*.jpg;*.jpeg" };
        if (dialog.ShowDialog(this) != true) return;
        try { InsertPicture(dialog.FileName); }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "插入图片失败"); }
    }
    private void DeletePictureClick(object sender, RoutedEventArgs e) => DeletePicture();
    private void ResizePictureClick(object sender, RoutedEventArgs e)
    {
        var selected = SelectedPicture(); if (selected == null) return;
        var old = PictureCodec.FromInline(selected);
        var dialog = new Window { Owner = this, Title = "图片尺寸", Width = 380, Height = 250, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = System.Windows.Media.Brushes.WhiteSmoke };
        var panel = new StackPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = "宽度（磅），高度按比例调整", Margin = new Thickness(0,0,0,12) });
        var input = new TextBox { Text = old.WidthPoints.ToString("0.####",CultureInfo.InvariantCulture), Padding = new Thickness(8), Name = "PictureWidth" };
        System.Windows.Automation.AutomationProperties.SetName(input,"图片宽度"); panel.Children.Add(input);
        var error = new TextBlock { Foreground = System.Windows.Media.Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,8) }; panel.Children.Add(error);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "取消", IsCancel = true, Padding = new Thickness(14,5,14,5) };
        var apply = new Button { Content = "应用", IsDefault = true, Padding = new Thickness(14,5,14,5), Margin = new Thickness(10,0,0,0) };
        apply.Click += (_, _) => {
            if (!double.TryParse(input.Text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var width)) { error.Text = "请输入数字宽度（磅）。"; return; }
            try { ResizePicture(width); dialog.DialogResult = true; } catch (Exception ex) { error.Text = ex.Message; }
        };
        buttons.Children.Add(cancel); buttons.Children.Add(apply); panel.Children.Add(buttons); dialog.Content = panel;
        dialog.Loaded += (_, _) => { input.Focus(); input.SelectAll(); }; dialog.ShowDialog(); Editor.Focus();
    }
}
