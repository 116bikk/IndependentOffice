using System;
using System.Globalization;
using System.Linq;

namespace IndependentOffice.Writer;

internal static class ChineseTypography
{
    internal static readonly string[] Fonts = { "宋体", "黑体", "微软雅黑", "仿宋", "楷体", "等线", "新宋体" };
    internal static readonly (string Name, double Points)[] Sizes = {
        ("初号",42), ("小初",36), ("一号",26), ("小一",24), ("二号",22), ("小二",18),
        ("三号",16), ("小三",15), ("四号",14), ("小四",12), ("五号",10.5), ("小五",9),
        ("六号",7.5), ("小六",6.5), ("七号",5.5), ("八号",5)
    };
    internal static string Format(double points) => Sizes.FirstOrDefault(s=>s.Points==points).Name ?? points.ToString("0.#",CultureInfo.InvariantCulture);
    internal static bool TryParse(string text, out double points)
    {
        text=text.Trim();
        foreach(var size in Sizes)
            if(text==size.Name || text==$"{size.Name} · {size.Points.ToString("0.#",CultureInfo.InvariantCulture)} 磅")
            { points=size.Points; return true; }
        return double.TryParse(text,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out points);
    }
}
