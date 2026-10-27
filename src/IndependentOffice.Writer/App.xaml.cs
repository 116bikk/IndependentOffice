using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace IndependentOffice.Writer
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var workspace = new DocumentWorkspace();
            string? restoredFile=null;
            try {
                var available=RecoveryStore.ListAvailable(RecoveryStore.DefaultRoot,out var skipped);
                if(available.Count>0)
                {
                    var selected=RecoveryPicker.Choose(available);
                    if(selected is {} entry) { workspace.Restore(entry.Snapshot); restoredFile=entry.File; }
                }
                if(skipped>0) MessageBox.Show("部分恢复副本无法读取，已保留原副本。其他文档仍可正常打开。","工作区恢复");
            }
            catch(Exception) {MessageBox.Show("恢复副本未能打开，原副本已保留。可以继续新建或打开文档。","工作区恢复");}
            if (e.Args.Length > 0)
            {
                foreach (var file in e.Args)
                    try { workspace.OpenDocument(file); }
                    catch (Exception ex)
                    {
                        var owner = workspace.Documents.Count == 0 ? workspace.NewDocument() : workspace.Documents[0].Window;
                        MessageBox.Show(owner, IndependentOffice.Writer.MainWindow.DescribeOpenFailure(ex, file), IndependentOffice.Writer.MainWindow.OpenFailureTitle);
                    }
            }
            else if(workspace.Documents.Count==0) workspace.NewDocument();
            try {
                workspace.EnableRecovery(RecoveryStore.DefaultRoot);
            }
            catch(Exception) {MessageBox.Show("自动恢复暂未启用，请及时手动保存文档。已有恢复副本仍保留。","工作区恢复");}
            if(restoredFile!=null && workspace.Recovery!=null)
                try {System.IO.File.Move(restoredFile,restoredFile+".restored-"+Guid.NewGuid().ToString("N"));}
                catch(System.IO.IOException) { /* Keep the old backup if archival fails. */ }
                catch(UnauthorizedAccessException) { /* The new checkpoint is already safe. */ }
            MainWindow = workspace.Documents[0].Window;
            ShutdownMode = ShutdownMode.OnLastWindowClose;
        }
    }
}
