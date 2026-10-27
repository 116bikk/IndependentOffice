using System;
using System.Linq;

namespace IndependentOffice.Writer;

internal sealed record AiProvider(string Name, string Endpoint, string Model)
{
    public override string ToString() => Name;
}

internal static class AiProviders
{
    // Official mainland Chat Completions endpoints, checked 2026-10-27.
    internal static readonly AiProvider[] All = {
        new("DeepSeek", "https://api.deepseek.com/chat/completions", "deepseek-flash"),
        new("Kimi · 月之暗面", "https://api.moonshot.cn/v1/chat/completions", "kimi-k3.1-pro"),
        new("通义千问 · 中国内地", "https://dashscope.aliyuncs.com/compatible-mode/v1/chat/completions", "qwen-plus"),
        new("自定义兼容接口", "", "")
    };
    internal static AiProvider Detect(AiSettings settings) => All.FirstOrDefault(p =>
        p.Endpoint.Length > 0 && Uri.TryCreate(settings.Endpoint, UriKind.Absolute, out var uri) &&
        uri == new Uri(p.Endpoint)) ?? All[^1];
}
