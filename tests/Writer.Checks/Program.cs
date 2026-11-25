// See https://aka.ms/new-console-template for more information
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Xml.Linq;
using W = DocumentFormat.OpenXml.Wordprocessing;
return Checks.Run(args);

static class Checks
{
    // Run WPF object tests on an STA thread; no desktop input injection is used.
    public static int Run(string[] args)
    {
        int code = 1;
        var thread = new Thread(() => { try { Work(args); code = 0; } catch (Exception e) { Console.Error.WriteLine(e); } });
        thread.SetApartmentState(ApartmentState.STA); thread.Start(); thread.Join(); return code;
    }
    static void Equal(IndependentOffice.Writer.TextDocument expected, IndependentOffice.Writer.TextDocument actual)
    {
        if (expected.Paragraphs.Count != actual.Paragraphs.Count) throw new Exception("Paragraph count differs");
        for (int i = 0; i < expected.Paragraphs.Count; i++)
        {
            var e = expected.Paragraphs[i]; var a = actual.Paragraphs[i];
            if (e.Alignment != a.Alignment) throw new Exception($"Alignment differs at {i}");
            var ec = e.Segments.SelectMany(s => s.Text.Select(c => (c, s.Bold))).ToArray();
            var ac = a.Segments.SelectMany(s => s.Text.Select(c => (c, s.Bold))).ToArray();
            if (!ec.SequenceEqual(ac)) throw new Exception($"Text/bold differs at {i}");
        }
    }
    static void Work(string[] args)
    {
        var root = Path.GetFullPath(args.Length > 1 ? args[1] : "evidence/writer"); Directory.CreateDirectory(root);
        var mode = args.Length > 0 ? args[0] : "verify";
        var sample = new IndependentOffice.Writer.TextDocument(new() {
            new(IndependentOffice.Writer.ParagraphAlignment.Left, new() { new("中文闭环：", false), new("粗体测试", true), new("，普通文字。", false) }),
            new(IndependentOffice.Writer.ParagraphAlignment.Center, new() { new("居中段落：你好，世界！", true) }),
            new(IndependentOffice.Writer.ParagraphAlignment.Right, new() { new("右对齐 ABC 123 😀", false) }),
            new(IndependentOffice.Writer.ParagraphAlignment.Justify, new() { new("  两端对齐\t空格保留\n同段换行  ", false) }),
            new(IndependentOffice.Writer.ParagraphAlignment.Left, new()) });
        var path = Path.Combine(root, "independent-roundtrip.docx");
        var results = new List<string>();
        if (mode == "import-probe") { var imported=IndependentOffice.Writer.DocxStore.Load(args[2]); results.Add($"PASS imported {imported.Paragraphs.Count} paragraphs"); }
        else if (mode == "import-compatibility") { results.AddRange(ImportCompatibilityChecks.Run(root)); }
        else if (mode == "paged-host") { PagedEditingChecks.Host(root); }
        else if (mode == "paged-ui-verify") { results.AddRange(PagedEditingChecks.VerifyDesktopSelection(root)); }
        else if (mode == "paged-editing") { results.AddRange(PagedEditingChecks.Run(root)); }
        else if (mode == "print-preview")
        {
            results.AddRange(PrintChecks.Run(root));
        }
        else if (mode == "recovery-crash-host")
        {
            RecoveryChecks.CrashHost(root);
        }
        else if (mode == "recovery-write" || mode == "recovery-verify")
        {
            results.AddRange(RecoveryChecks.Run(root,mode=="recovery-verify"));
        }
        else if (mode == "providers")
        {
            results.AddRange(ProviderChecks.Run(root));
        }
        else if (mode == "chat-write" || mode == "chat-verify")
        {
            results.AddRange(ChatHistoryChecks.Run(root, mode == "chat-verify"));
        }
        else if (mode == "assistant-desktop")
        {
            results.AddRange(AssistantChecks.Desktop(root));
        }
        else if (mode == "assistant-write" || mode == "assistant-verify")
        {
            results.AddRange(AssistantChecks.Run(root, mode == "assistant-verify"));
        }
        else if (mode == "pages-desktop")
        {
            results.AddRange(PageChecks.Desktop(root));
        }
        else if (mode == "pages-write" || mode == "pages-verify")
        {
            results.AddRange(PageChecks.Run(root, mode == "pages-verify"));
        }
        else if (mode == "workspace-desktop")
        {
            results.AddRange(WorkspaceChecks.Desktop(root));
        }
        else if (mode == "workspace-write" || mode == "workspace-verify")
        {
            results.AddRange(WorkspaceChecks.Run(root, mode == "workspace-verify"));
        }
        else if (mode == "appearance-write" || mode == "appearance-verify")
        {
            results.AddRange(AppearanceChecks.Run(root, mode == "appearance-verify"));
        }
        else if (mode == "shell-desktop")
        {
            results.AddRange(ShellChecks.Desktop(root));
        }
        else if (mode == "shell-write" || mode == "shell-verify")
        {
            results.AddRange(ShellChecks.Run(root, mode == "shell-verify"));
        }
        else if (mode == "equations-desktop")
        {
            results.AddRange(EquationChecks.Desktop(root));
        }
        else if (mode == "equations-write" || mode == "equations-verify")
        {
            results.AddRange(EquationChecks.Run(root,mode=="equations-verify"));
        }
        else if (mode == "resize-desktop")
        {
            results.AddRange(ResizeChecks.Desktop(root));
        }
        else if (mode == "resize-write" || mode == "resize-verify")
        {
            results.AddRange(ResizeChecks.Run(root, mode == "resize-verify"));
        }
        else if (mode == "table-edit-desktop")
        {
            results.AddRange(TableEditingChecks.Desktop(root));
        }
        else if (mode == "table-edit-write" || mode == "table-edit-verify")
        {
            results.AddRange(TableEditingChecks.Run(root, mode == "table-edit-verify"));
        }
        else if (mode == "tables-desktop")
        {
            results.AddRange(TableChecks.Desktop(root));
        }
        else if (mode == "tables-write" || mode == "tables-verify")
        {
            results.AddRange(TableChecks.Run(root, mode == "tables-verify"));
        }
        else if (mode == "pictures-desktop")
        {
            results.AddRange(PictureChecks.Desktop(root));
        }
        else if (mode == "hyperlinks-write" || mode == "hyperlinks-verify")
        {
            results.AddRange(HyperlinkChecks.Run(root, mode == "hyperlinks-verify"));
        }
        else if (mode == "headers-write" || mode == "headers-verify")
        {
            results.AddRange(HeaderFooterChecks.Run(root, mode == "headers-verify"));
        }
        else if (mode == "pictures-write" || mode == "pictures-verify")
        {
            results.AddRange(PictureChecks.Run(root, mode == "pictures-verify"));
        }
        else if (mode == "lists-desktop")
        {
            results.AddRange(ListChecks.Desktop(root));
        }
        else if (mode == "lists-write" || mode == "lists-verify")
        {
            results.AddRange(ListChecks.Run(root, mode == "lists-verify"));
        }
        else if (mode == "paragraph-desktop")
        {
            results.AddRange(ParagraphChecks.Desktop(root));
        }
        else if (mode == "paragraph-write" || mode == "paragraph-verify")
        {
            results.AddRange(ParagraphChecks.Run(root, mode == "paragraph-verify"));
        }
        else if (mode == "typography-write" || mode == "typography-verify")
        {
            results.AddRange(TypographyChecks.Run(root, mode == "typography-verify"));
        }
        else if (mode == "editing")
        {
            results.AddRange(EditingChecks.Run(root));
        }
        else if (mode == "faults")
        {
            var original = new IndependentOffice.Writer.TextDocument(new() {
                new(IndependentOffice.Writer.ParagraphAlignment.Center,new(){new("磁盘原文：中文与格式。",true)}) });
            var replacement = new IndependentOffice.Writer.TextDocument(new() {
                new(IndependentOffice.Writer.ParagraphAlignment.Right,new(){new("更新后的中文。",false)}) });
            foreach (var fault in new[] { "locked", "readonly" })
            {
                var target = Path.Combine(root,$"atomic-{fault}.docx");
                IndependentOffice.Writer.DocxStore.Save(target,original);
                var before = File.ReadAllBytes(target);
                var attributes = File.GetAttributes(target);
                FileStream? blocker = null;
                Exception? failure = null;
                try
                {
                    if (fault == "locked") blocker = new FileStream(target,FileMode.Open,FileAccess.Read,FileShare.Read);
                    else File.SetAttributes(target,attributes | FileAttributes.ReadOnly);
                    try { IndependentOffice.Writer.DocxStore.Save(target,replacement); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failure = ex; }
                }
                finally { blocker?.Dispose(); File.SetAttributes(target,attributes); }
                if (failure == null) throw new Exception($"Fault did not cause save failure: {fault}");
                if (!before.SequenceEqual(File.ReadAllBytes(target))) throw new Exception($"Original bytes changed: {fault}");
                Equal(original,IndependentOffice.Writer.DocxStore.Load(target));
                File.WriteAllBytes(Path.Combine(root,$"preserved-{fault}.docx"),before);
                results.Add($"PASS: {fault} save fails ({failure.GetType().Name}); original bytes, Chinese text, bold and alignment unchanged");
                if (Directory.EnumerateFiles(root,Path.GetFileName(target)+".*.tmp").Any()) throw new Exception($"Temporary file leaked: {fault}");
                results.Add($"PASS: {fault} failed save leaves no temporary package");
                IndependentOffice.Writer.DocxStore.Save(target,replacement);
                Equal(replacement,IndependentOffice.Writer.DocxStore.Load(target));
                using var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(target,false);
                if (new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any()) throw new Exception($"Retry schema invalid: {fault}");
                results.Add($"PASS: {fault} removed -> retry succeeds, replacement exact and schema valid");
            }
            if (File.Exists(Path.Combine(root,"desktop-target.docx")))
            {
                var baseline = File.ReadAllBytes(Path.Combine(root,"desktop-baseline.docx"));
                if (!baseline.SequenceEqual(File.ReadAllBytes(Path.Combine(root,"desktop-after-failure.docx")))) throw new Exception("Desktop original changed during failure");
                var expected = new IndependentOffice.Writer.TextDocument(new() {
                    new(IndependentOffice.Writer.ParagraphAlignment.Left,new(){new("保存失败验证：原文。恢复保存。",false)}) });
                Equal(expected,IndependentOffice.Writer.DocxStore.Load(Path.Combine(root,"desktop-target.docx")));
                results.Add("PASS: desktop failure preserved original bytes; successful retry contains all retained edits");
                using var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(Path.Combine(root,"desktop-target.docx"),false);
                if (new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any()) throw new Exception("Desktop retry schema invalid");
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                var xml = XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
                if (string.Concat(xml.Descendants(w+"t").Select(t=>t.Value)) != "保存失败验证：原文。恢复保存。") throw new Exception("Desktop retry XML text differs");
                File.WriteAllText(Path.Combine(root,"desktop-retry.xml"),package.MainDocumentPart.Document.OuterXml);
                results.Add("PASS: desktop retry OpenXmlValidator zero errors and independent XML exact-text assertion");
            }
        }
        else if (mode == "interaction")
        {
            // Fixtures are produced by actual IME and native unsaved-change dialogs,
            // never generated here. Reopen them in a fresh process and WPF document.
            var fixtures = new[] { ("ime-save-before-new.docx", "你好"), ("save-before-close.docx", "关闭保存验证：中文保留。") };
            foreach (var (file, text) in fixtures)
            {
                var expected = new IndependentOffice.Writer.TextDocument(new() {
                    new(IndependentOffice.Writer.ParagraphAlignment.Left,new(){new(text,false)}) });
                var actual = IndependentOffice.Writer.DocxStore.Load(Path.Combine(root,file));
                Equal(expected,actual);
                Equal(expected,IndependentOffice.Writer.DocumentBridge.FromFlow(IndependentOffice.Writer.DocumentBridge.ToFlow(actual)));
                results.Add($"PASS: actual interaction fixture {file} -> fresh reader/WPF, exact Chinese text and formatting");
                using var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(Path.Combine(root,file),false);
                if (new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any()) throw new Exception($"Invalid schema: {file}");
                var xml = XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
                XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
                if (string.Concat(xml.Descendants(w+"t").Select(t => t.Value)) != text) throw new Exception($"XML text differs: {file}");
                File.WriteAllText(Path.Combine(root,Path.GetFileNameWithoutExtension(file)+".xml"),package.MainDocumentPart.Document.OuterXml);
                results.Add($"PASS: {file} OpenXmlValidator zero errors and independent XML exact-text assertion");
            }
        }
        else if (mode == "lifecycle")
        {
            // Failure fixtures are inputs only; a failed open must never commit them.
            var corrupt = Path.Combine(root, "corrupt.docx");
            File.WriteAllText(corrupt, "This is not a DOCX package.");
            var unsupported = Path.Combine(root, "unsupported-table.docx");
            using (var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Create(unsupported, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
            {
                var part = package.AddMainDocumentPart();
                var table = new W.Table(
                    new W.TableProperties(new W.TableWidth { Type = W.TableWidthUnitValues.Auto }),
                    new W.TableGrid(new W.GridColumn { Width = "2400" }),
                    new W.TableRow(new W.TableCell(new W.Paragraph(new W.Run(new W.Text("表格内容"))))));
                part.Document = new W.Document(new W.Body(table));
                part.Document.Save();
            }
            var current = Path.Combine(root, "current-valid.docx");
            var currentDocument = new IndependentOffice.Writer.TextDocument(new() {
                new(IndependentOffice.Writer.ParagraphAlignment.Center, new() { new("保留当前文档：中文粗体。", true) }) });
            IndependentOffice.Writer.DocxStore.Save(current, currentDocument);
            var second = Path.Combine(root, "second-valid.docx");
            IndependentOffice.Writer.DocxStore.Save(second, new IndependentOffice.Writer.TextDocument(new() {
                new(IndependentOffice.Writer.ParagraphAlignment.Left, new() { new("第二个文档：成功打开。", false) }) }));
            Exception? corruptError = null;
            try { IndependentOffice.Writer.DocxStore.Load(corrupt); } catch (Exception ex) { corruptError = ex; }
            if (corruptError == null) throw new Exception("Corrupt DOCX unexpectedly loaded");
            results.Add($"PASS: corrupt DOCX rejected before a document is produced ({corruptError.GetType().Name})");

            Exception? tableError = null;
            try { IndependentOffice.Writer.DocxStore.Load(unsupported); } catch (Exception ex) { tableError = ex; }
            if (tableError is not NotSupportedException) throw new Exception("Table DOCX did not fail with NotSupportedException");
            results.Add("PASS: DOCX containing a table rejected with NotSupportedException");

            var dirtyWindow = new IndependentOffice.Writer.MainWindow();
            dirtyWindow.LoadDocument(current);
            dirtyWindow.Editor.AppendText("追加");
            var dirtyTitle = dirtyWindow.Title;
            var dirtyDocument = dirtyWindow.Editor.Document;
            var dirtyText = new System.Windows.Documents.TextRange(dirtyWindow.Editor.Document.ContentStart, dirtyWindow.Editor.Document.ContentEnd).Text;
            if (!dirtyTitle.EndsWith(" *") || dirtyWindow.SaveState.Text != "有未保存的更改") throw new Exception("Window did not become dirty");
            Exception? dirtyOpenError = null;
            try { dirtyWindow.LoadDocument(corrupt); } catch (Exception ex) { dirtyOpenError = ex; }
            if (dirtyOpenError == null) throw new Exception("Dirty window open unexpectedly succeeded");
            var dirtyTextAfter = new System.Windows.Documents.TextRange(dirtyWindow.Editor.Document.ContentStart, dirtyWindow.Editor.Document.ContentEnd).Text;
            if (!ReferenceEquals(dirtyDocument, dirtyWindow.Editor.Document) || dirtyWindow.Title != dirtyTitle || dirtyTextAfter != dirtyText ||
                dirtyWindow.SaveState.Text != "有未保存的更改") throw new Exception("Failed open changed the dirty document state");
            results.Add("PASS: failed open keeps same document instance, Chinese text, title and unsaved state on a dirty window");

            var missing = Path.Combine(root, "missing-open.docx");
            if (File.Exists(missing)) File.Delete(missing);
            Exception? missingError = null;
            try { dirtyWindow.LoadDocument(missing); } catch (Exception ex) { missingError = ex; }
            if (missingError is not FileNotFoundException)
                throw new Exception($"Missing DOCX did not fail with FileNotFoundException: {missingError?.GetType().Name ?? "none"}");
            var missingTextAfter = new System.Windows.Documents.TextRange(dirtyWindow.Editor.Document.ContentStart, dirtyWindow.Editor.Document.ContentEnd).Text;
            if (!ReferenceEquals(dirtyDocument, dirtyWindow.Editor.Document) || dirtyWindow.Title != dirtyTitle || missingTextAfter != dirtyText ||
                dirtyWindow.SaveState.Text != "有未保存的更改") throw new Exception("Missing DOCX open changed the dirty document state");
            results.Add("PASS: missing DOCX open fails with FileNotFoundException and keeps the dirty document");

            var locked = Path.Combine(root, "locked-open.docx");
            // Regenerate this fixture from a clean state: a stale copy left by an
            // interrupted run must not be overwritten in place.
            if (File.Exists(locked)) File.Delete(locked);
            foreach (var stale in Directory.EnumerateFiles(root, "locked-open.docx.*.tmp")) File.Delete(stale);
            IndependentOffice.Writer.DocxStore.Save(locked, currentDocument);
            Exception? lockedError = null;
            using (var lockStream = new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { dirtyWindow.LoadDocument(locked); } catch (Exception ex) { lockedError = ex; }
            }
            if (lockedError is not IOException)
                throw new Exception($"Locked DOCX did not fail with IOException: {lockedError?.GetType().Name ?? "none"}");
            var lockedTextAfter = new System.Windows.Documents.TextRange(dirtyWindow.Editor.Document.ContentStart, dirtyWindow.Editor.Document.ContentEnd).Text;
            if (!ReferenceEquals(dirtyDocument, dirtyWindow.Editor.Document) || dirtyWindow.Title != dirtyTitle || lockedTextAfter != dirtyText ||
                dirtyWindow.SaveState.Text != "有未保存的更改") throw new Exception("Locked DOCX open changed the dirty document state");
            results.Add("PASS: locked DOCX open fails with IOException and keeps the dirty document");

            var deniedDirectory = Path.Combine(root, "denied-open");
            Directory.CreateDirectory(deniedDirectory);
            var denied = Path.Combine(deniedDirectory, "denied-open.docx");
            IndependentOffice.Writer.DocxStore.Save(denied, currentDocument);
            var deniedFile = new FileInfo(denied);
            var deniedUser = WindowsIdentity.GetCurrent().User ?? throw new Exception("Current Windows identity has no SID");
            var deniedRule = new FileSystemAccessRule(deniedUser, FileSystemRights.Read, AccessControlType.Deny);
            Exception? deniedError = null;
            try
            {
                var deniedSecurity = deniedFile.GetAccessControl();
                deniedSecurity.AddAccessRule(deniedRule);
                deniedFile.SetAccessControl(deniedSecurity);
                try { dirtyWindow.LoadDocument(denied); } catch (Exception ex) { deniedError = ex; }
            }
            finally
            {
                var deniedSecurity = deniedFile.GetAccessControl();
                deniedSecurity.RemoveAccessRule(deniedRule);
                deniedFile.SetAccessControl(deniedSecurity);
                File.Delete(denied);
                Directory.Delete(deniedDirectory);
            }
            if (deniedError is not UnauthorizedAccessException)
                throw new Exception($"ACL-denied DOCX did not fail with UnauthorizedAccessException: {deniedError?.GetType().Name ?? "none"}");
            var deniedTextAfter = new System.Windows.Documents.TextRange(dirtyWindow.Editor.Document.ContentStart, dirtyWindow.Editor.Document.ContentEnd).Text;
            if (!ReferenceEquals(dirtyDocument, dirtyWindow.Editor.Document) || dirtyWindow.Title != dirtyTitle || deniedTextAfter != dirtyText ||
                dirtyWindow.SaveState.Text != "有未保存的更改") throw new Exception("ACL-denied DOCX open changed the dirty document state");
            results.Add("PASS: ACL-denied DOCX open fails with UnauthorizedAccessException and keeps the dirty document");

            dirtyWindow.LoadDocument(locked);
            var unlockedText = new System.Windows.Documents.TextRange(dirtyWindow.Editor.Document.ContentStart, dirtyWindow.Editor.Document.ContentEnd).Text;
            if (dirtyWindow.Title != "独立文字 · locked-open.docx" || dirtyWindow.Title.Contains("*") || !unlockedText.Contains("保留当前文档：中文粗体。"))
                throw new Exception("Open after lock release did not commit the new document");
            results.Add("PASS: lock released -> open succeeds and commits the new document");

            var cleanWindow = new IndependentOffice.Writer.MainWindow();
            cleanWindow.LoadDocument(current);
            var cleanTitle = cleanWindow.Title;
            var cleanDocument = cleanWindow.Editor.Document;
            Exception? cleanOpenError = null;
            try { cleanWindow.LoadDocument(unsupported); } catch (Exception ex) { cleanOpenError = ex; }
            if (cleanOpenError is not NotSupportedException) throw new Exception("Clean window unsupported open did not fail as expected");
            if (!ReferenceEquals(cleanDocument, cleanWindow.Editor.Document) || cleanWindow.Title != cleanTitle || cleanTitle.Contains("*")) throw new Exception("Failed open changed the clean document state");
            results.Add("PASS: failed open keeps the clean document, file name and saved state");

            cleanWindow.LoadDocument(second);
            var openedText = new System.Windows.Documents.TextRange(cleanWindow.Editor.Document.ContentStart, cleanWindow.Editor.Document.ContentEnd).Text;
            if (cleanWindow.Title != "独立文字 · second-valid.docx" || cleanWindow.Title.Contains("*") || !openedText.Contains("第二个文档：成功打开。")) throw new Exception("Successful open did not commit the new document");
            results.Add("PASS: successful open after failures still commits the new document and clears dirty");

            var saveCalls = 0;
            if (!IndependentOffice.Writer.MainWindow.CanLeaveAfter(System.Windows.MessageBoxResult.No, () => { saveCalls++; return false; }) || saveCalls != 0) throw new Exception("No branch did not leave without saving");
            if (!IndependentOffice.Writer.MainWindow.CanLeaveAfter(System.Windows.MessageBoxResult.Yes, () => true)) throw new Exception("Yes branch did not leave after a successful save");
            if (IndependentOffice.Writer.MainWindow.CanLeaveAfter(System.Windows.MessageBoxResult.Yes, () => false)) throw new Exception("Yes branch left after a failed save");
            if (IndependentOffice.Writer.MainWindow.CanLeaveAfter(System.Windows.MessageBoxResult.Cancel, () => true)) throw new Exception("Cancel branch left the document");
            results.Add("PASS: No leaves without calling Save; Yes needs Save success; Cancel stays");

            var openFailureCases = new (Exception Error, string File, string Expected)[]
            {
                (corruptError!, "corrupt.docx", "已损坏"),
                (new InvalidDataException("bad zip"), "truncated.docx", "已损坏"),
                (missingError!, "missing-open.docx", "找不到"),
                (new DirectoryNotFoundException("no folder"), "missing-folder.docx", "文件夹"),
                (new UnauthorizedAccessException("denied"), "denied.docx", "权限"),
                (lockedError!, "locked-open.docx", "其他程序"),
                (tableError!, "unsupported-table.docx", "暂不支持"),
            };
            foreach (var (error, file, expected) in openFailureCases)
            {
                var text = IndependentOffice.Writer.MainWindow.DescribeOpenFailure(error, file);
                if (!text.Contains(expected) || !text.Contains("当前文档未改变") || !text.Contains(Path.GetFileName(file)))
                    throw new Exception($"Open-failure message for {error.GetType().Name} is not actionable: {text}");
                if (text.Contains("技术信息")) throw new Exception($"Known open failure {error.GetType().Name} leaked technical details");
            }
            var corruptMessage = IndependentOffice.Writer.MainWindow.DescribeOpenFailure(corruptError!, "corrupt.docx");
            if (corruptMessage.Contains("File contains corrupted data.")) throw new Exception("Corrupt-package raw English text leaked into the dialog");
            var fallbackMessage = IndependentOffice.Writer.MainWindow.DescribeOpenFailure(new InvalidOperationException("boom"), "unknown.docx");
            if (!fallbackMessage.Contains("技术信息：InvalidOperationException: boom") || !fallbackMessage.Contains("当前文档未改变"))
                throw new Exception("Unexpected open failure did not keep a labeled technical detail");
            if (IndependentOffice.Writer.MainWindow.OpenFailureTitle != "打开失败") throw new Exception("Open-failure dialog title changed");
            results.Add("PASS: open-failure dialog is localized, names the file, preserves guidance and hides raw English for known failures");

            dirtyWindow.LoadDocument(current);
            dirtyWindow.Close();
            cleanWindow.Close();
        }
        else if (mode == "desktop")
        {
            var desktopPath = Path.Combine(root,"desktop-roundtrip.docx");
            var expected = new IndependentOffice.Writer.TextDocument(new() {
                new(IndependentOffice.Writer.ParagraphAlignment.Center,new(){new("桌面闭环：中文粗体与居中。",true)}) });
            Equal(expected,IndependentOffice.Writer.DocxStore.Load(desktopPath));
            results.Add("PASS: actual desktop-saved DOCX has exact Chinese text, per-character bold and center alignment");
            using var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(desktopPath,false);
            if (new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any()) throw new Exception("Desktop output schema invalid");
            var xml = XDocument.Parse(package.MainDocumentPart!.Document.OuterXml);
            XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            if (xml.Descendants(w+"jc").Single().Attribute(w+"val")?.Value != "center") throw new Exception("Desktop XML alignment mismatch");
            if (xml.Descendants(w+"b").Any(b => b.Attribute(w+"val")?.Value != "true") || !xml.Descendants(w+"b").Any()) throw new Exception("Desktop XML bold mismatch");
            File.WriteAllText(Path.Combine(root,"desktop-document.xml"),package.MainDocumentPart.Document.OuterXml);
            results.Add("PASS: desktop sample OpenXmlValidator zero errors and independent XML bold/center assertions");
        }
        else if (mode == "interop")
        {
            var expectedWps = new IndependentOffice.Writer.TextDocument(new() {
                new(IndependentOffice.Writer.ParagraphAlignment.Left,new(){new("中文闭环：普通文字。",false)}),
                new(IndependentOffice.Writer.ParagraphAlignment.Center,new(){new("居中粗体：你好，世界！",true)}) });
            var fromWps = IndependentOffice.Writer.DocxStore.Load(Path.Combine(root,"wps-created.docx"));
            Equal(expectedWps,fromWps);
            var flow = IndependentOffice.Writer.DocumentBridge.ToFlow(fromWps);
            Equal(expectedWps,IndependentOffice.Writer.DocumentBridge.FromFlow(flow));
            var destination = Path.Combine(root,"wps-through-independent.docx");
            IndependentOffice.Writer.DocxStore.Save(destination,IndependentOffice.Writer.DocumentBridge.FromFlow(flow));
            Equal(expectedWps,IndependentOffice.Writer.DocxStore.Load(destination));
            results.Add("PASS: actual WPS-created DOCX -> independent importer -> WPF -> independent save/reopen, text/bold/alignment exact");
            using var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(destination,false);
            if (new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any()) throw new Exception("Interop output schema invalid");
            results.Add("PASS: independent interop output OpenXmlValidator zero errors; bookmark metadata intentionally omitted");
        }
        else if (mode == "write")
        {
            var window = new IndependentOffice.Writer.MainWindow();
            if (!window.Title.Contains("未命名")) throw new Exception("Editor window initialization failed");
            window.Close();
            results.Add("PASS: actual MainWindow XAML and editor initialization (not displayed)");
            var box = new System.Windows.Controls.RichTextBox { Document = IndependentOffice.Writer.DocumentBridge.ToFlow(sample) };
            Equal(sample, IndependentOffice.Writer.DocumentBridge.FromFlow(box.Document));
            IndependentOffice.Writer.DocxStore.Save(path, IndependentOffice.Writer.DocumentBridge.FromFlow(box.Document));
            results.Add("PASS: WPF FlowDocument -> model -> DOCX, package disposed");
            // Verify selection formatting feeds the same serializer used by the editor.
            box.Document = IndependentOffice.Writer.DocumentBridge.Empty();
            var p = (System.Windows.Documents.Paragraph)box.Document.Blocks.FirstBlock;
            p.Inlines.Add(new System.Windows.Documents.Run("选择粗体中文"));
            box.SelectAll();
            System.Windows.Documents.EditingCommands.ToggleBold.Execute(null, box);
            System.Windows.Documents.EditingCommands.AlignCenter.Execute(null, box);
            var edited = IndependentOffice.Writer.DocumentBridge.FromFlow(box.Document);
            if (edited.Paragraphs[0].Alignment != IndependentOffice.Writer.ParagraphAlignment.Center || edited.Paragraphs[0].Segments.Any(s => !s.Bold)) throw new Exception("Selection formatting failed");
            IndependentOffice.Writer.DocxStore.Save(Path.Combine(root, "selection-format.docx"), edited);
            Equal(edited, IndependentOffice.Writer.DocxStore.Load(Path.Combine(root, "selection-format.docx")));
            results.Add("PASS: WPF selection bold and center -> DOCX -> reload");
            box.Document = new System.Windows.Documents.FlowDocument(new System.Windows.Documents.Paragraph(new System.Windows.Documents.Run("前文粗体后文")));
            var partialRun = (System.Windows.Documents.Run)((System.Windows.Documents.Paragraph)box.Document.Blocks.FirstBlock).Inlines.FirstInline;
            box.Selection.Select(partialRun.ContentStart.GetPositionAtOffset(2)!, partialRun.ContentStart.GetPositionAtOffset(4)!);
            System.Windows.Documents.EditingCommands.ToggleBold.Execute(null, box);
            var partialExpected = new IndependentOffice.Writer.TextDocument(new() {
                new(IndependentOffice.Writer.ParagraphAlignment.Left, new() { new("前文", false), new("粗体", true), new("后文", false) }) });
            Equal(partialExpected, IndependentOffice.Writer.DocumentBridge.FromFlow(box.Document));
            IndependentOffice.Writer.DocxStore.Save(Path.Combine(root, "partial-selection.docx"), IndependentOffice.Writer.DocumentBridge.FromFlow(box.Document));
            Equal(partialExpected, IndependentOffice.Writer.DocxStore.Load(Path.Combine(root, "partial-selection.docx")));
            results.Add("PASS: partial selection ToggleBold preserves adjacent normal text after DOCX reload");
            // Nested Bold spans inherit their effective property in WPF.
            var inherited = IndependentOffice.Writer.DocumentBridge.Empty();
            ((System.Windows.Documents.Paragraph)inherited.Blocks.FirstBlock).Inlines.Add(new System.Windows.Documents.Bold(new System.Windows.Documents.Run("继承粗体")));
            if (!IndependentOffice.Writer.DocumentBridge.FromFlow(inherited).Paragraphs[0].Segments[0].Bold) throw new Exception("Inherited bold failed");
            results.Add("PASS: nested WPF Bold inheritance");
        }
        else
        {
            var loaded = IndependentOffice.Writer.DocxStore.Load(path);
            Equal(sample, loaded);
            var freshBox = new System.Windows.Controls.RichTextBox { Document = IndependentOffice.Writer.DocumentBridge.ToFlow(loaded) };
            Equal(sample, IndependentOffice.Writer.DocumentBridge.FromFlow(freshBox.Document));
            results.Add("PASS: separate process reopen -> fresh RichTextBox, exact text and per-character bold, all 4 alignments");
            using var package = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(path, false);
            var errors = new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).ToArray();
            if (errors.Length != 0) throw new Exception(string.Join("\n", errors.Select(e => e.Description)));
            results.Add("PASS: OpenXmlValidator zero errors");
            File.WriteAllText(Path.Combine(root, "independent-document.xml"), package.MainDocumentPart!.Document.OuterXml);
            // Inspect XML independently of the product importer to avoid a symmetric codec false positive.
            var xml = System.Xml.Linq.XDocument.Parse(package.MainDocumentPart.Document.OuterXml);
            System.Xml.Linq.XNamespace w = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
            var paragraphs = xml.Descendants(w + "body").Elements(w + "p").ToArray();
            var alignments = paragraphs.Select(p => (string?)p.Element(w+"pPr")?.Element(w+"jc")?.Attribute(w+"val")).ToArray();
            if (!alignments.SequenceEqual(new[] { "left", "center", "right", "both", "left" })) throw new Exception("Independent XML alignment check failed");
            if (!paragraphs[0].Elements(w+"r").Any(r => r.Element(w+"rPr")?.Element(w+"b")?.Attribute(w+"val")?.Value == "true" && r.Element(w+"t")?.Value == "粗体测试")) throw new Exception("Independent XML bold check failed");
            results.Add("PASS: independent XML assertions for w:b, Chinese text and w:jc");
            IndependentOffice.Writer.DocxStore.Save(Path.Combine(root, "second-generation.docx"), IndependentOffice.Writer.DocumentBridge.FromFlow(freshBox.Document));
            Equal(sample, IndependentOffice.Writer.DocxStore.Load(Path.Combine(root, "second-generation.docx")));
            results.Add("PASS: second save/reopen; spaces, tab, line break, empty paragraph and emoji preserved");
        }
        File.WriteAllText(Path.Combine(root, $"checks-{mode}.json"), System.Text.Json.JsonSerializer.Serialize(new { mode, utc = DateTime.UtcNow, results }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        foreach (var result in results) Console.WriteLine(result);
    }
}
