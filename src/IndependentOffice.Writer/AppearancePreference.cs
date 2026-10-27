using System;
using System.IO;
using System.Security;

namespace IndependentOffice.Writer;

internal static class AppearancePreference
{
    internal static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IndependentOffice", "appearance.txt");

    internal static bool ReadDark(string file)
    {
        try { return new FileInfo(file).Length <= 32 && File.ReadAllText(file).Trim() == "dark"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { return false; }
    }
    internal static bool Save(string file, bool dark)
    {
        string? temporary = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
            temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(temporary, dark ? "dark" : "light");
            File.Move(temporary, file, true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { return false; }
        finally
        {
            if (temporary != null)
                try { File.Delete(temporary); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException) { }
        }
    }
}
