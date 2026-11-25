using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Text.Json.Serialization;

namespace IndependentOffice.Writer;

// All stored values use integer twips, so DOCX roundtrips do not accumulate conversion error.
public record PageLayout(int WidthTwips = 11906, int HeightTwips = 16838,
    int LeftTwips = 1020, int TopTwips = 960, int RightTwips = 1020, int BottomTwips = 1080)
{
    public static PageLayout Default { get; } = new();
    [JsonIgnore] public double WidthDip => WidthTwips / 15.0;
    [JsonIgnore] public double HeightDip => HeightTwips / 15.0;
    [JsonIgnore] public Thickness Padding => new(LeftTwips / 15.0, TopTwips / 15.0, RightTwips / 15.0, BottomTwips / 15.0);
    public static void Validate(PageLayout page)
    {
        if (page.WidthTwips is < 2880 or > 31680 || page.HeightTwips is < 2880 or > 31680 ||
            page.LeftTwips < 0 || page.TopTwips < 0 || page.RightTwips < 0 || page.BottomTwips < 0 ||
            (long)page.LeftTwips + page.RightTwips > page.WidthTwips - 720 ||
            (long)page.TopTwips + page.BottomTwips > page.HeightTwips - 720)
            throw new InvalidDataException("纸张尺寸或页边距无效：尺寸须为 2–22 英寸，正文区域至少保留半英寸。");
    }
}

internal sealed record PaperPreset(string Name, int WidthTwips, int HeightTwips)
{
    public string Label => $"{Name} · {WidthTwips * 25.4 / 1440:0.#} × {HeightTwips * 25.4 / 1440:0.#} mm";
    internal static IReadOnlyList<PaperPreset> All { get; } = new[] {
        new PaperPreset("A4",11906,16838), new PaperPreset("A3",16838,23811), new PaperPreset("A5",8391,11906),
        new PaperPreset("B5 (ISO)",9978,14173), new PaperPreset("Letter",12240,15840), new PaperPreset("Legal",12240,20160) };
}

internal static class DocumentPage
{
    private static readonly DependencyProperty LayoutProperty = DependencyProperty.RegisterAttached(
        "Layout", typeof(PageLayout), typeof(DocumentPage), new FrameworkPropertyMetadata(PageLayout.Default));
    internal static PageLayout Get(FlowDocument document) => (PageLayout)document.GetValue(LayoutProperty);
    internal static void Set(FlowDocument document, PageLayout page) => document.SetValue(LayoutProperty, page);
}

internal static class DocumentChrome
{
    private static readonly DependencyProperty ChromeProperty = DependencyProperty.RegisterAttached(
        "Chrome", typeof(SectionChrome), typeof(DocumentChrome), new FrameworkPropertyMetadata(null));
    internal static SectionChrome? Get(FlowDocument document) => (SectionChrome?)document.GetValue(ChromeProperty);
    internal static void Set(FlowDocument document, SectionChrome? chrome) => document.SetValue(ChromeProperty, chrome);
}
