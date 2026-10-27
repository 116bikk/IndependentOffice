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
        recovery.Dispose(); Require(RecoveryStore.ListAvailable(Path.Combine(root,"live"),out _).Any(s=>s.File==recovery.FileName),"Released lease not recoverable");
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
        closeManager.Recovery.Dispose();
        results.Add("PASS: ordinary clean close retains workspace; explicit Don't Save removes abandoned final draft");
        var sleepManager=new DocumentWorkspace(false); var sleep=sleepManager.NewDocument(); sleep.InsertAssistantText("保留退出");
        sleepManager.EnableRecovery(Path.Combine(root,"hibernate")); sleepManager.Recovery!.SuspendAndSave();
        Require(sleepManager.Recovery.Suspended && RecoveryStore.Load(sleepManager.Recovery.FileName).NormalExit,"Hibernate checkpoint failed");
        sleep.Close(); Require(sleepManager.Documents.Count==0 && RecoveryStore.ListAvailable(Path.Combine(root,"hibernate"),out _).Any(s=>s.File==sleepManager.Recovery.FileName),"Hibernate lost draft or lease");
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
                Require(RecoveryStore.ListAvailable(Path.Combine(crashRoot,"crash"),out _).Count==0,"Live child was recoverable");
                child.Kill(); Require(child.WaitForExit(5000),"Crash child did not terminate");
                var interrupted=RecoveryStore.ListAvailable(Path.Combine(crashRoot,"crash"),out _).Single();
                var recovered=new DocumentWorkspace(false); recovered.Restore(interrupted.Snapshot);
                Require(Capture(recovered.Documents.Single().Window).Contains("强制中断后的中文草稿",StringComparison.Ordinal) ||
                    DocumentBridge.Text(recovered.Documents.Single().Window.Editor.Document.ContentStart,recovered.Documents.Single().Window.Editor.Document.ContentEnd).Contains("强制中断后的中文草稿"),"Forced kill recovery lost content");
            }
            finally {if(!child.HasExited){child.Kill();child.WaitForExit();}}
        }
        results.Add("PASS: forcibly terminated isolated child releases OS lease and its encrypted Chinese draft restores without source file");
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
