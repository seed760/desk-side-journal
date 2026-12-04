using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class DiaryWorldUiTests
    {
        private static IEnumerable<T> Find<T>(DependencyObject root) where T:DependencyObject
        {
            if (root is T) yield return (T)root;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
                foreach(var child in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return child;
        }
        private static void Check(bool ok,string issue) { if(!ok) throw new Exception(issue); }
        private static void Pump(Window w)
        { w.UpdateLayout(); w.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {})); w.UpdateLayout(); }
        private static void Click(Window w,string label)
        {
            var b=Find<Button>(w).First(x=>x.IsVisible && AutomationProperties.GetName(x)==label);
            b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump(w);
        }
        private static bool Has(Window w,string words)
        { return Find<TextBlock>(w).Any(x=>x.IsVisible && x.Text.Contains(words)); }
        private static void Save(Window w,string name)
        {
            string dir=Environment.GetEnvironmentVariable("ZHIHUDESKPET_DIARY_PREVIEW");
            if(String.IsNullOrEmpty(dir)) return;
            Directory.CreateDirectory(dir); var scene=(FrameworkElement)w.Content;
            var image=new RenderTargetBitmap((int)Math.Ceiling(scene.ActualWidth),(int)Math.Ceiling(scene.ActualHeight),96,96,PixelFormats.Pbgra32);
            image.Render(scene); var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
            using(var output=File.Create(Path.Combine(dir,name+".png"))) png.Save(output);
        }
        // This is a disposable, already-written diary. No account, model or real chat is touched.
        private static void Seed(string directory,string who)
        {
            string file=Path.Combine(directory,"companion.json"); var json=new JavaScriptSerializer();
            var state=json.Deserialize<CompanionState>(File.ReadAllText(file)); var person=state.Character(who);
            person.Diary=new StoredDiary { Revision=1 }; var diary=person.Diary;
            string[] titles={"等你的第一场雪","夹在书里的蓝色","一枚月亮邮票","雨天的旧车票","书脊上的铅笔印","路灯亮的时候","铃兰开过了","海边的夜航"};
            string[] questions={"没有。明年我要去日本留学，等看见雪，我再说给你听。","我把蓝色那张留给你。","邮票上是一弯月亮。","车票还在口袋里。","这是你上次翻到的地方。","今天那盏灯亮了。","窗前的铃兰开过了。","我在海边走了一段。"};
            string[] answers={"那我等你的消息。","我还认得那个剪歪的小尖。","好小一弯。","边角都软了。","原来我读到这里了。","我们上次经过就亮着。","我想起它刚发芽的样子。","海风大吗？"};
            int[] strengths={92,78,47,63,35,69,22,53};
            string[] kinds={"promise","experience","interest","reflection","preference","plan","experience","interest"};
            var stamp=new DateTime(2026,11,27,6,15,0,DateTimeKind.Utc);
            for(int i=0;i<55;i++) {
                bool example=i<titles.Length; string id="fixture-"+i;
                var time=stamp.AddMinutes(i); string u=id+"-u",a=id+"-a";
                person.Turns.Add(new ChatEntry { Role="user",Content=example ? questions[i]:"换个话题 "+i,SentAtUtc=time,DiaryMessageId=u });
                person.Turns.Add(new ChatEntry { Role="assistant",Content=example ? answers[i]:"嗯，听着。",SentAtUtc=time.AddSeconds(1),DiaryMessageId=a });
                if(!example) continue;
                diary.Pages.Add(new DiaryPage { Id=id,Title=titles[i],Text=i==0 ? "我问起雪，你说，等明年去了日本，真遇见一场，就回来讲给我听。我把这句话留在这儿。":
                    questions[i]+" "+answers[i],Strength=strengths[i],Kind=kinds[i],State=i==0 ? "等一个后来":"记下了",
                    Reason=i==0 ? "是你亲口留给我的约定。":"那天的细节，我还记得。",
                    UpdatedAtUtc=time.ToString("o",CultureInfo.InvariantCulture),Aliases=new List<string> { i==0 ? "留学":"往事" },
                    EvidenceIds=new List<string> {u,a},Revisions=new List<DiaryRevision>() });
            }
            foreach(var pair in new[]{ new[]{0,7}, new[]{7,3}, new[]{1,4}, new[]{2,6} }) {
                var from=diary.Pages[pair[0]]; var to=diary.Pages[pair[1]];
                diary.Links.Add(new DiaryLink { FromId=from.Id,ToId=to.Id,Kind="related",Reason="两次聊天都说到出门路上想记住的事。",
                    EvidenceIds=new List<string>{ from.EvidenceIds[0],to.EvidenceIds[0] } });
            }
            ChatReplyBubbles.Store(person.Turns.Last(),new[] {"我在窗边听了一会儿雨。","后来才发现是屋檐上落下来的水滴。"});
            diary.Visits.Add(new DiaryVisit { PageId="fixture-2",Kind="recall",AtUtc=stamp.AddDays(4).ToString("o",CultureInfo.InvariantCulture) });
            File.WriteAllText(file,json.Serialize(state));
        }
        private static void CheckPresentation(DeskPanel panel,string directory,string owner)
        {
            string file=Path.Combine(directory,"companion.json");
            Func<ChatEntry> latest=()=>new JavaScriptSerializer().Deserialize<CompanionState>(File.ReadAllText(file)).Character(owner).Turns.Last();
            var methods=BindingFlags.Instance | BindingFlags.NonPublic; var present=typeof(DeskPanel).GetMethod("PresentReply",methods);
            var interrupt=typeof(DeskPanel).GetMethod("InterruptReplyPresentation",methods); var reveal=typeof(DeskPanel).GetMethod("RevealNextReply",methods);
            panel.OpenMiniChat(new Rect(0,0,1000,700),new Rect(100,150,180,240));
            panel.ReplyBubbleReceived+=delegate(string text) { panel.ReportDesktopReply(3); };
            var answer=latest(); present.Invoke(panel,new object[] {answer,owner});
            interrupt.Invoke(panel,null);
            Check(latest().DiaryShown.SequenceEqual(new[]{3,0}),"Interrupted compact chat records exactly the clipped prefix and no second bubble.");
            panel.Navigate("chat"); panel.Show(); Pump(panel);
            var next=Find<Button>(panel).FirstOrDefault(b=>b.IsVisible && AutomationProperties.GetName(b)=="较新的消息");
            if(next!=null) Click(panel,"较新的消息");
            present.Invoke(panel,new object[]{answer,owner}); reveal.Invoke(panel,new object[]{null,EventArgs.Empty});
            Check(latest().DiaryShown.SequenceEqual(new[]{-1,-1}),"An entire displayed answer is available before the next user message.");
        }
        [STAThread] public static int Main()
        {
            string dir=Path.Combine(Path.GetTempPath(),"ZhihuDeskPet-diary-ui-"+Guid.NewGuid().ToString("N"));
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown }; DeskPanel panel=null;
            try {
                var service=new CompanionService("# 人设\n我愿意等下一场雪。",dir); string owner=service.ActivePersona.Id;
                panel=new DeskPanel(service) { ShowActivated=false, ShowInTaskbar=false, Opacity=0 };
                panel.Show(); panel.Navigate("chat"); Pump(panel);
                Check(Find<Button>(panel).Any(x=>AutomationProperties.GetName(x)=="更换我的头像"),"The user's portrait still edits the user.");
                Click(panel,"打开她的星图"); var sky=panel.OwnedWindows.OfType<DiaryWorldWindow>().Single(); Pump(sky);
                Check(Has(sky,"第一篇日记") && Find<Button>(sky).Count(x=>Equals(x.Tag,"@persona"))==1,"Empty atlas has only a real persona.");
                Click(sky,"人设恒星"); Check(Has(sky,"我愿意等下一场雪。"),"The sun opens the actual persona."); sky.Close();
                Seed(dir,owner); Click(panel,"打开她的星图"); sky=panel.OwnedWindows.OfType<DiaryWorldWindow>().Single(); Pump(sky);
                Check(Has(sky,"8 篇日记") && Has(sky,"4 条关联"),"Atlas projects persisted fiction.");
                var stars=Find<Button>(sky).Where(b=>(b.Tag as string??"").StartsWith("fixture-")).ToArray();
                Check(stars.Length==8 && stars.All(b=>b.ActualWidth>=24 && b.ActualHeight>=24),"Every real star is an accessible target.");
                var snapshot=service.GetDiaryWorld(owner); var palette=DiarySky.ColorGroups(snapshot.Pages,snapshot.Links);
                Check(palette["fixture-0"]==palette["fixture-7"],"Connected memories share a colour.");
                Check(DiarySky.Band(70)=="中圈" && DiarySky.Band(50)=="中圈" && DiarySky.Band(49)=="外圈" &&
                    DiarySky.Intensity(49)<DiarySky.Intensity(92),"Band boundaries and brightness.");
                Click(sky,"等你的第一场雪 · 92%"); Check(Has(sky,"那我等你的消息。"),"Both parties' original visible lines can be read.");
                Save(sky,"diary-constellation");
                Click(sky,"↗  海边的夜航"); Check(Has(sky,"为什么相连") && Has(sky,"连线的出处"),"A real edge opens its own reason and sources.");
                Click(sky,"‹  日记簿");
                var search=Find<TextBox>(sky).Single(t=>AutomationProperties.GetName(t)=="查找日记");
                search.Text="留学"; Pump(sky);
                var expected=service.SearchDiaryWorld(owner,"留学",30);
                Check(expected[0].Id=="fixture-0" && Has(sky,expected.Count+" 篇日记") && expected.All(p=>Find<Button>(sky).Any(x=>Equals(x.Tag,p.Id))),
                    "User and model share the alias and connection search.");
                search.Clear(); Pump(sky);
                var date=Find<DatePicker>(sky).Single(); date.SelectedDate=new DateTime(2026,11,26); Pump(sky);
                Check(Has(sky,"没有找到这条线索"),"Calendar filters on Beijing date."); date.SelectedDate=null; Pump(sky);
                sky.Width=420; Pump(sky); Click(sky,"看星空"); Click(sky,"等你的第一场雪 · 92%");
                Check(Has(sky,"当时的聊天") && Find<ScrollViewer>(sky).Where(v=>v.IsVisible).All(v=>v.ScrollableWidth==0),"Narrow book is fully readable.");
                Click(sky,"回到原话 · 那我等你的消息。"); Pump(panel);
                Check(!panel.OwnedWindows.OfType<DiaryWorldWindow>().Any() && Find<DockPanel>(panel).Any(x=>Equals(x.Tag,"fixture-0-a") && x.IsVisible),
                    "Returning to an old reply goes through real 80-bubble paging.");
                Click(panel,"打开她的星图"); sky=panel.OwnedWindows.OfType<DiaryWorldWindow>().Single(); Pump(sky);
                Click(sky,"一枚月亮邮票 · 47%"); Click(sky,"忘记这一页"); Click(sky,"保留"); Check(Has(sky,"最近探访"),"Cancelling preserves a dark star.");
                Click(sky,"更正这一页"); var editor=Find<TextBox>(sky).Single(t=>AutomationProperties.GetName(t)=="日记正文");
                Check(editor.MaxLength==1600 && Find<TextBox>(sky).Single(t=>AutomationProperties.GetName(t)=="日记标题").MaxLength==120,"Edit limits match persistence.");
                editor.Text="我记得邮票上印的是弯月。"; Click(sky,"保存更正");
                Check(Has(sky,"手记更正") && !Find<Button>(sky).Any(b=>AutomationProperties.GetName(b).StartsWith("回到原话 · ")),
                    "A handwritten correction is not presented as a chat message.");
                Click(sky,"忘记这一页"); Click(sky,"确认忘记"); Check(!Find<Button>(sky).Any(x=>Equals(x.Tag,"fixture-2")),"Forgotten star vanishes in the open world.");
                sky.Close(); CheckPresentation(panel,dir,owner);
                Console.WriteLine("Diary world UI tests passed (portrait, empty sky, layers, paths, evidence, paging, narrow layout and forgetting).");
                return 0;
            } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { if(panel!=null) panel.ShutdownPanel(); app.Shutdown(); if(Directory.Exists(dir)) Directory.Delete(dir,true); }
        }
    }
}
