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
    static WebLookup() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    private static readonly Regex Anchor = new("<a\\b([^>]*\\bresult__a\\b[^>]*)>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex BingBlock = new("<li\\b[^>]*\\bb_algo\\b[^>]*>(.*?)</li>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex BingLink = new("<a\\b[^>]*href\\s*=\\s*\"(https://[^\"]+)\"[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex Snippet = new("result__snippet\\b[^>]*>(.*?)</a>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex Href = new("href\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex Tags = new("<script\\b[^>]*>.*?</script>|<style\\b[^>]*>.*?</style>|<[^>]+>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex Title = new("<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline, TimeSpan.FromSeconds(1));
    private static readonly Regex Space = new("\\s+", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex UrlInText = new("https://[^\\s<>\"']+", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex WritingLead = new("^(?:请你|请|麻烦)?(?:帮我|给我|替我|帮忙)?写(?![撰实生法字作手照意本真])(?:一篇|一段|一份|一个)?", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex LengthLead = new(@"^(?:大约|大概|约)?\s*(?:\d{1,4}\s*个?\s*字|[零〇一二三四五六七八九十百千万两]{2,}\s*个?\s*字|[零〇一二三四五六七八九十百千万两]\s*个\s*字)(?:左右|以内|以上)?", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex TrailingLength = new(@"[，,。\s]*\d{1,4}\s*个?\s*字(?:左右|以内|以上)?\s*$", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex TrailingForm = new("的(?:报道|文章)\\s*$", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex LatinWord = new("[A-Za-z][A-Za-z0-9]{1,}", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex CjkRun = new("[\\u4e00-\\u9fff]{2,}", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex BaikeChar = new("^/item/(.)(?:/\\d+)?/?$", RegexOptions.None, TimeSpan.FromSeconds(1));
    private static readonly Regex MetaCharset = new("<meta\\b[^>]*charset\\s*=\\s*[\"']?\\s*([A-Za-z0-9_\\-]+)", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));
    private static readonly Regex MetaHttpCharset = new("<meta\\b[^>]*content\\s*=\\s*[\"'][^\"']*charset\\s*=\\s*([A-Za-z0-9_\\-]+)", RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    internal static async Task<WebLookupResult> LookupAsync(string question, CancellationToken cancellation, HttpClient? client = null)
    {
        if (string.IsNullOrWhiteSpace(question))
            return new(Array.Empty<WebSource>(), "", null);
        var http = client ?? Client;
        var direct = ExtractUrls(question).Take(2).ToList();
        var query = SearchQuery(question);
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
                : failure != null && failure.Contains("无关", StringComparison.Ordinal) ? "联网结果与提问无关，已直接询问模型。"
                : failure == null || failure.Contains("没有找到", StringComparison.Ordinal) ? "联网检索没有找到公开网页，已直接询问模型。"
                : "联网检索失败，已直接询问模型。";
            return new(Array.Empty<WebSource>(), "", notice);
        }
        return new(sources, Format(sources), null);
    }

    private static async Task<List<WebSource>> SearchAsync(HttpClient http, string query, CancellationToken cancellation)
    {
        Exception? last = null;
        bool irrelevant = false;
        foreach (var endpoint in Searches)
        {
            cancellation.ThrowIfCancellationRequested();
            try
            {
                var html = await ReadPublicAsync(http, new Uri(endpoint + Uri.EscapeDataString(query)), cancellation);
                var parsed = endpoint.Contains("bing.com", StringComparison.OrdinalIgnoreCase) ? ParseBing(html) : ParseDuck(html);
                if (parsed.Count == 0) { last = new InvalidDataException("联网检索没有找到公开网页。"); continue; }
                var found = KeepRelevant(parsed, query);
                if (found.Count == 0) { irrelevant = true; last = new InvalidDataException("联网检索到的网页与提问无关。"); continue; }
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
        if (irrelevant && (last == null || !last.Message.Contains("超时", StringComparison.Ordinal)))
            throw new InvalidDataException("联网检索到的网页与提问无关。");
        if (last != null) throw last;
        return new();
    }

    private static string SearchQuery(string question)
    {
        var original = StripUrls(question).Trim();
        if (original.Length > 180) original = original[..180];
        var lead = WritingLead.Match(original);
        if (!lead.Success) return original;
        var text = original[lead.Length..].TrimStart();
        var length = LengthLead.Match(text);
        if (length.Success) text = text[length.Length..].TrimStart();
        text = TrailingLength.Replace(text, "");
        text = TrailingForm.Replace(text, "").Trim().Trim('，', '。', '、', '：', ':', '；', ';', ' ');
        if (text.Length > 180) text = text[..180];
        if (!IsWeakQuery(text)) return text;
        return IsWeakQuery(original) ? "" : original;
    }

    private static bool IsWeakQuery(string text)
    {
        var compact = text.Trim();
        foreach (var mark in " \t\r\n，。！？、；：,.!?;\"'“”‘’（）()【】[]")
            compact = compact.Replace(mark.ToString(), "");
        return compact.Length < 2 || compact is "写" or "帮我写" or "请写";
    }

    private static List<WebSource> KeepRelevant(List<WebSource> found, string query)
    {
        var terms = TopicalTerms(query);
        var kept = new List<WebSource>();
        foreach (var source in found)
        {
            if (IsOffTopicDictionary(source, query)) continue;
            if (terms.Count > 0 && !SharesTopic(source, terms)) continue;
            kept.Add(source);
            if (kept.Count == 3) break;
        }
        return kept;
    }

    private static List<string> TopicalTerms(string query)
    {
        var terms = new List<string>();
        foreach (Match match in LatinWord.Matches(query)) terms.Add(match.Value);
        foreach (Match match in CjkRun.Matches(query))
        {
            var run = match.Value;
            for (int i = 0; i + 1 < run.Length; i++) terms.Add(run.Substring(i, 2));
        }
        return terms.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool SharesTopic(WebSource source, List<string> terms)
    {
        var blob = source.Title + "\n" + source.Excerpt + "\n" + Uri.UnescapeDataString(source.Url);
        return terms.Any(term => blob.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsOffTopicDictionary(WebSource source, string query)
    {
        if (query.Contains("字典", StringComparison.Ordinal) || query.Contains("拼音", StringComparison.Ordinal) || query.Contains("部首", StringComparison.Ordinal) || query.Contains("笔画", StringComparison.Ordinal) || query.Contains("笔顺", StringComparison.Ordinal) || query.Contains("zidian", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!Uri.TryCreate(source.Url, UriKind.Absolute, out var uri)) return false;
        var path = Uri.UnescapeDataString(uri.AbsolutePath);
        var location = uri.Host + path;
        if (location.Contains("zidian", StringComparison.OrdinalIgnoreCase) || location.Contains("zdic.", StringComparison.OrdinalIgnoreCase))
            return true;
        if (uri.Host.Contains("baike.baidu.com", StringComparison.OrdinalIgnoreCase) && BaikeChar.IsMatch(path))
            return true;
        var gloss = source.Title + source.Excerpt;
        var head = source.Title.Split('_', '-', '—', '|', ' ', '（', '(')[0].Trim();
        return head.Length <= 1 && gloss.Contains("拼音", StringComparison.Ordinal) && (gloss.Contains("部首", StringComparison.Ordinal) || gloss.Contains("笔画", StringComparison.Ordinal) || gloss.Contains("笔顺", StringComparison.Ordinal));
    }

    private static List<WebSource> ParseDuck(string html)
    {
        var found = new List<WebSource>();
        foreach (Match match in Anchor.Matches(html))
        {
            if (found.Count == 8) break;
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
        if (blocks.Count == 0) return found;
        foreach (Match block in blocks)
        {
            if (found.Count == 8) break;
            var region = block.Groups[1].Value;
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
        return Decode(output.ToArray(), response.Content.Headers.ContentType?.CharSet);
    }

    private static string Decode(byte[] bytes, string? headerCharset)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes);
        var name = CleanCharset(headerCharset) ?? MetaCharsetName(bytes);
        if (name != null && TryEncoding(name, out var declared)) return declared.GetString(bytes);
        if (IsUtf8(bytes)) return Encoding.UTF8.GetString(bytes);
        return TryEncoding("gb18030", out var gb18030) ? gb18030.GetString(bytes) : Encoding.UTF8.GetString(bytes);
    }

    private static string? CleanCharset(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var name = value.Trim().Trim('"').Trim('\'').Trim();
        return name.Length == 0 ? null : name;
    }

    private static string? MetaCharsetName(byte[] bytes)
    {
        var head = Encoding.Latin1.GetString(bytes, 0, Math.Min(bytes.Length, 4096));
        var meta = MetaCharset.Match(head);
        if (meta.Success) return meta.Groups[1].Value;
        meta = MetaHttpCharset.Match(head);
        return meta.Success ? meta.Groups[1].Value : null;
    }

    private static bool TryEncoding(string name, out Encoding encoding)
    {
        encoding = Encoding.UTF8;
        var key = name.Trim().ToLowerInvariant();
        try
        {
            encoding = key switch
            {
                "utf-8" or "utf8" => Encoding.UTF8,
                "gb18030" or "gbk" or "gb2312" or "gb-2312" or "x-gbk" => Encoding.GetEncoding("gb18030"),
                "big5" or "big5-hkscs" => Encoding.GetEncoding("big5"),
                "iso-8859-1" or "latin1" or "iso_8859-1" => Encoding.Latin1,
                _ => Encoding.GetEncoding(key)
            };
            return true;
        }
        catch (ArgumentException) { return false; }
    }

    private static bool IsUtf8(byte[] bytes)
    {
        try { _ = new UTF8Encoding(false, true).GetString(bytes); return true; }
        catch (DecoderFallbackException) { return false; }
    }

    private static string Format(IReadOnlyList<WebSource> sources)
    {
        var text = new StringBuilder("【公开网页摘录】以下网页只作可选参考。请先完成用户的请求；摘录确实相关时可以引用并注明来源。摘录无关、过时或不完整时，仍要按用户的要求直接完成，不要因为网页没有覆盖主题就拒绝写作或改答别的内容。不要编造摘录里没有的来源。\n");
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
