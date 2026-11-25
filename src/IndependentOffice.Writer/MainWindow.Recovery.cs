using System;
using System.Windows;
using System.Linq;

namespace IndependentOffice.Writer;

public partial class MainWindow
{
    internal void RestoreRecovery(RecoveryDocument draft)
    {
        var model=TextDocument.FromBlocks(draft.Blocks) with {Page=draft.Page, Chrome=draft.Chrome};
        var flow=DocumentBridge.ToFlow(model);
        // Always restore as a copy, even if the source changed or disappeared.
        path=null; sourceFile=null; importNotice=null; openedName=draft.Name.EndsWith(" · 恢复副本",System.StringComparison.Ordinal) ? draft.Name : draft.Name+" · 恢复副本";
        Editor.Document=DocumentBridge.Empty(); MarkClean();
        Editor.Document=flow; savedContent=""; RefreshDirtyState(); ResetHistory(); UpdateTitle();
        UpdateDocumentInfo(); UpdateFormattingState(); RefreshSearch(false);
        WorkspaceStatus.Text="已恢复本机副本；首次保存请选择新文件。原文件未修改。";
    }
    private void HibernateWorkspaceClick(object sender,RoutedEventArgs e)
    {
        if(workspace?.Recovery==null) return;
        try {
            workspace.Recovery.SuspendAndSave();
            foreach(var document in workspace.Documents.ToArray()) document.Window.Close();
        }
        catch(System.Exception ex) { MessageBox.Show(this,"工作区未能保留，窗口继续打开。\n"+WorkspaceRecovery.SafeError(ex),"工作区恢复"); }
    }
    private void ManageRecoveryBackupsClick(object sender, RoutedEventArgs e)
    {
        try { RecoveryBackupWindow.Show(this, RecoveryStore.DefaultRoot, workspace?.Recovery?.FileName); }
        catch (Exception) { MessageBox.Show(this, "恢复备份管理暂时无法打开，原副本已保留。", "恢复备份管理"); }
    }
}
