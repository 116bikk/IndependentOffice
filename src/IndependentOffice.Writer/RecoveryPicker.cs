using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace IndependentOffice.Writer;

internal static class RecoveryPicker
{
    private sealed record Entry(string File,RecoverySnapshot Snapshot)
    {
        public override string ToString()=>$"{Snapshot.UpdatedUtc.ToLocalTime():yyyy-MM-dd HH:mm:ss} · {Snapshot.Documents.Count} 份文档 · {(Snapshot.NormalExit ? "正常退出" : "中断前副本")}";
    }
    internal static (string File,RecoverySnapshot Snapshot)? Choose(List<(string File,RecoverySnapshot Snapshot)> available)
    {
        var window=new Window {Title="恢复工作区",Width=570,Height=365,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterScreen,
            Background=new SolidColorBrush(Color.FromRgb(33,42,56)),Foreground=Brushes.WhiteSmoke,FontSize=13};
        var panel=new StackPanel {Margin=new Thickness(24)}; window.Content=panel;
        panel.Children.Add(new TextBlock {Text="继续上次的工作",FontSize=22,Margin=new Thickness(0,0,0,14)});
        panel.Children.Add(new TextBlock {Text="选择需要恢复的工作区。内容以副本打开，不覆盖原文件。",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,14)});
        var list=new ListBox {ItemsSource=available.Select(a=>new Entry(a.File,a.Snapshot)).ToList(),Height=135,SelectedIndex=0,
            Background=window.Background,Foreground=window.Foreground,Padding=new Thickness(5)}; panel.Children.Add(list);
        panel.Children.Add(new TextBlock {Text="暂不恢复会保留副本；下次启动仍可选择。",Margin=new Thickness(0,10,0,12)});
        var buttons=new StackPanel {Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right}; panel.Children.Add(buttons);
        buttons.Children.Add(new Button {Content="暂不恢复",IsCancel=true,Padding=new Thickness(14,7,14,7),Margin=new Thickness(0,0,10,0)});
        var restore=new Button {Content="恢复所选工作区",Padding=new Thickness(14,7,14,7),IsDefault=true}; buttons.Children.Add(restore);
        restore.Click+=(_,_)=> {if(list.SelectedItem is Entry) window.DialogResult=true;};
        return window.ShowDialog()==true && list.SelectedItem is Entry entry ? (entry.File,entry.Snapshot) : null;
    }
}
