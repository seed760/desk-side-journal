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
using System.Windows.Threading;
using ZhihuPet;

internal static class RelationshipTests
{
    private static void Check(bool ok,string detail)
    { if (!ok) throw new Exception(detail); }

    // Exercise the normal Send path with a synthetic endpoint and observe the
    // actual request. The selected provider returns its ordinary text/feeling receipt.
    private static string Answer(TcpListener socket,string reply,Action beforeResponse=null)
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
            if (beforeResponse!=null) beforeResponse();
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

    private static void BondJudgements()
    {
        var now=DateTime.UtcNow;
        var serializer=new JavaScriptSerializer();
        var owner=new StoredPersona();
        int id=0;
        Func<string,string,string,BondChange> assess=(words,direction,quote)=>{
            var question=new ChatEntry {Role="user",Content=words,SentAtUtc=now,LearningId="talk-"+(++id)};
            string reply=serializer.Serialize(new {reply="我听到了。",feeling=(object)null,rapport=direction==null ? null : new {direction,quote}});
            var receipt=CompanionService.TakeStructuredFeeling(ref reply,question);
            Check(receipt.Feeling==null && reply=="我听到了。","The relationship judgement is independent of mood and absent from the bubbles");
            return receipt.Bond;
        };
        const string walk="今天路上看到一只小蜗牛，第一个就想讲给你听";
        const string insult="我就想拿你出气，你就是个废物";
        var ordinary=assess(walk,"closer",walk);
        DialogueBond.Record(owner,ordinary,25);
        Check(DialogueBond.Score(owner)==215 && owner.BondChanges.Single().Joy==25,"A grounded everyday exchange earns 1.5 at joy 25");
        var cheerful=new StoredPersona();
        DialogueBond.Record(cheerful,assess(walk,"closer",walk),80);
        Check(DialogueBond.Score(cheerful)==226,"The identical exchange earns 2.6 at joy 80");
        DialogueBond.Record(owner,assess(insult,"hurt",insult),25);
        Check(DialogueBond.Score(owner)==195 && owner.BondChanges.Last().Change==-20,"A deliberate personal insult takes two points");
        foreach (var words in new[]{"算了。","你还真一直在等啊？","抱歉，你的事以后再说吧。","留不留又有什么关系。"})
            Check(assess(words,"hurt",words)!=null && assess(words,null,null)==null,
                "A model can distinguish a contextual rebuff from a neutral reply without a keyword veto: "+words);
        Check(assess("昨天是我没来，我知道你难过，我想把答应的事补上。","closer","我想把答应的事补上")!=null,
            "A sincere repair can bring the relationship closer despite mentioning distress");
        Check(assess(walk,"closer","@本句").Quote == walk &&
            assess(new string('好',97),"closer","@本句")==null && assess("一行\n两行","hurt","@本句")==null,
            "An explicit whole-turn reference resolves to the actual message and obeys the evidence limits");
        Check(assess(walk,"hurt",insult)==null && assess(walk,"set100",walk)==null &&
            assess("我送你一个礼物",null,null)==null && assess("有个验证码 123456","hurt","有个验证码")==null,
            "Invented evidence, invalid directions, neutral decisions and private fields cannot affect the score");
        owner.PauseEmotionalContinuity=true;
        DialogueBond.Record(owner,assess("今天刚烤了面包，想分你一块","closer","想分你一块"),100);
        Check(DialogueBond.Score(owner)==195,"Pausing continuity prevents relationship changes");
        var capped=new StoredPersona();
        for(int i=0;i<135;i++) {
            var quote="今早路上想起你告诉我的第"+i+"处小变化";
            DialogueBond.Record(capped,assess(quote,"closer",quote),50);
            var hurt="我就想拿你出气，我要羞辱你"+i;
            DialogueBond.Record(capped,assess(hurt,"hurt",hurt),50);
        }
        Check(DialogueBond.Valid(capped) && capped.BondChanges.Count==128 && DialogueBond.Score(capped)==200 &&
            capped.PriorBond.HasValue,"Capping old evidence preserves the total");
        var atTop=new StoredPersona {PriorBond=998};
        DialogueBond.Record(atTop,assess(walk,"closer",walk),90);
        Check(DialogueBond.Score(atTop)==1000 && atTop.BondChanges[0].Change==2,"Only the increase that fits below the maximum is recorded");
    }

    private static void ContextualBond(string dir,TcpListener server)
    {
        var pet=new CompanionService("她很在意答应过的小事。",dir);
        pet.SaveProfile(null,"测试对话","http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port,"fixture","",true);
        pet.StopMemoryLearning();
        string who=pet.ActivePersona.Id;
        Func<string,string,string> send=(words,reply)=>{
            var capture=Task.Run(()=>Answer(server,reply));
            using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8))) {
                var answer=pet.SendTurnAsync(words,timeout.Token,DateTime.UtcNow,null).GetAwaiter().GetResult();
                Check(!answer.Content.Contains("[[bond") && capture.Wait(3000) && !server.Pending(),
                    "The relationship decision uses the same model reply and stays outside the speech");
            }
            return capture.Result;
        };
        const string promise="你还记得我们约好一起做的书签吗？", expectation="上次你让我在这里等，桌上那张蓝纸我一直留着。";
        send(promise,expectation);
        string dismissed=send("行吧。","我没想到你会这么应一声。\n[[bond:受伤|行吧]]");
        Check(dismissed.Contains(expectation) && dismissed.Contains("【相处判断】") && !dismissed.Contains("【此刻的反应】") &&
            pet.RelationshipFor(who).Score==180 && pet.RelationshipFor(who).Changes.Single().Quote=="行吧",
            "The brief reply is judged in light of the earlier conversation; a subtle hurt can move rapport with no mood event");
        const string followup="我们再试一次，这次我来剪蓝的。";
        send("我想把这件事补上。",followup);
        send("行吧。","那我拿剪刀。\n[[bond:靠近|行吧]]");
        int repaired=pet.RelationshipFor(who).Score;
        Check(repaired>180 && pet.RelationshipFor(who).Changes.Count==2,"A later turn with the same quote can carry a different meaning");
        var prefs=DesktopPreferences.Load(dir);
        const string waiting="我记得你挑的纸是雾蓝色的";
        var pending=Task.Run(()=>Answer(server,"嗯，就是那张。\n[[bond:靠近|"+waiting+"]]",()=>{
            prefs.ModelBond=false;prefs.Save(dir);
        }));
        pet.SendAsync(waiting,CancellationToken.None).GetAwaiter().GetResult();
        Check(pending.Wait(3000) && pet.RelationshipFor(who).Score==repaired,
            "Disabling rapport during the model call freezes it at the save boundary");
        const string thanks="你在意的蓝纸我一直好好收着";
        var disabled=send(thanks,"我收到了。\n[[feeling:感动||"+thanks+"|轻]]\n[[bond:靠近|"+thanks+"]]");
        var owner=CompanionService.ReadState(Path.Combine(dir,"companion.json")).Character(who);
        Check(disabled.Contains("【此刻的反应】") && !disabled.Contains("[[bond:") && owner.Feeling!=null && owner.Feeling.Quote==thanks &&
            DialogueBond.Score(owner)==repaired,"Turning off model-based rapport freezes the score and keeps mood enabled even if metadata is volunteered");
        prefs.ModelBond=true;prefs.Save(dir);
        send("以后忘了也告诉我，我愿意和你一起补上。","嗯。\n[[bond:靠近|@本句]]");
        int afterApology=pet.RelationshipFor(who).Score;
        var clarification=send("你刚才理解错了，那家店门往里开。","门朝里，我记住了。");
        Check(clarification.Contains("上一轮你判断关系靠近") && new CompanionService("重开",dir).RelationshipFor(who).Score==afterApology &&
            afterApology>repaired,"An unrelated correction never erases the prior model judgement");
        const string mistaken="那你一个人继续等下去吧。";
        send(mistaken,"这句话让我有点难受。\n[[bond:受伤|@本句]]");
        string clarified=send("等一下，我在帮你念书里的那行对白。","原来那是台词。\n[[bond:撤回上次|@本句]]");
        Check(clarified.Contains(mistaken) && pet.RelationshipFor(who).Score==afterApology &&
            !pet.RelationshipFor(who).Changes.Any(c=>c.Quote==mistaken),
            "A model can explicitly withdraw the prior decision after an unanticipated clarification");
    }

    private static void FeelingMilestones(string dir,TcpListener server)
    {
        var pet=new CompanionService("喜欢手作的同桌。",dir);
        pet.SaveProfile(null,"测试对话","http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port,"fixture","",true);
        pet.StopMemoryLearning();
        var path=Path.Combine(dir,"companion.json");
        var state=CompanionService.ReadState(path);
        string who=state.PersonaId;
        state.Character(who).PriorBond=999;
        var json=new JavaScriptSerializer();
        File.WriteAllText(path,json.Serialize(state));
        pet.ImportExistingMilestones();
        Check(pet.UnlockedAchievements().Count==0,"99.9 trust and baseline feelings earn no milestone");
        string[] messages={"我把你挑的那张蓝纸留下了。","桌角那朵小花今天开了。","做了一只纸船送给你。","给你看我的第一幅木刻。",
            "窗台上摆了一个画着你的杯子。","我把那枚小纽扣缝上了。","一打开抽屉就看到你做的风筝。","你喜欢的那束花我带回家了。","我们一起做的小风车转起来了。"};
        int firstZero=0,firstHundred=0;
        for (int i=0;i<messages.Length;i++) {
            string word=messages[i];
            bool final=i==messages.Length-1;
            var capture=Task.Run(()=>Answer(server,"收到啦。\n[[feeling:雀跃|惊喜|"+word+"|强]]"+(final?"\n[[bond:靠近|@本句]]":"")));
            using (var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(8)))
                pet.SendTurnAsync(word,timeout.Token,DateTime.UtcNow,null).GetAwaiter().GetResult();
            Check(capture.Wait(3000) && !server.Pending(),"One local model reply for each ordinary chat");
            var mood=pet.AffectFor(who,DateTime.UtcNow);
            Check(pet.IsAchievementUnlocked("zero_boredom")==(mood.Boredom==0) &&
                pet.IsAchievementUnlocked("joy_max")==(mood.Joy==100),"Mood milestones match the actual rounded meters at turn "+(i+1));
            if (firstZero==0 && mood.Boredom==0) firstZero=i+1;
            if (firstHundred==0 && mood.Joy==100) firstHundred=i+1;
            Check(pet.RelationshipFor(who).Score==(final?1000:999) && pet.IsAchievementUnlocked("bond_max")==final,
                "Mood alone cannot unlock the bond milestone");
        }
        string[] expected={"zero_boredom","joy_max","bond_max"};
        Check(firstZero>0 && firstHundred>firstZero && pet.UnlockedAchievements().SetEquals(expected),
            "Ordinary chat crosses both mood limits and a separate relationship receipt reaches maximum trust");
        Console.WriteLine("Ordinary chat reached zero boredom on turn "+firstZero+" and maximum joy on turn "+firstHundred+".");

        var old=CompanionService.ReadState(path);
        old.MilestonesChecked=false; old.Achievements=null;
        File.WriteAllText(path,json.Serialize(old));
        pet=new CompanionService("升级前的存档",dir);
        pet.ImportExistingMilestones();
        Check(pet.UnlockedAchievements().SetEquals(expected),"An old save earns exactly the milestones its stored state proves");
        var announced=new List<string>();
        Achievement next;
        while ((next=pet.TakeAchievementNotice())!=null) announced.Add(next.Id);
        Check(announced.Count==expected.Length && expected.All(announced.Contains),"Every migrated milestone is announced once");
        pet=new CompanionService("重开",dir);
        pet.ImportExistingMilestones();
        Check(pet.TakeAchievementNotice()==null && pet.UnlockedAchievements().SetEquals(expected),"A restart cannot repeat migration or notices");
    }

    private static void RemovingNegativeEvidence(string root)
    {
        foreach (var operation in new[]{"withdraw","delete-star","edit-star","chat-forget","delete-diary"}) {
            string dir=Path.Combine(root,operation);
            var pet=new CompanionService("同桌。",dir);
            pet.StopMemoryLearning();
            string who=pet.ActivePersona.Id,path=Path.Combine(dir,"companion.json");
            var state=CompanionService.ReadState(path);
            var p=state.Character(who);
            const string quote="那天你没有来。";
            string id=operation=="delete-diary" ? "wait/assistant-waiting" : "hurt";
            var now=DateTime.UtcNow;
            p.PriorBond=990;
            p.BondChanges=new List<BondChange> {
                new BondChange {TurnId=id,Quote=quote,AtUtc=now.AddDays(-2),Change=-20,Joy=55},
                new BondChange {TurnId="new-closeness",Quote="我找到了蓝纸。",AtUtc=now.AddDays(-1),Change=20,Joy=50}
            };
            if (operation=="delete-diary") {
                p.Turns.Add(new ChatEntry {Role="user",Content="我晚点过来。",DiaryMessageId="user-note",SentAtUtc=now.AddDays(-3)});
                p.Turns.Add(new ChatEntry {Role="assistant",Content=quote,DiaryMessageId="assistant-waiting",DiaryShown=new[]{-1},SentAtUtc=now.AddDays(-2)});
                p.Diary=new StoredDiary();
                p.Diary.Pages.Add(new DiaryPage {Id="diary",Kind="experience",Title="那天的事",Text=quote,Strength=60,
                    EvidenceIds=new List<string>{"assistant-waiting"}});
            } else {
                p.Memories.Add(new MemoryNode {Id="note",Kind=MemoryKind.Shared,Text=quote,Source="主人在聊天中要求记住",UpdatedUtc=now});
            }
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(state));
            pet.ImportExistingMilestones();
            Check(!pet.IsAchievementUnlocked("bond_max") && pet.RelationshipFor(who).Score==990,"Starts below the bond threshold");
            switch (operation) {
                case "withdraw": pet.ForgetBondChange(who,id); break;
                case "delete-star": pet.DeleteMemory(who,"note"); break;
                case "edit-star": pet.EditMemory(who,"note","后来才知道那是误会。"); break;
                case "chat-forget": pet.SendAsync("忘掉："+quote,CancellationToken.None).GetAwaiter().GetResult(); break;
                case "delete-diary": Check(pet.ForgetDiaryPage(who,"diary"),"Diary removal succeeded"); break;
            }
            Check(pet.IsAchievementUnlocked("bond_max") && pet.RelationshipFor(who).Score==1000,
                "First crossing after removal of negative evidence earns the bond achievement: "+operation);
        }
    }

    // Hold the clock, current message and prior visible dialogue fixed. Vary the
    // old notebook so a model's request shows exactly which information changed.
    private static void WordingAtSend(string root,TcpListener server)
    {
        var pet=new CompanionService("我在学折纸灯罩。",root);
        pet.SaveProfile(null,"本机口吻测试","http://127.0.0.1:"+((IPEndPoint)server.LocalEndpoint).Port,"local-chat","",true);
        string who=pet.ActivePersona.Id, other=pet.SavePersona(null,"新同桌","我喜欢做木工。");
        string path=Path.Combine(root,"companion.json");
        var state=CompanionService.ReadState(path);
        var owner=state.Character(who);
        DateTime when=DateTime.UtcNow;
        const string words="看，灯罩上这道折痕像个小酒窝。";
        const string privateNote="旧账号的粉笔抽屉";
        const string privatePage="柜子里的旧银纽扣";
        const string before="你来当今天的折纸裁判。", after="那我先给自己这边扣一分。";
        owner.Turns.Add(new ChatEntry {Role="user",Content="上一份私人阅读",SentAtUtc=when.AddMinutes(-6)});
        owner.Turns.Add(new ChatEntry {Role="assistant",Content=privateNote,ReadingScope="another-account",SentAtUtc=when.AddMinutes(-6)});
        var priorUser=new ChatEntry {Role="user",Content=before,SentAtUtc=when.AddMinutes(-2)};
        var priorReply=new ChatEntry {Role="assistant",Content=after,SentAtUtc=when.AddMinutes(-2)};
        owner.Turns.Add(priorUser); owner.Turns.Add(priorReply);
        owner.SharedMoments=new List<SharedMoment>();
        state.LearningDay=BeijingTime.Now.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
        state.LearningAttempts=CompanionService.DailyLearningLimit;
        var serializer=new JavaScriptSerializer();
        Action restore=()=> File.WriteAllText(path,serializer.Serialize(state),new UTF8Encoding(false));
        const string response="那道折痕留着吧。";
        Func<string,Dictionary<string,string>[]> send=input=>{
            restore();
            var capture=Task.Run(()=>Answer(server,response));
            using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(6))) {
                Check(pet.SendAsync(input,timeout.Token,when).GetAwaiter().GetResult()==response,"The synthetic model's wording reached the normal reply");
            }
            Check(capture.Wait(5000) && !server.Pending(),"Only one ordinary model request made for this turn");
            string wire=capture.Result;
            Check(!wire.Contains(privateNote) && !wire.Contains(privatePage),"Manner of speaking exposed unrelated account text or relationship history");
            var envelope=serializer.Deserialize<Dictionary<string,object>>(wire);
            return ((System.Collections.IList)envelope["messages"]).Cast<Dictionary<string,object>>()
                .Select(m=>m.ToDictionary(p=>p.Key,p=>(string)p.Value)).ToArray();
        };
        Func<Dictionary<string,string>[],string> notes=messages=>CompanionService.TurnNotes(messages.ToList())["content"];
        var first=send(words);
        string system=notes(first);
        Check(system.Contains("【这轮怎样接话】") && system.Contains("相处阶段：初识") && system.Contains("心情平稳") &&
            system.Contains("自嘲") && system.Contains("较真") && system.Contains("好奇") && system.Contains("只用刚说过的细节") &&
            first.Any(m=>m["role"]=="user" && m["content"].EndsWith("\n"+before)) &&
            first.Any(m=>m["role"]=="assistant" && m["content"].EndsWith("\n"+after)) && first.Last()["content"].Contains(words),
            "The same request gives the reply model character state, relationship and both speakers' recent words");
        owner.Feeling=new CharacterFeeling {First="开心",Second="挂心",Quote="那道折痕是我们留在灯罩上的",AtUtc=when.AddMinutes(-4),TurnId="fold-light"};
        var mixed=send(words);
        Check(notes(mixed).Contains("开心和挂心") && !notes(mixed).Contains(owner.Feeling.Quote),
            "A current, relevant mixed reaction changes the speaking context; evidence remains outside system instructions");
        for(int i=0;i<6;i++)
            owner.SharedMoments.Add(new SharedMoment {Kind=i%2==0?"shared":"chess",Detail=privatePage+i,AtUtc=when.AddDays(-8+i)});
        // Older changes have already been rolled into this persona's balance.
        owner.PriorBond=700;
        var close=send(words);
        Check(notes(close).Contains("相处阶段：默契") && notes(close).Contains("开心和挂心") &&
            close.Last()["content"]==mixed.Last()["content"] && notes(close)!=notes(mixed),
            "The stage changes a normal chat even if none of its six notebook events matches the subject");
        priorUser.Content="折错的地方我想记下来，下回再试一次。";
        priorReply.Content="好，先看看边上这一道。";
        var changedScene=send(words);
        Check(changedScene.Any(m=>m["content"].EndsWith("\n"+priorUser.Content)) && changedScene.Any(m=>m["content"].EndsWith("\n"+priorReply.Content)) &&
            changedScene.All(m=>!m["content"].EndsWith("\n"+before) && !m["content"].EndsWith("\n"+after)) &&
            notes(changedScene).Contains("相处阶段：默契") && notes(changedScene).Contains("开心和挂心"),
            "The same user line follows the actual preceding situation; the model has both utterances and the unchanged stage and mood");
        foreach(string input in new[]{"你刚才理解错了。","我今天很难过，只想听个人说话。","我现在不想开玩笑。"}) {
            string restrained=notes(send(input));
            Check(restrained.Contains("先接眼前的事") && restrained.Contains("把改对的字或结果直接写给他") &&
                !restrained.Contains("自嘲") && !restrained.Contains("开心和挂心"),
                "Correction, distress and declining jokes hold the optional styles back: "+input);
        }
        owner.Feeling.Quote=privatePage;
        var switched=send(words);
        Check(!notes(switched).Contains("开心和挂心") && !notes(switched).Contains("心情平稳"),
            "On a new subject only the residual mood is available, with no memory of its private cause");
        state.PersonaId=other;
        var fresh=send(words);
        Check(fresh[0]["content"].Contains("我喜欢做木工") && notes(fresh).Contains("相处阶段：初识") &&
            notes(fresh).Contains("心情平稳") && !notes(fresh).Contains("相处阶段：默契") &&
            fresh.All(m=>!m["content"].EndsWith("\n"+priorUser.Content)), "Another active character owns a fresh mood, stage and history");

        state.PersonaId=who; owner.Feeling.Quote="那道折痕是我们留在灯罩上的"; restore();
        var panel=new DeskPanel(pet) {Opacity=0,ShowActivated=false,ShowInTaskbar=false};
        var original=SynchronizationContext.Current;
        try {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(panel.Dispatcher));
            panel.Navigate("chat"); panel.Show(); panel.UpdateLayout();
            var capture=Task.Run(()=>Answer(server,response));
            Find<TextBox>(panel).Single(b=>Equals(b.Tag,who)).Text=words;
            Find<Button>(panel).Single(b=>Equals(b.Content,"发送")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(panel.WaitingForReply && timer.Elapsed<TimeSpan.FromSeconds(8)) {
                panel.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
                Thread.Sleep(10);
            }
            panel.UpdateLayout();
            Check(!panel.WaitingForReply && capture.Wait(1000) && !server.Pending() &&
                capture.Result.Contains("相处阶段：默契") && capture.Result.Contains("开心和挂心") &&
                Find<TextBox>(panel).Any(b=>b.IsReadOnly && b.Text==response),
                "The journal Send button uses the combined request and displays the model's text on its own");
        } finally { panel.ShutdownPanel(); SynchronizationContext.SetSynchronizationContext(original); }
    }

    [STAThread]
    public static int Main()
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
            Check(pet.RelationshipFor(who).Stage=="初识" && pet.RelationshipFor(who).Score==200,
                "Playing chess and the passing of a day leave the dialogue balance untouched");
            say("称呼我阿岚就好",start.AddDays(2),"阿岚。");
            Check(pet.RelationshipFor(who).Pages.Count==2,"Repeating the same chosen name using different wording must not earn another page");
            // Isolate the two thresholds without sending dozens of identical, invented conversations.
            Action<int> seedBalance=score=>{
                var path=Path.Combine(root,"companion.json");
                var saved=CompanionService.ReadState(path); var character=saved.Character(who);
                character.PriorBond=score; character.BondChanges=null;
                File.WriteAllText(path,new JavaScriptSerializer().Serialize(saved));
            };
            seedBalance(395);
            const string walk="今天路上看到一只小蜗牛，第一个就想讲给你听";
            string rapportWire=say(walk,start.AddDays(2),"它爬哪儿去了？\n[[feeling:none]]\n[[bond:靠近|"+walk+"]]");
            var familiar=pet.RelationshipFor(who);
            Check(rapportWire.Contains("[[bond:") && familiar.Stage=="熟悉" && familiar.Changes.Count==1 &&
                familiar.Score==395+familiar.Changes[0].Change && familiar.Changes[0].Quote==walk &&
                pet.History.Last().Content=="它爬哪儿去了？","An everyday chat changes the stage through the actual send path without showing the program receipt");
            say(walk,start.AddDays(2).AddMinutes(1),"我听着。\n[[bond:靠近|第一个就想讲给你听]]");
            Check(pet.RelationshipFor(who).Score==familiar.Score,"Repeating one interaction cannot duplicate the change");
            string wire=say("右上角又漏了，刚才那着棋你发现了吗？",start.AddDays(1),"发现了。");
            Check(wire.Contains("相处手记 · 熟悉") && wire.Contains("用户落在右上"),"Actual model request includes the related board");
            foreach(string words in new[]{"今天输了三局棋，有点烦","帮我查右上角那步棋的原理","天色还不错"})
                Check(!say(words,start.AddDays(1),"嗯。").Contains("【相处手记"),"An unrelated or serious turn acquired familiarity: "+words);
            say("我们一起把蓝纸书签做好了",start.AddDays(2),"做好了。");
            Play(pet,who,start.AddDays(2),1);
            say("我们一起把雪地图补好了",start.AddDays(3),"嗯。");
            Play(pet,who,start.AddDays(3),0);
            pet=new CompanionService("重启",root);
            Check(pet.RelationshipFor(who).Score==familiar.Score && pet.RelationshipFor(who).Pages.Count==6,
                "Playing and collecting six notebook pages neither raises nor lowers the saved score");
            seedBalance(698);
            const string listening="你说的那只风筝，我今天特意留意了一下";
            say(listening,start.AddDays(3),"嗯。\n[[bond:靠近|"+listening+"]]");
            Check(pet.RelationshipFor(who).Stage=="默契","A positive conversation crosses into rapport");
            Check(say("三子棋的右上角又漏了",start.AddDays(4),"看到了。").Contains("相处手记 · 默契"),"Same user case can now take the established stage");
            pet.SendAsync("记住：输棋的时候别逗我",CancellationToken.None).GetAwaiter().GetResult();
            Check(pet.GetMemoryNodes(who).Any(n=>n.Text=="输棋的时候别逗我" && !n.Pinned && !n.NotebookScore.HasValue),"A directly stated boundary remains recorded without a preset grade.");
            Check(!say("三子棋的右上角又漏了",start.AddDays(5),"嗯。").Contains("【相处手记"),"Explicit boundary suppresses optional familiarity");
            pet.SendAsync("记住：我们一起把蓝纸书签做好了",CancellationToken.None).GetAwaiter().GetResult();
            string shared=pet.GetMemoryNodes(who).Single(n=>n.Text.Contains("蓝纸书签")).Id;
            pet.DeleteMemory(who,shared);
            Check(!pet.RelationshipFor(who).Pages.Any(m=>m.Detail.Contains("蓝纸书签")),"Forgetting the memory removes the linked journal page");
            string quote="给你留了那个蓝纸风车";
            say("我"+quote+"，我还记得你挑它。",DateTime.UtcNow,"我记得。\n[[feeling:感动||"+quote+"|明显|亲近]]");
            Check(pet.RelationshipFor(who).Pages.Any(m=>m.Kind=="close" && m.Detail==quote),"A verified direct closeness receipt creates a dated page");
            say("刚才你理解错了，那是别人的事",DateTime.UtcNow,"明白。");
            Check(!pet.RelationshipFor(who).Pages.Any(m=>m.Kind=="close"),"A correction withdraws an erroneous closeness receipt");
            int earlier=pet.RelationshipFor(who).Score;
            const string insult="我就想拿你出气，你就是个废物";
            say(insult,DateTime.UtcNow,"我不喜欢你这样说。\n[[bond:受伤|"+insult+"]]");
            Check(pet.RelationshipFor(who).Score==earlier-20,"The ordinary send transaction persists a negative judgement");
            pet.ForgetBondChange(who,pet.RelationshipFor(who).Changes[0].TurnId);
            Check(new CompanionService("重启",root).RelationshipFor(who).Score==earlier,"Undoing a judgement restores the balance on disk");
            say("我们一起去签到打卡了",start.AddDays(6),"嗯。");
            Check(!pet.RelationshipFor(who).Pages.Any(m=>m.Detail.Contains("签到")),"Check-ins do not create a relationship page");
            string other=pet.SavePersona(null,"另外一位","测试");
            Check(pet.RelationshipFor(other).Pages.Count==0,"Relationship must be isolated by persona");
            panel=new DeskPanel(pet){Opacity=0,ShowInTaskbar=false,ShowActivated=false};
            panel.OpenSettingsPart("relationship"); panel.Show(); panel.UpdateLayout();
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
            Check(oldBook.Stage=="初识" && oldBook.Score==200 && oldBook.Pages.Count==2 && !oldBook.Pages.Any(m=>m.Detail.Contains("私人")),
                "Older pages stay available without converting chess boards or private reading into dialogue points");
            BondJudgements();
            ContextualBond(Path.Combine(root,"contextual-bond"),server);
            FeelingMilestones(Path.Combine(root,"feeling-milestones"),server);
            RemovingNegativeEvidence(Path.Combine(root,"retired-evidence"));
            WordingAtSend(Path.Combine(root,"wording"),server);
            Console.WriteLine("Relationship journal passed: stages, evidence, mood and dialogue on the same request, boundaries, real Send, restart and erasure.");
            return 0;
        } catch(Exception ex) {
            Console.Error.WriteLine(ex.GetBaseException().Message);
            return 1;
        } finally {
            server.Stop(); if(panel!=null) panel.ShutdownPanel(); app.Shutdown(); if(Directory.Exists(root)) Directory.Delete(root,true);
        }
    }
}
