using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
namespace IndependentOffice.Writer;
public enum ParagraphAlignment { Left, Center, Right, Justify }
public enum TableAlignment { Left, Center, Right }
public enum ListKind { None, Bullet, Decimal }
public record InlinePicture(string Base64, string ContentType, double WidthPoints, double HeightPoints, string AltText = "");
public enum StoryFieldKind { Page, NumPages }
// Instruction is the original PAGE or NUMPAGES field text, including switches such as \* MERGEFORMAT.
public record StoryField(StoryFieldKind Kind, string Instruction);
public record TextSegment(string Text, bool Bold, bool Italic = false, bool Underline = false,
    string FontFamily = "Microsoft YaHei", double FontSizePoints = 13.5, InlinePicture? Picture = null, InlineEquation? Equation = null,
    HyperlinkData? Link = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] StoryField? Field = null);
public enum EquationKind { Fraction, Superscript, Subscript, SquareRoot }
public record InlineEquation(EquationKind Kind, string Base, string Argument = "");
public enum HyperlinkKind { Web, Mail, File, Internal, External, Preserved }
// Target is the relationship address, a file path, or an in-document anchor.
// PreservedMarkup keeps an unsupported hyperlink or HYPERLINK field so save does not drop it.
public record HyperlinkData(HyperlinkKind Kind, string Target, string? Anchor = null, string? Tooltip = null,
    bool History = false, string? TargetFrame = null, string? DocLocation = null,
    string? PreservedMarkup = null, string? PreservedText = null, string? PreservedRelationshipTarget = null);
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
public sealed record StoryRelation(string Id, string Type, string Target);
public sealed record StoryBlob(string Id, string ContentType, string RelationshipType, string Base64);
// Slot is default, first, even, or unused. Markup is the original header or footer part.
public sealed record PreservedStory
{
    public bool Header { get; init; }
    public string Slot { get; init; } = "default";
    public string Markup { get; init; } = "";
    public List<StoryRelation> Relations { get; init; } = new();
    public List<StoryBlob> Blobs { get; init; } = new();
    public List<TextParagraph> Preview { get; init; } = new();
}
public sealed record StoryContent
{
    public List<TextParagraph> Paragraphs { get; init; } = new();
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PreservedStory? Preserved { get; init; }
}
// One section. Header and Footer are the default stories. Extras keep first, even, and unreferenced parts.
public sealed record SectionChrome
{
    public StoryContent? Header { get; init; }
    public StoryContent? Footer { get; init; }
    public List<PreservedStory> Extras { get; init; } = new();
    public int HeaderDistanceTwips { get; init; }
    public int FooterDistanceTwips { get; init; }
    public bool DifferentFirstPage { get; init; }
    public bool OddAndEven { get; init; }
    public static SectionChrome Create(PageLayout page) => new()
    {
        HeaderDistanceTwips = page.TopTwips >= 900 ? 720 : Math.Max(0, page.TopTwips / 3),
        FooterDistanceTwips = page.BottomTwips >= 900 ? 720 : Math.Max(0, page.BottomTwips / 3)
    };
}
public record TextDocument
{
    public PageLayout Page { get; init; } = PageLayout.Default;
    public List<DocumentBlock> Blocks { get; init; }
    // Default headers and footers, plus preserved stories that are written back unchanged.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SectionChrome? Chrome { get; init; }
    // Set when a package contains stories this editor does not load. Not document content.
    [JsonIgnore]
    public string? ImportNotice { get; init; }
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
