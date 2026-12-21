using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using IndependentOffice.Writer;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;

// A document shaped like real Word/WPS output: style inheritance, a TOC field, a page break, two sections with
// different paper, a vertically merged table. Strict Load must still refuse it; LoadLenient must open it.
internal static class CompatImportChecks
{
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }

    internal static List<string> Run(string root)
    {
        Directory.CreateDirectory(root);
        var path = Path.Combine(root, "word-like.docx");
        using (var package = WordprocessingDocument.Create(path, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            var stylePart = main.AddNewPart<StyleDefinitionsPart>();
            stylePart.Styles = new W.Styles(
                new W.DocDefaults(new W.RunPropertiesDefault(new W.RunPropertiesBaseStyle(new W.FontSize { Val = "21" }))),
                new W.Style(new W.StyleName { Val = "Normal" }) { Type = W.StyleValues.Paragraph, StyleId = "Normal", Default = true },
                new W.Style(new W.StyleName { Val = "heading 1" }, new W.BasedOn { Val = "Normal" },
                    new W.StyleParagraphProperties(new W.Justification { Val = W.JustificationValues.Center }),
                    new W.StyleRunProperties(new W.Bold(), new W.FontSize { Val = "32" })) { Type = W.StyleValues.Paragraph, StyleId = "Heading1" });
            W.Paragraph Plain(string text) => new(new W.Run(new W.Text(text)));
            var section1 = new W.Paragraph(new W.ParagraphProperties(new W.SectionProperties(
                new W.PageSize { Width = 11906, Height = 16838 }, new W.PageMargin { Left = 1440, Right = 1440, Top = 1440, Bottom = 1440, Header = 720, Footer = 720, Gutter = 0 })),
                new W.Run(new W.Text("封面")));
            var toc = new W.Paragraph(
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Begin }),
                new W.Run(new W.FieldCode(" TOC \\o \"1-3\" ")),
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.Separate }),
                new W.Run(new W.Text("目录项")),
                new W.Run(new W.FieldChar { FieldCharType = W.FieldCharValues.End }));
            var pageBreak = new W.Paragraph(new W.Run(new W.Break { Type = W.BreakValues.Page }));
            var merged = new W.Table(new W.TableProperties(new W.TableStyle { Val = "TableGrid" }), new W.TableGrid(new W.GridColumn { Width = "2000" }),
                new W.TableRow(new W.TableCell(new W.TableCellProperties(new W.TableCellWidth { Type = W.TableWidthUnitValues.Dxa, Width = "2000" },
                    new W.VerticalMerge { Val = W.MergedCellValues.Restart }), Plain("表内文字"))));
            var nested = new W.Table(new W.TableProperties(), new W.TableGrid(new W.GridColumn { Width = "2000" }),
                new W.TableRow(new W.TableCell(new W.TableCellProperties(new W.TableCellWidth { Type = W.TableWidthUnitValues.Dxa, Width = "2000" }),
                    new W.Table(new W.TableProperties(), new W.TableGrid(new W.GridColumn { Width = "1500" }),
                        new W.TableRow(new W.TableCell(new W.TableCellProperties(), Plain("嵌套表文字")))))));
            main.Document = new W.Document(new W.Body(
                section1,
                new W.Paragraph(new W.ParagraphProperties(new W.ParagraphStyleId { Val = "Heading1" }), new W.Run(new W.Text("商业计划书"))),
                toc, pageBreak, Plain("第二页正文"), merged, nested,
                new W.Paragraph(new W.ParagraphProperties(new W.SectionProperties(
                    new W.PageSize { Width = 11906, Height = 16838 },
                    new W.PageMargin { Left = 1440, Right = 1440, Top = 1440, Bottom = 1440, Header = 720, Footer = 720, Gutter = 0 })), new W.Run(new W.Text("正文末段"))),
                Plain("横向节"),
                new W.SectionProperties(new W.PageSize { Width = 16838, Height = 11906, Orient = W.PageOrientationValues.Landscape }, new W.PageMargin { Left = 1440, Right = 1440, Top = 1440, Bottom = 1440, Header = 720, Footer = 720, Gutter = 0 })));
        }
        var strictRejected = false;
        try { DocxStore.Load(path); } catch (NotSupportedException) { strictRejected = true; }
        Require(strictRejected, "Strict Load unexpectedly accepted the Word-like document");
        var loaded = DocxStore.LoadLenient(path);
        string ParaText(TextParagraph p) => string.Concat(p.Segments.Select(s => s.Text));
        var allTexts = loaded.Blocks.SelectMany(b => b is TextParagraph p ? new[] { ParaText(p) } :
            b is DocumentTable t ? t.Rows.SelectMany(r => r.Cells).SelectMany(c => c.Paragraphs).Select(ParaText) : Array.Empty<string>()).ToList();
        foreach (var expected in new[] { "封面", "商业计划书", "目录项", "第二页正文", "表内文字", "嵌套表文字", "横向节" })
            Require(allTexts.Contains(expected), "Lenient import lost text: " + expected);
        var keptTable = loaded.Blocks.OfType<DocumentTable>().Single();
        Require(keptTable.Rows.SelectMany(r => r.Cells).SelectMany(c => c.Paragraphs).Any(p => ParaText(p) == "表内文字"), "Vertically merged table was not preserved as a table");
        var heading = loaded.Blocks.OfType<TextParagraph>().Single(p => ParaText(p) == "商业计划书");
        Require(heading.Alignment == ParagraphAlignment.Center && heading.Segments.All(s => s.Bold && s.FontSizePoints == 16), "Heading style was not resolved into direct formatting: " + System.Text.Json.JsonSerializer.Serialize(heading) + " | notice=" + loaded.ImportNotice);
        Require(loaded.Blocks.OfType<TextParagraph>().Single(p => ParaText(p) == "第二页正文").PageBreakBefore, "Page break did not become page-break-before");
        Require(loaded.Blocks.OfType<TextParagraph>().Single(p => ParaText(p) == "目录项").Segments.All(s => s.FontSizePoints == 10.5), "docDefaults size was not applied");
        Require(loaded.Page.WidthTwips == 11906 && !string.IsNullOrEmpty(loaded.ImportNotice) && !loaded.ImportNotice.Contains("段格式已简化"), "Page layout or compatibility notice unexpected: " + loaded.ImportNotice);
        var window = new MainWindow();
        window.OpenDocument(path);
        Require(window.SaveState.Text.Contains("兼容模式打开"), "Window status bar did not display compatibility notice: " + window.SaveState.Text);
        var saved = Path.Combine(root, "word-like-copy.docx");
        DocxStore.Save(saved, loaded);
        Require(DocxStore.Load(saved).Blocks.Count == loaded.Blocks.Count, "Compatibility copy did not reopen strictly");
        var results = new List<string> { "PASS: Word/WPS-style file (styles, TOC field, page/section breaks, merged/nested tables, mixed paper) opens via compatibility mode with formatting & table preserved and status notice shown; saved copy reopens strictly" };

        // Second sample: WPS theme font (script="Hans"), Chinese char/line indents, multi-level lists, and mc:AlternateContent text box.
        var wpsRich = Path.Combine(root, "wps-rich.docx");
        using (var package = WordprocessingDocument.Create(wpsRich, WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            var themePart = main.AddNewPart<ThemePart>();
            themePart.Theme = new A.Theme(new A.ThemeElements(
                new A.ColorScheme { Name = "WPS" },
                new A.FontScheme(
                    new A.MajorFont(new A.LatinFont { Typeface = "Calibri Light" }, new A.EastAsianFont { Typeface = "" }, new A.ComplexScriptFont { Typeface = "" },
                        new A.SupplementalFont { Script = "Hans", Typeface = "黑体" }),
                    new A.MinorFont(new A.LatinFont { Typeface = "Calibri" }, new A.EastAsianFont { Typeface = "" }, new A.ComplexScriptFont { Typeface = "" },
                        new A.SupplementalFont { Script = "Hans", Typeface = "宋体" })) { Name = "WPS" },
                new A.FormatScheme { Name = "WPS" })) { Name = "WPS" };
            var stylePart = main.AddNewPart<StyleDefinitionsPart>();
            stylePart.Styles = new W.Styles(
                new W.DocDefaults(new W.RunPropertiesDefault(new W.RunPropertiesBaseStyle(
                    new W.RunFonts { AsciiTheme = W.ThemeFontValues.MinorHighAnsi, EastAsiaTheme = W.ThemeFontValues.MinorEastAsia },
                    new W.FontSize { Val = "21" }))),
                new W.Style(new W.StyleName { Val = "Normal" }) { Type = W.StyleValues.Paragraph, StyleId = "Normal", Default = true });
            var numPart = main.AddNewPart<NumberingDefinitionsPart>();
            numPart.Numbering = new W.Numbering(
                new W.AbstractNum(
                    new W.Level(new W.StartNumberingValue { Val = 1 }, new W.NumberingFormat { Val = W.NumberFormatValues.Bullet }, new W.LevelText { Val = "" }) { LevelIndex = 0 },
                    new W.Level(new W.StartNumberingValue { Val = 1 }, new W.NumberingFormat { Val = W.NumberFormatValues.Bullet }, new W.LevelText { Val = "" }) { LevelIndex = 1 }) { AbstractNumberId = 0 },
                new W.AbstractNum(
                    new W.Level(new W.StartNumberingValue { Val = 1 }, new W.NumberingFormat { Val = W.NumberFormatValues.ChineseCounting }, new W.LevelText { Val = "%1、" }) { LevelIndex = 0 }) { AbstractNumberId = 1 },
                new W.NumberingInstance(new W.AbstractNumId { Val = 0 }) { NumberID = 10 },
                new W.NumberingInstance(new W.AbstractNumId { Val = 1 }) { NumberID = 20 });
            var altBox = new AlternateContent(
                new AlternateContentChoice(new W.Drawing(new DW.Anchor(new W.TextBoxContent(
                    new W.Paragraph(new W.Run(new W.RunProperties(new W.Bold()), new W.Text("封面文本框标题"))))))) { Requires = "wps" },
                new AlternateContentFallback(new W.Picture(new W.TextBoxContent(
                    new W.Paragraph(new W.Run(new W.Text("封面文本框标题")))))));
            main.Document = new W.Document(new W.Body(
                new W.Paragraph(new W.Run(altBox)),
                new W.Paragraph(new W.ParagraphProperties(
                    new W.SpacingBetweenLines { BeforeLines = 50 },
                    new W.Indentation { FirstLineChars = 200 }), new W.Run(new W.Text("中文首行缩进正文"))),
                new W.Paragraph(new W.ParagraphProperties(new W.NumberingProperties(new W.NumberingLevelReference { Val = 0 }, new W.NumberingId { Val = 10 })), new W.Run(new W.Text("一级圆点"))),
                new W.Paragraph(new W.ParagraphProperties(new W.NumberingProperties(new W.NumberingLevelReference { Val = 1 }, new W.NumberingId { Val = 10 })), new W.Run(new W.Text("二级圆点"))),
                new W.Paragraph(new W.ParagraphProperties(new W.NumberingProperties(new W.NumberingLevelReference { Val = 0 }, new W.NumberingId { Val = 20 })), new W.Run(new W.Text("第一条"))),
                new W.Paragraph(new W.ParagraphProperties(new W.NumberingProperties(new W.NumberingLevelReference { Val = 0 }, new W.NumberingId { Val = 20 })), new W.Run(new W.Text("第二条")))));
        }
        var rich = DocxStore.LoadLenient(wpsRich);
        var richParas = rich.Blocks.OfType<TextParagraph>().ToList();
        Require(richParas.Count(p => ParaText(p) == "封面文本框标题") == 1, "Text box was lost or duplicated across AlternateContent: " + richParas.Count);
        Require(richParas.Single(p => ParaText(p) == "封面文本框标题").Segments.All(s => s.Bold), "Text box bold formatting was lost");
        var bodyP = richParas.Single(p => ParaText(p) == "中文首行缩进正文");
        Require(bodyP.Segments.Single().FontFamily == "宋体", "WPS theme Hans font was not resolved: " + bodyP.Segments.Single().FontFamily);
        Require(Math.Abs(bodyP.FirstLineIndent - 21.0) < 0.1 && Math.Abs(bodyP.SpaceBefore - 5.25) < 0.1, $"Chinese char/line indent wrong: first={bodyP.FirstLineIndent}, before={bodyP.SpaceBefore}");
        var b1 = richParas.Single(p => ParaText(p) == "一级圆点");
        var b2 = richParas.Single(p => ParaText(p) == "二级圆点");
        var n1 = richParas.Single(p => ParaText(p) == "第一条");
        var n2 = richParas.Single(p => ParaText(p) == "第二条");
        Require(b1.ListKind == ListKind.Bullet && b2.ListKind == ListKind.Bullet && b2.LeftIndent > b1.LeftIndent, "Multi-level bullet list lost markers or sub-level indent");
        Require(n1.ListKind == ListKind.Decimal && n2.ListKind == ListKind.Decimal && n1.ListId == n2.ListId && n1.ListStart == 1, "WPS Chinese numbered list lost numbering");
        Require(rich.ImportNotice != null && rich.ImportNotice.Contains("1 个文本框文字已提取为段落"), "Missing text box notice: " + rich.ImportNotice);
        var richCopy = Path.Combine(root, "wps-rich-copy.docx");
        DocxStore.Save(richCopy, rich);
        Require(DocxStore.Load(richCopy).Blocks.Count == rich.Blocks.Count, "Rich WPS compatibility copy did not reopen strictly");
        results.Add("PASS: WPS theme font (Hans), Chinese char/line indents, multi-level lists, and AlternateContent text box open cleanly without duplication and round-trip strictly");

        // Third sample: embedded BMP image with oversized extent (900x450pt), SdtRow/SdtCell table without tblGrid (tcW proportions), and NoBreakHyphen.
        var mediaAndTable = Path.Combine(root, "bmp-sdt-table.docx");
        using (var package = WordprocessingDocument.Create(mediaAndTable, WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            var bmpPart = main.AddImagePart(ImagePartType.Bmp);
            var wb = new WriteableBitmap(4, 2, 96, 96, PixelFormats.Bgra32, null);
            var bmpEncoder = new BmpBitmapEncoder();
            bmpEncoder.Frames.Add(BitmapFrame.Create(wb));
            using (var bmpMs = new MemoryStream()) { bmpEncoder.Save(bmpMs); bmpMs.Position = 0; bmpPart.FeedData(bmpMs); }
            var relId = main.GetIdOfPart(bmpPart);
            var pic = new PIC.Picture(
                new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = 1U, Name = "Bmp1" }, new PIC.NonVisualPictureDrawingProperties()),
                new PIC.BlipFill(new A.Blip { Embed = relId }, new A.Stretch(new A.FillRectangle())),
                new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = 900L * 12700L, Cy = 450L * 12700L }),
                    new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle }));
            var oversizedBmp = new W.Paragraph(new W.Run(new W.Drawing(new DW.Inline(
                new DW.Extent { Cx = 900L * 12700L, Cy = 450L * 12700L },
                new DW.DocProperties { Id = 1U, Name = "Bmp1" },
                new A.Graphic(new A.GraphicData(pic) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" })))));
            var sdtTable = new W.Table(
                new W.TableProperties(new W.TableStyle { Val = "TableGrid" }),
                new W.SdtRow(new W.SdtContentRow(new W.TableRow(
                    new W.SdtCell(new W.SdtContentCell(new W.TableCell(
                        new W.TableCellProperties(new W.TableCellWidth { Type = W.TableWidthUnitValues.Dxa, Width = "2000" }),
                        new W.Paragraph(new W.Run(new W.Text("AI"), new W.NoBreakHyphen(), new W.Text("Writer")))))),
                    new W.TableCell(
                        new W.TableCellProperties(new W.TableCellWidth { Type = W.TableWidthUnitValues.Dxa, Width = "4000" }),
                        new W.Paragraph(new W.Run(new W.Text("第二列"))))))));
            main.Document = new W.Document(new W.Body(oversizedBmp, sdtTable));
        }
        var mtDoc = DocxStore.LoadLenient(mediaAndTable);
        var img = mtDoc.Paragraphs.SelectMany(p => p.Segments).Select(s => s.Picture).Single(p => p != null)!;
        Require(img.ContentType == "image/png" && Math.Abs(img.WidthPoints - 720.0) < 0.1 && Math.Abs(img.HeightPoints - 360.0) < 0.1,
            $"BMP transcode/clamp mismatch: {img.ContentType} {img.WidthPoints}x{img.HeightPoints}");
        var sdtModel = mtDoc.Blocks.OfType<DocumentTable>().Single();
        Require(sdtModel.ColumnWidths.SequenceEqual(new double[] { 100, 200 }) &&
            ParaText(sdtModel.Rows[0].Cells[0].Paragraphs[0]) == "AI-Writer" &&
            ParaText(sdtModel.Rows[0].Cells[1].Paragraphs[0]) == "第二列",
            "SdtRow/SdtCell, tcW proportions, or NoBreakHyphen failed");
        var mtSaved = Path.Combine(root, "bmp-sdt-copy.docx");
        DocxStore.Save(mtSaved, mtDoc);
        Require(DocxStore.Load(mtSaved).Blocks.Count == mtDoc.Blocks.Count, "Transcoded BMP/SDT copy did not reopen strictly");
        results.Add("PASS: embedded BMP transcodes to PNG with 720pt proportional clamp; SdtRow/SdtCell, tcW widths and NoBreakHyphen survive strict round-trip");

        // Fourth sample: UTF-8 & GB18030 plain text / Markdown import, drag-drop filtering, and Save As default name.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var gbkPath = Path.Combine(root, "计划书草稿.txt");
        File.WriteAllBytes(gbkPath, Encoding.GetEncoding("GB18030").GetBytes("第一行中文\r\n第二行正文"));
        var mdPath = Path.Combine(root, "readme-note.md");
        File.WriteAllText(mdPath, "# 标题\n含**粗体**、*斜体*、~~删除线~~、`代码`与[官网](https://example.com)以及[跳到章节](#第二章)\n- 项一\n  - 子项\n1. 步骤一\n2. 步骤二\n| 指标 | 目标 |\n| --- | --- |\n| 用户 | 10万 |\n## 第二章\n正文结束", new UTF8Encoding(false));
        var badDrop = Path.Combine(root, "ignored.bin");
        File.WriteAllBytes(badDrop, new byte[] { 1, 2, 3 });
        var dropWin = new MainWindow();
        Require(dropWin.OpenDroppedFiles(new[] { badDrop }) == 0, "Unsupported dropped extension was accepted");
        Require(dropWin.OpenDroppedFiles(new[] { gbkPath }) == 1, "GB18030 txt drop failed");
        var gbkLoaded = DocumentBridge.FromFlow(dropWin.Editor.Document);
        Require(gbkLoaded.Paragraphs.Select(ParaText).SequenceEqual(new[] { "第一行中文", "第二行正文" }), "GB18030 txt content corrupted");
        Require(dropWin.SaveState.Text.Contains("纯文本导入") && dropWin.SuggestSaveFileName() == "计划书草稿-副本.docx",
            "Txt import notice or suggested save name wrong: " + dropWin.SaveState.Text + " / " + dropWin.SuggestSaveFileName());
        var txtCopy = Path.Combine(root, "计划书草稿-副本.docx");
        dropWin.SaveDocument(txtCopy);
        Require(DocxStore.Load(txtCopy).Paragraphs.Select(ParaText).SequenceEqual(new[] { "第一行中文", "第二行正文" }), "Saved txt copy did not reopen strictly");

        // Structured Markdown import + strict DOCX round-trip + in-document #anchor jump.
        Require(dropWin.OpenDroppedFiles(new[] { mdPath }) == 1, "Markdown drop failed");
        var mdModel = DocumentBridge.FromFlow(dropWin.Editor.Document);
        Require(dropWin.SaveState.Text.Contains("Markdown 导入"), "Missing Markdown notice: " + dropWin.SaveState.Text);
        Require(ParaText(mdModel.Paragraphs[0]) == "标题" && mdModel.Paragraphs[0].Segments.All(s => s.Bold && s.FontSizePoints == 22), "Markdown H1 failed");
        var inlinePara = mdModel.Paragraphs[1];
        Require(inlinePara.Segments.Any(s => s.Text == "粗体" && s.Bold) && inlinePara.Segments.Any(s => s.Text == "斜体" && s.Italic) &&
            inlinePara.Segments.Any(s => s.Text == "删除线" && s.Strikethrough) &&
            inlinePara.Segments.Any(s => s.Text == "官网" && s.Link?.Kind == HyperlinkKind.Web) &&
            inlinePara.Segments.Any(s => s.Text == "跳到章节" && s.Link?.Kind == HyperlinkKind.Internal && s.Link.Anchor == "第二章"), "Markdown inline styles/links failed");
        var bullets = mdModel.Paragraphs.Where(p => p.ListKind == ListKind.Bullet).ToList();
        var decimals = mdModel.Paragraphs.Where(p => p.ListKind == ListKind.Decimal).ToList();
        Require(bullets.Count == 2 && bullets[1].LeftIndent > bullets[0].LeftIndent && decimals.Count == 2 && decimals[0].ListId == decimals[1].ListId, "Markdown lists failed");
        var mdCopy = Path.Combine(root, "readme-note-副本.docx");
        dropWin.SaveDocument(mdCopy);
        Require(DocxStore.Load(mdCopy).Blocks.Count == mdModel.Blocks.Count, "Markdown DOCX copy did not reopen strictly");
        var mdTable = mdModel.Blocks.OfType<DocumentTable>().Single();
        Require(mdTable.Rows.Count == 2 && mdTable.ColumnWidths.Count == 2 &&
            ParaText(mdTable.Rows[0].Cells[0].Paragraphs[0]) == "指标" && mdTable.Rows[0].Cells[0].Paragraphs[0].Segments.All(s => s.Bold) &&
            ParaText(mdTable.Rows[1].Cells[1].Paragraphs[0]) == "10万", "Markdown pipe table import failed");
        var exportedMd = Path.Combine(root, "exported-roundtrip.md");
        var exportedTxt = Path.Combine(root, "exported-roundtrip.txt");
        dropWin.ExportDocument(exportedMd, "md");
        dropWin.ExportDocument(exportedTxt, "txt");
        var mdOut = File.ReadAllText(exportedMd, Encoding.UTF8);
        var txtOut = File.ReadAllText(exportedTxt, Encoding.UTF8);
        Require(mdOut.Contains("# 标题") && mdOut.Contains("**粗体**") && mdOut.Contains("~~删除线~~") && mdOut.Contains("| 指标 | 目标 |") && mdOut.Contains("| 用户 | 10万 |"), "Markdown export missing expected syntax: " + mdOut);
        Require(txtOut.Contains("指标\t目标") && txtOut.Contains("用户\t10万") && txtOut.Contains("1. 步骤一"), "Plain-text export missing expected table/list content");
        Require(dropWin.TryJumpToAnchor("第二章") && DocumentBridge.Text(dropWin.Editor.CaretPosition.Paragraph!.ContentStart, dropWin.Editor.CaretPosition.Paragraph!.ContentEnd).Trim() == "第二章",
            "Internal anchor jump did not move caret to matching heading");
        results.Add("PASS: UTF-8/GB18030 .txt and structured .md (with pipe tables) import, jump to #anchors, save strictly to DOCX, and export back to .md/.txt");

        // Fifth sample: safe external clipboard paste (RTF+text sanitized) and screenshot bitmap paste.
        var pasteWin = new MainWindow();
        pasteWin.Editor.ApplyTemplate();
        var rtfAndText = new System.Windows.DataObject();
        rtfAndText.SetData(System.Windows.DataFormats.Rtf, @"{\rtf1\ansi {\*\unsupported}外部文字}");
        rtfAndText.SetData(System.Windows.DataFormats.UnicodeText, "来自外部的第一行\r\n第二行内容");
        Require(pasteWin.PasteDataObject(rtfAndText), "External text paste returned false");
        var pastedDoc = DocumentBridge.FromFlow(pasteWin.Editor.Document);
        Require(pastedDoc.Paragraphs.Select(ParaText).SequenceEqual(new[] { "来自外部的第一行", "第二行内容" }), "Sanitized text paste mismatch");
        var pasteCopy = Path.Combine(root, "pasted-text.docx");
        pasteWin.SaveDocument(pasteCopy);
        Require(DocxStore.Load(pasteCopy).Paragraphs.Count == 2, "Pasted text DOCX did not save/reopen cleanly");
        Require(pasteWin.Editor.Undo(), "External text paste undo unavailable");

        var shot = new WriteableBitmap(8, 6, 96, 96, PixelFormats.Bgra32, null);
        var imgObj = new System.Windows.DataObject();
        imgObj.SetData(System.Windows.DataFormats.Bitmap, shot);
        Require(pasteWin.PasteDataObject(imgObj), "Screenshot bitmap paste returned false");
        var withShot = DocumentBridge.FromFlow(pasteWin.Editor.Document);
        Require(withShot.Paragraphs.SelectMany(p => p.Segments).Any(s => s.Picture?.ContentType == "image/png"), "Screenshot paste did not insert PNG InlinePicture");
        var shotCopy = Path.Combine(root, "pasted-screenshot.docx");
        pasteWin.SaveDocument(shotCopy);
        Require(DocxStore.Load(shotCopy).Paragraphs.SelectMany(p => p.Segments).Any(s => s.Picture != null), "Screenshot DOCX did not reopen strictly");
        results.Add("PASS: external RTF/text paste sanitizes safely for DOCX save with undo; screenshot bitmap paste inserts valid PNG InlinePicture");

        // Sixth sample: DOCX footnotes extracted inline [1] + appended notes section, plus InsertPageBreak and ClearFormatting.
        var fnDocPath = Path.Combine(root, "with-footnotes.docx");
        using (var package = WordprocessingDocument.Create(fnDocPath, WordprocessingDocumentType.Document))
        {
            var main = package.AddMainDocumentPart();
            var fnPart = main.AddNewPart<FootnotesPart>();
            fnPart.Footnotes = new W.Footnotes(
                new W.Footnote { Type = W.FootnoteEndnoteValues.Separator, Id = 0 },
                new W.Footnote(new W.Paragraph(new W.Run(new W.Text("参考来源说明")))) { Id = 1 });
            main.Document = new W.Document(new W.Body(
                new W.Paragraph(new W.Run(new W.Text("关键结论")), new W.Run(new W.FootnoteReference { Id = 1 }))));
        }
        var fnDoc = DocxStore.LoadLenient(fnDocPath);
        var fnTexts = fnDoc.Paragraphs.Select(ParaText).ToList();
        Require(fnTexts.Contains("关键结论[1]") && fnTexts.Contains("附注（原脚注/尾注）") && fnTexts.Contains("[1] 参考来源说明"),
            "Footnotes were not extracted cleanly: " + string.Join(" | ", fnTexts));
        Require(fnDoc.ImportNotice != null && fnDoc.ImportNotice.Contains("已将 1 条脚注/尾注附于文末") && !fnDoc.ImportNotice.Contains("未载入脚注"),
            "Footnote notice incorrect: " + fnDoc.ImportNotice);

        var fmtWin = new MainWindow();
        fmtWin.Editor.ApplyTemplate();
        fmtWin.Editor.Selection.Text = "第一页标题第二页正文";
        fmtWin.Editor.SelectAll();
        fmtWin.ApplyFontSize(22);
        fmtWin.Editor.Selection.ApplyPropertyValue(System.Windows.Documents.TextElement.FontWeightProperty, System.Windows.FontWeights.Bold);
        fmtWin.Editor.Selection.ApplyPropertyValue(System.Windows.Documents.TextElement.FontStyleProperty, System.Windows.FontStyles.Italic);
        fmtWin.ClearFormatting();
        var cleared = DocumentBridge.FromFlow(fmtWin.Editor.Document).Paragraphs[0].Segments.Single();
        Require(!cleared.Bold && !cleared.Italic && Math.Abs(cleared.FontSizePoints - 13.5) < 0.01 && cleared.FontFamily == "Microsoft YaHei",
            "ClearFormatting did not reset text style");
        var splitPos = fmtWin.Editor.Document.ContentStart.GetPositionAtOffset(7) ?? fmtWin.Editor.Document.ContentEnd;
        fmtWin.Editor.CaretPosition = splitPos;
        Require(fmtWin.InsertPageBreak(), "InsertPageBreak returned false on normal body paragraph");
        var pagedModel = DocumentBridge.FromFlow(fmtWin.Editor.Document);
        Require(pagedModel.Paragraphs.Count == 2 && pagedModel.Paragraphs[1].PageBreakBefore, "InsertPageBreak did not create page-break-before paragraph");
        var pbFile = Path.Combine(root, "inserted-page-break.docx");
        fmtWin.SaveDocument(pbFile);
        Require(DocxStore.Load(pbFile).Paragraphs[1].PageBreakBefore, "Inserted page break did not persist through DOCX");
        results.Add("PASS: DOCX footnotes extract as [1] + end notes; ClearFormatting resets styles and InsertPageBreak persists through DOCX");

        // Seventh sample: text color & strikethrough strict DOCX round-trip + schema validation, heading styles, and sidebar outline jump.
        var richWin = new MainWindow();
        richWin.Editor.ApplyTemplate();
        richWin.Editor.Selection.Text = "项目背景\r\n市场分析\r\n重点提示";
        var allParas = DocumentBridge.Paragraphs(richWin.Editor.Document).ToList();
        richWin.Editor.Selection.Select(allParas[0].ContentStart, allParas[0].ContentEnd);
        Require(richWin.ApplyHeadingStyle(1), "ApplyHeadingStyle(1) failed");
        richWin.Editor.Selection.Select(allParas[1].ContentStart, allParas[1].ContentEnd);
        Require(richWin.ApplyHeadingStyle(2), "ApplyHeadingStyle(2) failed");
        richWin.Editor.Selection.Select(allParas[2].ContentStart, allParas[2].ContentEnd);
        Require(richWin.ApplyTextColor("C62828"), "ApplyTextColor failed");
        richWin.ToggleStrikethrough();
        var styledModel = DocumentBridge.FromFlow(richWin.Editor.Document);
        var tipSeg = styledModel.Paragraphs[2].Segments.Single();
        Require(tipSeg.Color == "C62828" && tipSeg.Strikethrough, $"Color/strikethrough not captured: color={tipSeg.Color}, strike={tipSeg.Strikethrough}");
        Require(richWin.OutlinePanel.Visibility == System.Windows.Visibility.Visible && richWin.OutlineItems.Children.Count == 2,
            "Outline did not list the two headings: " + richWin.OutlineItems.Children.Count);
        var secondOutlineBtn = (System.Windows.Controls.Button)richWin.OutlineItems.Children[1];
        secondOutlineBtn.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        Require(DocumentBridge.Text(richWin.Editor.CaretPosition.Paragraph!.ContentStart, richWin.Editor.CaretPosition.Paragraph!.ContentEnd).Trim() == "市场分析",
            "Clicking outline item did not jump caret to heading 2");
        var styledDocx = Path.Combine(root, "color-strike-headings.docx");
        richWin.SaveDocument(styledDocx);
        using (var pkg = WordprocessingDocument.Open(styledDocx, false))
        {
            var schemaErrors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(pkg).ToList();
            Require(schemaErrors.Count == 0, "Color/strikethrough DOCX failed schema validation: " + string.Join("; ", schemaErrors.Select(e => e.Description)));
        }
        var reloadedStyled = DocxStore.Load(styledDocx);
        var reloadedTip = reloadedStyled.Paragraphs[2].Segments.Single();
        Require(reloadedTip.Color == "C62828" && reloadedTip.Strikethrough &&
            reloadedStyled.Paragraphs[0].Segments.Single().FontSizePoints == 22 &&
            reloadedStyled.Paragraphs[1].Segments.Single().FontSizePoints == 18, "Color/strikethrough/headings did not round-trip strictly");
        richWin.Editor.Selection.Select(allParas[1].ContentStart, allParas[1].ContentEnd);
        Require(richWin.ApplyHeadingStyle(0) && richWin.OutlineItems.Children.Count == 1, "Reverting heading to body did not update outline");
        results.Add("PASS: text color and strikethrough round-trip schema-valid DOCX; heading styles populate sidebar outline and jump on click");
        return results;
    }
}
