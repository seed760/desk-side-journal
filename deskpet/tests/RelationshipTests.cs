using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ZhihuPet;

internal static class RelationshipTests
{
    private static void Check(bool ok,string detail)
    { if (!ok) throw new Exception(detail); }

    // Exercise the normal Send path with a synthetic endpoint and observe the
    // actual request. The selected provider returns its ordinary text/feeling receipt.
    private static string Answer(TcpListener socket,string reply)
    {
        using (var peer=socket.AcceptTcpClient())
        using (var stream=peer.GetStream()) {
            var buffer=new StringBuilder();
            while (!buffer.ToString().EndsWith("\r\n\r\n",StringComparison.Ordinal)) {
                int b=stream.ReadByte(); if (b<0 || buffer.Length>20000) throw new IOException("Bad test header");
                buffer.Append((char)b);
            }
            string size=buffer.ToString().Split('\n').Single(h => h.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase)).Substring(15).Trim();
            if (buffer.ToString().IndexOf("100-continue",StringComparison.OrdinalIgnoreCase)>=0) {
                byte[] ready=Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); stream.Write(ready,0,ready.Length);
            }
            byte[] body=new byte[Int32.Parse(size)];
            for(int read=0;read<body.Length;) { int got=stream.Read(body,read,body.Length-read); if (got==0) throw new EndOfStreamException(); read+=got; }
            var envelope=new JavaScriptSerializer().Serialize(new {choices=new[]{new {message=new {content=reply}}}});
            byte[] response=Encoding.UTF8.GetBytes(envelope);
            byte[] header=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: "+response.Length+"\r\n\r\n");
            stream.Write(header,0,header.Length); stream.Write(response,0,response.Length);
            return Encoding.UTF8.GetString(body);
        }
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
    {
        for (int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++) {
            var child=VisualTreeHelper.GetChild(root,i); if(child is T) yield return (T)child;
            foreach (var next in Find<T>(child)) yield return next;
        }
    }

    private static void Play(CompanionService service,string who,DateTime when,int last)
    { service.RecordChessResult(who,new[]{1,1,1,0,-1,0,0,-1,0},last,new[]{0,1,2},when); }

    [STAThread]
    public static void Main()
    {
        var root=Path.Combine(Path.GetTempPath(),"ZhihuPet-relation-"+Guid.NewGuid().ToString("N"));
        var server=new TcpListener(IPAddress.Loopback,0);
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        DeskPanel panel=null;
        try {
            server.Start();
            var pet=new CompanionService("话很少，偶尔陪主人下棋。",root);
            string who=pet.ActivePersona.Id;
            string host="http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port;
            pet.SaveProfile(null,"测试接口",host,"local-chat","",true);
            // These dates are in the past; the same records must remain in a new
            // service after the time-limited mood for that day has faded.
            DateTime start=DateTime.UtcNow.Date.AddDays(-12).AddHours(3);
            Play(pet,who,start,2);
            Play(pet,who,start.AddDays(1),2);
            Check(pet.RelationshipFor(who).Pages.Count==1,"An identical board on another day cannot earn another page");
            Func<string,DateTime,string,string> say=(words,when,reply)=>{
                var pending=Task.Run(()=>Answer(server,reply));
                pet.SendAsync(words,CancellationToken.None,when).GetAwaiter().GetResult();
                Check(pending.Wait(5000),"Normal chat was not delivered to the test server");
                return pending.Result;
            };
            say("以后你叫我阿岚吧",start.AddDays(1),"阿岚。");
            Check(pet.RelationshipFor(who).Stage=="熟悉","Two concrete moments on two days establish familiarity");
            say("称呼我阿岚就好",start.AddDays(2),"阿岚。");
            Check(pet.RelationshipFor(who).Pages.Count==2,"Repeating the same chosen name using different wording must not earn another page");
            string wire=say("右上角又漏了，刚才那着棋你发现了吗？",start.AddDays(1),"发现了。");
            Check(wire.Contains("相处手记 · 熟悉") && wire.Contains("用户落在右上"),"Actual model request includes the related board");
            foreach(string words in new[]{"今天输了三局棋，有点烦","帮我查右上角那步棋的原理","天色还不错"})
                Check(!say(words,start.AddDays(1),"嗯。").Contains("【相处手记"),"An unrelated or serious turn acquired familiarity: "+words);
            say("我们一起把蓝纸书签做好了",start.AddDays(2),"做好了。");
            Play(pet,who,start.AddDays(2),1);
            say("我们一起把雪地图补好了",start.AddDays(3),"嗯。");
            Play(pet,who,start.AddDays(3),0);
            pet=new CompanionService("重启",root);
            Check(pet.RelationshipFor(who).Stage=="默契" && pet.RelationshipFor(who).Pages.Count==6,"Six verified pages in four Beijing days persist");
            Check(say("三子棋的右上角又漏了",start.AddDays(4),"看到了。").Contains("相处手记 · 默契"),"Same user case can now take the established stage");
            say("输棋的时候别逗我",start.AddDays(4),"嗯。");
            Check(pet.GetMemoryNodes(who).Any(n=>n.Text=="输棋的时候别逗我" && n.Pinned),"A lasting, directly stated boundary survives ordinary memory fading");
            Check(!say("三子棋的右上角又漏了",start.AddDays(5),"嗯。").Contains("【相处手记"),"Explicit boundary suppresses optional familiarity");
            string shared=pet.GetMemoryNodes(who).Single(n=>n.Text.Contains("蓝纸书签")).Id;
            pet.DeleteMemory(who,shared);
            Check(!pet.RelationshipFor(who).Pages.Any(m=>m.Detail.Contains("蓝纸书签")),"Forgetting the memory removes the linked journal page");
            string quote="给你留了那个蓝纸风车";
            say("我"+quote+"，我还记得你挑它。",DateTime.UtcNow,"我记得。\n[[feeling:感动||"+quote+"|明显|亲近]]");
            Check(pet.RelationshipFor(who).Pages.Any(m=>m.Kind=="close" && m.Detail==quote),"A verified direct closeness receipt creates a dated page");
            say("刚才你理解错了，那是别人的事",DateTime.UtcNow,"明白。");
            Check(!pet.RelationshipFor(who).Pages.Any(m=>m.Kind=="close"),"A correction withdraws an erroneous closeness receipt");
            say("我们一起去签到打卡了",start.AddDays(6),"嗯。");
            Check(!pet.RelationshipFor(who).Pages.Any(m=>m.Detail.Contains("签到")),"Check-ins do not create a relationship page");
            string other=pet.SavePersona(null,"另外一位","测试");
            Check(pet.RelationshipFor(other).Pages.Count==0,"Relationship must be isolated by persona");
            panel=new DeskPanel(pet){Opacity=0,ShowInTaskbar=false,ShowActivated=false};
            panel.OpenSettingsPart("memory"); panel.Show(); panel.UpdateLayout();
            var card=Find<RelationshipJournalCard>(panel).Single(); card.IsExpanded=true; panel.UpdateLayout();
            var chess=Find<Expander>(card).First(x=>x.Header.ToString().Contains("三子棋")); chess.IsExpanded=true; panel.UpdateLayout();
            Check(Find<TextBlock>(chess).Any(t=>t.Text.Contains("棋盘记录") && t.Text.Contains("连线经过")),"Journal displays a selectable source with actual board detail");
            pet.ClearRelationship(who);
            pet=new CompanionService("再启动",root);
            Check(pet.RelationshipFor(who).Stage=="初识" && pet.RelationshipFor(who).Pages.Count==0,"Explicit reset survives restart without backfilling old data");
            pet.SetEmotionalContinuity(who,false); Play(pet,who,start.AddDays(6),2);
            Check(pet.RelationshipFor(who).Pages.Count==0,"Paused mode does not record boards");
            pet.SetEmotionalContinuity(who,true); Play(pet,who,start.AddDays(7),2);
            pet.ClearHistory();
            Check(pet.RelationshipFor(who).Pages.Count==0,"Clearing history also clears the journal");
            // Reopen a pre-journal save with a real board, visible user-authored
            // chat and a similar-looking archived private discussion.
            string file=Path.Combine(root,"companion.json");
            var old=CompanionService.ReadState(file); var legacy=old.Character(who);
            legacy.SharedMoments=null;
            legacy.LastGame=new ChessExperience {GameId="old",AtUtc=start,Result="平局",LastMove="用户落在正中"};
            foreach (string word in new[]{"我们一起收好了红色风筝","我们一起看了私人的旧收藏"}) {
                var q=new ChatEntry {Role="user",Content=word,SentAtUtc=start.AddDays(2)};
                CompanionService.CaptureConversationMemory(legacy,q);
                legacy.Turns.Add(q);
                legacy.Turns.Add(new ChatEntry {Role="assistant",Content="嗯。",ReadingScope=word.Contains("私人") ? "old-account" : null});
            }
            File.WriteAllText(file,new JavaScriptSerializer().Serialize(old));
            var oldBook=new CompanionService("升级",root).RelationshipFor(who);
            Check(oldBook.Stage=="熟悉" && oldBook.Pages.Count==2 && !oldBook.Pages.Any(m=>m.Detail.Contains("私人")),
                "Older scoped discussions cannot become an enduring personal page");
            Console.WriteLine("Relationship journal passed: verified sources, three stages, deduplication, live prompts, boundaries, evidence in WPF, restart and erasure.");
        } finally {
            server.Stop(); if(panel!=null) panel.ShutdownPanel(); app.Shutdown(); if(Directory.Exists(root)) Directory.Delete(root,true);
        }
    }
}
