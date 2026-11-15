using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace IndependentOffice.Writer;

internal sealed record AiSettings(string Endpoint = "", string Model = "", string ApiKey = "")
{
    internal Uri Validate()
    {
        if (!Uri.TryCreate(Endpoint.Trim(), UriKind.Absolute, out var uri) ||
            !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback) ||
            uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            throw new InvalidDataException("请输入完整 HTTPS 接口地址，例如 https://服务地址/v1/chat/completions。本地调试允许 HTTP 回环地址。");
        if (string.IsNullOrWhiteSpace(Model) || Model.Length > 200 || Model.Contains('\n') || ApiKey.Contains('\n') || ApiKey.Contains('\r'))
            throw new InvalidDataException("请填写模型名称，并检查 API Key 格式。");
        return uri;
    }
}
internal static class AiSettingsStore
{
    internal static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IndependentOffice", "ai-settings.json");
    private sealed record Stored(string Endpoint, string Model, string ProtectedKey);
    internal static void Save(string file, AiSettings settings)
    {
        settings.Validate();
        var key = settings.ApiKey.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(settings.ApiKey), null, DataProtectionScope.CurrentUser));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(new Stored(settings.Endpoint.Trim(), settings.Model.Trim(), key))); File.Move(temp,file,true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    internal static AiSettings Load(string file)
    {
        if (!File.Exists(file)) return new();
        var saved = JsonSerializer.Deserialize<Stored>(File.ReadAllText(file)) ?? throw new InvalidDataException("AI 设置文件为空。");
        if (saved.Endpoint == null || saved.Model == null || saved.ProtectedKey == null)
            throw new InvalidDataException("AI 设置文件字段不完整，请重新配置。");
        var key = saved.ProtectedKey.Length == 0 ? "" : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(saved.ProtectedKey),null,DataProtectionScope.CurrentUser));
        var result = new AiSettings(saved.Endpoint,saved.Model,key); result.Validate(); return result;
    }
}
internal sealed record AiMessage(string role, string content);
internal readonly record struct AiReply(string Text, IReadOnlyList<WebSource> Sources, string? WebNotice = null);
internal static class AiService
{
    // No automatic redirects: a server must not redirect the configured credential to another endpoint.
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(120) };
    // Web lookup uses a separate client. The bearer token is attached only to the chat endpoint below.
    internal static async Task<AiReply> ReplyAsync(AiSettings settings, IReadOnlyList<AiMessage> messages, bool online, string webQuestion, CancellationToken cancellation, HttpClient? modelClient = null, HttpClient? webClient = null)
    {
        var prepared = messages.ToList();
        IReadOnlyList<WebSource> sources = Array.Empty<WebSource>();
        string? notice = null;
        if (online)
        {
            cancellation.ThrowIfCancellationRequested();
            var lookup = await WebLookup.LookupAsync(webQuestion, cancellation, webClient);
            if (lookup.Sources.Count > 0 && lookup.ForModel.Length > 0)
            {
                sources = lookup.Sources;
                var last = prepared[^1];
                prepared[^1] = last with { content = last.content + "\n\n" + lookup.ForModel };
            }
            notice = lookup.Notice;
        }
        cancellation.ThrowIfCancellationRequested();
        return new(await CompleteAsync(settings, prepared, cancellation, modelClient), sources, notice);
    }
    internal static async Task<string> CompleteAsync(AiSettings settings, IReadOnlyList<AiMessage> messages, CancellationToken cancellation, HttpClient? client = null)
    {
        var uri = settings.Validate();
        if (messages.Count == 0 || messages.Count > 41 || messages.SumTextLength() > 100000)
            throw new InvalidDataException("对话过长，请开启新对话后重试。");
        using var request = new HttpRequestMessage(HttpMethod.Post,uri);
        if (settings.ApiKey.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",settings.ApiKey);
        request.Content = new StringContent(JsonSerializer.Serialize(new { model = settings.Model.Trim(), messages, stream = false, max_tokens = 4096 }),Encoding.UTF8,"application/json");
        using var response = await (client ?? Client).SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cancellation);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"AI 请求失败（HTTP {(int)response.StatusCode}），请检查接口、模型、密钥或额度。");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellation);
        using var output = new MemoryStream(); var buffer = new byte[8192]; int n;
        while ((n = await stream.ReadAsync(buffer,cancellation)) > 0)
        {
            if (output.Length+n > 2*1024*1024) throw new InvalidDataException("AI 响应过大，请缩小请求范围。");
            output.Write(buffer,0,n);
        }
        try
        {
            using var json = JsonDocument.Parse(output.ToArray());
            var text = json.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 60000) throw new InvalidDataException("AI 未返回可用文字，或文字超过 60000 字符。");
            return text;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        { throw new InvalidDataException("接口返回格式不兼容，请使用 Chat Completions 文字接口。"); }
    }
    private static int SumTextLength(this IReadOnlyList<AiMessage> messages)
    { int count=0; foreach(var m in messages) count += m.content.Length; return count; }
}
