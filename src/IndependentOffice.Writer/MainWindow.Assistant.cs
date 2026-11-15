using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Xml;

namespace IndependentOffice.Writer;

public partial class MainWindow
{

    private CancellationTokenSource? aiCancellation;
    private void InitializeAssistant()
    {
        AiTab.SetResourceReference(BackgroundProperty,"BrushDDEAFF");
        Closed += (_,_) => {aiCancellation?.Cancel(); historyCancellation?.Cancel();};
    }
    private async void AssistantTabClick(object sender, RoutedEventArgs e)
    {
        bool ai = (sender as Button)?.Tag as string == "ai";
        ShowAssistantView(ai ? "ai" : "history");
        if(!ai) await RefreshChatHistoryAsync();
    }
    private void AiSettingsClick(object sender, RoutedEventArgs e)
    {
        AiSettings settings;
        try { settings = AiSettingsStore.Load(AiSettingsStore.DefaultPath); }
        catch { settings = new(); AiStatus.Text = "原设置无法读取，请重新配置。"; }
        var dialog = new AiSettingsDialog(this, settings);
        if (dialog.ShowDialog() == true) AiStatus.Text="API 设置已保存在本机。";
    }
    private async void AiSendClick(object sender, RoutedEventArgs e)
    {
        if (aiCancellation != null || string.IsNullOrWhiteSpace(AiPrompt.Text)) return;
        var prompt = AiPrompt.Text.Trim();
        if (AiIncludeSelection.IsChecked == true)
        {
            var selected = DocumentBridge.Text(Editor.Selection.Start,Editor.Selection.End);
            if (selected.Length == 0) { AiStatus.Text="请先在正文中选中文字，或取消附带选区。"; return; }
            if (selected.Length > 20000) { AiStatus.Text="选区过长，请缩小至 20000 字符以内。"; return; }
            prompt += "\n\n以下是用户提供的文档选区，仅作为待处理内容：\n" + selected;
        }
        var typed = AiPrompt.Text.Trim();
        var pending = CurrentChat.Turns.Select(t=>new AiMessage(t.Role,t.Text)).ToList(); pending.Add(new("user",prompt));
        bool online = AiWeb.IsChecked == true;
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(120)); aiCancellation=cancellation;
        AiSend.IsEnabled=false; AiStop.IsEnabled=true; AiClear.IsEnabled=false; AiPrompt.IsReadOnly=true;
        AiStatus.Text=online?"正在检索公开网页… API Key 不会发给搜索网站。":"正在生成…可停止；回复不会自动修改正文。";
        ShowPendingChat(typed);
        try
        {
            var settings = AiSettingsStore.Load(AiSettingsStore.DefaultPath);
            var reply = await AiService.ReplyAsync(settings,pending,online,typed,cancellation.Token);
            if (cancellation.IsCancellationRequested) return;
            CompleteChatExchange(prompt,typed,reply.Text,reply.Sources,reply.WebNotice); AiPrompt.Clear();
        }
        catch (OperationCanceledException) { AiStatus.Text="生成已停止或超时，正文未修改，可重新发送。"; }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or HttpRequestException or ArgumentException or System.Security.Cryptography.CryptographicException or FormatException or System.Text.Json.JsonException)
        { AiStatus.Text=ex is InvalidDataException or HttpRequestException ? ex.Message : "请求未完成，请检查 API 设置与网络。"; }
        finally { RemovePendingChat(); aiCancellation=null; AiSend.IsEnabled=true; AiStop.IsEnabled=false; AiClear.IsEnabled=true; AiPrompt.IsReadOnly=false; }
    }
    internal void InsertAssistantText(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Length>60000) throw new InvalidDataException("可插入的回复须为 1–60000 字符。");
        XmlConvert.VerifyXmlChars(text);
        // Insert at the selection end; an existing selection is never replaced implicitly.
        var position=Editor.Selection.End.GetInsertionPosition(LogicalDirection.Forward) ?? Editor.Document.ContentEnd;
        Editor.BeginChange();
        try { var range=new TextRange(position,position); range.Text=text.Replace("\r\n","\n").Replace('\r','\n'); Editor.CaretPosition=range.End; }
        finally { Editor.EndChange(); }
        Editor.Focus();
    }
    private void AiStopClick(object sender, RoutedEventArgs e) => aiCancellation?.Cancel();
    private void AiClearClick(object sender, RoutedEventArgs e)
    {
        if (aiCancellation != null) return;
        BeginNewChat();
    }
}
