using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DocumentFormat.OpenXml.Packaging;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace IndependentOffice.Writer;
public static partial class DocxStore
{
    private static void WriteNumbering(MainDocumentPart part, TextDocument document)
    {
        var groups = new Dictionary<int, TextParagraph>();
        int previous = 0;
        foreach (var p in document.Paragraphs)
        {
            if (p.ListKind == ListKind.None)
            {
                if (p.ListId != 0 || p.ListStart != 1) throw new InvalidDataException("普通段落不能带列表编号。");
                previous = 0; continue;
            }
            if (p.ListKind != ListKind.Bullet && p.ListKind != ListKind.Decimal || p.ListId < 1 || p.ListStart < 1 || p.ListStart > 1000000 ||
                p.ListKind == ListKind.Bullet && p.ListStart != 1) throw new InvalidDataException("列表类型或起始编号无效。");
            if (groups.TryGetValue(p.ListId, out var first))
            {
                if (previous != p.ListId || first.ListKind != p.ListKind || first.ListStart != p.ListStart)
                    throw new InvalidDataException("同一列表必须连续且类型、起始编号一致。");
            }
            else groups.Add(p.ListId, p);
            previous = p.ListId;
        }
        if (groups.Count == 0) return;
        var numbering = new W.Numbering();
        foreach (var (id, p) in groups)
        {
            var level = new W.Level(new W.StartNumberingValue { Val = p.ListStart },
                new W.NumberingFormat { Val = p.ListKind == ListKind.Bullet ? W.NumberFormatValues.Bullet : W.NumberFormatValues.Decimal },
                new W.LevelText { Val = p.ListKind == ListKind.Bullet ? "•" : "%1." },
                new W.LevelJustification { Val = W.LevelJustificationValues.Left }) { LevelIndex = 0 };
            numbering.Append(new W.AbstractNum(new W.MultiLevelType { Val = W.MultiLevelValues.SingleLevel }, level) { AbstractNumberId = id - 1 });
        }
        foreach (var (id, _) in groups) numbering.Append(new W.NumberingInstance(new W.AbstractNumId { Val = id - 1 }) { NumberID = id });
        var definitions = part.AddNewPart<NumberingDefinitionsPart>(); definitions.Numbering = numbering; numbering.Save();
    }
    private sealed class NumberingReader
    {
        private readonly MainDocumentPart part;
        private readonly Dictionary<int, int> used = new();
        private int previous, group, groupStart;
        internal NumberingReader(MainDocumentPart part) { this.part = part; }
        internal (ListKind Kind, int Id, int Start) Read(W.NumberingProperties? props)
        {
            if (props != null && props.NumberingId?.Val == null) throw new InvalidDataException("列表缺少编号引用。");
            var id = props?.NumberingId?.Val?.Value ?? 0;
            if (id == 0) { previous = 0; return (ListKind.None, 0, 1); }
            if (props?.NumberingLevelReference?.Val?.Value is int index && index != 0)
                throw new NotSupportedException("当前只支持一级列表。");
            var root = part.NumberingDefinitionsPart?.Numbering ?? throw new InvalidDataException("列表缺少编号定义。");
            var instances = root.Elements<W.NumberingInstance>().Where(n => n.NumberID?.Value == id).ToList();
            if (instances.Count != 1) throw new InvalidDataException("列表编号引用无效。");
            var instance = instances[0];
            if (instance.Elements<W.LevelOverride>().Any()) throw new NotSupportedException("暂不支持列表层级覆盖。");
            var abstracts = root.Elements<W.AbstractNum>().Where(n => n.AbstractNumberId?.Value == instance.AbstractNumId?.Val?.Value).ToList();
            if (abstracts.Count != 1) throw new InvalidDataException("列表抽象定义引用无效。");
            var levels = abstracts[0].Elements<W.Level>().ToList();
            if (abstracts[0].Elements<W.StyleLink>().Any() || abstracts[0].Elements<W.NumberingStyleLink>().Any())
                throw new NotSupportedException("暂不支持编号样式继承。");
            if (levels.Count != 1 || levels[0].LevelIndex?.Value != 0) throw new NotSupportedException("当前只支持单层编号定义。");
            var level = levels[0]; var format = level.NumberingFormat?.Val?.Value;
            var kind = format == W.NumberFormatValues.Bullet ? ListKind.Bullet : format == W.NumberFormatValues.Decimal ? ListKind.Decimal :
                throw new NotSupportedException("当前仅支持圆点和十进制编号。");
            if (level.LevelText?.Val?.Value != (kind == ListKind.Bullet ? "•" : "%1.") ||
                level.Elements<W.PreviousParagraphProperties>().Any() || level.Elements<W.NumberingSymbolRunProperties>().Any())
                throw new NotSupportedException("暂不支持自定义列表符号、字体或层级段落格式。");
            var start = level.StartNumberingValue?.Val?.Value ?? 1;
            if (start < 1 || start > 1000000) throw new InvalidDataException("列表起始编号无效。");
            if (previous != id)
            {
                group++; groupStart = kind == ListKind.Bullet ? 1 : checked(start + used.GetValueOrDefault(id));
                if (groupStart > 1000000) throw new InvalidDataException("列表编号超出范围。");
            }
            used[id] = used.GetValueOrDefault(id) + 1; previous = id;
            return (kind, group, groupStart);
        }
    }
}
