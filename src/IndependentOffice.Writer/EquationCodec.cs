using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Xml;

namespace IndependentOffice.Writer;
public static class EquationCodec
{
    private const string Prefix = "IndependentOffice.Equation:";
    public static void Validate(InlineEquation equation)
    {
        if (!Enum.IsDefined(equation.Kind) || string.IsNullOrWhiteSpace(equation.Base) || equation.Argument is null || equation.Base.Length > 128 || equation.Argument.Length > 128 ||
            equation.Kind != EquationKind.SquareRoot && string.IsNullOrWhiteSpace(equation.Argument) || equation.Kind == EquationKind.SquareRoot && equation.Argument.Length != 0)
            throw new InvalidDataException("公式各项须为 1–128 字符；平方根仅需根号内内容。");
        if ((equation.Base + equation.Argument).Any(char.IsControl)) throw new InvalidDataException("公式暂不支持换行、制表符或控制字符。");
        try { XmlConvert.VerifyXmlChars(equation.Base + equation.Argument); }
        catch (XmlException ex) { throw new InvalidDataException("公式包含无效字符。",ex); }
    }
    internal static bool IsEquation(InlineUIContainer container) => container.Child is Border { Tag: string tag } && tag.StartsWith(Prefix,StringComparison.Ordinal);
    internal static FrameworkElement Render(InlineEquation equation)
    {
        Validate(equation);
        TextBlock Text(string text,double size=20) => new() { Text=text,FontFamily=new FontFamily("Cambria Math"),FontSize=size,Foreground=Brushes.Black,
            VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center };
        if (equation.Kind == EquationKind.Fraction)
        {
            var panel=new StackPanel {HorizontalAlignment=HorizontalAlignment.Center};panel.Children.Add(Text(equation.Base));
            panel.Children.Add(new Border { Height=1,Background=Brushes.Black,Margin=new Thickness(2,1,2,1) });panel.Children.Add(Text(equation.Argument));return panel;
        }
        if (equation.Kind == EquationKind.SquareRoot)
        {
            var panel=new StackPanel {Orientation=Orientation.Horizontal};panel.Children.Add(Text("√",26));
            panel.Children.Add(new Border {BorderBrush=Brushes.Black,BorderThickness=new Thickness(0,1,0,0),Padding=new Thickness(2,1,2,0),Child=Text(equation.Base)});return panel;
        }
        var grid=new Grid {HorizontalAlignment=HorizontalAlignment.Center};grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});grid.ColumnDefinitions.Add(new(){Width=GridLength.Auto});grid.RowDefinitions.Add(new(){Height=GridLength.Auto});grid.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var main=Text(equation.Base);Grid.SetRow(main,equation.Kind==EquationKind.Superscript?1:0);grid.Children.Add(main);
        var argument=Text(equation.Argument,14);Grid.SetColumn(argument,1);Grid.SetRow(argument,equation.Kind==EquationKind.Superscript?0:1);grid.Children.Add(argument);return grid;
    }
    internal static InlineUIContainer ToInline(InlineEquation equation,TextPointer? position=null)
    {
        var border=new Border { Tag=Prefix+JsonSerializer.Serialize(equation),Child=Render(equation),Padding=new Thickness(3,1,3,1),ToolTip="双击编辑公式" };
        System.Windows.Automation.AutomationProperties.SetName(border,"数学公式");
        var container=position==null?new InlineUIContainer(border):new InlineUIContainer(border,position);container.BaselineAlignment=BaselineAlignment.Center;return container;
    }
    internal static InlineEquation FromInline(InlineUIContainer container)
    {
        if (!IsEquation(container)) throw new NotSupportedException("不支持该公式对象。");
        var border=(Border)container.Child;InlineEquation equation;
        try { equation=JsonSerializer.Deserialize<InlineEquation>(((string)border.Tag)[Prefix.Length..]) ?? throw new JsonException(); }
        catch(JsonException ex) { throw new InvalidDataException("公式元数据无效。",ex); }
        Validate(equation);
        var expected=equation.Kind==EquationKind.SquareRoot?new[]{"√",equation.Base}:new[]{equation.Base,equation.Argument};
        if(border.Child==null || !VisibleText(border.Child).SequenceEqual(expected))border.Child=Render(equation);return equation;
    }
    private static System.Collections.Generic.IEnumerable<string> VisibleText(DependencyObject obj)
    {
        if(obj is TextBlock text){yield return text.Text;yield break;}
        foreach(var child in LogicalTreeHelper.GetChildren(obj).OfType<DependencyObject>())foreach(var part in VisibleText(child))yield return part;
    }
}
