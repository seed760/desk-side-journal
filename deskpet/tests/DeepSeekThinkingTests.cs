using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using ZhihuPet;

internal static class DeepSeekThinkingTests
{
    private static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
    private static void Check(bool pass,string reason) { if (!pass) throw new Exception(reason); }

    // Capture the exact chat-completions payload as it leaves the service. The handler stays offline.
    private sealed class Capture : HttpMessageHandler
    {
        internal Dictionary<string,object> Last;
        internal int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Calls++;
            Last=Json.Deserialize<Dictionary<string,object>>(await request.Content.ReadAsStringAsync());
            var content=Last.ContainsKey("response_format") ? "{\"reply\":\"书签放好了。\",\"feeling\":null,\"rapport\":null}" : "书签放好了。";
            string body=Json.Serialize(new {choices=new[]{new{message=new{content=content,reasoning_content="synthetic hidden field"}}}});
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body,Encoding.UTF8,"application/json")};
        }
        internal string Type { get { return (string)((Dictionary<string,object>)Last["thinking"])["type"]; } }
    }

    private static async Task Verify(string root,Capture capture)
    {
        var pet=new CompanionService("同桌。",root);
        pet.StopMemoryLearning();
        var current=pet.ActiveProfile;
        Check(current.ThinkingMode=="max" && DeepSeekThinking.Mode(null)=="high","Fresh installs use max and legacy settings without an explicit choice retain high");
        pet.SaveProfile(current.Id,current.Name,current.BaseUrl,current.Model,"local-fixture-credential",true);
        var ordinary=await pet.SendTurnAsync("今天我把书签剪好了。",CancellationToken.None,DateTime.UtcNow,null);
        Check(ordinary.Content=="书签放好了。" && capture.Type=="enabled" && (string)capture.Last["reasoning_effort"]=="max",
            "A fresh official text turn explicitly uses max; internal model text is never displayed");
        pet.SaveProfileWithThinking(current.Id,current.Name,current.BaseUrl,current.Model,null,true,"max");
        var model=pet.GetModelTaskProfile();
        await pet.RunModelTaskAsync(model,"写一句短消息。","测试素材",200,CancellationToken.None,true);
        Check(capture.Type=="enabled" && (string)capture.Last["reasoning_effort"]=="max" &&
            (int)capture.Last["max_tokens"]>16000,"The proactive writer receives the saved setting and enough reasoning space");
        await pet.RunModelTaskAsync(model,"提取短字段。","测试素材",200,CancellationToken.None);
        Check(capture.Type=="disabled" && !capture.Last.ContainsKey("reasoning_effort") && (int)capture.Last["max_tokens"]==200,
            "Mechanical extraction keeps the small response limit");
        var reopened=new CompanionService("同桌。",root);
        Check(reopened.ActiveProfile.ThinkingMode=="max" && !reopened.History.Any(t=>t.Content.Contains("synthetic hidden field")),
            "Choice persists, hidden model reasoning does not");
        foreach (string mode in new[]{"low","off"}) {
            pet.SetThinkingMode(current.Id,mode);
            var nextLaunch = new CompanionService("同桌。",root);
            await nextLaunch.SendTurnAsync("那张书签还在。",CancellationToken.None,DateTime.UtcNow,null);
            Check(mode=="off" ? capture.Type=="disabled" && !capture.Last.ContainsKey("reasoning_effort") :
                capture.Type=="enabled" && (string)capture.Last["reasoning_effort"]=="low","Other user settings reach the API");
        }
        var alternate = pet.SaveProfile(null,"另一份 DeepSeek",current.BaseUrl,current.Model,null,false);
        pet.SetThinkingMode(alternate,"max");
        Check(pet.ActiveProfile.Id==current.Id && pet.ActiveProfile.ThinkingMode=="off" &&
            pet.Profiles.Single(a=>a.Id==alternate).ThinkingMode=="max","Editing an inactive profile never activates it or changes the active profile's effort");
        var preference=DesktopPreferences.Load(root);
        preference.ModelAgenda=false; preference.Save(root);
        const string assignment="明天汇报前准备项目资料，下周一交设计稿。";
        int before=capture.Calls;
        var local=await AgendaParser.ParseAsync(pet,assignment,BeijingTime.Now,CancellationToken.None);
        Check(local.Items.Count>0 && local.Notice.Contains("本机") && capture.Calls==before,"Agenda local-only mode makes no chat-completions request");
        preference.ModelAgenda=true; preference.Save(root);
        await AgendaParser.ParseAsync(pet,assignment,BeijingTime.Now,CancellationToken.None);
        Check(capture.Calls==before+1,"Switching agenda model work back on applies at the next parse");
        var custom=new Dictionary<string,object>();
        DeepSeekThinking.Apply(custom,new Uri("https://example.org"),current.Model,"max",500);
        DeepSeekThinking.Apply(custom,new Uri("https://api.deepseek.com"),"legacy-custom-model","max",500);
        Check(custom.Count==0,"Only supported official models receive these extension parameters");
    }

    public static void Main()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Deskpet-reasoning-"+Guid.NewGuid().ToString("N"));
        var field=typeof(CompanionService).GetField("Client",BindingFlags.Static|BindingFlags.NonPublic);
        var original=field.GetValue(null);
        try { using(var capture=new Capture()) using(var http=new HttpClient(capture)) {
            field.SetValue(null,http);
            Verify(dir,capture).GetAwaiter().GetResult();
            Console.WriteLine("DeepSeek request payloads: normal chat, short structured replies, proactive drafts, levels, legacy and custom providers passed.");
        } } finally { field.SetValue(null,original); if (Directory.Exists(dir)) Directory.Delete(dir,true); }
    }
}
