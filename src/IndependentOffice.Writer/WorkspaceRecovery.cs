using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace IndependentOffice.Writer;

internal sealed record RecoveryDocument(string Name, string? Source, int Group, PageLayout Page, List<DocumentBlock> Blocks)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SectionChrome? Chrome { get; init; }
}
internal sealed record RecoverySnapshot(int Version, DateTimeOffset UpdatedUtc, bool NormalExit, List<string> Groups, List<RecoveryDocument> Documents, int Active);
internal static class RecoveryStore
{
    internal static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IndependentOffice","recovery");
    private static readonly byte[] Entropy=Encoding.UTF8.GetBytes("IndependentOffice.Recovery.v1");
    internal static void Save(string file,RecoverySnapshot snapshot)
    {
        Validate(snapshot);
        var plain=JsonSerializer.SerializeToUtf8Bytes(snapshot);
        if(plain.Length>32*1024*1024) throw new InvalidDataException("工作区恢复副本超过 32 MiB，请先保存部分大文档。");
        var bytes=ProtectedData.Protect(plain,Entropy,DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try { File.WriteAllBytes(temporary,bytes); File.Move(temporary,file,true); }
        finally { if(File.Exists(temporary)) File.Delete(temporary); }
    }
    internal static RecoverySnapshot Load(string file)
    {
        if(new FileInfo(file).Length>34*1024*1024) throw new InvalidDataException("恢复副本过大。");
        var plain=ProtectedData.Unprotect(File.ReadAllBytes(file),Entropy,DataProtectionScope.CurrentUser);
        if(plain.Length>32*1024*1024) throw new InvalidDataException("恢复副本过大。");
        var snapshot=JsonSerializer.Deserialize<RecoverySnapshot>(plain) ?? throw new InvalidDataException("恢复副本为空。");
        Validate(snapshot); return snapshot;
    }
    private static void Validate(RecoverySnapshot snapshot)
    {
        if(snapshot.Version!=1 || snapshot.Groups==null || snapshot.Groups.Count is <1 or >100 || snapshot.Documents==null || snapshot.Documents.Count>32 ||
            snapshot.Groups.Any(g=>string.IsNullOrWhiteSpace(g) || g.Length>24 || g.Any(char.IsControl)) ||
            snapshot.Groups.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=snapshot.Groups.Count ||
            snapshot.Documents.Count>0 && (snapshot.Active<0 || snapshot.Active>=snapshot.Documents.Count)) throw new InvalidDataException("恢复工作区结构无效。");
        foreach(var document in snapshot.Documents)
        {
            if(document==null || string.IsNullOrWhiteSpace(document.Name) || document.Name.Length>300 || document.Group<0 || document.Group>=snapshot.Groups.Count || document.Blocks==null)
                throw new InvalidDataException("恢复文档结构无效。");
            PageLayout.Validate(document.Page);
        }
    }
    // A separate OS lease prevents another app process from recovering a live workspace.
    internal static List<(string File,RecoverySnapshot Snapshot)> ListAvailable(string root,out int skipped)
    {
        skipped=0; var result=new List<(string,RecoverySnapshot)>();
        try { RecoveryBackups.CleanupUnused(root,null); }
        catch { /* Leftover cleanup must not block the startup list. */ }
        if(!Directory.Exists(root)) return result;
        foreach(var file in Directory.EnumerateFiles(root,"*.session").Where(file=>!RecoveryBackups.IsArchivedName(Path.GetFileName(file))).OrderByDescending(File.GetLastWriteTimeUtc).Take(100))
        {
            var lockPath=Path.ChangeExtension(file,"lock");
            FileStream? lease=null;
            try {
                if(RecoveryBackups.IsUnsafeToOpen(lockPath)) continue;
                lease=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
                var snapshot=Load(file);
                if(snapshot.Documents.Count>0) result.Add((file,snapshot));
                else RecoveryBackups.TryDeleteEmptySession(file);
            }
            catch(IOException) { /* Busy sessions are never offered. */ }
            catch(Exception ex) when(ex is UnauthorizedAccessException or CryptographicException or JsonException or InvalidDataException or ArgumentException) { skipped++; }
            finally {
                if(lease!=null) {
                    try { lease.Dispose(); } catch { /* The offer decision already stands. */ }
                    try { RecoveryBackups.TryDeleteReleasedLock(lockPath,out _); } catch { /* The next sweep retries a lock that is still there. */ }
                }
            }
        }
        try { RecoveryBackups.SweepReleasedLocks(root); }
        catch { /* Released locks that remain are retried the next time the directory is opened. */ }
        return result.OrderByDescending(s=>s.Item2.UpdatedUtc).ToList();
    }
}

internal sealed class WorkspaceRecovery : IDisposable
{
    private readonly DocumentWorkspace workspace;
    private readonly FileStream lease;
    private readonly DispatcherTimer timer=new() {Interval=TimeSpan.FromSeconds(10)};
    private readonly object gate=new();
    private Task pending=Task.CompletedTask;
    private bool disposed;
    internal string FileName {get;}
    internal bool Suspended {get;private set;}
    internal WorkspaceRecovery(DocumentWorkspace workspace,string root)
    {
        this.workspace=workspace; Directory.CreateDirectory(root);
        FileName=Path.Combine(root,Guid.NewGuid().ToString("N")+".session");
        lease=new FileStream(Path.ChangeExtension(FileName,"lock"),FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None);
        timer.Tick+=async(_,_)=> {
            var write=Task.CompletedTask;
            lock(gate) {
                if(disposed || Suspended || !pending.IsCompleted || workspace.Documents.Count==0) return;
                var snapshot=Capture(false); write=pending=Task.Run(()=>RecoveryStore.Save(FileName,snapshot));
            }
            try {
                await write;
                if(!disposed) Status("恢复副本已更新 · "+DateTime.Now.ToString("HH:mm:ss"));
            }
            catch(Exception ex) { if(!disposed) Status("恢复副本未更新："+SafeError(ex)); }
        };
        timer.Start();
    }
    internal RecoverySnapshot Capture(bool normalExit,MainWindow? exclude=null)
    {
        var documents=workspace.Documents.Where(d=>d.Window!=exclude && (d.Window.WorkspaceFile!=null || d.Window.WorkspaceDirty)).ToArray();
        var active=Array.FindIndex(documents,d=>d.Window.IsActive);
        return new(1,DateTimeOffset.UtcNow,normalExit,workspace.Groups.Select(g=>g.Name).ToList(),documents.Select(d=> {
            var model=DocumentBridge.FromFlow(d.Window.Editor.Document);
            return new RecoveryDocument(d.Window.DocumentName.Text,d.Window.WorkspaceFile,workspace.Groups.ToList().IndexOf(d.Group),model.Page,model.Blocks) { Chrome = model.Chrome };
        }).ToList(),Math.Max(0,active));
    }
    internal void Flush(RecoverySnapshot snapshot)
    {
        try { pending.GetAwaiter().GetResult(); } catch { /* A final write retries the latest content. */ }
        RecoveryStore.Save(FileName,snapshot); Status("恢复副本已保存在本机");
    }
    internal bool PrepareClose(MainWindow window)
    {
        if(Suspended) return true;
        // A dirty window at this point explicitly chose Don't Save. Never resurrect it.
        var snapshot=workspace.Documents.Count==1 && !window.WorkspaceDirty ? Capture(true) : Capture(workspace.Documents.Count==1,window);
        try { Flush(snapshot); return true; }
        catch(Exception ex) { Status("恢复副本未更新："+SafeError(ex)); return false; }
    }
    internal void SuspendAndSave()
    {
        Flush(Capture(true)); Suspended=true; timer.Stop();
    }
    private void Status(string text) { foreach(var item in workspace.Documents) {item.Window.WorkspaceStatus.Text=text; item.Window.RecoveryStatus.Text=text;} }
    internal static string SafeError(Exception ex) => ex is InvalidDataException ? ex.Message : "请检查本机存储空间或权限。";
    public void Dispose()
    {
        lock(gate) { if(disposed)return; disposed=true; timer.Stop(); }
        try { pending.GetAwaiter().GetResult(); } catch { /* Release the lease even when the last checkpoint failed. */ }
        var root=Path.GetDirectoryName(FileName);
        try { lease.Dispose(); } catch { /* Still try to remove a lock the handle no longer needs. */ }
        try { RecoveryBackups.ReleaseOwnLease(FileName); } catch { /* One leftover file must not tear down the process. */ }
        try { if(!string.IsNullOrWhiteSpace(root)) RecoveryBackups.CleanupUnused(root,null); } catch { /* A directory sweep must not tear down the process. */ }
    }
}
