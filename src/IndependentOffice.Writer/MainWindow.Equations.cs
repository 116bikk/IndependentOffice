using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace IndependentOffice.Writer;
public partial class MainWindow
{
    internal static System.Collections.Generic.IEnumerable<InlineUIContainer> Equations(InlineCollection inlines)
    {
        foreach(var inline in inlines)
            if(inline is InlineUIContainer c && EquationCodec.IsEquation(c))yield return c;
            else if(inline is Span span)foreach(var nested in Equations(span.Inlines))yield return nested;
    }
    internal InlineUIContainer? SelectedEquation()
    {
        if(DocumentBridge.Text(Editor.Selection.Start,Editor.Selection.End).Trim().Length!=0)return null;
        var matches=DocumentBridge.Paragraphs(Editor.Document).SelectMany(p=>Equations(p.Inlines)).Where(c=>
            Editor.Selection.Start.CompareTo(c.ElementStart)<=0 && Editor.Selection.End.CompareTo(c.ElementEnd)>=0).ToList();
        return matches.Count==1?matches[0]:null;
    }
    internal void SelectEquation(InlineUIContainer equation) { Editor.Focus();Editor.Selection.Select(equation.ElementStart,equation.ElementEnd); }
    internal void ApplyEquation(InlineEquation equation)
    {
        EquationCodec.Validate(equation);var existing=SelectedEquation();var inline=EquationCodec.ToInline(equation);
        Editor.BeginChange();
        try
        {
            if(existing!=null){existing.SiblingInlines.InsertBefore(existing,inline);existing.SiblingInlines.Remove(existing);}
            else { Editor.Selection.Text="";inline=EquationCodec.ToInline(equation,Editor.Selection.Start.GetInsertionPosition(LogicalDirection.Forward)); }
            SelectEquation(inline);
        }
        finally { Editor.EndChange(); }
    }
    private void FormulaMouseDown(object sender,System.Windows.Input.MouseButtonEventArgs e)
    {
        for(DependencyObject? current=e.OriginalSource as DependencyObject;current!=null;current=(current as FrameworkElement)?.Parent ?? (current as FrameworkContentElement)?.Parent)
            if(current is Border {Parent:InlineUIContainer container} && EquationCodec.IsEquation(container))
            { SelectEquation(container);if(e.ClickCount==2)EquationClick(this,new());e.Handled=true;return; }
    }
    private void EquationClick(object sender,RoutedEventArgs e)
    {
        if (BlockStoryObjects("插入公式")) return;
        var selected=SelectedEquation();var old=selected==null?new InlineEquation(EquationKind.Fraction,"a","b"):EquationCodec.FromInline(selected);
        var dialog=new Window {Owner=this,Title=selected==null?"插入公式":"编辑公式",Width=440,Height=470,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=System.Windows.Media.Brushes.WhiteSmoke};
        var panel=new StackPanel {Margin=new Thickness(24)};
        var kind=new ComboBox {ItemsSource=new[]{"分式","上标","下标","平方根"},SelectedIndex=(int)old.Kind,Margin=new Thickness(0,0,0,12)};
        System.Windows.Automation.AutomationProperties.SetName(kind,"公式类型");panel.Children.Add(kind);
        TextBox Field(string label,string value) {panel.Children.Add(new TextBlock {Text=label,Margin=new Thickness(0,6,0,4)});var box=new TextBox {Text=value,Padding=new Thickness(7)};System.Windows.Automation.AutomationProperties.SetName(box,label);panel.Children.Add(box);return box;}
        var first=Field("主体 / 分子 / 根号内",old.Base);var argument=Field("分母 / 上下标（平方根留空）",old.Argument);
        var preview=new Border {Background=System.Windows.Media.Brushes.White,Padding=new Thickness(12),Margin=new Thickness(0,14,0,8),MinHeight=72};panel.Children.Add(preview);
        var error=new TextBlock {Foreground=System.Windows.Media.Brushes.Firebrick,TextWrapping=TextWrapping.Wrap,MinHeight=36};panel.Children.Add(error);
        InlineEquation Value() => new((EquationKind)kind.SelectedIndex,first.Text,argument.Text);
        void Refresh() {try {preview.Child=EquationCodec.Render(Value());error.Text="";}catch(Exception ex){preview.Child=null;error.Text=ex.Message;}}
        kind.SelectionChanged+=(_,_)=>{argument.IsEnabled=kind.SelectedIndex!=3;if(!argument.IsEnabled)argument.Text="";Refresh();};
        first.TextChanged+=(_,_)=>Refresh();argument.TextChanged+=(_,_)=>Refresh();argument.IsEnabled=old.Kind!=EquationKind.SquareRoot;Refresh();
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right};
        buttons.Children.Add(new Button {Content="取消",IsCancel=true,Padding=new Thickness(14,6,14,6)});
        var apply=new Button {Content=selected==null?"插入":"应用",IsDefault=true,Padding=new Thickness(14,6,14,6),Margin=new Thickness(10,0,0,0)};
        apply.Click+=(_,_)=>{try {ApplyEquation(Value());dialog.DialogResult=true;}catch(Exception ex){error.Text=ex.Message;}};buttons.Children.Add(apply);panel.Children.Add(buttons);dialog.Content=panel;
        dialog.Loaded+=(_,_)=>{first.Focus();first.SelectAll();};dialog.ShowDialog();Editor.Focus();
    }
}
