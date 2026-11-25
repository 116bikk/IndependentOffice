using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace IndependentOffice.Writer;

internal sealed class AiSettingsDialog : Window
{
    internal ComboBox Provider { get; } = new();
    internal TextBox Endpoint { get; } = new();
    internal TextBox Model { get; } = new();
    internal PasswordBox Key { get; } = new();
    private readonly Dictionary<AiProvider, AiSettings> drafts = new();
    private AiProvider? active;
    private readonly Expander advanced = new() { Header="高级设置 · 地址与模型", Margin=new Thickness(0,20,0,0) };
    internal AiSettings Value => new(Endpoint.Text.Trim(), Model.Text.Trim(), Key.Password.Trim());

    internal AiSettingsDialog(Window owner, AiSettings settings)
    {
        Owner=owner; Title="AI 设置"; Width=550; Height=690; MinHeight=610;
        ResizeMode=ResizeMode.NoResize; WindowStartupLocation=WindowStartupLocation.CenterOwner;
        Background=owner.Background; Foreground=owner.Foreground; FontSize=13; advanced.Foreground=Foreground;
        Resources.MergedDictionaries.Add(owner.Resources);
        var panel=new StackPanel { Margin=new Thickness(28) };
        Content=new ScrollViewer { Content=panel, VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled, Style=(Style)owner.FindResource("ChatScroll") };
        void Label(Panel parent,string text) => parent.Children.Add(new TextBlock { Text=text, TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,12,0,8) });
        panel.Children.Add(new TextBlock { Text="连接你的 AI", FontSize=22, FontWeight=FontWeights.SemiBold });
        Label(panel,"选择服务商，粘贴对应 API Key 即可。地址与默认模型已准备好。");
        Label(panel,"服务商"); Provider.ItemsSource=AiProviders.All;
        AutomationProperties.SetName(Provider,"AI 服务商"); panel.Children.Add(Provider);
        Label(panel,"API Key"); Key.Padding=new Thickness(10); Key.SetResourceReference(BackgroundProperty,"BrushECF0F7");
        Key.Foreground=Foreground; AutomationProperties.SetName(Key,"API Key"); panel.Children.Add(Key);
        Label(panel,"密钥仅在本机当前 Windows 用户下加密保存。更换服务商后，请填写该服务商的密钥。");
        var fields=new StackPanel(); advanced.Content=fields; panel.Children.Add(advanced);
        Label(fields,"模型名称（可按账号权限调整）"); Model.Style=(Style)owner.FindResource("Field");
        AutomationProperties.SetName(Model,"模型名称"); fields.Children.Add(Model);
        Label(fields,"完整 Chat Completions 地址"); Endpoint.Style=(Style)owner.FindResource("Field");
        AutomationProperties.SetName(Endpoint,"API 地址"); fields.Children.Add(Endpoint);
        Label(panel,"仅点击发送时连接服务商；勾选后才附带选区。侧栏的“联网”默认关闭，开启后才会检索公开网页，且不会把 API Key 发给搜索网站。通义千问预设使用中国内地接口，需对应地域的 API Key。调用费用由服务商计费。");
        var error=new TextBlock { TextWrapping=TextWrapping.Wrap, Margin=new Thickness(0,8,0,10) }; panel.Children.Add(error);
        var buttons=new StackPanel { Orientation=Orientation.Horizontal, HorizontalAlignment=HorizontalAlignment.Right }; panel.Children.Add(buttons);
        buttons.Children.Add(new Button { Content="取消", IsCancel=true, Style=(Style)owner.FindResource("Action") });
        var save=new Button { Content="保存设置", Style=(Style)owner.FindResource("Primary") }; buttons.Children.Add(save);
        save.Click+=(_,_)=> {
            try {
                if(active != AiProviders.All[^1] && string.IsNullOrWhiteSpace(Key.Password)) throw new InvalidDataException("请粘贴所选服务商的 API Key。");
                AiSettingsStore.Save(AiSettingsStore.DefaultPath,Value); DialogResult=true;
            }
            catch(Exception ex) when(ex is InvalidDataException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or ArgumentException)
            { error.Text=ex is InvalidDataException ? ex.Message : "设置未能保存，请检查字段与本机权限。"; }
        };
        var initial=string.IsNullOrEmpty(settings.Endpoint) ? AiProviders.All[0] : AiProviders.Detect(settings);
        if(!string.IsNullOrEmpty(settings.Endpoint)) drafts[initial]=settings;
        Provider.SelectionChanged+=(_,_)=> {
            if(active!=null) drafts[active]=Value;
            active=(AiProvider)Provider.SelectedItem;
            var value=drafts.TryGetValue(active,out var draft) ? draft : new AiSettings(active.Endpoint,active.Model,"");
            Endpoint.Text=value.Endpoint; Model.Text=value.Model; Key.Password=value.ApiKey;
            Endpoint.IsReadOnly=active!=AiProviders.All[^1]; advanced.IsExpanded=active==AiProviders.All[^1]; error.Text="";
        };
        Provider.SelectedItem=initial;
    }
}
