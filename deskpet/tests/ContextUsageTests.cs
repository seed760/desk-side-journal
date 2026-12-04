using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ZhihuPet;

internal static class ContextUsageTests
{
    private static void Check(bool condition,string reason)
    {
        if (!condition) throw new Exception(reason);
    }

    private sealed class Provider : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            Calls++;
            string usage=Calls==1 ? ",\"usage\":{\"prompt_tokens\":3321,\"prompt_cache_hit_tokens\":2500,\"completion_tokens\":40}" : "";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) {Content=new StringContent(
                "{\"choices\":[{\"message\":{\"content\":\"那片叶子很漂亮。\"}}]"+usage+"}",Encoding.UTF8,"application/json")});
        }
    }

    [STAThread]
    public static void Main()
    {
        string dir=Path.Combine(Path.GetTempPath(),"deskpet-context-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var field=typeof(CompanionService).GetField("Client",BindingFlags.Static|BindingFlags.NonPublic);
        var original=field.GetValue(null);
        try {
            var handler=new Provider();
            using(var client=new HttpClient(handler)) {
                field.SetValue(null,client);
                var pet=new CompanionService("你是蓝墨。",dir);
                pet.StopMemoryLearning();
                Check(pet.GetContextUsage("").CapacityTokens==1000000,"Official DeepSeek window");
                var id=pet.SaveProfile(null,"本地测试","http://127.0.0.1:34567/v1","test","",true);
                var start=pet.GetContextUsage("");
                Check(start.IsEstimated && start.CapacityIsEstimated && start.CapacityTokens==32768,"Unknown window uses a labelled estimate");
                pet.SaveProfileWithThinking(id,"本地测试","http://127.0.0.1:34567/v1","test",null,true,null,20000);
                var estimate=pet.GetContextUsage("");
                Check(estimate.CapacityTokens==20000 && !estimate.CapacityIsEstimated,"Manual window saved");
                Check(pet.GetContextUsage(new string('墨',100)).UsedTokens>estimate.UsedTokens,"Typing adds tokens");
                pet.SendAsync("一起看看落叶吧。",CancellationToken.None).GetAwaiter().GetResult();
                var response=pet.GetContextUsage("");
                Check(handler.Calls==1 && !response.IsEstimated && response.UsedTokens==3321 && response.Percent==17,"Reads prompt_tokens including cache hits");
                var restarted=new CompanionService("你是蓝墨。",dir);
                restarted.StopMemoryLearning();
                Check(!restarted.GetContextUsage("").IsEstimated && restarted.GetContextUsage("").UsedTokens==3321,"Receipt restored after restart");
                var draft=restarted.GetContextUsage("草稿");
                Check(draft.IsEstimated && draft.LastReplyTokens==3321 && draft.CoveredRounds==0 &&
                    !restarted.GetContextUsage("").IsEstimated,"Draft preview retains the independent provider receipt and cannot imply compaction");
                Check(restarted.PreviewContextUsage("",true,null).IsEstimated && restarted.PreviewContextUsage("",false,"共读摘录").IsEstimated,
                    "An unsent image or shared post gets a preview even without typed text");
                restarted.SendAsync("它是金黄色的。",CancellationToken.None).GetAwaiter().GetResult();
                Check(restarted.GetContextUsage("").IsEstimated,"Missing usage does not reuse earlier receipt");
                var second=restarted.SavePersona(null,"蓝青","你是蓝青。");
                restarted.SelectPersona(second);
                Check(restarted.History.Count==0 && restarted.GetContextUsage("").IsEstimated,"Independent persona context");
                Check(ContextWindowBudget.InputLimit(new StoredApi{ContextWindowTokens=10000})==8500 &&
                    ContextWindowBudget.Target(new StoredApi{ContextWindowTokens=10000})==6000,"Compression points track the chosen capacity");
            }
        } finally { field.SetValue(null,original); Directory.Delete(dir,true); }
        Console.WriteLine("Context usage receipts, draft estimates, restart, personas and window settings passed.");
    }
}
