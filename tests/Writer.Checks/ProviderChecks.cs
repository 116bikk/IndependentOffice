using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using IndependentOffice.Writer;

internal static class ProviderChecks
{
    private static void Require(bool condition,string message) { if(!condition) throw new Exception(message); }
    private sealed class Handler(AiSettings expected):HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation)
        {
            Require(request.RequestUri==new Uri(expected.Endpoint),"Provider endpoint changed");
            Require(request.Headers.Authorization?.Parameter==expected.ApiKey,"Wrong provider credential");
            using var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellation));
            Require(body.RootElement.GetProperty("model").GetString()==expected.Model,"Provider model changed");
            return new(HttpStatusCode.OK) { Content=new StringContent("{\"choices\":[{\"message\":{\"content\":\"中文回复\"}}]}",Encoding.UTF8,"application/json") };
        }
    }
    internal static List<string> Run(string root)
    {
        var results=new List<string>(); var owner=new MainWindow();
        new System.Windows.Interop.WindowInteropHelper(owner).EnsureHandle();
        var dialog=new AiSettingsDialog(owner,new());
        Require(dialog.Value.Endpoint==AiProviders.All[0].Endpoint && dialog.Value.Model=="deepseek-flash" && dialog.Value.ApiKey=="","Empty settings did not default DeepSeek");
        dialog.Key.Password="synthetic-deepseek";
        dialog.Model.Text="existing-custom-model";
        dialog.Provider.SelectedItem=AiProviders.All[1];
        Require(dialog.Value==new AiSettings(AiProviders.All[1].Endpoint,"kimi-k3.1-pro",""),"Kimi prefill or credential isolation failed");
        dialog.Key.Password="synthetic-kimi";
        dialog.Provider.SelectedItem=AiProviders.All[2];
        Require(dialog.Value==new AiSettings(AiProviders.All[2].Endpoint,"qwen-plus",""),"Qwen prefill or credential isolation failed");
        dialog.Provider.SelectedItem=AiProviders.All[0];
        Require(dialog.Value.ApiKey=="synthetic-deepseek" && dialog.Value.Model=="existing-custom-model" && dialog.Endpoint.IsReadOnly,"Returning to provider lost draft or endpoint protection");
        results.Add("PASS: provider UI prefills official endpoint/model, isolates keys and preserves per-provider dialog drafts");
        var custom=new AiSettings("https://example.invalid/v1/chat/completions","legacy-model","synthetic-custom");
        var legacy=new AiSettingsDialog(owner,custom);
        Require(legacy.Value==custom && !legacy.Endpoint.IsReadOnly && Equals(legacy.Provider.SelectedItem,AiProviders.All[^1]),"Existing custom settings changed");
        Require(AiProviders.Detect(custom with {Endpoint="https://api.deepseek.com.evil.invalid/chat/completions"})==AiProviders.All[^1],"Lookalike host matched provider");
        Require(AiProviders.Detect(custom with {Endpoint="https://api.deepseek.com/chat/completions?other=1"})==AiProviders.All[^1],"Query endpoint matched preset");
        var existing=custom with {Endpoint=AiProviders.All[0].Endpoint};
        Require(new AiSettingsDialog(owner,existing).Value==existing,"Existing preset model/key changed");
        results.Add("PASS: legacy custom and provider settings preserved; lookalike and query endpoints stay custom");
        foreach(var provider in AiProviders.All.Take(3))
        {
            var settings=new AiSettings(provider.Endpoint,provider.Model,"synthetic-"+provider.Model);
            using var client=new HttpClient(new Handler(settings));
            Require(AiService.CompleteAsync(settings,new[]{new AiMessage("user","你好")},CancellationToken.None,client).GetAwaiter().GetResult()=="中文回复","Provider reply failed");
            var file=Path.Combine(root,provider.Model+".json"); AiSettingsStore.Save(file,settings);
            Require(AiSettingsStore.Load(file)==settings && !File.ReadAllText(file).Contains(settings.ApiKey),"Encrypted provider persistence failed");
        }
        results.Add("PASS: three provider requests route URL/model/Bearer correctly using mock HTTP; encrypted settings roundtrip");
        dialog.Close(); legacy.Close(); owner.Close(); return results;
    }
}
