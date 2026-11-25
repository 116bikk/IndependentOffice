using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace IndependentOffice.Writer;

public partial class MainWindow
{
    private ChatConversation chat=ChatConversation.New();
    private bool chatNeedsSave;
    private FrameworkElement? pendingChat;
    private CancellationTokenSource? historyCancellation;
    private int historyTake=30;
    internal ChatConversation CurrentChat=>chat;
    internal string ChatHistoryDirectory {get;set;}=ChatHistoryStore.DefaultDirectory;
    private ChatHistoryStore ChatStore=>new(ChatHistoryDirectory);
    private void ShowAssistantView(string view)
    {
        AiPanel.Visibility=view=="ai"?Visibility.Visible:Visibility.Collapsed;
        HistoryPanel.Visibility=view=="history"?Visibility.Visible:Visibility.Collapsed;
        PagePanel.Visibility=view=="page"?Visibility.Visible:Visibility.Collapsed;
        AiTab.SetResourceReference(BackgroundProperty,view=="ai"?"BrushDDEAFF":"Brush65FAFBFD");
        HistoryTab.SetResourceReference(BackgroundProperty,view=="history"?"BrushDDEAFF":"Brush65FAFBFD");
    }
    internal void ShowPageTools()
    {
        inspectorRequested=true;
        if(focusMode)FocusClick(this,new RoutedEventArgs());
        UpdateShellLayout(); ShowAssistantView("page");
    }
    private bool SavePendingChat()
    {
        if(!chatNeedsSave)return true;
        try {chat=ChatStore.Save(chat);chatNeedsSave=false;return true;}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or InvalidDataException)
        {AiStatus.Text="历史记录暂时无法保存，当前会话仍保留在窗口中，请稍后重试。";return false;}
    }
    internal bool BeginNewChat()
    {
        if(aiCancellation!=null || !SavePendingChat())return false;
        chat=ChatConversation.New(); AiPrompt.Clear(); AiIncludeSelection.IsChecked=false;
        RenderChat(); ShowAssistantView("ai"); AiStatus.Text="新对话已就绪，之前的会话保留在历史中。"; AiPrompt.Focus(); return true;
    }
    internal bool OpenChat(Guid id)
    {
        if(aiCancellation!=null || !SavePendingChat())return false;
        try
        {
            var restored=ChatStore.Load(id); chat=restored;chatNeedsSave=false;
            AiPrompt.Clear();AiIncludeSelection.IsChecked=false;RenderChat();ShowAssistantView("ai");
            AiStatus.Text="已载入历史，可继续提问。点击插入才会写入当前文档。";return true;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or InvalidDataException)
        {HistoryStatus.Text="这条历史暂时无法读取，当前会话未改变。";return false;}
    }
    internal void CompleteChatExchange(string prompt,string displayPrompt,string reply,IReadOnlyList<WebSource>? sources=null,string? webNotice=null)
    {
        bool follow=AiScroll.ScrollableHeight-AiScroll.VerticalOffset<64;
        RemovePendingChat(); var now=DateTimeOffset.UtcNow;
        var listed=sources is {Count:>0}?sources.ToList():null;
        var turns=chat.Turns.ToList();turns.Add(new("user",prompt,displayPrompt,now));turns.Add(new("assistant",reply,reply,now,listed));
        var candidate=chat with {Turns=turns};
        string status=!string.IsNullOrWhiteSpace(webNotice)?webNotice:listed==null?"回复已就绪，确认后可插入正文。":"回复已就绪，下方列出来源。插入正文不会自动附上这份来源列表。";
        try
        {
            try {chat=ChatStore.Save(candidate);}
            catch(ChatHistoryConflictException)
            {chat=ChatStore.Save(candidate with {Id=Guid.NewGuid(),Revision=0,CreatedUtc=now});status="原会话已在其他窗口更新，本次回复已另存为新会话。";}
            chatNeedsSave=false;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or InvalidDataException)
        {chat=candidate;chatNeedsSave=true;status="回复已就绪，但历史暂时无法保存；请保留当前窗口并稍后重试。";}
        AiWelcome.Visibility=Visibility.Collapsed;
        AiMessages.Children.Add(CreateChatBubble(turns[^2]));AiMessages.Children.Add(CreateChatBubble(turns[^1]));
        if(!string.IsNullOrWhiteSpace(webNotice))
        {
            var note=new TextBlock {Text=webNotice,TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(4,0,8,12)};
            note.SetResourceReference(ForegroundProperty,"Muted");AiMessages.Children.Add(note);
        }
        ConversationTitle.Text=chat.Title;ConversationTitle.ToolTip=chat.Title;AiStatus.Text=status;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
            if(follow)AiScroll.ScrollToEnd();else AiLatest.Visibility=Visibility.Visible;
        }));
    }
    private void RenderChat()
    {
        AiMessages.Children.Clear();AiMessages.Children.Add(AiWelcome);
        AiWelcome.Visibility=chat.Turns.Count==0?Visibility.Visible:Visibility.Collapsed;
        foreach(var turn in chat.Turns)AiMessages.Children.Add(CreateChatBubble(turn));
        ConversationTitle.Text=chat.Title;ConversationTitle.ToolTip=chat.Title;AiLatest.Visibility=Visibility.Collapsed;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>AiScroll.ScrollToEnd()));
    }
    private FrameworkElement CreateChatBubble(ChatTurn turn)
    {
        bool user=turn.Role=="user";
        var root=new Grid {Margin=new Thickness(user?32:0,4,user?0:8,20)};
        var border=new Border {CornerRadius=new CornerRadius(17),Padding=new Thickness(user?14:4,user?12:4,user?14:4,12),
            HorizontalAlignment=user?HorizontalAlignment.Right:HorizontalAlignment.Stretch};
        if(user)border.SetResourceReference(Border.BackgroundProperty,"BrushDDEAFF");
        var body=new StackPanel();border.Child=body;root.Children.Add(border);
        var heading=new DockPanel {Margin=new Thickness(0,0,0,9)};
        var time=new TextBlock {Text=turn.CreatedUtc.ToLocalTime().ToString("HH:mm"),FontSize=10,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0)};
        time.SetResourceReference(ForegroundProperty,"Muted");DockPanel.SetDock(time,Dock.Right);heading.Children.Add(time);
        var name=new TextBlock {Text=user?"你":"AI 助手",FontWeight=FontWeights.SemiBold,FontSize=12};
        name.SetResourceReference(ForegroundProperty,user?"Brush2D486B":"Brush347EEB");heading.Children.Add(name);body.Children.Add(heading);
        var text=new TextBox {Text=turn.DisplayText,IsReadOnly=true,TextWrapping=TextWrapping.Wrap,BorderThickness=new Thickness(0),
            Background=Brushes.Transparent,FontSize=14,Padding=new Thickness(0),VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,AcceptsReturn=true,FocusVisualStyle=null};
        text.SetResourceReference(ForegroundProperty,"Brush202D43");TextBlock.SetLineHeight(text,23);
        text.PreviewMouseWheel+=(_,e)=>{AiScroll.ScrollToVerticalOffset(AiScroll.VerticalOffset-e.Delta);e.Handled=true;};
        body.Children.Add(text);
        if(user && turn.Text!=turn.DisplayText)
        {var context=new TextBlock {Text="附带了选区",FontSize=10,Margin=new Thickness(0,8,0,0),ToolTip="续聊会携带当时提供的选区；新对话可清除上下文。"};context.SetResourceReference(ForegroundProperty,"Muted");body.Children.Add(context);}
        if(!user && turn.Sources is {Count:>0})
        {
            var sources=new TextBlock {Text="来源\n"+string.Join("\n",turn.Sources.Select(s=>$"{s.Title}\n{s.Url}")),TextWrapping=TextWrapping.Wrap,FontSize=11,Margin=new Thickness(0,8,0,0),
                ToolTip="来源只显示在助手中。插入正文不会自动附上这份列表。"};
            sources.SetResourceReference(ForegroundProperty,"Muted");body.Children.Add(sources);
        }
        if(!user)
        {
            var actions=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(0,10,0,0)};
            var copy=new Button {Content="复制",Style=(Style)FindResource("Action"),Padding=new Thickness(8,5,8,5),FontSize=11};
            copy.Click+=(_,_)=>{try{Clipboard.SetText(turn.DisplayText);AiStatus.Text="已复制回复。";}catch(System.Runtime.InteropServices.ExternalException){AiStatus.Text="剪贴板正忙，请稍后再试。";}};
            var insert=new Button {Content="插入正文 ↗",Style=(Style)FindResource("Action"),Padding=new Thickness(8,5,8,5),FontSize=11,Margin=new Thickness(6,0,0,0)};
            insert.SetResourceReference(ForegroundProperty,"Brush347EEB");
            insert.Click+=(_,_)=>{try{InsertAssistantText(turn.DisplayText);AiStatus.Text="已插入正文，可按 Ctrl+Z 撤销。";}catch(Exception ex) when(ex is InvalidDataException or System.Xml.XmlException){AiStatus.Text=ex.Message;}};
            actions.Children.Add(copy);actions.Children.Add(insert);body.Children.Add(actions);
        }
        return root;
    }
    private void ShowPendingChat(string prompt)
    {
        AiWelcome.Visibility=Visibility.Collapsed;
        var panel=new StackPanel();panel.Children.Add(CreateChatBubble(new("user",prompt,prompt,DateTimeOffset.UtcNow)));
        var waiting=new TextBlock {Text="AI 正在思考 · · ·",Margin=new Thickness(4,0,0,20),FontSize=12};waiting.SetResourceReference(ForegroundProperty,"Muted");panel.Children.Add(waiting);
        pendingChat=panel;AiMessages.Children.Add(panel);AiScroll.ScrollToEnd();
    }
    private void RemovePendingChat()
    {if(pendingChat!=null){AiMessages.Children.Remove(pendingChat);pendingChat=null;}if(chat.Turns.Count==0)AiWelcome.Visibility=Visibility.Visible;}
    private void AiPromptKeyDown(object sender,KeyEventArgs e)
    {if(e.Key==Key.Enter && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;AiSendClick(sender,new());}else if(e.Key==Key.Escape && aiCancellation!=null){e.Handled=true;aiCancellation.Cancel();}}
    private void AiScrollChanged(object sender,ScrollChangedEventArgs e)
    {if(AiLatest!=null && AiScroll.ScrollableHeight-AiScroll.VerticalOffset<48)AiLatest.Visibility=Visibility.Collapsed;}
    private void AiLatestClick(object sender,RoutedEventArgs e){AiScroll.ScrollToEnd();AiLatest.Visibility=Visibility.Collapsed;}
    private async void HistoryQueryChanged(object sender,TextChangedEventArgs e)
    {if(HistoryPanel?.Visibility!=Visibility.Visible)return;historyTake=30;await RefreshChatHistoryAsync(true);}
    private async void HistoryMoreClick(object sender,RoutedEventArgs e){historyTake+=30;await RefreshChatHistoryAsync();}
    internal async Task RefreshChatHistoryAsync(bool debounce=false)
    {
        historyCancellation?.Cancel();var source=new CancellationTokenSource();historyCancellation=source;
        var query=HistoryQuery.Text.Trim();int take=historyTake;var store=ChatStore;HistoryStatus.Text="正在载入历史…";
        try
        {
            if(debounce)await Task.Delay(180,source.Token);
            var page=await Task.Run(()=>store.List(query,take,source.Token),source.Token);
            if(source.IsCancellationRequested)return;
            HistoryItems.Children.Clear();
            foreach(var conversation in page.Conversations)
            {
                var content=new StackPanel();content.Children.Add(new TextBlock {Text=conversation.Title,FontSize=14,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
                var meta=new TextBlock {Text=$"{conversation.UpdatedUtc.ToLocalTime():MM-dd HH:mm} · {conversation.Turns.Count/2} 轮对话",FontSize=10,Margin=new Thickness(0,7,0,7)};
                meta.SetResourceReference(ForegroundProperty,"Muted");content.Children.Add(meta);
                var preview=new TextBlock {Text=ChatConversation.Shorten(conversation.Turns[^1].DisplayText,90),TextWrapping=TextWrapping.Wrap,TextTrimming=TextTrimming.CharacterEllipsis,Height=40,FontSize=12,LineHeight=20,LineStackingStrategy=LineStackingStrategy.BlockLineHeight};preview.SetResourceReference(ForegroundProperty,"Muted");content.Children.Add(preview);
                var button=new Button {Content=content,Style=(Style)FindResource("Action"),HorizontalContentAlignment=HorizontalAlignment.Stretch,
                    Margin=new Thickness(0,0,0,10),Padding=new Thickness(14),ToolTip="查看并继续此会话",Tag=conversation.Id};
                button.SetResourceReference(BackgroundProperty,conversation.Id==chat.Id?"BrushDDEAFF":"BrushECF0F7");
                button.Click+=(_,_)=>{if(!OpenChat(conversation.Id) && aiCancellation!=null)HistoryStatus.Text="请先停止当前生成，再切换会话。";};
                HistoryItems.Children.Add(button);
            }
            HistoryStatus.Text=page.Conversations.Count==0?(query.Length==0?"还没有历史会话。新版完成的对话会保存在这里。":"没有匹配的会话。"):$"已显示 {page.Conversations.Count} 条会话 · 仅保存在此设备";
            if(page.Unreadable>0)HistoryStatus.Text+=$" · {page.Unreadable} 条暂时无法读取";
            HistoryMore.Visibility=page.HasMore?Visibility.Visible:Visibility.Collapsed;
        }
        catch(OperationCanceledException){}
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
        {HistoryStatus.Text="历史目录暂时无法访问，请稍后重试。";}
        finally {if(historyCancellation==source)historyCancellation=null;source.Dispose();}
    }
}
