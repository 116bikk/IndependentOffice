using System.IO;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using IndependentOffice.Writer;

internal static class AppearanceChecks
{
    private static void Require(bool value, string message) { if (!value) throw new Exception(message); }
    private static string Capture(MainWindow w) => JsonSerializer.Serialize(DocumentBridge.FromFlow(w.Editor.Document));
    internal static List<string> Run(string root, bool verify)
    {
        var preference = Path.Combine(root, "appearance.txt");
        var file = Path.Combine(root, "appearance-document.docx");
        if (verify)
        {
            Require(AppearancePreference.ReadDark(preference), "Saved appearance lost in fresh process");
            var w = new MainWindow(); w.Editor.ApplyTemplate(); w.LoadDocument(file);
            w.ApplyAppearance(AppearancePreference.ReadDark(preference));
            Require(w.IsDarkTheme && w.ThemeSlider.Value == 1 && w.Foreground is SolidColorBrush brush && brush.Color == Color.FromRgb(228,234,244),
                "Fresh process failed to restore dark palette/slider");
            Require(DocumentBridge.FromFlow(w.Editor.Document).Paragraphs.Single().Segments.Single().Text == "明暗切换：中文内容不变。", "Theme document changed");
            return new() { "PASS: fresh process restores persisted dark preference, slider/palette and saved Chinese document" };
        }
        var sample = new TextDocument(new() { new(ParagraphAlignment.Left, new() { new("明暗切换：中文内容不变。", false) }) });
        DocxStore.Save(file, sample);
        var window = new MainWindow(); window.Editor.ApplyTemplate(); window.LoadDocument(file); window.Editor.SelectAll();
        var content = Capture(window); var title = window.Title; var selection = window.Editor.Selection.Text;
        foreach (var dark in new[] { true, false, true })
        {
            window.ApplyAppearance(dark);
            Require(window.IsDarkTheme == dark && window.ThemeSlider.Value == (dark ? 1 : 0) && Capture(window) == content &&
                window.Title == title && window.Editor.Selection.Text == selection, "Appearance changed document, selection or save state");
            Require(window.Paper.Background is SolidColorBrush paper && paper.Color == Colors.Transparent &&
                window.Editor.Foreground is SolidColorBrush ink && ink.Color == Colors.Black, "Paper/ink changed with shell theme");
            Require(window.Foreground is SolidColorBrush text && text.Color == (dark ? Color.FromRgb(228,234,244) : Color.FromRgb(32,45,67)), "Theme text failed to update");
        }
        var results = new List<string> { "PASS: live dark/light palettes and slider switch without changing content, selection, save state, white paper or black ink" };
        EditingCommands.ToggleBold.Execute(null, window.Editor);
        var bold = Capture(window);
        window.ApplyAppearance(false); window.Editor.Undo();
        Require(Capture(window) == content && !window.Title.EndsWith(" *"), "Theme switching broke undo or clean checkpoint");
        window.ApplyAppearance(true); window.Editor.Redo();
        Require(Capture(window) == bold, "Theme switching broke redo");
        window.SaveDocument(file);
        Require(JsonSerializer.Serialize(DocxStore.Load(file)) == bold, "Theme affected DOCX formatting persistence");
        results.Add("PASS: theme switches preserve native undo/redo history and exact DOCX text/formatting through save");
        Require(AppearancePreference.Save(preference, false) && !AppearancePreference.ReadDark(preference), "Light preference failed");
        Require(AppearancePreference.Save(preference, true) && AppearancePreference.ReadDark(preference), "Dark preference failed");
        var invalid = Path.Combine(root, "invalid-appearance.txt"); File.WriteAllText(invalid, "unknown");
        Require(!AppearancePreference.ReadDark(invalid) && !AppearancePreference.ReadDark(Path.Combine(root, "missing.txt")), "Invalid/missing preference did not fall back to light");
        var blocked = Path.Combine(root, "blocked-parent.txt"); File.WriteAllText(blocked, "keep");
        Require(!AppearancePreference.Save(Path.Combine(blocked, "appearance.txt"), true) && File.ReadAllText(blocked) == "keep" &&
            !Directory.GetFiles(root,"*.tmp").Any(), "Preference failure changed existing file or leaked temporary file");
        results.Add("PASS: preference persists both choices, defaults safely for missing/invalid data and handles unwritable location without data loss");
        return results;
    }
}
