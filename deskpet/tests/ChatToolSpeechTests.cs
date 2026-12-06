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

internal static class ChatToolSpeechTests
{
    private const string Bad="<｜｜DSML｜｜ calls><｜｜DSML｜｜ invoke name=\"send_image\"><｜｜DSML｜｜ parameter name=\"id\" string=\"true\">img1</｜｜DSML｜｜ parameter></｜｜DSML｜｜ invoke></｜｜DSML｜｜ calls>";
    private static readonly JavaScriptSerializer Json=new JavaScriptSerializer();
    private static void Check(bool value,string why) { if (!value) throw new Exception(why); }
    private static object Speech(string content) { return new {content=content}; }
    private static object Call(string name,object args)
    {
        return new {tool_calls=new[]{new {id=name,type="function",function=new {name=name,arguments=Json.Serialize(args)}}}};
    }

    private sealed class Transport : HttpMessageHandler
    {
        internal readonly Queue<Func<Dictionary<string,object>,object>> Steps=new Queue<Func<Dictionary<string,object>,object>>();
        internal int Searches;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
        {
            object body;
            if (req.RequestUri.Host=="api.openverse.org") {
                Searches++;
                body=new {results=new[]{
                    new{id="11000000-0000-0000-0000-000000000001",title="第一张",foreign_landing_url="https://example.org/one",license="cc0",creator="A"},
                    new{id="11000000-0000-0000-0000-000000000002",title="第二张",foreign_landing_url="https://example.org/two",license="by",creator="B"}
                }};
            } else {
                Check(Steps.Count>0,"Unexpected model request");
                var payload=(Dictionary<string,object>)Json.DeserializeObject(await req.Content.ReadAsStringAsync());
                body=new {choices=new[]{new {message=Steps.Dequeue()(payload)}}};
            }
            return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(Json.Serialize(body),Encoding.UTF8,"application/json")};
        }
    }

    private static async Task Run(string dir,Transport transport,HttpClient http)
    {
        var pet=new CompanionService("同桌",dir);
        pet.StopMemoryLearning();
        var profile=pet.ActiveProfile;
        pet.SaveProfile(profile.Id,profile.Name,profile.BaseUrl,profile.Model,"FORMAT-FIXTURE",true);
        pet.WebSearch=new WebSearchClient(null,http);
        int fetched=0;
        pet.ReadImage=(sources,token)=>{
            Check(sources.Single().Url=="https://example.org/two","Only the model's second candidate should be fetched");
            fetched++;
            using(var file=Art.Open("pet.portrait"))
                return Task.FromResult(ChatImageAttachment.Load(file,"two.png",8000000));
        };
        Func<string,Task<ChatEntry>> send=text=>pet.SendTurnAsync(text,CancellationToken.None,DateTime.UtcNow,null);
        var steps=transport.Steps;
        steps.Enqueue(p=>Call("search_images",new {query="Clannad",library="openverse"}));
        steps.Enqueue(p=>Call("fetch_image",new {id="img2"}));
        steps.Enqueue(p=>Speech(Json.Serialize(new {reply=Bad,feeling=(object)null})));
        steps.Enqueue(p=>{
            var messages=((object[])p["messages"]).Cast<Dictionary<string,object>>().ToArray();
            Check(p.ContainsKey("tools") && messages.Any(m=>Equals(m["role"],"user") && m["content"] is string &&
                ((string)m["content"]).StartsWith("【本轮手记】") && ((string)m["content"]).Contains("tool_calls")) &&
                messages.Count(m=>Equals(m["role"],"tool"))==2 && Json.Serialize(messages.Last()).Contains("data:image/png;base64,") &&
                !Json.Serialize(messages).Contains("DSML"),"Repair must preserve native receipts and pixels without replaying call markup");
            return Call("send_image",new {id="img2"});
        });
        steps.Enqueue(p=>Speech("这张给你。"));
        var answer=await send("给我古河渚的图。");
        Check(transport.Searches==1 && fetched==1 && File.Exists(pet.ChatPicturePath(answer.PictureId)) &&
            answer.Sources.Single().Url=="https://example.org/two" && answer.Content=="这张给你。" &&
            new CompanionService("同桌",dir).History.Last().PictureId==answer.PictureId,"Only a successful native send is attached and persisted");

        steps.Enqueue(p=>Speech(Bad));
        steps.Enqueue(p=>Speech(Bad));
        var failed=await send("再选一张。");
        Check(failed.Artwork==null && failed.PictureId==null && !failed.Content.Contains("DSML") && failed.Content.Contains("没有完成") &&
            steps.Count==0 && fetched==1 && transport.Searches==1,"Two malformed calls must neither execute text nor reuse an old image");

        const string example="这些是网页上展示的接口标记，例如 `<|DSML|invoke>`。";
        steps.Enqueue(p=>Speech(example));
        var question=await send("帮我解释这段文本："+Bad);
        Check(question.Content==example && question.PictureId==null && fetched==1 && steps.Count==0,"User markup is data; quoted technical explanations still display");
        Check(!CompanionService.ContainsMisplacedToolMarkup(Json.Serialize(new {reply="看到了。",feeling=new{quote=Bad}})),
            "A quoted user message in a mood receipt does not invalidate valid speech");
        string noTools=Json.Serialize(new {choices=new[]{new {message=Speech("<|DSML|function_calls>")}}});
        try { CompanionService.ReadAnswer(noTools); throw new Exception("No-tools responses must never display wire markup"); }
        catch(IOException) {}
    }

    public static void Main()
    {
        var dir=Path.Combine(Path.GetTempPath(),"Deskpet-tool-speech-"+Guid.NewGuid().ToString("N"));
        var client=typeof(CompanionService).GetField("Client",BindingFlags.Static|BindingFlags.NonPublic);
        object old=client.GetValue(null);
        try { using(var transport=new Transport()) using(var http=new HttpClient(transport)) {
            client.SetValue(null,http);
            Run(dir,transport,http).GetAwaiter().GetResult();
            Console.WriteLine("Native tool-call recovery, real image delivery and quoted protocol text passed.");
        }} catch (Exception e) {
            for (; e!=null; e=e.InnerException) Console.Error.WriteLine(e.GetType().Name+": "+e.Message);
            Environment.ExitCode=1;
        } finally { client.SetValue(null,old); if(Directory.Exists(dir)) Directory.Delete(dir,true); }
    }
}
