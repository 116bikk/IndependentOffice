using IndependentOffice.Writer;
using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;

internal static class EditingChecks
{
    internal static List<string> Run(string root)
    {
        var results = new List<string>();
        void Require(bool value, string message) { if (!value) throw new Exception(message); }
        var source = new TextDocument(new() {
            new(ParagraphAlignment.Center,new(){new("前你好",false),new("世界",true),new(" 你好世界 😀 Aa aa",false)}),
            new(ParagraphAlignment.Right,new(){new("你好世界",true)}) });
        var sourcePath = Path.Combine(root,"editing-source.docx");
        DocxStore.Save(sourcePath,source);
        var window = new MainWindow();
        window.LoadDocument(sourcePath);
        var editor = window.Editor;
        editor.ApplyTemplate(); // Attach the real WPF text view/undo manager without showing a window.
        var matches = DocumentSearch.Find(editor.Document,"你好世界",false);
        Require(matches.Count == 3 && matches.All(m=>new TextRange(m.Start,m.End).Text == "你好世界"),"Cross-run search missed text");
        Require(DocumentSearch.Find(editor.Document,"Aa",false).Count == 2 && DocumentSearch.Find(editor.Document,"Aa",true).Count == 1,"Case matching differs");
        Require(DocumentSearch.Find(editor.Document,"😀",true).Count == 1 && DocumentSearch.Find(editor.Document,"",true).Count == 0 && DocumentSearch.Find(editor.Document,"界\r\n你好",false).Count == 0,"Empty/Unicode/paragraph matching differs");
        results.Add("PASS: search crosses bold run boundaries, handles Chinese/emoji/case, rejects empty and cross-paragraph queries");

        window.SearchPanel.Visibility = Visibility.Visible;
        window.SearchQuery.Text = "你好世界"; // Live query selects the first result.
        Require(editor.Selection.Text == "你好世界", "Query did not select first match");
        var first = editor.Selection.Start;
        window.FindNextMatch(); window.FindNextMatch(); window.FindNextMatch();
        Require(editor.Selection.Start.CompareTo(first)==0,"Next did not wrap");
        window.FindNextMatch(true);
        Require(editor.Selection.Start.Paragraph!.TextAlignment == TextAlignment.Right,"Previous did not wrap");
        results.Add("PASS: live query selection and next/previous navigation wrap across paragraphs");

        window.ReplacementText.Text = "完成";
        Require(window.ReplaceCurrentMatch()==1,"Replace current did not run");
        var replaced = DocumentBridge.FromFlow(editor.Document);
        Require(replaced.Paragraphs[1].Alignment==ParagraphAlignment.Right && replaced.Paragraphs[1].Segments.All(s=>s.Bold) && string.Concat(replaced.Paragraphs[1].Segments.Select(s=>s.Text))=="完成","Current replacement lost bold/alignment");
        Require(window.Title.EndsWith(" *"),"Replacement did not dirty document");
        editor.Undo();
        Require(!window.Title.EndsWith(" *") && DocumentSearch.Find(editor.Document,"你好世界",false).Count==3,"Undo did not restore clean document: "+window.Title+" "+System.Text.Json.JsonSerializer.Serialize(DocumentBridge.FromFlow(editor.Document)));
        results.Add("PASS: replace-current preserves first-character bold and paragraph alignment; undo restores clean content");

        window.SearchQuery.Text="你好世界"; window.ReplacementText.Text="完成";
        Require(window.ReplaceAllMatches()==3,"Replace-all count differs");
        replaced=DocumentBridge.FromFlow(editor.Document);
        Require(replaced.Paragraphs[0].Alignment==ParagraphAlignment.Center && replaced.Paragraphs[1].Alignment==ParagraphAlignment.Right,"Replace-all changed paragraph properties");
        Require(!replaced.Paragraphs[0].Segments[0].Bold && replaced.Paragraphs[1].Segments[0].Bold,"Replace-all bold policy differs");
        editor.Undo();
        Require(DocumentSearch.Find(editor.Document,"你好世界",false).Count==3 && !window.Title.EndsWith(" *"),"One undo failed to restore whole batch");
        editor.Redo();
        Require(DocumentSearch.Find(editor.Document,"完成",false).Count==3 && window.Title.EndsWith(" *"),"Redo failed to restore batch");
        results.Add("PASS: all replacements form one undo/redo operation and retain paragraph formatting");

        var output=Path.Combine(root,"editing-replaced.docx");
        window.SaveDocument(output);
        Require(!window.Title.EndsWith(" *") && window.SaveState.Text=="已保存到本机","Save checkpoint not clean");
        editor.Undo(); Require(window.Title.EndsWith(" *"),"Undo away from save checkpoint should be dirty");
        editor.Redo(); Require(!window.Title.EndsWith(" *"),"Redo to save checkpoint should be clean");
        var reopened=DocxStore.Load(output);
        Require(reopened.Paragraphs[1].Segments.Single().Text=="完成" && reopened.Paragraphs[1].Segments.Single().Bold,"Reopen lost replacement");
        using(var package=DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(output,false))
        {
            Require(!new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(package).Any(),"Replacement schema invalid");
            File.WriteAllText(Path.Combine(root,"editing-replaced.xml"),package.MainDocumentPart!.Document.OuterXml);
        }
        results.Add("PASS: saved replacement DOCX reopens with text/bold/alignment; undo/redo tracks the successful-save checkpoint");

        editor.AppendText("待保存");
        using(var blocker=new FileStream(output,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            var failed=false;
            try { window.SaveDocument(output); }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { failed=true; }
            Require(failed && window.Title.EndsWith(" *"),"Failed save changed checkpoint");
        }
        editor.Undo(); Require(!window.Title.EndsWith(" *"),"Failed save replaced successful-save checkpoint");
        results.Add("PASS: failed save retains the previous successful-save checkpoint; undo restores clean state");

        window.SearchQuery.Text="完成"; window.ReplacementText.Text="";
        Require(window.ReplaceAllMatches()==3 && DocumentSearch.Find(editor.Document,"完成",false).Count==0,"Empty replacement failed");
        editor.Undo(); Require(DocumentSearch.Find(editor.Document,"完成",false).Count==3,"Empty replacement undo failed");
        window.ReplacementText.Text="完成完成";
        Require(window.ReplaceAllMatches()==3 && DocumentSearch.Find(editor.Document,"完成",false).Count==6,"Self-containing replacement repeated or missed");
        editor.Undo(); Require(!window.Title.EndsWith(" *"),"Undo self-containing replacement not clean");
        results.Add("PASS: empty and self-containing replacements are finite, correct and undoable");

        window.SearchQuery.Text="不存在";
        Require(!window.FindNextMatch() && window.ReplaceAllMatches()==0 && !window.Title.EndsWith(" *"),"No-match operation changed document");
        window.LoadDocument(sourcePath);
        Require(!editor.CanUndo && !editor.CanRedo && !window.Title.EndsWith(" *"),"Open inherited prior undo history");
        ApplicationCommands.New.Execute(null,window);
        Require(!editor.CanUndo && !editor.CanRedo && window.CharacterCount.Text=="0 字符" && !window.Title.EndsWith(" *"),"New inherited history/content");
        window.Close();
        results.Add("PASS: no-match is a no-op; open and new clear undo/redo history and retain clean state");
        return results;
    }
}
