using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Threading;
using IndependentOffice.Writer;

internal static class ChatHistoryChecks
{
    private static void Require(bool value,string message){if(!value)throw new Exception(message);}
    private static string Document(MainWindow w)=>JsonSerializer.Serialize(DocumentBridge.FromFlow(w.Editor.Document));
    private static void Pump(Func<Task> work)
    {
        var previous=SynchronizationContext.Current;var dispatcher=Dispatcher.CurrentDispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        try {var task=work();if(!task.IsCompleted){var frame=new DispatcherFrame();
            task.ContinueWith(_=>dispatcher.BeginInvoke(new Action(()=>frame.Continue=false)),TaskScheduler.Default);Dispatcher.PushFrame(frame);}
            task.GetAwaiter().GetResult();}
        finally {SynchronizationContext.SetSynchronizationContext(previous);}
    }
    internal static List<string> Run(string root,bool verify)
    {
        var directory=Path.Combine(root,"history");Directory.CreateDirectory(directory);var store=new ChatHistoryStore(directory);
        var manifest=Path.Combine(root,"ids.json");var results=new List<string>();
        if(verify)
        {
            var id=JsonSerializer.Deserialize<Guid[]>(File.ReadAllText(manifest))![0];var restored=store.Load(id);
            Require(restored.Turns.Count==4 && restored.Turns[0].DisplayText=="第一条测试提问" && restored.Turns[1].Text.Contains("长回复"),"New process lost full conversation");
            var window=new MainWindow {ChatHistoryDirectory=directory};window.Editor.ApplyTemplate();window.Editor.Selection.Text="独立文档";var before=Document(window);
            Require(window.OpenChat(id) && Document(window)==before && window.CurrentChat.Turns.Count==4,"Reopen history changed document or lost context");
            window.CompleteChatExchange("继续提问","继续提问","历史续聊结果");
            Require(store.Load(id).Turns.Count==6,"New-process continuation did not persist to original history");
            return new(){"PASS: fresh process decrypts complete history, resumes in a new editor without document edits, and persists continuation"};
        }
        var windowA=new MainWindow {ChatHistoryDirectory=directory};windowA.Editor.ApplyTemplate();windowA.Editor.Selection.Text="原文内容";windowA.Editor.SelectAll();
        var original=Document(windowA);var selection=windowA.Editor.Selection.Text;
        var longReply=string.Join("\n\n",Enumerable.Range(1,35).Select(i=>$"长回复第{i}段：这是中文界面和历史的自建验收样本。"));
        windowA.CompleteChatExchange("第一条测试提问\n附带选区内容","第一条测试提问",longReply);
        var first=windowA.CurrentChat;var bytes=File.ReadAllBytes(Path.Combine(directory,first.Id.ToString("N")+".chat"));
        Require(first.Revision==1 && store.Load(first.Id).Turns[0].Text.Contains("附带选区") && !Encoding.UTF8.GetString(bytes).Contains("第一条测试提问"),"History persistence encryption/context differs");
        Require(Document(windowA)==original && windowA.Editor.Selection.Text==selection,"Receiving/persisting reply changed document/selection");
        results.Add("PASS: complete Chinese exchanges and explicit selection context persist with per-user encryption without modifying document or selection");
        var secondWindow=new MainWindow {ChatHistoryDirectory=directory};Require(secondWindow.OpenChat(first.Id),"Second window could not load history");
        windowA.CompleteChatExchange("第二条测试提问","第二条测试提问","第二条回复");
        secondWindow.CompleteChatExchange("另一窗口提问","另一窗口提问","分支回复");
        Require(secondWindow.CurrentChat.Id!=first.Id && store.Load(first.Id).Turns.Count==4 && store.Load(secondWindow.CurrentChat.Id).Turns.Count==4,"Concurrent continuation overwrote instead of forking");
        results.Add("PASS: stale concurrent history continuation creates a separate conversation and preserves both branches");
        var stale=first with {Turns=store.Load(first.Id).Turns};var preserved=File.ReadAllBytes(Path.Combine(directory,first.Id.ToString("N")+".chat"));bool conflict=false;
        try{store.Save(stale);}catch(ChatHistoryConflictException){conflict=true;}
        Require(conflict && File.ReadAllBytes(Path.Combine(directory,first.Id.ToString("N")+".chat")).SequenceEqual(preserved),"Revision conflict overwrote saved history");
        var nextVersion=store.Load(first.Id);ChatConversation? replaced=null;
        using(var reader=new FileStream(Path.Combine(directory,first.Id.ToString("N")+".chat"),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        {
            try{replaced=store.Save(nextVersion);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException)
            {Require(File.ReadAllBytes(Path.Combine(directory,first.Id.ToString("N")+".chat")).SequenceEqual(preserved),"Sharing failure overwrote history");}
            using var previousBytes=new MemoryStream();reader.CopyTo(previousBytes);
            Require(previousBytes.ToArray().SequenceEqual(preserved),"Atomic history replacement broke a concurrent reader");
        }
        replaced??=store.Save(nextVersion);Require(store.Load(first.Id).Revision==replaced.Revision,"History save did not recover after reader released");
        results.Add("PASS: storage revision conflicts reject atomically and preserve prior encrypted bytes");
        var invalid=ChatConversation.New();bool failed=false;try{store.Save(invalid);}catch(InvalidDataException){failed=true;}Require(failed,"Empty conversation was persisted");
        var badId=Guid.NewGuid();File.WriteAllText(Path.Combine(directory,badId.ToString("N")+".chat"),"broken-encrypted-data");
        var page=store.List("",1,CancellationToken.None);Require(page.Conversations.Count==1 && page.HasMore,"History pagination failed");
        var matching=store.List("第二条测试提问",30,CancellationToken.None);Require(matching.Conversations.Count>=1 && matching.Unreadable>=1,"History full-message search/corruption handling failed");
        Require(!windowA.OpenChat(badId) && windowA.CurrentChat.Id==first.Id && Document(windowA)==original,"Unreadable history displaced active chat/document");
        results.Add("PASS: history supports content search/paging, skips corrupt records visibly, and failed open preserves active chat and document");
        Require(windowA.BeginNewChat() && windowA.CurrentChat.Turns.Count==0 && store.Load(first.Id).Turns.Count==4 && Document(windowA)==original,"New chat erased history or document");
        Require(windowA.OpenChat(first.Id) && windowA.CurrentChat.Turns[0].Text.Contains("附带选区"),"History did not restore actual API context");
        results.Add("PASS: new conversation archives prior chat; reopening restores full request context and leaves the document unchanged");
        Pump(()=>windowA.RefreshChatHistoryAsync());Require(windowA.HistoryItems.Children.Count>=2,"History UI list is empty");
        var historyButton=windowA.HistoryItems.Children.OfType<Button>().First(b=>b.Tag is Guid id && id==first.Id);
        historyButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));Require(windowA.CurrentChat.Id==first.Id,"History card did not open conversation");
        var replyBoxes=windowA.AiMessages.Children.OfType<Grid>().SelectMany(g=>LogicalTextBoxes(g)).ToArray();
        Require(replyBoxes.Any(t=>t.Text==longReply) && replyBoxes.All(t=>double.IsPositiveInfinity(t.MaxHeight) && t.VerticalScrollBarVisibility==ScrollBarVisibility.Disabled),"Messages retain nested scrollbars/height cap");
        var bubble=windowA.AiMessages.Children.OfType<Grid>().First(g=>LogicalTextBoxes(g).Any(t=>t.Text==longReply));
        var insert=LogicalButtons(bubble).Single(b=>b.Content as string=="插入正文 ↗");insert.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Require(DocumentBridge.Text(windowA.Editor.Document.ContentStart,windowA.Editor.Document.ContentEnd).Contains(longReply.Split('\n')[0]),"History reply insert failed");
        windowA.Editor.Undo();Require(Document(windowA)==original,"History insertion not one undo");
        results.Add("PASS: real history cards reopen full uncapped single-scroll messages; reply insertion is one undo and preserves original text");
        var readOnlyDirectory=Path.Combine(root,"blocked");File.WriteAllText(readOnlyDirectory,"not-a-directory");
        var failingWindow=new MainWindow {ChatHistoryDirectory=readOnlyDirectory};failingWindow.CompleteChatExchange("保存失败验收","保存失败验收","回复仍可见");
        Require(failingWindow.CurrentChat.Turns.Count==2 && !failingWindow.BeginNewChat() && failingWindow.CurrentChat.Turns.Count==2,"Failed save silently discarded visible conversation");
        results.Add("PASS: storage failure keeps the reply visible and prevents a new-chat action from silently discarding unsaved history");
        File.WriteAllText(manifest,JsonSerializer.Serialize(new[]{first.Id,secondWindow.CurrentChat.Id}));
        return results;
    }
    private static IEnumerable<TextBox> LogicalTextBoxes(DependencyObject root)
    {foreach(var obj in LogicalTreeHelper.GetChildren(root)){if(obj is TextBox t)yield return t;if(obj is DependencyObject d)foreach(var nested in LogicalTextBoxes(d))yield return nested;}}
    private static IEnumerable<Button> LogicalButtons(DependencyObject root)
    {foreach(var obj in LogicalTreeHelper.GetChildren(root)){if(obj is Button b)yield return b;if(obj is DependencyObject d)foreach(var nested in LogicalButtons(d))yield return nested;}}
}
