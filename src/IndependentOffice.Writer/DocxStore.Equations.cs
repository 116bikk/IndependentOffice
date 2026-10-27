using System;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml;
using M = DocumentFormat.OpenXml.Math;

namespace IndependentOffice.Writer;
public static partial class DocxStore
{
    private static M.Run MathRun(string text) => new(new M.Text(text) {Space=SpaceProcessingModeValues.Preserve});
    private static M.OfficeMath WriteEquation(InlineEquation equation)
    {
        EquationCodec.Validate(equation);
        OpenXmlElement expression=equation.Kind switch {
            EquationKind.Fraction=>new M.Fraction(new M.Numerator(MathRun(equation.Base)),new M.Denominator(MathRun(equation.Argument))),
            EquationKind.Superscript=>new M.Superscript(new M.Base(MathRun(equation.Base)),new M.SuperArgument(MathRun(equation.Argument))),
            EquationKind.Subscript=>new M.Subscript(new M.Base(MathRun(equation.Base)),new M.SubArgument(MathRun(equation.Argument))),
            _=>new M.Radical(new M.RadicalProperties(new M.HideDegree {Val=M.BooleanValues.One}),new M.Degree(),new M.Base(MathRun(equation.Base))) };
        return new M.OfficeMath(expression);
    }
    private static InlineEquation ReadEquation(M.OfficeMath math)
    {
        // Only this explicitly modeled subset is editable. Do not flatten unknown math.
        if(math.ChildElements.Count!=1)throw new NotSupportedException("当前公式只支持一个分式、上下标或平方根结构。");
        var expression=math.FirstChild!;
        string Text(OpenXmlElement? node)
        {
            if(node==null || node.ChildElements.Count!=1 || node.FirstChild is not M.Run run || run.ChildElements.Count!=1 || run.FirstChild is not M.Text t)
                throw new NotSupportedException("暂不支持嵌套公式、公式内样式或复合表达式。");
            return t.Text;
        }
        var equation=expression switch {
            M.Fraction f when f.ChildElements.Count==2=>new InlineEquation(EquationKind.Fraction,Text(f.GetFirstChild<M.Numerator>()),Text(f.GetFirstChild<M.Denominator>())),
            M.Superscript s when s.ChildElements.Count==2=>new(EquationKind.Superscript,Text(s.GetFirstChild<M.Base>()),Text(s.GetFirstChild<M.SuperArgument>())),
            M.Subscript s when s.ChildElements.Count==2=>new(EquationKind.Subscript,Text(s.GetFirstChild<M.Base>()),Text(s.GetFirstChild<M.SubArgument>())),
            M.Radical r when r.ChildElements.Count==3 && r.GetFirstChild<M.Degree>()?.ChildElements.Count==0 && r.GetFirstChild<M.RadicalProperties>()?.ChildElements.Count==1 && r.GetFirstChild<M.RadicalProperties>()?.GetFirstChild<M.HideDegree>()?.Val?.Value==M.BooleanValues.One=>new(EquationKind.SquareRoot,Text(r.GetFirstChild<M.Base>())),
            _=>throw new NotSupportedException("暂不支持该公式结构、属性或根指数。") };
        EquationCodec.Validate(equation);return equation;
    }
}
