using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using IndependentOffice.Writer;

internal static class AssistantChecks
{
    private static void Require(bool value,string message) { if(!value) throw new Exception(message); }
    private static string Capture(MainWindow w)=>JsonSerializer.Serialize(DocumentBridge.FromFlow(w.Editor.Document));
    private sealed class Handler(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> response):HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken c) => response(request,c); }
    internal static List<string> Desktop(string root)
    {
        var original=DocxStore.Load(Path.GetFullPath(Path.Combine(root,"../../ui/refresh-2026-10/界面体验.docx")));
        var blocks=original.Blocks.ToList(); var first=(TextParagraph)blocks[0]; var segments=first.Segments.ToList();
        segments[0]=segments[0] with {Text="连接成功"+segments[0].Text}; blocks[0]=first with {Segments=segments};
        var expected=original with {Blocks=blocks}; var actual=DocxStore.Load(Path.Combine(root,"desktop-ai.docx"));
        Require(JsonSerializer.Serialize(expected)==JsonSerializer.Serialize(actual),"Real AI desktop insertion/save changed other rich content");
        var window=new MainWindow();window.Editor.ApplyTemplate();window.LoadDocument(Path.Combine(root,"desktop-ai.docx"));
        Require(Capture(window)==JsonSerializer.Serialize(expected) && !window.WorkspaceDirty,"Real AI desktop artifact reopen differs");
        return new(){"PASS: real DeepSeek reply inserted and natively saved DOCX restores exact Chinese text, formatting, table, formula and paper without other edits"};
    }
    internal static List<string> Run(string root,bool verify)
    {
        var results=new List<string>(); var settingsFile=Path.Combine(root,"synthetic-settings.json");
        var settings=new AiSettings("https://example.invalid/v1/chat/completions","test-model","synthetic-test-key-not-a-secret");
        if(verify)
        {
            Require(AiSettingsStore.Load(settingsFile)==settings,"Fresh process lost encrypted AI settings");
            var file=Path.Combine(root,"ai-export.docx"); var window=new MainWindow(); window.Editor.ApplyTemplate(); window.LoadDocument(file);
            Require(DocumentBridge.FromFlow(window.Editor.Document).Paragraphs.Any(p=>p.Segments.Any(s=>s.Text.Contains("AI生成中文"))),"AI DOCX reopen lost inserted text");
            return new() { "PASS: fresh process decrypts synthetic per-user settings and restores AI-inserted Chinese DOCX" };
        }
        AiSettingsStore.Save(settingsFile,settings);
        Require(AiSettingsStore.Load(settingsFile)==settings && !File.ReadAllText(settingsFile).Contains(settings.ApiKey),"API key stored plaintext");
        results.Add("PASS: synthetic API key uses Windows current-user DPAPI and settings roundtrip without plaintext key");
        var badSettings=Path.Combine(root,"incomplete-settings.json");File.WriteAllText(badSettings,"{}");
        bool incomplete=false;try{AiSettingsStore.Load(badSettings);}catch(InvalidDataException){incomplete=true;}Require(incomplete,"Incomplete settings did not return actionable error");
        foreach(var url in new[]{"http://example.com/v1/chat/completions","https://user:pass@example.com/v1","https://example.com/path?key=bad","file:///D:/test"})
        { bool rejected=false; try{ (settings with {Endpoint=url}).Validate(); }catch(InvalidDataException){rejected=true;} Require(rejected,"Unsafe API endpoint accepted"); }
        Require((settings with {Endpoint="http://127.0.0.1:12345/v1/chat/completions"}).Validate().IsLoopback,"Loopback development endpoint rejected");
        results.Add("PASS: endpoint validation requires HTTPS except loopback and refuses URL credentials/query secrets");
        using(var client=new HttpClient(new Handler(async(request,c)=>{
            var body=await request.Content!.ReadAsStringAsync(c); using var json=JsonDocument.Parse(body);
            Require(request.RequestUri==new Uri(settings.Endpoint) && request.Headers.Authorization?.Parameter==settings.ApiKey,"Transport endpoint/key differs");
            Require(json.RootElement.GetProperty("model").GetString()=="test-model" && json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()=="写中文" && !body.Contains("正文秘密"),"Unexpected context sent");
            return new(HttpStatusCode.OK) {Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"AI生成中文\\n第二段\"}}]}",Encoding.UTF8,"application/json")};
        }))) Require(AiService.CompleteAsync(settings,new[]{new AiMessage("user","写中文")},CancellationToken.None,client).GetAwaiter().GetResult()=="AI生成中文\n第二段","Reply parser differs");
        results.Add("PASS: mocked Chat Completions transport sends exact endpoint/model/bearer/messages and parses Chinese response without implicit document context");
        foreach(var response in new[]{new HttpResponseMessage(HttpStatusCode.Unauthorized){Content=new StringContent(settings.ApiKey)},new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("invalid-json")},new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(new string('x',2*1024*1024+1))}})
        {
            using var client=new HttpClient(new Handler((_,_)=>Task.FromResult(response))); bool rejected=false;
            try{ AiService.CompleteAsync(settings,new[]{new AiMessage("user","test")},CancellationToken.None,client).GetAwaiter().GetResult(); }
            catch(Exception ex) when(ex is HttpRequestException or InvalidDataException){rejected=true;Require(!ex.Message.Contains(settings.ApiKey),"Server body leaked key");}
            Require(rejected,"Invalid/error/oversized response accepted");
        }
        results.Add("PASS: authentication errors, malformed JSON and responses over 2 MiB reject with bounded messages without echoing server secrets");
        using(var cancellation=new CancellationTokenSource(50))
        using(var client=new HttpClient(new Handler(async(_,c)=>{await Task.Delay(10000,c); return new(HttpStatusCode.OK);})))
        { bool canceled=false;try{AiService.CompleteAsync(settings,new[]{new AiMessage("user","test")},cancellation.Token,client).GetAwaiter().GetResult();}catch(OperationCanceledException){canceled=true;}Require(canceled,"Cancellation ignored"); }
        results.Add("PASS: AI request cancellation interrupts pending transport");
        var workspace=new DocumentWorkspace(false);var a=workspace.NewDocument(); var b=workspace.NewDocument(); a.Editor.ApplyTemplate();b.Editor.ApplyTemplate();
        a.Editor.Selection.Text="原有正文秘密";a.Editor.SelectAll(); var before=Capture(a); var selection=a.Editor.Selection.Text;
        Require(a.DocumentItems.Children.Count==2 && b.DocumentItems.Children.Count==2 && a.AiPanel.Visibility==Visibility.Visible,"Sidebar does not list live documents or default AI panel missing");
        a.ShowPageTools(); Require(a.PagePanel.Visibility==Visibility.Visible && a.AiPanel.Visibility==Visibility.Collapsed && Capture(a)==before,"Assistant tools changed content");
        a.AiTab.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));Require(a.Editor.Selection.Text==selection && a.AiIncludeSelection.IsChecked!=true && a.AiWeb.IsChecked!=true,"Assistant tabs lost selection or opt-in context enabled by default");
        results.Add("PASS: actual sidebar lists independent documents, AI/page tabs preserve editor selection and document context is opt-in");
        a.InsertAssistantText("AI生成中文\n第二段");var inserted=Capture(a);
        var insertedText=DocumentBridge.Text(a.Editor.Document.ContentStart,a.Editor.Document.ContentEnd);
        Require(insertedText.Contains("原有正文秘密") && insertedText.Contains("AI生成中文") && a.WorkspaceDirty && Capture(b)!=inserted,"Insertion replaced selected content or leaked to other document");
        a.Editor.Undo();Require(Capture(a)==before,"AI insertion not a single undo");a.Editor.Redo();Require(Capture(a)==inserted,"AI redo differs");
        results.Add("PASS: Chinese multi-paragraph AI insertion preserves selection text, is one undo/redo unit and stays within its document");
        var current=Path.Combine(root,"current.docx");a.SaveDocument(current);a.InsertAssistantText("新增");var dirty=Capture(a);var originalBytes=File.ReadAllBytes(current);var title=a.Title;
        a.ExportDocument(Path.Combine(root,"ai-export.docx"),"docx");
        Require(Capture(a)==dirty && a.WorkspaceDirty && a.Title==title && File.ReadAllBytes(current).SequenceEqual(originalBytes) && JsonSerializer.Serialize(DocxStore.Load(Path.Combine(root,"ai-export.docx")))==dirty,"DOCX export changed save state/source or lost content");
        results.Add("PASS: DOCX export matches live rich model without changing source bytes, current identity, dirty state or editor content");
        bool blocked=false;try{a.ExportDocument(current,"docx");}catch(IOException){blocked=true;}Require(blocked,"Export overwrote current source");
        var other=Path.Combine(root,"other.docx");b.SaveDocument(other);blocked=false;try{a.ExportDocument(other,"docx");}catch(IOException){blocked=true;}Require(blocked,"Export overwrote another open document");
        results.Add("PASS: export refuses current source and destinations belonging to another open document");
        var demo=DocxStore.Load(Path.GetFullPath(Path.Combine(root,"../../ui/refresh-2026-10/界面体验.docx")));
        var demoWindow=new MainWindow();demoWindow.Editor.ApplyTemplate();demoWindow.Editor.Document=DocumentBridge.ToFlow(demo);var richBefore=Capture(demoWindow);
        Require(demoWindow.ExportDocument(Path.Combine(root,"rich-a4.pdf"),"pdf")==1 && Capture(demoWindow)==richBefore,"Rich A4 PDF wrong page count or changed editor");
        var a3=demo with {Page=demo.Page with {WidthTwips=23811,HeightTwips=16838}};
        Require(PdfExporter.Save(Path.Combine(root,"rich-a3-landscape.pdf"),a3)==1,"Landscape PDF count differs");
        var objects=DocxStore.Load(Path.GetFullPath(Path.Combine(root,"../pages/page-seed.docx")));
        Require(PdfExporter.Save(Path.Combine(root,"objects.pdf"),objects)==1,"Picture/table/equation PDF export differs");
        var paragraphs=Enumerable.Range(1,130).Select(i=>new TextParagraph(ParagraphAlignment.Left,new(){new($"第{i}段 多页中文导出：保留每一行内容。",i%5==0,FontSizePoints:14)},SpaceAfter:10)).Cast<DocumentBlock>().ToArray();
        Require(PdfExporter.Save(Path.Combine(root,"multipage.pdf"),TextDocument.FromBlocks(paragraphs))>2,"Long PDF was not paginated");
        results.Add("PASS: real WPF pagination exports rich A4 and A3 landscape plus multi-page Chinese PDF without mutating the editor");
        var locked=Path.Combine(root,"locked.pdf");File.WriteAllText(locked,"original");using(var held=new FileStream(locked,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
        {blocked=false;try{PdfExporter.Save(locked,demo);}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){blocked=true;}Require(blocked,"Locked PDF export unexpectedly succeeded");}
        Require(File.ReadAllText(locked)=="original" && Directory.GetFiles(root,"*.tmp").Length==0,"Failed PDF export lost file or left temp");
        results.Add("PASS: failed PDF destination replacement preserves prior bytes and cleans temporary output");
        var searchHtml="<html><a class=\"result__a\" href=\"https://duckduckgo.com/l/?uddg=https%3A%2F%2Fexample.com%2Fnews&amp;rut=1\">示例新闻</a><a class=\"result__snippet\" href=\"https://example.com/news\">这是公开摘要。</a></html>";
        var pageHtml="<html><title>示例新闻</title><p>公开网页里的可核对事实。</p></html>";
        int webCalls=0, modelCalls=0;
        using var web=new HttpClient(new Handler(async(request,_)=>{
            webCalls++;
            Require(request.Headers.Authorization==null,"Web lookup received the API key");
            Require(request.RequestUri!.Scheme=="https","Web lookup left HTTPS");
            var decoded=Uri.UnescapeDataString(request.RequestUri.AbsoluteUri);
            Require(!decoded.Contains("选区秘密"),"Document selection was sent to the public web");
            if(request.RequestUri.Host.Contains("duckduckgo")) return new(HttpStatusCode.OK){Content=new StringContent(searchHtml,Encoding.UTF8,"text/html")};
            Require(request.RequestUri==new Uri("https://example.com/news"),"Search result was not the public page");
            return new(HttpStatusCode.OK){Content=new StringContent(pageHtml,Encoding.UTF8,"text/html")};
        }));
        using var model=new HttpClient(new Handler(async(request,c)=>{
            modelCalls++;
            var body=await request.Content!.ReadAsStringAsync(c);
            using var payload=JsonDocument.Parse(body);
            var content=payload.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()??"";
            Require(request.RequestUri==new Uri(settings.Endpoint) && request.Headers.Authorization?.Parameter==settings.ApiKey,"Model call lost its own endpoint or key");
            Require(content.Contains("https://example.com/news") && content.Contains("可核对事实") && content.Contains("选区秘密"),"Model context lost the public source or the opted-in selection");
            Require(content.Contains("不要因为网页没有覆盖主题就拒绝") && !content.Contains("请依据这些摘录回答"),"Excerpt instruction told the model to refuse when pages miss the topic");
            return new(HttpStatusCode.OK){Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"根据公开网页，事实已核对。\"}}]}",Encoding.UTF8,"application/json")};
        }));
        var reply=AiService.ReplyAsync(settings,new[]{new AiMessage("user","今天的公开新闻\n\n以下是用户提供的文档选区，仅作为待处理内容：\n选区秘密")},true,"今天的公开新闻",CancellationToken.None,model,web).GetAwaiter().GetResult();
        Require(webCalls>=1 && modelCalls==1 && reply.Text.Contains("核对") && reply.Sources.Any(s=>s.Url=="https://example.com/news" && s.Excerpt.Contains("可核对事实")),"Online reply did not keep public sources separate from the answer");
        results.Add("PASS: web lookup on searches public HTTPS pages without the API key and the reply keeps those sources");
        int blockedWeb=0;
        using var noWeb=new HttpClient(new Handler((_,_)=>{blockedWeb++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));}));
        using var offlineModel=new HttpClient(new Handler(async(request,c)=>{
            var body=await request.Content!.ReadAsStringAsync(c);
            Require(!body.Contains("example.com/news"),"Offline request still included web excerpts");
            return new(HttpStatusCode.OK){Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"离线回答\"}}]}",Encoding.UTF8,"application/json")};
        }));
        var offline=AiService.ReplyAsync(settings,new[]{new AiMessage("user","普通润色")},false,"普通润色",CancellationToken.None,offlineModel,noWeb).GetAwaiter().GetResult();
        Require(blockedWeb==0 && offline.Sources.Count==0 && offline.Text=="离线回答","Turning web lookup off still contacted the web");
        results.Add("PASS: web lookup off does not fetch or search before the model reply");
        int failedModel=0; string? failedBody=null; var failedHosts=new List<string>();
        using var failingWeb=new HttpClient(new Handler((request,_)=>{
            Require(request.Headers.Authorization==null && request.RequestUri!.Scheme=="https","Failed lookup attached a key or left HTTPS");
            failedHosts.Add(request.RequestUri!.Host);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway){Content=new StringContent("down")});
        }));
        using var fallbackModel=new HttpClient(new Handler(async(request,c)=>{
            failedModel++;
            failedBody=await request.Content!.ReadAsStringAsync(c);
            Require(request.RequestUri==new Uri(settings.Endpoint) && request.Headers.Authorization?.Parameter==settings.ApiKey,"Fallback model call lost its endpoint or key");
            return new(HttpStatusCode.OK){Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"未检索到网页，直接回答。\"}}]}",Encoding.UTF8,"application/json")};
        }));
        var failed=AiService.ReplyAsync(settings,new[]{new AiMessage("user","今天的新闻")},true,"今天的新闻",CancellationToken.None,fallbackModel,failingWeb).GetAwaiter().GetResult();
        using var failedJson=JsonDocument.Parse(failedBody ?? "{}");
        var failedContent=failedJson.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()??"";
        Require(failedModel==1 && failedHosts.Any(h=>h.Contains("duckduckgo")) && failedHosts.Any(h=>h.Contains("bing")) && failed.Sources.Count==0 && failed.Text=="未检索到网页，直接回答。" && failed.WebNotice!=null && failed.WebNotice.Contains("已直接询问模型") && !failed.WebNotice.Contains("没有把提问发给模型") && failedContent=="今天的新闻" && !failedContent.Contains("公开网页摘录"),"A failed web lookup did not try another search or fall back to the original question");
        int timedModel=0;
        using var timingOut=new HttpClient(new Handler((_,_)=>throw new TaskCanceledException()));
        using var timedModelClient=new HttpClient(new Handler((_,_)=>{
            timedModel++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"超时后的模型回答。\"}}]}",Encoding.UTF8,"application/json")});
        }));
        var timed=AiService.ReplyAsync(settings,new[]{new AiMessage("user","今天的新闻")},true,"今天的新闻",CancellationToken.None,timedModelClient,timingOut).GetAwaiter().GetResult();
        Require(timedModel==1 && timed.Sources.Count==0 && timed.Text=="超时后的模型回答。" && timed.WebNotice=="联网检索超时，已直接询问模型。","A timed-out lookup did not ask the model with an empty source list");
        results.Add("PASS: a failed or timed-out web lookup still asks the model once, keeps sources empty, and says the question was sent");
        var topicPrompt="写100字未来ai的发展，社会会变成怎么样";
        var mixedHtml="<html><a class=\"result__a\" href=\"https://baike.baidu.com/item/%E5%86%99/4944503\">写</a><a class=\"result__snippet\" href=\"https://baike.baidu.com/item/%E5%86%99\">拼音部首笔画笔顺</a><a class=\"result__a\" href=\"https://www.hanyuguoxue.com/zidian/zi-20889\">写</a><a class=\"result__snippet\">汉语字典</a><a class=\"result__a\" href=\"https://www.hgcha.com/zidian/158e8c1f.html\">写</a><a class=\"result__snippet\">字典</a><a class=\"result__a\" href=\"https://example.com/future-ai\">未来AI的发展与社会</a><a class=\"result__snippet\">人工智能如何改变社会</a></html>";
        var gbkPage=new byte[]{60,104,116,109,108,62,60,104,101,97,100,62,60,109,101,116,97,32,99,104,97,114,115,101,116,61,34,103,98,107,34,62,60,47,104,101,97,100,62,60,116,105,116,108,101,62,206,180,192,180,200,203,185,164,214,199,196,220,60,47,116,105,116,108,101,62,60,112,62,201,231,187,225,183,162,213,185,60,47,112,62,60,47,104,116,109,108,62};
        string TopicQuery(Uri uri){var raw=Uri.UnescapeDataString(uri.Query).TrimStart('?');foreach(var part in raw.Split('&')){var pair=part.Split('=',2);if(pair.Length==2 && pair[0]=="q")return pair[1];}return "";}
        int topicModel=0; string? topicBody=null; var topicUrls=new List<string>();
        using var topicWeb=new HttpClient(new Handler((request,_)=>{
            Require(request.Headers.Authorization==null && request.RequestUri!.Scheme=="https","Topic lookup attached a key or left HTTPS");
            topicUrls.Add(request.RequestUri!.AbsoluteUri);
            var query=TopicQuery(request.RequestUri!);
            if(request.RequestUri.Host.Contains("duckduckgo")){
                Require(query.Contains("未来") && query.Contains("ai",StringComparison.OrdinalIgnoreCase) && query!="写" && !query.StartsWith("写"),"Writing prompt was searched as the character 写");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(mixedHtml,Encoding.UTF8,"text/html")});
            }
            Require(request.RequestUri.Host=="example.com","Topic lookup fetched a dictionary page");
            var page=new HttpResponseMessage(HttpStatusCode.OK){Content=new ByteArrayContent(gbkPage)};
            page.Content.Headers.ContentType=new MediaTypeHeaderValue("text/html");
            return Task.FromResult(page);
        }));
        using var topicModelClient=new HttpClient(new Handler(async(request,c)=>{
            topicModel++; topicBody=await request.Content!.ReadAsStringAsync(c);
            return new(HttpStatusCode.OK){Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"一百字的未来社会。\"}}]}",Encoding.UTF8,"application/json")};
        }));
        var topical=AiService.ReplyAsync(settings,new[]{new AiMessage("user",topicPrompt)},true,topicPrompt,CancellationToken.None,topicModelClient,topicWeb).GetAwaiter().GetResult();
        using var topicJson=JsonDocument.Parse(topicBody ?? "{}");
        var topicContent=topicJson.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()??"";
        Require(topicModel==1 && topical.Sources.Count==1 && topical.Sources[0].Url=="https://example.com/future-ai" && topical.Sources[0].Excerpt.Contains("未来人工智能") && topical.Sources[0].Excerpt.Contains("社会发展"),"On-topic page was dropped or the GBK page was misread");
        Require(!topical.Sources.Any(s=>s.Url.Contains("baike") || s.Url.Contains("zidian")) && !topicUrls.Any(u=>u.Contains("baike") || u.Contains("zidian") || u.Contains("bing.com")),"Dictionary pages about 写 were kept or Bing was used before a relevant DuckDuckGo hit");
        Require(topicContent.Contains(topicPrompt) && topicContent.Contains("不要因为网页没有覆盖主题就拒绝") && !topicContent.Contains("请依据这些摘录回答") && !topicContent.Contains("拼音") && !topicContent.Contains("zidian"),"Writing prompt attached dictionary excerpts or a refusal instruction");
        var rocketPrompt="帮我写一篇刚刚spacex成功回收火箭的报道";
        var rocketHtml="<html><a href=\"https://www.hgcha.com/zidian/158e8c1f.html\">写</a><li class=\"b_algo\"><h2><a href=\"https://example.com/rocket\">SpaceX成功回收火箭</a></h2><p>火箭成功回收。</p></li></html>";
        var rocketUrls=new List<string>();
        using var rocketWeb=new HttpClient(new Handler((request,_)=>{
            Require(request.Headers.Authorization==null && request.RequestUri!.Scheme=="https","Rocket lookup attached a key or left HTTPS");
            rocketUrls.Add(request.RequestUri!.AbsoluteUri);
            var query=TopicQuery(request.RequestUri!);
            if(request.RequestUri.Host.Contains("duckduckgo")){
                Require(query.Contains("spacex",StringComparison.OrdinalIgnoreCase) && query.Contains("火箭") && !query.Contains("写") && !query.EndsWith("的报道"),"Rocket writing prompt was not searched as the recovery itself");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("<html></html>",Encoding.UTF8,"text/html")});
            }
            if(request.RequestUri.Host.Contains("bing")){
                Require(query.Contains("spacex",StringComparison.OrdinalIgnoreCase) && query.Contains("火箭") && !query.Contains("写"),"Bing fallback searched the writing verb");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(rocketHtml,Encoding.UTF8,"text/html")});
            }
            Require(request.RequestUri==new Uri("https://example.com/rocket"),"Bing parser kept a nav or dictionary link");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("<html><title>SpaceX成功回收火箭</title><p>火箭已经成功回收。</p></html>",Encoding.UTF8,"text/html")});
        }));
        using var rocketModel=new HttpClient(new Handler((_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"回收报道。\"}}]}",Encoding.UTF8,"application/json")})));
        var rocket=AiService.ReplyAsync(settings,new[]{new AiMessage("user",rocketPrompt)},true,rocketPrompt,CancellationToken.None,rocketModel,rocketWeb).GetAwaiter().GetResult();
        Require(rocket.Sources.Count==1 && rocket.Sources[0].Url=="https://example.com/rocket" && rocket.Sources[0].Excerpt.Contains("成功回收") && !rocketUrls.Any(u=>u.Contains("zidian") || u.Contains("hgcha")),"Bing organic result was dropped or a dictionary widget was fetched");
        results.Add("PASS: writing prompts search the topic, drop character-dictionary hits, and still let the model write");
        var dictionaryHtml="<html><li class=\"b_algo\"><a class=\"result__a\" href=\"https://baike.baidu.com/item/%E5%86%99/4944503\">写</a><a class=\"result__snippet\">拼音部首笔画笔顺</a></li><li class=\"b_algo\"><a class=\"result__a\" href=\"https://www.hanyuguoxue.com/zidian/zi-20889\">写</a><a class=\"result__snippet\">汉语字典</a></li><li class=\"b_algo\"><a class=\"result__a\" href=\"https://www.hgcha.com/zidian/158e8c1f.html\">写</a><a class=\"result__snippet\">字典</a></li><li class=\"b_algo\"><a class=\"result__a\" href=\"https://baike.baidu.com/item/写\">写</a><a class=\"result__snippet\">拼音</a></li></html>";
        int dictionaryModel=0; string? dictionaryBody=null;
        using var dictionaryWeb=new HttpClient(new Handler((request,_)=>{
            Require(request.Headers.Authorization==null && request.RequestUri!.Scheme=="https","Dictionary lookup attached a key or left HTTPS");
            var query=TopicQuery(request.RequestUri!);
            Require(query.Contains("未来") && query.Contains("ai",StringComparison.OrdinalIgnoreCase) && query!="写","Off-topic lookup searched the character 写");
            if(request.RequestUri!.Host.Contains("duckduckgo") || request.RequestUri.Host.Contains("bing"))
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(dictionaryHtml,Encoding.UTF8,"text/html")});
            throw new InvalidDataException("Off-topic dictionary page was fetched: "+request.RequestUri);
        }));
        using var dictionaryModelClient=new HttpClient(new Handler(async(request,c)=>{
            dictionaryModel++; dictionaryBody=await request.Content!.ReadAsStringAsync(c);
            return new(HttpStatusCode.OK){Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"直接写成一百字。\"}}]}",Encoding.UTF8,"application/json")};
        }));
        var unrelated=AiService.ReplyAsync(settings,new[]{new AiMessage("user",topicPrompt)},true,topicPrompt,CancellationToken.None,dictionaryModelClient,dictionaryWeb).GetAwaiter().GetResult();
        using var dictionaryJson=JsonDocument.Parse(dictionaryBody ?? "{}");
        var dictionaryContent=dictionaryJson.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()??"";
        Require(dictionaryModel==1 && unrelated.Sources.Count==0 && unrelated.Text=="直接写成一百字。" && unrelated.WebNotice!=null && unrelated.WebNotice.Contains("无关") && unrelated.WebNotice.Contains("已直接询问模型") && dictionaryContent==topicPrompt && !dictionaryContent.Contains("公开网页摘录") && !dictionaryContent.Contains("拼音") && !dictionaryContent.Contains("zidian") && !dictionaryContent.Contains("baike"),"Off-topic dictionary hits were attached or the model was not asked");
        results.Add("PASS: only off-topic dictionary hits still ask the model once with the original question and an empty source list");
        a.ChatHistoryDirectory=Path.Combine(root,"web-chat"); a.BeginNewChat();
        a.CompleteChatExchange("今天的公开新闻","今天的公开新闻","根据公开网页，事实已核对。",reply.Sources.ToList());
        var shown=new List<string>();
        void Walk(DependencyObject node)
        {
            if(node is TextBlock block && block.Text!=null) shown.Add(block.Text);
            foreach(var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>()) Walk(child);
        }
        Walk(a.AiMessages);
        Require(shown.Any(t=>t.Contains("https://example.com/news")) && !Capture(a).Contains("example.com"),"Sidebar hid the source or wrote it into the document");
        a.CompleteChatExchange("今天的新闻","今天的新闻","未检索到网页，直接回答。",null,"联网检索超时，已直接询问模型。");
        shown.Clear(); Walk(a.AiMessages);
        Require(shown.Any(t=>t.Contains("联网检索超时，已直接询问模型。")) && a.AiStatus.Text.Contains("联网检索超时，已直接询问模型。") && !Capture(a).Contains("联网检索超时"),"Sidebar hid the lookup notice or wrote it into the document");
        results.Add("PASS: sidebar shows web sources and a failed-lookup notice without inserting either into the document");
        return results;
    }
}
