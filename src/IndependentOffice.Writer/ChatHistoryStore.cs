using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace IndependentOffice.Writer;

internal sealed record ChatTurn(string Role, string Text, string DisplayText, DateTimeOffset CreatedUtc, List<WebSource>? Sources = null);
internal sealed record ChatConversation(Guid Id, int Revision, DateTimeOffset CreatedUtc, DateTimeOffset UpdatedUtc, List<ChatTurn> Turns)
{
    internal static ChatConversation New() => new(Guid.NewGuid(),0,DateTimeOffset.UtcNow,DateTimeOffset.UtcNow,new());
    internal string Title => Turns.Count==0 ? "新对话" : Shorten(Turns[0].DisplayText,44);
    internal static string Shorten(string text,int length) { var line=text.Replace('\r',' ').Replace('\n',' ').Trim(); return line.Length>length?line[..length]+"…":line; }
}
internal sealed record ChatHistoryPage(List<ChatConversation> Conversations, bool HasMore, int Unreadable);
internal sealed class ChatHistoryConflictException : IOException
{ internal ChatHistoryConflictException():base("此会话已在其他窗口更新，本次回复需要另存为新会话。"){} }

// One encrypted file per conversation. A revision check prevents two live windows
// from silently overwriting each other's continuation of a shared history entry.
internal sealed class ChatHistoryStore(string directory)
{
    internal static string DefaultDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"IndependentOffice","chat-history");
    private static readonly byte[] Entropy=Encoding.UTF8.GetBytes("IndependentOffice.ChatHistory.v1");
    private string FileFor(Guid id)=>Path.Combine(directory,id.ToString("N")+".chat");
    private static void Validate(ChatConversation c)
    {
        if(c.Id==Guid.Empty || c.Revision<0 || c.Turns==null || c.Turns.Count is <2 or >42 || c.Turns.Count%2!=0 ||
            c.Turns.Select((t,i)=>t==null || t.Role!=(i%2==0?"user":"assistant") || t.Text==null || t.DisplayText==null ||
                t.Text.Length is <1 or >100000 || t.DisplayText.Length>100000 || BadSources(t)).Any(b=>b) || c.Turns.Sum(t=>t.Text.Length)>300000)
            throw new InvalidDataException("会话记录格式无效。");
    }
    private static bool BadSources(ChatTurn turn) => turn.Sources != null && (turn.Role != "assistant" || turn.Sources.Count is < 1 or > 6 ||
        turn.Sources.Any(s => s == null || string.IsNullOrWhiteSpace(s.Title) || s.Title.Length > 200 || string.IsNullOrWhiteSpace(s.Url) ||
            s.Url.Length > 500 || !s.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || s.Excerpt == null || s.Excerpt.Length > 2000));
    internal ChatConversation Load(Guid id)
    {
        var file=FileFor(id);
        using var input=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
        if(input.Length>4*1024*1024) throw new InvalidDataException("会话记录过大，无法载入。");
        using var encrypted=new MemoryStream();input.CopyTo(encrypted);
        var plain=ProtectedData.Unprotect(encrypted.ToArray(),Entropy,DataProtectionScope.CurrentUser);
        var conversation=JsonSerializer.Deserialize<ChatConversation>(plain) ?? throw new InvalidDataException("会话记录为空。");
        Validate(conversation); if(conversation.Id!=id) throw new InvalidDataException("会话记录标识不一致。");
        return conversation;
    }
    internal ChatConversation Save(ChatConversation conversation)
    {
        Validate(conversation); Directory.CreateDirectory(directory);
        using var mutex=new Mutex(false,"Local\\IndependentOffice.ChatHistory.v1"); bool held=false;
        try
        {
            try { held=mutex.WaitOne(TimeSpan.FromSeconds(5)); } catch(AbandonedMutexException){held=true;}
            if(!held) throw new IOException("历史记录正在更新，请稍后重试保存。");
            var file=FileFor(conversation.Id);
            int revision=File.Exists(file)?Load(conversation.Id).Revision:0;
            if(revision!=conversation.Revision) throw new ChatHistoryConflictException();
            var saved=conversation with {Revision=revision+1,UpdatedUtc=DateTimeOffset.UtcNow};
            var bytes=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(saved),Entropy,DataProtectionScope.CurrentUser);
            var temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {File.WriteAllBytes(temp,bytes);File.Move(temp,file,true);}
            finally {if(File.Exists(temp))File.Delete(temp);}
            return saved;
        }
        finally {if(held)mutex.ReleaseMutex();}
    }
    internal ChatHistoryPage List(string query,int take,CancellationToken cancellation)
    {
        var result=new List<ChatConversation>(); int unreadable=0;
        if(!Directory.Exists(directory))return new(result,false,0);
        foreach(var file in new DirectoryInfo(directory).EnumerateFiles("*.chat").OrderByDescending(f=>f.LastWriteTimeUtc))
        {
            cancellation.ThrowIfCancellationRequested();
            if(!Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name),"N",out var id))continue;
            try
            {
                var conversation=Load(id);
                if(query.Length>0 && !conversation.Turns.Any(t=>t.DisplayText.Contains(query,StringComparison.OrdinalIgnoreCase)))continue;
                result.Add(conversation);
                if(result.Count>take)return new(result.Take(take).ToList(),true,unreadable);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or InvalidDataException)
            {unreadable++;}
        }
        return new(result,false,unreadable);
    }
}
