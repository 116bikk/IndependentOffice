using System.IO;
using System.Text;
using System.Text.Json;
using IndependentOffice.Writer;

internal static class RecoveryChecks
{
    private static void Require(bool condition,string message) {if(!condition)throw new Exception(message);}
    private static string Capture(MainWindow window)=>JsonSerializer.Serialize(DocumentBridge.FromFlow(window.Editor.Document));
    internal static List<string> Run(string root,bool verify)
    {
        var file=Path.Combine(root,"rich.session"); var expectedFile=Path.Combine(root,"expected.json");
        if(verify)
        {
            var reloaded=RecoveryStore.Load(file); var workspace=new DocumentWorkspace(false); workspace.Restore(reloaded);
            Require(workspace.Groups.Select(g=>g.Name).SequenceEqual(new[]{"工作区 1","中文创作"}) && workspace.Documents.Count==2,"Fresh process lost groups/documents");
            Require(Capture(workspace.Documents[0].Window)==File.ReadAllText(expectedFile),"Fresh process rich recovery differs");
            Require(workspace.Documents.All(d=>d.Window.WorkspaceFile==null && d.Window.WorkspaceDirty),"Recovery did not force unsaved copy identity");
            var restored=Path.Combine(root,"recovered.docx"); workspace.Documents[0].Window.SaveDocument(restored);
            Require(JsonSerializer.Serialize(DocxStore.Load(restored))==File.ReadAllText(expectedFile),"Recovered DOCX changed rich content");
            return new(){"PASS: fresh process restores groups, rich models and copy identity; recovered DOCX preserves Chinese/formatting/image/table/formula/paper"};
        }
        var results=new List<string>();
        var manager=new DocumentWorkspace(false); var a=manager.NewDocument(); var group=manager.CreateGroup(); manager.RenameGroup(group,"中文创作",out _);
        var b=manager.NewDocument(group);
        a.LoadDocument(Path.GetFullPath(Path.Combine(root,"../../ui/refresh-2026-10/界面体验.docx")));
        a.Editor.ApplyTemplate(); a.InsertPicture(Path.GetFullPath(Path.Combine(root,"../pictures/sample.png")));
        a.InsertAssistantText("恢复检查中文：未保存段落。🙂"); b.InsertAssistantText("另一份未命名草稿");
        manager.EnableRecovery(Path.Combine(root,"live")); var recovery=manager.Recovery!;
        var snapshot=recovery.Capture(false) with {Active=1}; recovery.Flush(snapshot);
        RecoveryStore.Save(file,snapshot); File.WriteAllText(expectedFile,Capture(a));
        Require(!Encoding.UTF8.GetString(File.ReadAllBytes(file)).Contains("恢复检查中文") && RecoveryStore.Load(file).Active==1,"Snapshot plaintext or active index lost");
        Require(!RecoveryStore.ListAvailable(Path.Combine(root,"live"),out _).Any(s=>s.File==recovery.FileName),"Active workspace was offered for restore");
        var releasedLock=Path.ChangeExtension(recovery.FileName,"lock");
        recovery.Dispose();
        Require(File.Exists(recovery.FileName) && !File.Exists(releasedLock),"Dispose removed a documented session or left its released lock");
        Require(RecoveryStore.ListAvailable(Path.Combine(root,"live"),out _).Any(s=>s.File==recovery.FileName),"Released lease not recoverable");
        results.Add("PASS: encrypted atomic recovery retains active document and excludes live process lease until released");
        var bytes=File.ReadAllBytes(file); var invalid=snapshot with {Documents=new(){snapshot.Documents[0] with {Group=55}}};
        var rejected=false; try {RecoveryStore.Save(file,invalid);}catch(InvalidDataException){rejected=true;}
        Require(rejected && File.ReadAllBytes(file).SequenceEqual(bytes),"Invalid snapshot replaced prior checkpoint");
        File.WriteAllText(Path.Combine(root,"broken.session"),"corrupt recovery");
        var available=RecoveryStore.ListAvailable(root,out var skipped); Require(available.Count==1 && skipped==1,"Broken recovery did not isolate failure");
        results.Add("PASS: invalid checkpoint preserves prior bytes and corrupt encrypted recovery is isolated from valid workspace");
        var source=a.WorkspaceFile!; var sourceBytes=File.ReadAllBytes(source);
        var restoredManager=new DocumentWorkspace(false); restoredManager.Restore(snapshot);
        var restoredWindow=restoredManager.Documents[0].Window;
        restoredWindow.Editor.ApplyTemplate();
        Require(Capture(restoredWindow)==Capture(a) && restoredWindow.WorkspaceFile==null && restoredWindow.WorkspaceDirty,"Restored copy mismatch");
        restoredWindow.InsertAssistantText("新编辑"); Require(restoredWindow.Editor.Undo() && Capture(restoredWindow)==Capture(a),"Fresh restored undo failed");
        Require(File.ReadAllBytes(source).SequenceEqual(sourceBytes),"Restore changed source file");
        results.Add("PASS: rich recovery leaves source bytes intact, starts fresh undo and preserves exact model");
        var missing=snapshot with {Documents=snapshot.Documents.Select(d=>d with {Source=Path.Combine(root,"missing.docx")}).ToList()};
        new DocumentWorkspace(false).Restore(missing);
        results.Add("PASS: deleted/moved source is not required to restore encrypted document copy");
        var closeManager=new DocumentWorkspace(false); var clean=closeManager.NewDocument(); clean.SaveDocument(Path.Combine(root,"saved.docx"));
        closeManager.EnableRecovery(Path.Combine(root,"closing"));
        Require(closeManager.Recovery!.PrepareClose(clean) && RecoveryStore.Load(closeManager.Recovery.FileName).Documents.Count==1,"Clean last document not retained");
        clean.InsertAssistantText("明确放弃的编辑");
        Require(closeManager.Recovery.PrepareClose(clean) && RecoveryStore.Load(closeManager.Recovery.FileName).Documents.Count==0,"Don't Save draft resurrected");
        var discardedSession=closeManager.Recovery.FileName; var discardedLock=Path.ChangeExtension(discardedSession,"lock");
        Require(File.Exists(discardedSession) && File.Exists(discardedLock),"Don't Save did not leave a session to clean");
        closeManager.Recovery.Dispose();
        Require(!File.Exists(discardedSession) && !File.Exists(discardedLock),"Empty discarded session or its released lock remained");
        results.Add("PASS: ordinary clean close retains workspace; explicit Don't Save removes abandoned final draft");
        var sleepManager=new DocumentWorkspace(false); var sleep=sleepManager.NewDocument(); sleep.InsertAssistantText("保留退出");
        sleepManager.EnableRecovery(Path.Combine(root,"hibernate")); sleepManager.Recovery!.SuspendAndSave();
        Require(sleepManager.Recovery.Suspended && RecoveryStore.Load(sleepManager.Recovery.FileName).NormalExit,"Hibernate checkpoint failed");
        var sleepFile=sleepManager.Recovery.FileName; var sleepLock=Path.ChangeExtension(sleepFile,"lock");
        sleep.Close();
        Require(sleepManager.Documents.Count==0 && File.Exists(sleepFile) && !File.Exists(sleepLock) && RecoveryStore.ListAvailable(Path.Combine(root,"hibernate"),out _).Any(s=>s.File==sleepFile),"Hibernate lost draft or left its released lock");
        results.Add("PASS: keep-workspace exit checkpoints unsaved edits, bypasses discard prompt and releases session lease");
        var crashRoot=Path.Combine(root,"crash-run-"+Guid.NewGuid().ToString("N")); Directory.CreateDirectory(crashRoot);
        var start=new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) {UseShellExecute=false,CreateNoWindow=true};
        if(string.Equals(Path.GetFileNameWithoutExtension(Environment.ProcessPath),"dotnet",StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(typeof(RecoveryChecks).Assembly.Location);
        start.ArgumentList.Add("recovery-crash-host"); start.ArgumentList.Add(Path.GetFullPath(crashRoot));
        using(var child=System.Diagnostics.Process.Start(start)!)
        {
            try {
                var ready=Path.Combine(crashRoot,"crash-ready.txt"); var deadline=DateTime.UtcNow.AddSeconds(15);
                while(!File.Exists(ready) && DateTime.UtcNow<deadline && !child.HasExited) Thread.Sleep(50);
                Require(File.Exists(ready),"Crash fixture did not reach checkpoint");
                var crashedSession=File.ReadAllText(ready).Trim(); var crashedLock=Path.ChangeExtension(crashedSession,"lock");
                Require(RecoveryStore.ListAvailable(Path.Combine(crashRoot,"crash"),out _).Count==0,"Live child was recoverable");
                child.Kill(); Require(child.WaitForExit(5000),"Crash child did not terminate");
                Require(File.Exists(crashedSession) && File.Exists(crashedLock),"Forced kill removed the session or its lock before startup");
                var interrupted=RecoveryStore.ListAvailable(Path.Combine(crashRoot,"crash"),out _).Single();
                Require(SameFile(interrupted.File,crashedSession) && File.Exists(crashedSession) && !File.Exists(crashedLock),"Startup cleanup removed the interrupted draft or left the released lock");
                var recovered=new DocumentWorkspace(false); recovered.Restore(interrupted.Snapshot);
                Require(Capture(recovered.Documents.Single().Window).Contains("强制中断后的中文草稿",StringComparison.Ordinal) ||
                    DocumentBridge.Text(recovered.Documents.Single().Window.Editor.Document.ContentStart,recovered.Documents.Single().Window.Editor.Document.ContentEnd).Contains("强制中断后的中文草稿"),"Forced kill recovery lost content");
            }
            finally {if(!child.HasExited){child.Kill();child.WaitForExit();}}
        }
        results.Add("PASS: forcibly terminated isolated child releases OS lease and its encrypted Chinese draft restores without source file");
        results.AddRange(ManageBackups(root, snapshot));
        results.AddRange(CleanupLeftovers(root, snapshot));
        return results;
    }
    private static bool SameFile(string left, string right) =>
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
    private static List<string> ManageBackups(string root, RecoverySnapshot snapshot)
    {
        var results = new List<string>();
        Require(snapshot.Documents.Count >= 1, "Recovery sample has no documents");
        Require(RecoveryStore.DefaultRoot.EndsWith(Path.Combine("IndependentOffice", "recovery"), StringComparison.OrdinalIgnoreCase), "DefaultRoot changed");
        var manageRoot = Path.Combine(root, "backup-admin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(manageRoot);
        Require(!SameFile(manageRoot, RecoveryStore.DefaultRoot), "Backup admin used the real recovery folder");
        var normal = snapshot with { NormalExit = true, Documents = snapshot.Documents.Select(document => document with { Name = "季度计划.docx" }).ToList() };
        var interrupted = snapshot with { NormalExit = false, Active = 0, Documents = new() { snapshot.Documents[0] with { Name = "中断草稿" } } };
        var normalFile = Path.Combine(manageRoot, Guid.NewGuid().ToString("N") + ".session");
        var interruptedFile = Path.Combine(manageRoot, Guid.NewGuid().ToString("N") + ".session");
        var otherFile = Path.Combine(manageRoot, Guid.NewGuid().ToString("N") + ".session");
        RecoveryStore.Save(normalFile, normal);
        RecoveryStore.Save(interruptedFile, interrupted);
        RecoveryStore.Save(otherFile, interrupted with { Documents = new() { interrupted.Documents[0] with { Name = "另一份草稿" } } });
        DocumentWorkspace? liveManager = null;
        try
        {
            liveManager = new DocumentWorkspace(false);
            var liveWindow = liveManager.NewDocument();
            liveWindow.InsertAssistantText("使用中的中文草稿");
            var liveText = Capture(liveWindow);
            liveManager.EnableRecovery(manageRoot);
            var recovery = liveManager.Recovery ?? throw new Exception("Live recovery lease was not kept");
            var liveFile = recovery.FileName;
            Require(File.Exists(liveFile) && !SameFile(liveFile, normalFile), "Live session was not created beside the fixtures");
            var archived = RecoveryBackups.ArchiveRestored(normalFile);
            var archivedOther = RecoveryBackups.ArchiveRestored(otherFile);
            Require(!File.Exists(normalFile) && archived.Contains(".session.restored-", StringComparison.Ordinal), "Archive rename did not match the startup backup name");
            RecoveryBackupListing listed;
            try { listed = RecoveryBackups.List(manageRoot, liveFile); }
            catch (Exception ex) { throw new Exception("Backup listing threw: " + ex.Message, ex); }
            var archivedItem = listed.Items.Single(item => SameFile(item.File, archived));
            Require(archivedItem.ArchivedFile && archivedItem.Kind == RecoveryBackupKind.Archived && archivedItem.NormalExit == true, "Archived backup missing from manager");
            Require(archivedItem.DocumentCount == normal.Documents.Count && archivedItem.DocumentNames.All(name => name == "季度计划.docx"), "Archive listing lost document names");
            Require(archivedItem.DisplayText.Contains("已恢复", StringComparison.Ordinal) && archivedItem.DisplayText.Contains("正常退出", StringComparison.Ordinal)
                && archivedItem.DisplayText.Contains("季度计划.docx", StringComparison.Ordinal), "Archive listing omitted status or names");
            Require(!archivedItem.DisplayText.Contains("恢复检查中文", StringComparison.Ordinal) && !archivedItem.DisplayText.Contains("界面体验", StringComparison.Ordinal), "Archive listing exposed document body or source");
            var startup = RecoveryStore.ListAvailable(manageRoot, out _);
            Require(!startup.Any(item => SameFile(item.File, archived) || SameFile(item.File, archivedOther)), "Archived backup appeared in startup recovery");
            Require(startup.Any(item => SameFile(item.File, interruptedFile)), "Unused session disappeared from startup recovery");
            var interruptedItem = listed.Items.Single(item => SameFile(item.File, interruptedFile));
            Require(interruptedItem.Kind == RecoveryBackupKind.Unused && interruptedItem.NormalExit == false && interruptedItem.DisplayText.Contains("中断前副本", StringComparison.Ordinal)
                && !interruptedItem.DisplayText.Contains("已恢复", StringComparison.Ordinal) && interruptedItem.DocumentNames.Contains("中断草稿"), "Unused session was not listed as an interrupted copy");
            var liveItem = listed.Items.Single(item => SameFile(item.File, liveFile));
            Require(liveItem.Kind == RecoveryBackupKind.InUse && !liveItem.Deletable && !liveItem.CanOffer && liveItem.DisplayText.Contains("使用中", StringComparison.Ordinal), "Live session was not marked in use");
            Require(!liveItem.DisplayText.Contains("使用中的中文草稿", StringComparison.Ordinal) && !startup.Any(item => SameFile(item.File, liveFile)), "Live session exposed its body or was offered for restore");
            results.Add("PASS: restored archive is listed for backup management and stays out of startup recovery");
            RecoveryBackups.Delete(manageRoot, archived, liveFile);
            Require(!File.Exists(archived) && File.Exists(archivedOther) && File.Exists(interruptedFile) && File.Exists(liveFile) && SameFile(recovery.FileName, liveFile), "Deleting one archive removed another session");
            results.Add("PASS: deleting a selected archive leaves other sessions and archives in place");
            var corruptArchive = Path.Combine(manageRoot, Guid.NewGuid().ToString("N") + ".session.restored-" + Guid.NewGuid().ToString("N"));
            var corruptSession = Path.Combine(manageRoot, "broken-admin.session");
            File.WriteAllText(corruptArchive, "corrupt archive");
            File.WriteAllText(corruptSession, "corrupt session");
            RecoveryBackupListing isolated;
            try { isolated = RecoveryBackups.List(manageRoot, liveFile); }
            catch (Exception ex) { throw new Exception("Corrupt backup listing threw: " + ex.Message, ex); }
            var corruptItem = isolated.Items.Single(item => SameFile(item.File, corruptArchive));
            Require(isolated.Skipped >= 2 && corruptItem.Kind == RecoveryBackupKind.Unreadable && corruptItem.ArchivedFile
                && corruptItem.DisplayText.Contains("无法读取", StringComparison.Ordinal), "Corrupt archive was not isolated");
            Require(!RecoveryStore.ListAvailable(manageRoot, out var startupSkipped).Any(item => SameFile(item.File, corruptArchive)) && startupSkipped >= 1, "Corrupt archive entered startup recovery");
            results.Add("PASS: corrupt restored backups are isolated and listing does not throw");
            var parked = Path.Combine(manageRoot, Guid.NewGuid().ToString("N") + ".session");
            RecoveryStore.Save(parked, interrupted);
            var parkedArchive = RecoveryBackups.ArchiveRestored(parked);
            var offered = RecoveryBackups.OfferAtNextStartup(manageRoot, parkedArchive, liveFile);
            Require(!File.Exists(parkedArchive) && File.Exists(offered) && offered.EndsWith(".session", StringComparison.OrdinalIgnoreCase), "Archive was not moved back to a session");
            Require(!SameFile(offered, liveFile) && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetDirectoryName(offered)!)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(manageRoot)), StringComparison.OrdinalIgnoreCase), "Offered session replaced the live file or left the recovery root");
            Require(RecoveryStore.ListAvailable(manageRoot, out _).Any(item => SameFile(item.File, offered)), "Moved archive was not offered at next startup");
            Require(!RecoveryStore.ListAvailable(manageRoot, out _).Any(item => SameFile(item.File, parkedArchive)), "Moved archive was still hidden as a restored backup");
            Require(Capture(liveWindow) == liveText && liveManager!.Documents.Count == 1 && File.Exists(liveFile), "Next-startup offer changed the open workspace or live session");
            var offerLiveRejected = false;
            try { RecoveryBackups.OfferAtNextStartup(manageRoot, liveFile, liveFile); }
            catch (InvalidOperationException ex) { offerLiveRejected = ex.Message.Contains("保留工作区并退出", StringComparison.Ordinal); }
            Require(offerLiveRejected && File.Exists(liveFile) && SameFile(recovery.FileName, liveFile), "Live session was renamed for next startup");
            var offerExistingRejected = false;
            try { RecoveryBackups.OfferAtNextStartup(manageRoot, interruptedFile, liveFile); }
            catch (InvalidOperationException ex) { offerExistingRejected = ex.Message.Contains("已经可以选择", StringComparison.Ordinal); }
            Require(offerExistingRejected && File.Exists(interruptedFile), "Unused session was renamed");
            var offerCorruptRejected = false;
            try { RecoveryBackups.OfferAtNextStartup(manageRoot, corruptArchive, liveFile); }
            catch (InvalidDataException ex) { offerCorruptRejected = ex.Message.Contains("已保留", StringComparison.Ordinal); }
            Require(offerCorruptRejected && File.Exists(corruptArchive), "Unreadable archive was not kept");
            results.Add("PASS: an archived backup can be offered at next startup without changing the open workspace");
            File.SetAttributes(archivedOther, File.GetAttributes(archivedOther) | FileAttributes.ReadOnly);
            try
            {
                var blocked = RecoveryBackups.CleanupArchived(manageRoot, liveFile);
                Require(blocked.Failed >= 1 && blocked.Deleted >= 1 && (blocked.Error ?? "").Contains("已保留", StringComparison.Ordinal), "Read-only archive was removed or the error was not localized");
                Require(File.Exists(archivedOther) && !File.Exists(corruptArchive), "Cleanup did not keep the failed archive or remove the other restored backup");
            }
            finally { if (File.Exists(archivedOther)) File.SetAttributes(archivedOther, FileAttributes.Normal); }
            var cleaned = RecoveryBackups.CleanupArchived(manageRoot, null);
            Require(cleaned.Failed == 0 && !File.Exists(archivedOther), "Cleanup left a restored archive behind");
            Require(File.Exists(interruptedFile) && File.Exists(offered) && File.Exists(corruptSession) && File.Exists(liveFile), "Cleanup removed an unused session, corrupt session, or live lease");
            Require(!RecoveryStore.ListAvailable(manageRoot, out _).Any(item => SameFile(item.File, liveFile)), "Cleanup made the live session recoverable");
            results.Add("PASS: cleanup removes restored archives, reports a failed delete without losing that file, and keeps unused sessions plus a live lease");
            var liveBytes = File.ReadAllBytes(liveFile);
            var deleteRejected = false;
            try { RecoveryBackups.Delete(manageRoot, liveFile, liveFile); }
            catch (InvalidOperationException ex) { deleteRejected = ex.Message.Contains("不能删除", StringComparison.Ordinal) && ex.Message.Contains("已保留", StringComparison.Ordinal); }
            var lockRejected = false;
            try { RecoveryBackups.Delete(manageRoot, liveFile, null); }
            catch (InvalidOperationException ex) { lockRejected = ex.Message.Contains("正在使用", StringComparison.Ordinal); }
            Require(deleteRejected && lockRejected && File.Exists(liveFile) && File.ReadAllBytes(liveFile).SequenceEqual(liveBytes) && SameFile(recovery.FileName, liveFile), "Live leased session was deleted or changed");
            results.Add("PASS: a live leased session cannot be deleted and the current session file is untouched");
        }
        finally { liveManager?.Recovery?.Dispose(); }
        return results;
    }
    private static void WriteReleasedLock(string path)
    {
        using (new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)) { }
    }
    private static List<string> CleanupLeftovers(string root, RecoverySnapshot snapshot)
    {
        var results = new List<string>();
        Require(snapshot.Documents.Count >= 1, "Cleanup sample has no documents");
        var cleanupRoot = Path.Combine(root, "lease-cleanup-" + Guid.NewGuid().ToString("N"));
        var outsideRoot = Path.Combine(root, "lease-outside-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(cleanupRoot);
        Directory.CreateDirectory(outsideRoot);
        Require(!SameFile(cleanupRoot, RecoveryStore.DefaultRoot) && !SameFile(outsideRoot, RecoveryStore.DefaultRoot), "Lease cleanup used the real recovery folder");
        var emptySnapshot = snapshot with { Documents = new(), Active = 0, NormalExit = true };
        var emptyFile = Path.Combine(cleanupRoot, Guid.NewGuid().ToString("N") + ".session");
        var keptInterrupted = Path.Combine(cleanupRoot, Guid.NewGuid().ToString("N") + ".session");
        var keptNormal = Path.Combine(cleanupRoot, Guid.NewGuid().ToString("N") + ".session");
        var orphan = Path.Combine(cleanupRoot, Guid.NewGuid().ToString("N") + ".lock");
        var corrupt = Path.Combine(cleanupRoot, "unreadable-lease.session");
        var sticky = Path.Combine(cleanupRoot, Guid.NewGuid().ToString("N") + ".session");
        var note = Path.Combine(cleanupRoot, "keep.txt");
        var outsideSession = Path.Combine(outsideRoot, Guid.NewGuid().ToString("N") + ".session");
        RecoveryStore.Save(emptyFile, emptySnapshot);
        WriteReleasedLock(Path.ChangeExtension(emptyFile, "lock"));
        RecoveryStore.Save(keptInterrupted, snapshot with { NormalExit = false });
        WriteReleasedLock(Path.ChangeExtension(keptInterrupted, "lock"));
        RecoveryStore.Save(keptNormal, snapshot with { NormalExit = true });
        WriteReleasedLock(Path.ChangeExtension(keptNormal, "lock"));
        WriteReleasedLock(orphan);
        File.WriteAllText(corrupt, "corrupt recovery");
        WriteReleasedLock(Path.ChangeExtension(corrupt, "lock"));
        RecoveryStore.Save(sticky, emptySnapshot);
        File.WriteAllText(note, "keep");
        RecoveryStore.Save(outsideSession, emptySnapshot);
        var outsideLock = Path.ChangeExtension(outsideSession, "lock");
        WriteReleasedLock(outsideLock);
        var archiveSource = Path.Combine(cleanupRoot, Guid.NewGuid().ToString("N") + ".session");
        RecoveryStore.Save(archiveSource, snapshot);
        var archived = RecoveryBackups.ArchiveRestored(archiveSource);
        var heldEmpty = Path.Combine(cleanupRoot, Guid.NewGuid().ToString("N") + ".session");
        RecoveryStore.Save(heldEmpty, emptySnapshot);
        var heldEmptyLock = Path.ChangeExtension(heldEmpty, "lock");
        DocumentWorkspace? liveManager = null;
        FileStream? heldOrphan = null;
        FileStream? heldEmptyStream = null;
        try
        {
            liveManager = new DocumentWorkspace(false);
            var liveWindow = liveManager.NewDocument();
            liveWindow.InsertAssistantText("仍在使用的中文草稿");
            liveManager.EnableRecovery(cleanupRoot);
            var liveFile = liveManager.Recovery?.FileName ?? throw new Exception("Live lease was not kept");
            var liveLock = Path.ChangeExtension(liveFile, "lock");
            Require(RecoveryStore.Load(liveFile).Documents.Count > 0 && File.Exists(liveLock), "In-use documented session was not written");
            heldEmptyStream = new FileStream(heldEmptyLock, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            var heldOrphanPath = Path.Combine(cleanupRoot, Guid.NewGuid().ToString("N") + ".lock");
            heldOrphan = new FileStream(heldOrphanPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            File.SetAttributes(sticky, File.GetAttributes(sticky) | FileAttributes.ReadOnly);
            RecoveryCleanupResult cleaned;
            try { cleaned = RecoveryBackups.CleanupUnused(cleanupRoot, null); }
            catch (Exception ex) { throw new Exception("Lease cleanup threw: " + ex.Message, ex); }
            Require(!File.Exists(emptyFile) && !File.Exists(Path.ChangeExtension(emptyFile, "lock")), "Empty unused session or its lock remained");
            Require(File.Exists(keptInterrupted) && !File.Exists(Path.ChangeExtension(keptInterrupted, "lock")), "Interrupted session was removed or its released lock remained");
            Require(File.Exists(keptNormal) && !File.Exists(Path.ChangeExtension(keptNormal, "lock")), "Normal-exit session was removed or its released lock remained");
            Require(!File.Exists(orphan), "Orphan released lock remained");
            Require(File.Exists(archived) && !File.Exists(archiveSource), "Cleanup removed a restored archive");
            Require(File.Exists(corrupt) && !File.Exists(Path.ChangeExtension(corrupt, "lock")), "Corrupt session was deleted or its released lock remained");
            Require(File.Exists(sticky) && cleaned.Failed >= 1 && (cleaned.Error ?? "").Contains("已保留", StringComparison.Ordinal), "Unremovable empty session was deleted or the failure was not reported");
            Require(File.Exists(note) && File.Exists(outsideSession) && File.Exists(outsideLock), "Cleanup removed a non-recovery file or a file outside the recovery root");
            Require(File.Exists(heldEmpty) && File.Exists(heldEmptyLock), "In-use empty session or its held lock was removed");
            Require(File.Exists(liveFile) && File.Exists(liveLock), "In-use documented session or its held lock was removed");
            Require(File.Exists(heldOrphanPath), "Held lock with no session was removed");
            var offered = RecoveryStore.ListAvailable(cleanupRoot, out var skipped);
            Require(offered.Any(item => SameFile(item.File, keptInterrupted) && item.Snapshot.NormalExit == false && item.Snapshot.Documents.Count > 0), "Interrupted session was not offered");
            Require(offered.Any(item => SameFile(item.File, keptNormal) && item.Snapshot.NormalExit && item.Snapshot.Documents.Count > 0), "Normal-exit session was not offered");
            Require(!offered.Any(item => SameFile(item.File, emptyFile) || SameFile(item.File, heldEmpty) || SameFile(item.File, liveFile) || SameFile(item.File, archived) || SameFile(item.File, corrupt) || SameFile(item.File, sticky) || SameFile(item.File, outsideSession)), "Startup offered an empty, in-use, archived, corrupt, or outside session");
            Require(skipped >= 1 && File.Exists(corrupt), "Corrupt session was not isolated");
            Require(File.Exists(heldEmpty) && File.Exists(heldEmptyLock) && File.Exists(liveFile) && File.Exists(liveLock) && File.Exists(heldOrphanPath), "Startup listing removed a held lease");
            results.Add("PASS: empty unused sessions and released locks are removed; held leases, documented sessions, archives, and corrupt sessions stay");
            heldEmptyStream.Dispose();
            heldEmptyStream = null;
            heldOrphan.Dispose();
            heldOrphan = null;
            var released = RecoveryBackups.CleanupUnused(cleanupRoot, null);
            Require(released.Failed >= 1 && !File.Exists(heldEmpty) && !File.Exists(heldEmptyLock) && !File.Exists(heldOrphanPath), "Released empty session or orphan lock remained");
            Require(File.Exists(liveFile) && File.Exists(liveLock), "Cleaning a released empty session removed the live workspace");
            liveManager.Recovery!.Dispose();
            Require(File.Exists(liveFile) && !File.Exists(liveLock), "Dispose removed a session that still has documents or left its lock");
            var after = RecoveryStore.ListAvailable(cleanupRoot, out _);
            Require(after.Any(item => SameFile(item.File, liveFile)) && after.Any(item => SameFile(item.File, keptInterrupted)) && after.Any(item => SameFile(item.File, keptNormal)), "Startup list lost a session that still has documents");
            Require(!after.Any(item => SameFile(item.File, heldEmpty)) && File.Exists(archived) && File.Exists(corrupt) && File.Exists(sticky) && File.Exists(outsideSession) && File.Exists(outsideLock), "Later cleanup removed a kept file");
            File.SetAttributes(sticky, FileAttributes.Normal);
            var retried = RecoveryBackups.CleanupUnused(cleanupRoot, null);
            Require(!File.Exists(sticky) && retried.Failed == 0 && File.Exists(keptInterrupted) && File.Exists(keptNormal) && File.Exists(liveFile) && File.Exists(archived) && File.Exists(corrupt) && File.Exists(outsideSession), "Retry removed a kept file or left the empty session");
            results.Add("PASS: releasing a lease removes its lock and an empty session, and keeps a session that still has documents");
        }
        finally
        {
            try { heldEmptyStream?.Dispose(); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
            try { heldOrphan?.Dispose(); } catch (Exception ex) when (ex is IOException or ObjectDisposedException) { }
            try { if (File.Exists(sticky)) File.SetAttributes(sticky, FileAttributes.Normal); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            try { liveManager?.Recovery?.Dispose(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return results;
    }
    internal static void CrashHost(string root)
    {
        var manager=new DocumentWorkspace(false); var window=manager.NewDocument(); window.InsertAssistantText("强制中断后的中文草稿");
        manager.EnableRecovery(Path.Combine(root,"crash"));
        File.WriteAllText(Path.Combine(root,"crash-ready.txt"),manager.Recovery!.FileName);
        Thread.Sleep(Timeout.Infinite);
    }
}
