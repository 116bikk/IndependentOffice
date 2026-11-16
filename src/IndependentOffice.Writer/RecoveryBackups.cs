using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace IndependentOffice.Writer;

internal enum RecoveryBackupKind { Unused, Archived, InUse, Unreadable }

internal sealed record RecoveryBackupItem(
    string File,
    RecoveryBackupKind Kind,
    DateTimeOffset UpdatedUtc,
    int DocumentCount,
    IReadOnlyList<string> DocumentNames,
    bool? NormalExit,
    bool ArchivedFile,
    bool Deletable,
    bool CanOffer,
    string DisplayText);

internal sealed record RecoveryBackupListing(IReadOnlyList<RecoveryBackupItem> Items, int Skipped, bool Truncated, bool RootUnreadable);

internal readonly record struct RecoveryCleanupResult(int Deleted, int Failed, string? Error);

/// <summary>
/// Lists and removes recovery files without changing <see cref="RecoveryStore.DefaultRoot"/>
/// or the startup picker. Archived names follow App startup: "{session}.restored-{guid}".
/// </summary>
internal static class RecoveryBackups
{
    private const int ListLimit = 200;
    private const string ArchiveMarker = ".session.restored-";

    internal static string ArchiveRestored(string sessionFile)
    {
        var full = Path.GetFullPath(sessionFile);
        var destination = full + ".restored-" + Guid.NewGuid().ToString("N");
        File.Move(full, destination);
        return destination;
    }

    internal static RecoveryBackupListing List(string root, string? protectedSession)
    {
        if (!TryRoot(root, out var rootFull) || !Directory.Exists(rootFull))
            return new RecoveryBackupListing(Array.Empty<RecoveryBackupItem>(), 0, false, false);
        List<string> files;
        try { files = Directory.EnumerateFiles(rootFull).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new RecoveryBackupListing(Array.Empty<RecoveryBackupItem>(), 0, false, true);
        }
        var sessions = new List<string>();
        var archives = new List<string>();
        foreach (var file in files)
        {
            if (IsReparse(file)) continue;
            var name = Path.GetFileName(file);
            if (IsArchivedName(name)) archives.Add(file);
            else if (IsSessionName(name)) sessions.Add(file);
        }
        var truncated = sessions.Count > ListLimit || archives.Count > ListLimit;
        var skipped = 0;
        var items = new List<RecoveryBackupItem>();
        foreach (var file in sessions.OrderByDescending(File.GetLastWriteTimeUtc).Take(ListLimit)
                     .Concat(archives.OrderByDescending(File.GetLastWriteTimeUtc).Take(ListLimit)))
        {
            var item = Inspect(file, protectedSession, out var unreadable);
            if (unreadable) skipped++;
            if (item != null) items.Add(item);
        }
        items.Sort(static (a, b) =>
        {
            var byTime = b.UpdatedUtc.CompareTo(a.UpdatedUtc);
            return byTime != 0 ? byTime : string.Compare(a.File, b.File, StringComparison.OrdinalIgnoreCase);
        });
        return new RecoveryBackupListing(items, skipped, truncated, false);
    }

    internal static int CountArchived(string root)
    {
        if (!TryRoot(root, out var rootFull) || !Directory.Exists(rootFull)) return 0;
        return Directory.EnumerateFiles(rootFull).Count(file => !IsReparse(file) && IsArchivedName(Path.GetFileName(file)));
    }

    internal static void Delete(string root, string file, string? protectedSession)
    {
        var full = RequireManagedFile(root, file);
        if (IsProtected(full, protectedSession))
            throw new InvalidOperationException("当前工作区的恢复副本正在使用，不能删除。原文件已保留。");
        if (IsReparse(full))
            throw new InvalidOperationException("只能管理当前恢复目录中的副本。原文件已保留。");
        if (IsSessionName(Path.GetFileName(full)))
        {
            using var lease = OpenLeaseOrThrow(full);
            try { File.Delete(full); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw new IOException("这份恢复副本未能删除，原文件已保留。请检查它是否正在使用或没有写入权限。");
            }
            return;
        }
        try { File.Delete(full); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException("这份备份未能删除，原文件已保留。请检查它是否正在使用或没有写入权限。");
        }
    }

    internal static RecoveryCleanupResult CleanupArchived(string root, string? protectedSession)
    {
        if (!TryRoot(root, out var rootFull) || !Directory.Exists(rootFull))
            return new RecoveryCleanupResult(0, 0, null);
        List<string> archives;
        try { archives = Directory.EnumerateFiles(rootFull).Where(file => IsArchivedName(Path.GetFileName(file))).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new RecoveryCleanupResult(0, 0, "恢复目录暂时无法读取，原文件已保留。");
        }
        var deleted = 0;
        var failed = 0;
        string? error = null;
        foreach (var file in archives)
        {
            if (IsReparse(file) || IsSessionName(Path.GetFileName(file)) || IsProtected(file, protectedSession))
            {
                failed++;
                error ??= "有一份备份未能清理，原文件已保留。";
                continue;
            }
            try { Delete(rootFull, file, protectedSession); deleted++; }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                failed++;
                error ??= ex.Message;
            }
        }
        return new RecoveryCleanupResult(deleted, failed, error);
    }

    internal static string OfferAtNextStartup(string root, string file, string? protectedSession)
    {
        var full = RequireManagedFile(root, file);
        if (IsProtected(full, protectedSession))
            throw new InvalidOperationException("当前工作区正在使用，不能改动这份副本。请先使用“保留工作区并退出”。当前文档不会被关闭或覆盖。");
        if (IsReparse(full))
            throw new InvalidOperationException("只能管理当前恢复目录中的副本。原文件已保留。");
        var name = Path.GetFileName(full);
        if (!IsArchivedName(name))
        {
            if (IsSessionName(name) && !TryProbeLease(full))
                throw new InvalidOperationException("这份副本正在使用，不能移回。请先使用“保留工作区并退出”。当前文档不会被关闭或覆盖。");
            try
            {
                if (RecoveryStore.Load(full).Documents.Count == 0)
                    throw new InvalidOperationException("这份副本没有可恢复的文档。当前文档保持打开。");
            }
            catch (InvalidOperationException) { throw; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or InvalidDataException or ArgumentException)
            {
                throw new InvalidDataException("这份备份无法读取，已保留原文件。");
            }
            throw new InvalidOperationException("这份副本下次启动时已经可以选择，无需移回。当前文档保持打开。");
        }
        RecoverySnapshot snapshot;
        try { snapshot = RecoveryStore.Load(full); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or InvalidDataException or ArgumentException)
        {
            throw new InvalidDataException("这份备份无法读取，已保留原文件。");
        }
        if (snapshot.Documents.Count == 0)
            throw new InvalidOperationException("这份备份没有可恢复的文档，已保留原文件。");
        var rootFull = NormalizeDirectory(root);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var destination = Path.Combine(rootFull, Guid.NewGuid().ToString("N") + ".session");
            if (IsProtected(destination, protectedSession) || File.Exists(destination)) continue;
            try
            {
                File.Move(full, destination, false);
                return destination;
            }
            catch (IOException) when (File.Exists(full) && attempt < 4) { continue; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!File.Exists(full)) throw new IOException("暂时无法确认这份备份是否已移回。请重新打开恢复备份管理。");
                throw new IOException("暂时无法移回这份备份，原文件已保留。");
            }
        }
        throw new IOException("暂时无法移回这份备份，原文件已保留。");
    }

    private static RecoveryBackupItem? Inspect(string file, string? protectedSession, out bool unreadable)
    {
        unreadable = false;
        var archived = IsArchivedName(Path.GetFileName(file));
        var inUse = IsProtected(file, protectedSession);
        if (!archived && !TryProbeLease(file)) inUse = true;
        try
        {
            var snapshot = RecoveryStore.Load(file);
            if (!archived && !inUse && snapshot.Documents.Count == 0) return null;
            var names = snapshot.Documents.Select(document => document.Name).Where(name => !string.IsNullOrWhiteSpace(name)).ToList();
            var kind = inUse ? RecoveryBackupKind.InUse : archived ? RecoveryBackupKind.Archived : RecoveryBackupKind.Unused;
            var deletable = !inUse;
            return new RecoveryBackupItem(file, kind, snapshot.UpdatedUtc, snapshot.Documents.Count, names, snapshot.NormalExit, archived,
                deletable, archived && deletable && snapshot.Documents.Count > 0,
                Describe(snapshot.UpdatedUtc, snapshot.Documents.Count, names, snapshot.NormalExit, archived, inUse, false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or InvalidDataException or ArgumentException)
        {
            unreadable = true;
            var updated = new DateTimeOffset(File.GetLastWriteTimeUtc(file));
            var kind = inUse ? RecoveryBackupKind.InUse : RecoveryBackupKind.Unreadable;
            return new RecoveryBackupItem(file, kind, updated, 0, Array.Empty<string>(), null, archived, !inUse, false,
                Describe(updated, 0, Array.Empty<string>(), null, archived, inUse, true));
        }
    }

    private static string Describe(DateTimeOffset updated, int count, IReadOnlyList<string> names, bool? normalExit, bool archived, bool inUse, bool unreadable)
    {
        if (unreadable && count == 0 && !inUse && !archived)
            return $"{Format(updated)} · 无法读取 · 原文件已保留";
        var parts = new List<string> { Format(updated), $"{count} 份文档" };
        var label = JoinNames(names);
        if (label.Length > 0) parts.Add(label);
        if (normalExit == true) parts.Add("正常退出");
        else if (normalExit == false) parts.Add("中断前副本");
        if (archived) parts.Add("已恢复");
        if (inUse) parts.Add("使用中");
        if (unreadable) parts.Add("无法读取");
        return string.Join(" · ", parts);
    }

    private static string JoinNames(IReadOnlyList<string> names)
    {
        var clean = new List<string>();
        foreach (var name in names)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            var text = new string(name.Where(ch => !char.IsControl(ch)).ToArray()).Trim();
            if (text.Length == 0) continue;
            if (text.Length > 40) text = text[..40] + "…";
            clean.Add(text);
            if (clean.Count == 6) break;
        }
        if (clean.Count == 0) return "";
        var joined = string.Join("、", clean);
        return names.Count > clean.Count ? joined + " 等" : joined;
    }

    private static string Format(DateTimeOffset updated) => updated.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

    private static bool TryRoot(string root, out string rootFull)
    {
        rootFull = "";
        if (string.IsNullOrWhiteSpace(root)) return false;
        rootFull = NormalizeDirectory(root);
        return true;
    }

    private static string RequireManagedFile(string root, string file)
    {
        if (!TryRoot(root, out var rootFull)) throw new InvalidOperationException("只能管理当前恢复目录中的副本。");
        var full = Path.GetFullPath(file);
        var parent = Path.GetDirectoryName(full);
        if (parent == null || !string.Equals(NormalizeDirectory(parent), rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("只能管理当前恢复目录中的副本。");
        var name = Path.GetFileName(full);
        if (!IsSessionName(name) && !IsArchivedName(name))
            throw new InvalidOperationException("只能管理恢复副本。");
        if (Directory.Exists(full) || !File.Exists(full))
            throw new InvalidOperationException("这份副本已经不在恢复目录中。");
        return full;
    }

    private static bool IsProtected(string file, string? protectedSession)
    {
        if (string.IsNullOrWhiteSpace(protectedSession)) return false;
        return string.Equals(Path.GetFullPath(file), Path.GetFullPath(protectedSession), StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsArchivedName(string name)
    {
        var index = name.IndexOf(ArchiveMarker, StringComparison.OrdinalIgnoreCase);
        return index > 0 && index + ArchiveMarker.Length < name.Length;
    }

    private static bool IsSessionName(string name) =>
        name.EndsWith(".session", StringComparison.OrdinalIgnoreCase) && !IsArchivedName(name);

    private static bool TryProbeLease(string sessionFile)
    {
        try { using var lease = OpenLease(sessionFile); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static FileStream OpenLeaseOrThrow(string sessionFile)
    {
        try { return OpenLease(sessionFile); }
        catch (IOException) { throw new InvalidOperationException("这份恢复副本正在使用，不能删除。原文件已保留。"); }
        catch (UnauthorizedAccessException) { throw new IOException("这份恢复副本未能删除，原文件已保留。请检查本机权限。"); }
    }

    private static FileStream OpenLease(string sessionFile)
    {
        var lockPath = Path.ChangeExtension(sessionFile, "lock");
        if (File.Exists(lockPath) && IsReparse(lockPath)) throw new IOException("恢复副本正在使用。");
        return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private static bool IsReparse(string file)
    {
        try { return (File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    private static string NormalizeDirectory(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
