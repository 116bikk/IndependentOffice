using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Documents;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using IndependentOffice.Writer;
using W = DocumentFormat.OpenXml.Wordprocessing;

internal static class HeaderFooterChecks
{
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    private static string Json(object value) => JsonSerializer.Serialize(value);

    internal static List<string> Run(string root, bool verify)
    {
        Directory.CreateDirectory(root);
        var results = new List<string>();
        var authored = Authored();
        var path = Path.Combine(root, "header-authored.docx");
        if (verify)
        {
            var reopened = DocxStore.Load(path);
            Require(Json(authored) == Json(DocumentBridge.FromFlow(DocumentBridge.ToFlow(reopened))), "Reopening the authored header document changed the body or the stories");
            results.Add("PASS: separate process reopens default header text, footer PAGE field and body text");
            var next = Path.Combine(root, "header-authored-second.docx");
            DocxStore.Save(next, reopened);
            Require(Json(reopened) == Json(DocxStore.Load(next)), "Second-generation header document changed");
            results.Add("PASS: second-generation header and footer keep the PAGE field instruction");
            return results;
        }

        var story = StoryFlow.FromFlow(StoryFlow.ToFlow(authored.Chrome!.Header!.Paragraphs, 1, 1));
        Require(Json(authored.Chrome.Header.Paragraphs) == Json(story), "Header editor flow dropped alignment or bold text");
        var footer = StoryFlow.FromFlow(StoryFlow.ToFlow(authored.Chrome.Footer!.Paragraphs, 1, 1));
        Require(footer[0].Segments.Any(segment => segment.Field is { Kind: StoryFieldKind.Page } && segment.Field.Instruction.Contains("PAGE", StringComparison.Ordinal)), "Footer editor flow flattened the PAGE field");
        results.Add("PASS: header and footer editing flow keeps formatting and the page field");
        Require(Json(authored) == Json(DocumentBridge.FromFlow(DocumentBridge.ToFlow(authored))), "Attaching stories to the body flow changed them");
        DocxStore.Save(path, authored);
        var loaded = DocxStore.Load(path);
        Require(Json(authored) == Json(loaded), "Authored header save/load changed: " + Json(loaded));
        using (var package = WordprocessingDocument.Open(path, false))
        {
            var errors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).ToList();
            Require(errors.Count == 0, "Header schema invalid: " + string.Join(";", errors.Select(error => error.Description)));
            var xml = package.MainDocumentPart!.HeaderParts.Single().Header.InnerXml + package.MainDocumentPart.FooterParts.Single().Footer.InnerXml;
            Require(xml.Contains("独立文字", StringComparison.Ordinal) && xml.Contains("instrText", StringComparison.Ordinal) && xml.Contains("PAGE", StringComparison.Ordinal), "Saved header package lost the text or the PAGE field");
            Require(!package.MainDocumentPart.Document.Body!.InnerXml.Contains("独立文字", StringComparison.Ordinal), "Header text was written into the body");
        }
        results.Add("PASS: authored default header and PAGE footer are schema-valid and are not merged into the body");

        var word = Path.Combine(root, "word-like-header.docx");
        WriteWordLike(word);
        var wordBytes = File.ReadAllBytes(word);
        var wordLoaded = DocxStore.Load(word);
        Require(wordBytes.SequenceEqual(File.ReadAllBytes(word)), "Loading a Word-like header changed the original bytes");
        Require(wordLoaded.ImportNotice == null, "A loaded header still produced an unloaded-header notice");
        var wordHeader = string.Concat(wordLoaded.Chrome!.Header!.Paragraphs.SelectMany(paragraph => paragraph.Segments.Select(segment => segment.Text)));
        Require(wordHeader == "独立文字页眉" && wordLoaded.Chrome.Header.Paragraphs[0].Alignment == ParagraphAlignment.Center, "Word-like header text or alignment changed");
        Require(wordLoaded.Chrome.Header.Paragraphs[0].Segments[0].FontFamily == "宋体" && Math.Abs(wordLoaded.Chrome.Header.Paragraphs[0].Segments[0].FontSizePoints - 10.5) < 0.001 && wordLoaded.Chrome.Header.Paragraphs[0].Segments[1].Bold, "Word-like header formatting was not read");
        var footerText = StoryPlacement.Visible(wordLoaded.Chrome.Footer, 2, 4);
        Require(footerText.Contains("第2页", StringComparison.Ordinal) && footerText.Contains("共4页", StringComparison.Ordinal), "PAGE and NUMPAGES were not displayed from the Word-like footer: " + footerText);
        Require(wordLoaded.Chrome.Footer!.Paragraphs[0].Segments.Any(segment => segment.Field is { Kind: StoryFieldKind.Page } && segment.Field.Instruction.Contains("MERGEFORMAT", StringComparison.Ordinal)) &&
            wordLoaded.Chrome.Footer.Paragraphs[0].Segments.Any(segment => segment.Field is { Kind: StoryFieldKind.NumPages }), "Word-like footer fields were flattened");
        Require(wordLoaded.Chrome.HeaderDistanceTwips == 720 && wordLoaded.Chrome.FooterDistanceTwips == 851, "Header or footer distance was not kept");
        var wordSaved = Path.Combine(root, "word-like-header-roundtrip.docx");
        DocxStore.Save(wordSaved, wordLoaded);
        Require(wordBytes.SequenceEqual(File.ReadAllBytes(word)), "Saving the Word-like copy overwrote the original");
        Require(Json(wordLoaded) == Json(DocxStore.Load(wordSaved)), "Word-like header round-trip changed the model");
        results.Add("PASS: Word-like default header, PAGE and NUMPAGES footer round-trip without changing the source file");

        var wps = Path.Combine(root, "wps-like-header.docx");
        WriteWpsLike(wps);
        var wpsLoaded = DocxStore.Load(wps);
        Require(string.Concat(wpsLoaded.Chrome!.Header!.Paragraphs[0].Segments.Select(segment => segment.Text)) == "WPS页眉" && wpsLoaded.Chrome.Header.Paragraphs[0].Alignment == ParagraphAlignment.Center && wpsLoaded.Chrome.Header.Paragraphs[0].Segments[0].FontFamily == "宋体", "WPS-like header text, alignment or font changed");
        Require(wpsLoaded.Chrome.Footer!.Paragraphs[0].Segments.Any(segment => segment.Field is { Kind: StoryFieldKind.Page } && segment.Field.Instruction.Contains("MERGEFORMAT", StringComparison.Ordinal)), "WPS-like simple PAGE field was flattened");
        var wpsSaved = Path.Combine(root, "wps-like-header-roundtrip.docx");
        DocxStore.Save(wpsSaved, wpsLoaded);
        using (var package = WordprocessingDocument.Open(wpsSaved, false))
        {
            var footerXml = package.MainDocumentPart!.FooterParts.Single().Footer.InnerXml;
            Require(footerXml.Contains("instrText", StringComparison.Ordinal) && footerXml.Contains("PAGE", StringComparison.Ordinal) && footerXml.Contains("MERGEFORMAT", StringComparison.Ordinal), "WPS-like PAGE field was not written back as a field");
        }
        Require(Json(wpsLoaded) == Json(DocxStore.Load(wpsSaved)), "WPS-like header second load changed");
        results.Add("PASS: WPS-like header style id and simple PAGE footer round-trip as a field");

        var kept = Path.Combine(root, "preserved-header.docx");
        WritePreserved(kept);
        var keptBytes = File.ReadAllBytes(kept);
        var keptLoaded = DocxStore.Load(kept);
        Require(keptBytes.SequenceEqual(File.ReadAllBytes(kept)), "Loading a preserved header changed the original bytes");
        Require(keptLoaded.Chrome!.Header!.Preserved != null && keptLoaded.ImportNotice != null && keptLoaded.ImportNotice.Contains("脚注", StringComparison.Ordinal) && !keptLoaded.ImportNotice.Contains("页眉", StringComparison.Ordinal), "A preserved header was treated as editable or the footnote notice was wrong");
        Require(StoryPlacement.Visible(StoryPlacement.Pick(keptLoaded.Chrome, true, 1), 1, 2).Contains("表格页眉", StringComparison.Ordinal), "Preserved header text is not visible");
        Require(keptLoaded.Chrome.Footer!.Paragraphs.SelectMany(paragraph => paragraph.Segments).Any(segment => segment.Field?.Kind == StoryFieldKind.Page), "Preserved PAGE footer lost the field in the preview");
        Require(StoryPlacement.Visible(keptLoaded.Chrome.Footer, 2, 3).Contains("2026", StringComparison.Ordinal) && StoryPlacement.Visible(keptLoaded.Chrome.Footer, 2, 3).Contains("2", StringComparison.Ordinal), "Preserved footer did not display the date result and page number");
        var keptSaved = Path.Combine(root, "preserved-header-roundtrip.docx");
        DocxStore.Save(keptSaved, keptLoaded);
        Require(keptBytes.SequenceEqual(File.ReadAllBytes(kept)), "Saving a preserved header overwrote the original");
        using (var package = WordprocessingDocument.Open(keptSaved, false))
        {
            var headerXml = package.MainDocumentPart!.HeaderParts.First().Header.InnerXml;
            var footerXml = package.MainDocumentPart.FooterParts.First().Footer.InnerXml;
            Require(headerXml.Contains("tbl", StringComparison.Ordinal) && headerXml.Contains("表格页眉", StringComparison.Ordinal) && headerXml.Contains("example.com/header", StringComparison.Ordinal) == false, "Preserved header table was dropped");
            var headerRelationship = package.MainDocumentPart.HeaderParts.First().HyperlinkRelationships.Single();
            Require(headerRelationship.Uri.OriginalString.Contains("example.com/header", StringComparison.Ordinal) && headerXml.Contains(headerRelationship.Id, StringComparison.Ordinal), "Preserved header hyperlink was dropped");
            Require(footerXml.Contains("DATE", StringComparison.Ordinal) && footerXml.Contains("PAGE", StringComparison.Ordinal), "Preserved footer fields were flattened");
            Require(package.MainDocumentPart.FootnotesPart == null, "The footnote was written into the copy");
        }
        results.Add("PASS: table, hyperlink and DATE in header or footer are preserved, the footnote is not written, and the original file is unchanged");

        var sections = Path.Combine(root, "first-even-header.docx");
        WriteFirstAndEven(sections);
        var sectionLoaded = DocxStore.Load(sections);
        Require(sectionLoaded.Chrome!.DifferentFirstPage && sectionLoaded.Chrome.OddAndEven, "First-page or odd/even flags were dropped");
        Require(StoryPlacement.Visible(StoryPlacement.Pick(sectionLoaded.Chrome, true, 1), 1, 4).Contains("首页眉", StringComparison.Ordinal), "First-page header is not shown on page 1");
        Require(StoryPlacement.Visible(StoryPlacement.Pick(sectionLoaded.Chrome, true, 2), 2, 4).Contains("偶数眉", StringComparison.Ordinal), "Even header is not shown on page 2");
        Require(StoryPlacement.Visible(StoryPlacement.Pick(sectionLoaded.Chrome, true, 3), 3, 4).Contains("默认眉", StringComparison.Ordinal), "Default header is not shown on an odd page");
        var sectionSaved = Path.Combine(root, "first-even-header-roundtrip.docx");
        DocxStore.Save(sectionSaved, sectionLoaded);
        using (var package = WordprocessingDocument.Open(sectionSaved, false))
        {
            var headers = string.Concat(package.MainDocumentPart!.HeaderParts.Select(item => item.Header.InnerXml));
            Require(headers.Contains("首页眉", StringComparison.Ordinal) && headers.Contains("偶数眉", StringComparison.Ordinal) && headers.Contains("默认眉", StringComparison.Ordinal), "First, even or default header text was dropped");
            Require(package.MainDocumentPart.Document.Body!.Descendants<W.TitlePage>().Any(), "titlePg was dropped");
            Require(package.MainDocumentPart.DocumentSettingsPart?.Settings?.Descendants<W.EvenAndOddHeaders>().Any() == true, "evenAndOddHeaders was dropped");
        }
        results.Add("PASS: different first page and odd/even headers stay in the package and are visible on the matching page");

        var duplicate = Path.Combine(root, "duplicate-header.docx");
        WriteDuplicate(duplicate);
        var duplicateBytes = File.ReadAllBytes(duplicate);
        var refused = false;
        try { DocxStore.Load(duplicate); }
        catch (NotSupportedException) { refused = true; }
        Require(refused && duplicateBytes.SequenceEqual(File.ReadAllBytes(duplicate)), "A duplicated header reference was opened or the file changed");
        results.Add("PASS: a duplicated header reference is refused and the original file is unchanged");

        var window = new MainWindow();
        window.Editor.ApplyTemplate();
        window.LoadDocument(word);
        Require(!DocumentBridge.Text(window.Editor.Document.ContentStart, window.Editor.Document.ContentEnd).Contains("独立文字", StringComparison.Ordinal), "Opening a header put it into the body text");
        window.Editor.CaretPosition = window.Editor.Document.ContentStart.GetInsertionPosition(LogicalDirection.Forward) ?? window.Editor.Document.ContentStart;
        window.Editor.BeginChange();
        try { window.Editor.Selection.Text = "增"; }
        finally { window.Editor.EndChange(); }
        var caret = window.Editor.CaretPosition;
        Require(window.Editor.CanUndo, "Body edit did not become undoable");
        window.EditStory(true, null);
        Require(window.StoryEditing && window.Editor.CanUndo && window.Editor.CaretPosition.CompareTo(caret) == 0, "Header editing changed the body caret or cleared body undo");
        Require(DocumentBridge.Text(window.PagePresenter.StoryEditor.Document.ContentStart, window.PagePresenter.StoryEditor.Document.ContentEnd).Contains("独立文字", StringComparison.Ordinal), "Header editor did not show the header");
        window.ReplaceStoryText("新页眉");
        Require(window.PagePresenter.StoryEditor.Undo(), "Header edit undo missing");
        Require(DocumentBridge.Text(window.PagePresenter.StoryEditor.Document.ContentStart, window.PagePresenter.StoryEditor.Document.ContentEnd).Contains("独立文字", StringComparison.Ordinal), "Header undo did not restore the loaded text");
        Require(window.PagePresenter.StoryEditor.Redo(), "Header edit redo missing");
        Require(window.Editor.CanUndo, "Header undo cleared the body undo stack");
        window.CloseStory();
        Require(!window.StoryEditing, "Closing the header left the story editor active");
        var copy = Path.Combine(root, "header-editor-copy.docx");
        window.SaveDocument(copy);
        Require(wordBytes.SequenceEqual(File.ReadAllBytes(word)), "Editor save overwrote the imported Word-like file");
        var edited = DocxStore.Load(copy);
        Require(string.Concat(edited.Chrome!.Header!.Paragraphs.SelectMany(paragraph => paragraph.Segments.Select(segment => segment.Text))) == "新页眉", "Saved copy lost the edited header");
        Require(edited.Paragraphs[0].Segments[0].Text.StartsWith("增", StringComparison.Ordinal), "Saved copy lost the body edit");
        Require(edited.Chrome.Footer!.Paragraphs[0].Segments.Any(segment => segment.Field?.Kind == StoryFieldKind.Page), "Editing the header flattened the footer page field");
        window.Editor.Undo();
        Require(!DocumentBridge.Text(window.Editor.Document.ContentStart, window.Editor.Document.ContentEnd).Contains("增", StringComparison.Ordinal), "Body undo after header editing did not remove the body text");
        results.Add("PASS: header editing, undo and redo stay outside the body caret and undo stack, and the first save creates a copy");

        window.LoadDocument(kept);
        var keptModel = Json(DocumentBridge.FromFlow(window.Editor.Document));
        window.EditStory(true, null);
        Require(!window.StoryEditing && window.StoryMessage.Contains("原样保留", StringComparison.Ordinal) && Json(DocumentBridge.FromFlow(window.Editor.Document)) == keptModel, "Trying to edit a preserved header changed it");
        window.EditStory(false, null);
        window.InsertStoryField(StoryFieldKind.NumPages);
        Require(!window.StoryEditing && window.StoryMessage.Length > 0, "A preserved footer accepted a new page field");
        results.Add("PASS: preserved header and footer structures cannot be edited in place");

        var fresh = Path.Combine(root, "header-inserted.docx");
        var blank = new MainWindow();
        blank.Editor.ApplyTemplate();
        blank.EditStory(false, null);
        blank.InsertStoryField(StoryFieldKind.Page);
        blank.CloseStory();
        blank.SaveDocument(fresh);
        var inserted = DocxStore.Load(fresh);
        Require(inserted.Chrome?.Footer?.Paragraphs.SelectMany(paragraph => paragraph.Segments).Any(segment => segment.Field is { Kind: StoryFieldKind.Page } && segment.Field.Instruction.Contains("MERGEFORMAT", StringComparison.Ordinal)) == true, "Inserted page number was not saved as a PAGE field");
        using (var package = WordprocessingDocument.Open(fresh, false))
            Require(package.MainDocumentPart!.FooterParts.Single().Footer.InnerXml.Contains("PAGE", StringComparison.Ordinal), "Inserted page number was stored as plain text");
        results.Add("PASS: inserting a page number from the editor writes a PAGE field");
        window.Close();
        blank.Close();
        return results;
    }

    private static TextDocument Authored()
    {
        var header = new StoryContent { Paragraphs = new() { new(ParagraphAlignment.Center, new() { new("独立文字", true) }) } };
        var footer = new StoryContent
        {
            Paragraphs = new()
            {
                new(ParagraphAlignment.Left, new()
                {
                    new("第", false),
                    new("1", false, Field: new StoryField(StoryFieldKind.Page, " PAGE  \\* MERGEFORMAT ")),
                    new("页", false)
                })
            }
        };
        return TextDocument.FromBlocks(new DocumentBlock[] { new TextParagraph(ParagraphAlignment.Left, new() { new("正文", false) }) })
            with { Chrome = SectionChrome.Create(PageLayout.Default) with { Header = header, Footer = footer } };
    }

    private static void WriteWordLike(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var styles = main.AddNewPart<StyleDefinitionsPart>();
        styles.Styles = new W.Styles(
            new W.Style(new W.StyleName { Val = "header" }, new W.StyleParagraphProperties(new W.Justification { Val = W.JustificationValues.Center }))
            { Type = W.StyleValues.Paragraph, StyleId = "Header" },
            new W.Style(new W.StyleName { Val = "footer" }) { Type = W.StyleValues.Paragraph, StyleId = "Footer" });
        styles.Styles.Save();
        var header = main.AddNewPart<HeaderPart>();
        header.Header = new W.Header(new W.Paragraph(
            new W.ParagraphProperties(new W.ParagraphStyleId { Val = "Header" }, new W.Justification { Val = W.JustificationValues.Center }),
            WordRun("独立文字", false),
            WordRun("页眉", true)));
        header.Header.Save();
        var footer = main.AddNewPart<FooterPart>();
        var footerParagraph = new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = "Footer" }, new W.Justification { Val = W.JustificationValues.Center }));
        footerParagraph.Append(new W.Run(new W.Text("第") { Space = SpaceProcessingModeValues.Preserve }));
        AppendField(footerParagraph, " PAGE  \\* MERGEFORMAT ", "1");
        footerParagraph.Append(new W.Run(new W.Text("页共") { Space = SpaceProcessingModeValues.Preserve }));
        AppendField(footerParagraph, " NUMPAGES  \\* MERGEFORMAT ", "1");
        footerParagraph.Append(new W.Run(new W.Text("页")));
        footer.Footer = new W.Footer(footerParagraph);
        footer.Footer.Save();
        main.Document = new W.Document(new W.Body(
            new W.Paragraph(new W.Run(new W.Text("正文"))),
            Section(main.GetIdOfPart(header), main.GetIdOfPart(footer), 720, 851)));
        main.Document.Save();
    }

    private static W.Run WordRun(string text, bool bold)
    {
        var properties = new W.RunProperties(
            new W.RunFonts { Ascii = "Calibri", HighAnsi = "Calibri", EastAsia = "宋体", ComplexScript = "Calibri" },
            new W.FontSize { Val = "21" }, new W.FontSizeComplexScript { Val = "21" });
        if (bold) properties.InsertAt(new W.Bold(), 1);
        return new W.Run(properties, new W.Text(text));
    }

    private static void AppendField(W.Paragraph paragraph, string instruction, string result)
    {
        paragraph.Append(
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin }),
            new W.Run(new W.FieldCode(instruction) { Space = SpaceProcessingModeValues.Preserve }),
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate }),
            new W.Run(new W.Text(result)),
            new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.End }));
    }

    private static void WriteWpsLike(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var styles = main.AddNewPart<StyleDefinitionsPart>();
        styles.Styles = new W.Styles(
            new W.Style(new W.StyleName { Val = "header" }) { Type = W.StyleValues.Paragraph, StyleId = "a3" },
            new W.Style(new W.StyleName { Val = "footer" }) { Type = W.StyleValues.Paragraph, StyleId = "a4" });
        styles.Styles.Save();
        var header = main.AddNewPart<HeaderPart>();
        header.Header = new W.Header(new W.Paragraph(
            new W.ParagraphProperties(new W.ParagraphStyleId { Val = "a3" }, new W.Justification { Val = W.JustificationValues.Center }),
            new W.Run(new W.RunProperties(
                new W.RunFonts { Ascii = "宋体", HighAnsi = "宋体", EastAsia = "宋体" },
                new W.FontSize { Val = "18" }, new W.FontSizeComplexScript { Val = "18" }), new W.Text("WPS页眉"))));
        header.Header.Save();
        var footer = main.AddNewPart<FooterPart>();
        var paragraph = new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = "a4" }, new W.Justification { Val = W.JustificationValues.Center }));
        paragraph.Append(new W.SimpleField(new W.Run(new W.Text("1"))) { Instruction = " PAGE  \\* MERGEFORMAT " });
        footer.Footer = new W.Footer(paragraph);
        footer.Footer.Save();
        main.Document = new W.Document(new W.Body(new W.Paragraph(new W.Run(new W.Text("正文"))), Section(main.GetIdOfPart(header), main.GetIdOfPart(footer), 851, 992)));
        main.Document.Save();
    }

    private static void WritePreserved(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var header = main.AddNewPart<HeaderPart>();
        var link = header.AddHyperlinkRelationship(new Uri("https://example.com/header"), true);
        var table = new W.Table(
            new W.TableProperties(new W.TableWidth { Width = "0", Type = W.TableWidthUnitValues.Auto }),
            new W.TableGrid(new W.GridColumn { Width = "4500" }),
            new W.TableRow(new W.TableCell(
                new W.TableCellProperties(new W.TableCellWidth { Width = "4500", Type = W.TableWidthUnitValues.Dxa }),
                new W.Paragraph(new W.Hyperlink(new W.Run(new W.Text("表格页眉"))) { Id = link.Id }))));
        header.Header = new W.Header(table);
        header.Header.Save();
        var footer = main.AddNewPart<FooterPart>();
        var paragraph = new W.Paragraph();
        AppendField(paragraph, " DATE \\@ \"yyyy\" ", "2026");
        AppendField(paragraph, " PAGE ", "1");
        footer.Footer = new W.Footer(paragraph);
        footer.Footer.Save();
        var notes = main.AddNewPart<FootnotesPart>();
        notes.Footnotes = new W.Footnotes(new W.Footnote(new W.Paragraph(new W.Run(new W.Text("脚注")))) { Id = 1 });
        notes.Footnotes.Save();
        main.Document = new W.Document(new W.Body(new W.Paragraph(new W.Run(new W.Text("正文"))), Section(main.GetIdOfPart(header), main.GetIdOfPart(footer), 720, 720)));
        main.Document.Save();
    }

    private static void WriteFirstAndEven(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        HeaderPart Add(string text)
        {
            var part = main.AddNewPart<HeaderPart>();
            part.Header = new W.Header(new W.Paragraph(new W.Run(new W.Text(text))));
            part.Header.Save();
            return part;
        }
        var first = Add("首页眉");
        var even = Add("偶数眉");
        var normal = Add("默认眉");
        var settings = main.AddNewPart<DocumentSettingsPart>();
        settings.Settings = new W.Settings(new W.EvenAndOddHeaders());
        settings.Settings.Save();
        var section = new W.SectionProperties(
            new W.HeaderReference { Type = W.HeaderFooterValues.Even, Id = main.GetIdOfPart(even) },
            new W.HeaderReference { Type = W.HeaderFooterValues.Default, Id = main.GetIdOfPart(normal) },
            new W.HeaderReference { Type = W.HeaderFooterValues.First, Id = main.GetIdOfPart(first) },
            new W.PageSize { Width = 11906, Height = 16838 },
            new W.PageMargin { Left = 1020, Top = 1440, Right = 1020, Bottom = 1440, Header = 720, Footer = 720, Gutter = 0 },
            new W.TitlePage());
        main.Document = new W.Document(new W.Body(new W.Paragraph(new W.Run(new W.Text("正文"))), section));
        main.Document.Save();
    }

    private static void WriteDuplicate(string path)
    {
        using var package = WordprocessingDocument.Create(path, WordprocessingDocumentType.Document);
        var main = package.AddMainDocumentPart();
        var header = main.AddNewPart<HeaderPart>();
        header.Header = new W.Header(new W.Paragraph(new W.Run(new W.Text("重复"))));
        header.Header.Save();
        var id = main.GetIdOfPart(header);
        main.Document = new W.Document(new W.Body(new W.Paragraph(new W.Run(new W.Text("正文"))), new W.SectionProperties(
            new W.HeaderReference { Type = W.HeaderFooterValues.Default, Id = id },
            new W.HeaderReference { Type = W.HeaderFooterValues.Default, Id = id })));
        main.Document.Save();
    }

    private static W.SectionProperties Section(string headerId, string footerId, int headerDistance, int footerDistance) => new(
        new W.HeaderReference { Type = W.HeaderFooterValues.Default, Id = headerId },
        new W.FooterReference { Type = W.HeaderFooterValues.Default, Id = footerId },
        new W.PageSize { Width = 11906, Height = 16838 },
        new W.PageMargin { Left = 1020, Top = 1440, Right = 1020, Bottom = 1440, Header = (uint)headerDistance, Footer = (uint)footerDistance, Gutter = 0 });
}
