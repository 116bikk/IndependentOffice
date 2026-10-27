using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;

namespace IndependentOffice.Writer;
public partial class MainWindow
{
    private void ExportMenuClick(object sender,RoutedEventArgs e)
    { ExportButton.ContextMenu.PlacementTarget=ExportButton; ExportButton.ContextMenu.Placement=PlacementMode.Bottom; ExportButton.ContextMenu.IsOpen=true; }
    private void ExportClick(object sender,RoutedEventArgs e)
    {
        if(sender is not MenuItem { Tag:string kind }) return;
        var name=Path.GetFileNameWithoutExtension(DocumentName.Text);
        var dialog=new SaveFileDialog { Title="导出文档", Filter=kind=="pdf" ? "PDF 文档|*.pdf" : "DOCX 文档|*.docx", DefaultExt="."+kind, FileName=name+"-导出."+kind };
        if(dialog.ShowDialog(this)!=true) return;
        try
        {
            int pages=ExportDocument(dialog.FileName,kind);
            AiStatus.Text=kind=="pdf" ? $"已导出 {pages} 页 PDF（外观版，文字不可搜索）。" : "DOCX 已导出，当前文档的保存状态未改变。";
            SelectionInfo.Text=kind=="pdf" ? $"已导出 PDF · {pages} 页" : "已导出 DOCX";
        }
        catch(Exception ex) { MessageBox.Show(this,ex.Message,"导出未完成"); }
    }
    internal int ExportDocument(string destination,string kind)
    {
        if(kind is not ("pdf" or "docx") || !string.Equals(Path.GetExtension(destination),"."+kind,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请使用与导出格式对应的文件扩展名。");
        var full=Path.GetFullPath(destination);
        if(WorkspaceFile != null && string.Equals(full,Path.GetFullPath(WorkspaceFile),StringComparison.OrdinalIgnoreCase))
            throw new IOException("导出请选择其他文件名；保存当前文档请使用“保存”。");
        workspace?.CheckSaveTarget(this,full);
        var snapshot=DocumentBridge.FromFlow(Editor.Document);
        if(kind=="pdf") return PdfExporter.Save(full,snapshot);
        DocxStore.Save(full,snapshot); return 0;
    }
}
