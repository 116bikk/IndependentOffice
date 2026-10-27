using System;
using System.IO;

namespace IndependentOffice.Writer;

public static class ParagraphLayout
{
    public static void Validate(TextParagraph p)
    {
        static bool Valid(double v, double min, double max) => double.IsFinite(v) && v >= min && v <= max &&
            Math.Abs(v * 20 - Math.Round(v * 20)) < 0.00001;
        if (!Valid(p.SpaceBefore, 0, 200) || !Valid(p.SpaceAfter, 0, 200) ||
            !Valid(p.LeftIndent, 0, 300) || !Valid(p.RightIndent, 0, 300) ||
            !Valid(p.FirstLineIndent, -300, 300) || p.LeftIndent + p.FirstLineIndent < 0 ||
            !(p.ExactLineHeight == 0 || Valid(p.ExactLineHeight, 1, 400)))
            throw new InvalidDataException("段落数值无效：间距 0–200、左右缩进 0–300、首行 -300–300、固定行距 1–400 磅；步长 0.05。悬挂不得超出左边界。");
    }
}
