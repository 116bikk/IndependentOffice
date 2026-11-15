using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace IndependentOffice.Writer;

internal sealed record WebSource(string Title, string Url, string Excerpt);
internal sealed record WebLookupResult(IReadOnlyList<WebSource> Sources, string ForModel, string? Notice);

// Public-web lookup that never sees the chat API key. Redirects are followed
// only when the next hop is still public HTTPS; the credentialed client stays separate.
internal static class WebLookup
{
    private static readonly string[] Searches = {
        "https://html.duckduckgo.com/html/?q=",
        "https://www.bing.com/search?q="
    };
    private const string Agent = "IndependentOffice-Writer/1.0 (public page lookup)";
    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly Regex Anchor = new("<a\\b([^>]*\\bresult__a\\b[^>]*)>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex BingBlock = new("<li\\b[^>]*\\bb_algo\\b[^>]*>(.*?)</li>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex BingLink = new("<a\\b[^>]*href\\s*=\\s*\"(https://[^\"]+)\"[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex Snippet = new("result__snippet\\b[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex Href = new("href\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex Tags = new("<script\\b[^>]*>.*?</script>|<style\\b[^>]*>.*?</style>|<[^>]+>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex Title = new("<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex Space = new("\\s+", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex UrlInText = new("https://[^\\s<>\"']+", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    internal static async Task<WebLookupResult> LookupAsync(string question, CancellationToken cancellation, HttpClient? client = null)
    {
        if (string.IsNullOrWhiteSpace(question))
            return new(Array.Empty<WebSource>(), "", null);
        var http = client ?? Client;
        var direct = ExtractUrls(question).Take(2).ToList();
        var query = StripUrls(question).Trim();
        if (query.Length > 180) query = query[..180];
        var sources = new List<WebSource>();
        string? failure = null;
        if (query.Length > 0)
        {
            try { sources.AddRange(await SearchAsync(http, query, cancellation)); }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            { failure = "联网检索超时。"; }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException)
            { failure = ex.Message; }
        }
        foreach (var url in direct)
        {
            if (sources.Any(s => s.Url == url)) continue;
            try { sources.Add(await FetchPageAsync(http, url, cancellation)); }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            { failure ??= "联网检索超时。"; }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException)
            { failure ??= ex.Message; }
        }
        if (sources.Count == 0)
        {
            var notice = failure != null && failure.Contains("超时", StringComparison.Ordinal) ? "联网检索超时，已直接询问模型。"
                : failure == null || failure.Contains("没有找到", StringComparison.Ordinal) ? "联网检索没有找到公开网页，已直接询问模型。"
                : "联网检索失败，已直接询问模型。";
            return new(Array.Empty<WebSource>(), "", notice);
        }
        return new(sources, Format(sources), null);
    }

    private static async Task<List<WebSource>> SearchAsync(HttpClient http, string query, CancellationToken cancellation)
    {
        Exception? last = null;
        foreach (var endpoint in Searches)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var html = await ReadPublicAsync(http, new Uri(endpoint + Uri.EscapeDataString(query)), cancellation);
                var found = endpoint.Contains("bing.com", StringComparison.OrdinalIgnoreCase) ? ParseBing(html) : ParseDuck(html);
                if (found.Count == 0) { last = new InvalidDataException("联网检索没有找到公开网页。"); continue; }
                try
                {
                    var page = await FetchPageAsync(http, found[0].Url, cancellation);
                    found[0] = page with { Title = page.Title.Length > 0 ? page.Title : found[0].Title };
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException) { }
                return found;
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            { last = new InvalidDataException("联网检索超时。"); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or IOException)
            { last = ex; }
        }
        if (last != null) throw last;
        return new();
    }

    private static List<WebSource> ParseDuck(string html)
    {
        var found = new List<WebSource>();
        foreach (Match match in Anchor.Matches(html))
        {
            if (found.Count == 3) break;
            var href = Href.Match(match.Groups[1].Value);
            if (!href.Success) continue;
            var target = Unwrap(WebUtility.HtmlDecode(href.Groups[1].Value));
            if (!IsPublicHttps(target)) continue;
            var title = Clean(match.Groups[2].Value);
            if (title.Length == 0) title = target;
            var snippet = "";
            var after = Snippet.Match(html, match.Index + match.Length);
            if (after.Success && after.Index < match.Index + 1200) snippet = Clean(after.Groups[1].Value);
            if (snippet.Length == 0) snippet = title;
            found.Add(new(Trim(title, 160), target, Trim(snippet, 500)));
        }
        return found;
    }

    private static List<WebSource> ParseBing(string html)
    {
        var found = new List<WebSource>();
        var blocks = BingBlock.Matches(html);
        IEnumerable<string> regions = blocks.Count > 0 ? blocks.Select(match => match.Groups[1].Value) : new[] { html };
        foreach (var region in regions)
        {
            if (found.Count == 3) break;
            foreach (Match link in BingLink.Matches(region))
            {
                var target = Unwrap(WebUtility.HtmlDecode(link.Groups[1].Value));
                if (!IsPublicHttps(target) || target.Contains("bing.com", StringComparison.OrdinalIgnoreCase)) continue;
                var title = Clean(link.Groups[2].Value);
                if (title.Length == 0) title = target;
                var snippet = Clean(region);
                if (snippet.Length == 0) snippet = title;
                found.Add(new(Trim(title, 160), target, Trim(snippet, 500)));
                break;
            }
        }
        return found;
    }

    private static async Task<WebSource> FetchPageAsync(HttpClient http, string url, CancellationToken cancellation)
    {
        var html = await ReadPublicAsync(http, new Uri(url), cancellation);
        var title = Title.Match(html);
        var name = title.Success ? Clean(title.Groups[1].Value) : url;
        if (name.Length == 0) name = url;
        return new(Trim(name, 160), url, Trim(Clean(html), 800));
    }

    private static async Task<string> ReadPublicAsync(HttpClient http, Uri uri, CancellationToken cancellation, int hops = 0)
    {
        if (!IsPublicHttps(uri.AbsoluteUri)) throw new InvalidDataException("只检索公网 HTTPS 页面。");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("User-Agent", Agent);
        request.Headers.Accept.ParseAdd("text/html,text/plain;q=0.9");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
        if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
        {
            if (hops >= 3) throw new InvalidDataException("网页跳转次数过多。");
            var location = response.Headers.Location ?? throw new InvalidDataException("网页跳转缺少地址。");
            var next = location.IsAbsoluteUri ? location : new Uri(uri, location);
            if (!IsPublicHttps(next.AbsoluteUri)) throw new InvalidDataException("网页跳转到了不受支持的地址。");
            return await ReadPublicAsync(http, next, cancellation, hops + 1);
        }
        if (!response.IsSuccessStatusCode) throw new InvalidDataException($"网页读取失败（HTTP {(int)response.StatusCode}）。");
        await using var stream = await response.Content.ReadAsStreamAsync(cancellation);
        using var output = new MemoryStream();
        var buffer = new byte[8192]; int n;
        while ((n = await stream.ReadAsync(buffer, cancellation)) > 0)
        {
            if (output.Length + n > 512 * 1024) break;
            output.Write(buffer, 0, n);
        }
        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static string Format(IReadOnlyList<WebSource> sources)
    {
        var text = new StringBuilder("【公开网页摘录】请依据这些摘录回答，并在回答中注明用到的来源。摘录没有覆盖的实时事实请直接说明未查到。\n");
        for (int i = 0; i < sources.Count; i++)
            text.Append($"\n[{i + 1}] {sources[i].Title}\n{sources[i].Url}\n{sources[i].Excerpt}\n");
        return text.ToString();
    }

    private static IEnumerable<string> ExtractUrls(string text)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in UrlInText.Matches(text))
        {
            var url = Unwrap(match.Value.TrimEnd('.', ',', ')', ']', '。', '，'));
            if (!IsPublicHttps(url) || !seen.Add(url)) continue;
            yield return url;
        }
    }

    private static string StripUrls(string text) => UrlInText.Replace(text, " ");

    private static string Unwrap(string href)
    {
        if (!Uri.TryCreate(href, UriKind.Absolute, out var uri)) return href;
        if (!uri.Host.EndsWith("duckduckgo.com", StringComparison.OrdinalIgnoreCase)) return href;
        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var pair = part.Split('=', 2);
            if (pair.Length == 2 && pair[0] == "uddg") return Uri.UnescapeDataString(pair[1]);
        }
        return href;
    }

    private static bool IsPublicHttps(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.UserInfo.Length > 0 || uri.IsLoopback)
            return false;
        if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return false;
        if (uri.HostNameType == UriHostNameType.IPv4 && IPAddress.TryParse(uri.Host, out var ip))
        {
            var b = ip.GetAddressBytes();
            if (b[0] is 10 or 127 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254) || b[0] == 0)
                return false;
        }
        return uri.Host.Contains('.');
    }

    private static string Clean(string html)
    {
        string text;
        try { text = Tags.Replace(html, " "); }
        catch (RegexMatchTimeoutException) { text = html; }
        return WebUtility.HtmlDecode(text).Replace('\u00a0', ' ');
    }

    private static string Trim(string text, int limit)
    {
        string compact;
        try { compact = Space.Replace(text, " ").Trim(); }
        catch (RegexMatchTimeoutException) { compact = text.Trim(); }
        return compact.Length <= limit ? compact : compact[..limit];
    }
}
