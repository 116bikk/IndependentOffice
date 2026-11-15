using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
namespace IndependentOffice.Writer;
public enum ParagraphAlignment { Left, Center, Right, Justify }
public enum TableAlignment { Left, Center, Right }
public enum ListKind { None, Bullet, Decimal }
public record InlinePicture(string Base64, string ContentType, double WidthPoints, double HeightPoints, string AltText = "");
public record TextSegment(string Text, bool Bold, bool Italic = false, bool Underline = false,
    string FontFamily = "Microsoft YaHei", double FontSizePoints = 13.5, InlinePicture? Picture = null, InlineEquation? Equation = null);
public enum EquationKind { Fraction, Superscript, Subscript, SquareRoot }
public record InlineEquation(EquationKind Kind, string Base, string Argument = "");
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(TextParagraph), "paragraph")]
[JsonDerivedType(typeof(DocumentTable), "table")]
public abstract record DocumentBlock;
public record TextParagraph(ParagraphAlignment Alignment, List<TextSegment> Segments,
    double SpaceBefore = 0, double SpaceAfter = 0, double LeftIndent = 0, double RightIndent = 0,
    double FirstLineIndent = 0, double ExactLineHeight = 0,
    ListKind ListKind = ListKind.None, int ListId = 0, int ListStart = 1, bool PageBreakBefore = false) : DocumentBlock;
public record DocumentCell(List<TextParagraph> Paragraphs, int ColumnSpan = 1);
public record DocumentRow(List<DocumentCell> Cells);
public record TableAppearance(double BorderPoints = .5, string BorderColor = "A8B3C4",
    double PaddingTop = 4, double PaddingRight = 4, double PaddingBottom = 4, double PaddingLeft = 4);
public record DocumentTable(List<double> ColumnWidths, List<DocumentRow> Rows, TableAppearance? Appearance = null, TableAlignment Alignment = TableAlignment.Left) : DocumentBlock;
public record TextDocument
{
    public PageLayout Page { get; init; } = PageLayout.Default;
    public List<DocumentBlock> Blocks { get; init; }
    // Compatibility view for paragraph-level formatting and existing callers.
    // Table cells participate in document order; Blocks is the sole stored tree.
    [JsonIgnore]
    public List<TextParagraph> Paragraphs
    {
        get => Blocks.SelectMany(b => b switch {
            TextParagraph p => new[] { p },
            DocumentTable t => t.Rows.SelectMany(r => r.Cells.SelectMany(c => c.Paragraphs)),
            _ => Enumerable.Empty<TextParagraph>() }).ToList();
        init => Blocks = value.Cast<DocumentBlock>().ToList();
    }
    public TextDocument(List<TextParagraph> paragraphs) => Blocks = paragraphs.Cast<DocumentBlock>().ToList();
    public static TextDocument FromBlocks(IEnumerable<DocumentBlock> blocks) => new(new List<TextParagraph>()) { Blocks = blocks.ToList() };
}
