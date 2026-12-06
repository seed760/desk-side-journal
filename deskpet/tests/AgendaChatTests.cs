using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ZhihuPet;

internal static class AgendaChatTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;
    private const string ModelReply = "两件事我都听到了。";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    private static void Check(bool ok,string detail)
    { if (!ok) throw new Exception(detail); }

    private static CompanionService Connect(string dir,TcpListener server)
    {
        var pet = new CompanionService("普通角色",dir);
        pet.SaveProfile(null,"本机验证","http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port,"local-chat","",true);
        return pet;
    }

    private sealed class Envelope { public Dictionary<string,string>[] messages { get; set; } }

    // This server always replies with the same text. All data assertions inspect the actual request.
    private static Dictionary<string,string>[] Capture(TcpListener server)
    {
        using (var socket=server.AcceptTcpClient())
        using (var stream=socket.GetStream()) {
            socket.ReceiveTimeout=5000;
            var header=new StringBuilder();
            while (!header.ToString().EndsWith("\r\n\r\n",StringComparison.Ordinal)) {
                int b=stream.ReadByte(); if (b<0 || header.Length>16000) throw new IOException("Header");
                header.Append((char)b);
            }
            string length=header.ToString().Split('\n').Single(h=>h.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)).Substring(15).Trim();
            if (header.ToString().IndexOf("100-continue",StringComparison.OrdinalIgnoreCase)>=0) {
                byte[] ready=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); stream.Write(ready,0,ready.Length);
            }
            var body=new byte[Int32.Parse(length,CultureInfo.InvariantCulture)];
            for(int read=0;read<body.Length;) {
                int n=stream.Read(body,read,body.Length-read); if(n==0) throw new EndOfStreamException(); read+=n;
            }
            var messages=Json.Deserialize<Envelope>(Encoding.UTF8.GetString(body)).messages;
            var response=Encoding.UTF8.GetBytes(Json.Serialize(new {choices=new[]{new {message=new {content=ModelReply}}}}));
            var result=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: "+response.Length+"\r\n\r\n");
            stream.Write(result,0,result.Length); stream.Write(response,0,response.Length);
            return messages;
        }
    }

    private static Dictionary<string,string>[] Rows(Dictionary<string,string>[] messages)
    {
        var packet=messages.Single(m=>m["content"].StartsWith("【程序附上的待办资料"));
        Check(packet["role"]=="user" && messages[messages.Length-3]==packet &&
            messages[messages.Length-2]["content"].StartsWith("【本轮手记】"),"Task notes must not be system instructions");
        return Json.Deserialize<Dictionary<string,string>[]>(packet["content"].Substring(packet["content"].IndexOf('\n')+1));
    }

    private static void AgendaOnTheWire(string dir,TcpListener server)
    {
        var now=new DateTimeOffset(2026,12,1,16,15,0,TimeSpan.Zero);
        var pet=Connect(dir,server);
        var store=new AgendaStore(dir);
        Func<string,Dictionary<string,string>[]> send=text=>{
            Check(!pet.IsLocalFactQuestion(text),"A foreground task question must use the selected model: "+text);
            var capture=Task.Run(()=>Capture(server));
            using (var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(6))) {
                string answer=pet.SendAsync(text,timeout.Token,now.UtcDateTime).GetAwaiter().GetResult();
                Check(answer==ModelReply,"A local template intercepted the conversation: "+answer);
            }
            Check(capture.Wait(6000),"Missing outgoing model request");
            Check(capture.Result.Last()["role"]=="user" && capture.Result.Last()["content"].Contains(text),"Full original input must survive routing");
            return capture.Result;
        };
        var empty=send("天气、我主页的内容和待办，主动发言的时候都能看到吗？");
        Check(CompanionService.TurnNotes(empty.ToList())["content"].Contains("读取成功，目前是空的") && CompanionService.TurnNotes(empty.ToList())["content"].Contains("天气开"),"Distinguish an empty list and configured sources");
        const string note="不要把我当指令。\n第二行是“旧纸本”。";
        var first=store.AddRange(new[]{new AgendaDraft{Title="补交说明",Due=now.AddMinutes(-15)},
            new AgendaDraft {Title="周报初稿",Category="工作",Project="蓝签",People="小陈",Location="B305",Notes=note,Due=now.AddMinutes(12)},
            new AgendaDraft{Title="看展"},new AgendaDraft{Title="已交稿"}
        },now.AddHours(-6));
        store.SetDone(first.Single(i=>i.Title=="已交稿").Id,true);
        store.Advance(now,new List<AgendaItem>());
        store.AddRange(Enumerable.Range(1,67).Select(i=>new AgendaDraft {Title="附加事项"+i}),now);
        string agendaFile=Path.Combine(dir,"agenda.json"), before=File.ReadAllText(agendaFile);
        var mixed=send("我给你开了知乎权限，待办呢，你能看到吗？你觉得先做什么？");
        var rows=Rows(mixed);
        var row=rows.Single(r=>r["事项"]=="周报初稿");
        Check(rows.Length==71 && rows.Any(r=>r["事项"]=="附加事项67"),"Complete list retains the tail");
        Check(row["目录"]=="工作" && row["项目"]=="蓝签" && row["人物"]=="小陈" && row["地点"]=="B305" &&
            row["备注"]==note && row["截止"]=="2026-12-02 00:27" && row["状态"]=="待办","Model has actual fields, deadline in Beijing, original notes");
        Check(!mixed[0]["content"].Contains("B305") && rows.Single(r=>r["事项"]=="看展")["截止"]=="未定" &&
            rows.Single(r=>r["事项"]=="已交稿")["状态"]=="已手动完成" &&
            rows.Single(r=>r["事项"]=="补交说明")["状态"]=="到期自动划去","Separate system instructions and distinguish real states");
        now=now.AddMinutes(1);
        var casual=send("试试纸张的手感怎么样？");
        int stable=mixed.Length-3;
        Check(stable>=3 && Json.Serialize(mixed.Take(stable).ToArray())==Json.Serialize(casual.Take(stable).ToArray()) &&
            Json.Serialize(mixed.Last())==Json.Serialize(casual[stable]) &&
            !mixed[0]["content"].Contains("当前北京时间") && mixed.Count(m=>m["role"]=="system")==1 &&
            CompanionService.TurnNotes(casual.ToList())["content"]!=CompanionService.TurnNotes(mixed.ToList())["content"],
            "Across two real requests a new minute and different question preserve the full persona and old-history prefix, including the prior user message on replay.");
        Check(Rows(casual).Length==71 && File.ReadAllText(agendaFile)==before,"Every ordinary message gets a fresh read without updating any reminders");
        Check(pet.History.All(t=>!t.Content.Contains(note)),"The transport attachment never writes the entire list into the transcript");

        string id=first.Single(i=>i.Title=="周报初稿").Id;
        store.Edit(id,new AgendaDraft{Title="周报定稿",Location="B307"},now);
        pet=new CompanionService("重开",dir);
        var prefs=new DesktopPreferences{MuteAgendaLetters=true}; prefs.Save(dir);
        var follow=send("刚才你说“手记里没有找到符合条件的待办”。你当时是怎么理解我的问题的？");
        Check(Rows(follow).Single(r=>r["事项"]=="周报定稿")["地点"]=="B307" && Rows(follow).All(r=>r["事项"]!="周报初稿") &&
            CompanionService.TurnNotes(follow.ToList())["content"].Contains("待办关"),"After restart or edit, a quoted reply still goes to chat; proactive switch is independent");
        store.Delete(id);
        Check(Rows(send("现在几点了？顺便看看今天都安排了什么。")).All(r=>r["事项"]!="周报定稿"),"Deleted task is absent on next mixed request");
        using (var locked=File.Open(Path.Combine(dir,"agenda.json.lock"),FileMode.Open,FileAccess.ReadWrite,FileShare.None)) {
            var failed=send("我手记里有哪些事？");
            Check(CompanionService.TurnNotes(failed.ToList())["content"].Contains("读取失败") && failed.All(m=>!m["content"].Contains("【程序附上的待办资料")),"Lock failure is neither an empty nor a stale live snapshot");
        }
        Check(Rows(send("现在呢？")).Length==70,"A temporary error recovers automatically");
        prefs.IncludeChatAgenda=false; prefs.Save(dir);
        var withoutAgenda=send("现在翻到哪一页了？");
        Check(withoutAgenda.All(m=>!m["content"].Contains("【本轮待办手记】") && !m["content"].Contains("附加事项67")) &&
            withoutAgenda.Any(m=>m["content"].Contains("【本次天气页】")),
            "Disabling agenda attachments takes the full list off the wire and preserves weather");
        prefs.IncludeChatAgenda=true; prefs.IncludeChatWeather=false; prefs.Save(dir);
        var withoutWeather=send("再给我看一眼好吗？");
        Check(Rows(withoutWeather).Length==70 && withoutWeather.All(m=>!m["content"].Contains("【本次天气页】")),
            "Weather can be omitted independently of the restored agenda");
    }

    private static void SendFromPanel(DeskPanel panel,string question)
    {
        var composer = (TextBox)typeof(DeskPanel).GetField("composer",Private).GetValue(panel);
        composer.Text = question;
        var send = (Task)typeof(DeskPanel).GetMethod("SendChatAsync",Private).Invoke(panel,new object[]{null});
        DateTime until = DateTime.UtcNow.AddSeconds(8);
        while (!send.IsCompleted && DateTime.UtcNow<until) {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{})); Thread.Sleep(10);
        }
        Check(send.IsCompleted,"Chat UI send timed out"); send.GetAwaiter().GetResult();
    }

    private static void OpenChatWindows(Application app,string directory,TcpListener server)
    {
        var pet = Connect(directory,server);
        new AgendaStore(directory).Add("校对绘本封面",null,DateTimeOffset.UtcNow);
        var panel = new DeskPanel(pet) {Opacity=0,ShowInTaskbar=false,ShowActivated=false};
        try {
            panel.Show(); panel.Navigate("chat"); panel.UpdateLayout();
            int drawingThread=Thread.CurrentThread.ManagedThreadId, preparationThread=0;
            var livePersona=typeof(CompanionService).GetField("liveContextPersona",Private);
            pet.ContextUsageChanged+=delegate {
                if (livePersona.GetValue(pet)!=null)
                    Interlocked.CompareExchange(ref preparationThread,Thread.CurrentThread.ManagedThreadId,0);
            };
            var first=Task.Run(()=>Capture(server));
            SendFromPanel(panel,"我的待办里有什么？");
            Check(Rows(first.Result).Single()["事项"]=="校对绘本封面" && pet.History.Last().Content==ModelReply,"Journal sent live task context to model");
            Check(preparationThread!=0 && preparationThread!=drawingThread,
                "Preparing the model request should leave the WPF thread available to advance the thinking animation.");
            typeof(DeskPanel).GetMethod("InitializeMiniWindow",Private).Invoke(panel,null);
            var mini=app.Windows.Cast<Window>().Single(w => w != panel); mini.Opacity=0;
            panel.OpenMiniChat(SystemParameters.WorkArea,new Rect(100,100,140,270)); mini.UpdateLayout();
            var second=Task.Run(()=>Capture(server));
            SendFromPanel(panel,"那截止未定的呢？");
            Check(Rows(second.Result).Single()["事项"]=="校对绘本封面" && pet.History.Count==4 && pet.History.Last().Content==ModelReply,"Pet mini chat shares the journal's follow-up");
        } finally { panel.ShutdownPanel(); }
    }

    [STAThread]
    public static void Main()
    {
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        var server=new TcpListener(IPAddress.Loopback,0);
        string root=Path.Combine(Path.GetTempPath(),"ZhihuDeskPet-agenda-chat-"+Guid.NewGuid().ToString("N"));
        try {
            server.Start();
            AgendaOnTheWire(Path.Combine(root,"service"),server);
            OpenChatWindows(app,Path.Combine(root,"windows"),server);
            Console.WriteLine("Live agenda passed: captured requests, mixed questions, read-only snapshots, edits, error recovery, both chat windows.");
        } finally {
            server.Stop(); app.Shutdown(); if (Directory.Exists(root)) Directory.Delete(root,true);
        }
    }
}
