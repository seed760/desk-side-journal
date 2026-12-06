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
using System.Windows.Input;
using System.Windows.Interop;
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
        private static void Escape(Window w)
        {
            w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),Environment.TickCount,Key.Escape)
                { RoutedEvent=Keyboard.PreviewKeyDownEvent }); Pump(w);
        }
        private static void CheckFullWindow(Window w,Window owner)
        {
            var monitor=System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(owner).Handle).Bounds;
            var origin=w.PointToScreen(new Point(0,0)); var far=w.PointToScreen(new Point(w.ActualWidth,w.ActualHeight));
            Check(Math.Abs(origin.X-monitor.Left)<2 && Math.Abs(origin.Y-monitor.Top)<2 &&
                Math.Abs(far.X-monitor.Right)<2 && Math.Abs(far.Y-monitor.Bottom)<2 && w.ResizeMode==ResizeMode.NoResize,
                "The sky covers the owner's full monitor, including its taskbar area. Bounds "+origin+"–"+far+", monitor "+monitor);
        }
        private static void CheckFilterPanel(DiaryWorldWindow w,CompanionService service,string owner)
        {
            var world=service.GetDiaryLibrary(owner); var sky=Find<DiarySky>(w).Single();
            Click(w,"筛选星图"); Click(w,"记忆度 · 高于 70%"); Click(w,"笔记特征 · 承诺");
            var choices=world.Pages.Where(p=>p.Strength>70 && DiaryTraits.Read(p).Contains("promise")).ToList();
            Check(choices.Any(p=>p.Kind=="experience"),"A promise can also appear as the secondary trait of an experience.");
            Check(choices.Count>0 && Has(w,choices.Count+" / 37 篇"),"Memory strength and category intersect.");
            Click(w,"完成"); Click(w,"查找日记");
            var rows=Find<Button>(w).Where(b=>b.IsVisible && AutomationProperties.GetName(b).StartsWith("翻开日记 · ")).ToList();
            Check(rows.Count==choices.Count && choices.All(p=>rows.Any(b=>AutomationProperties.GetName(b)=="翻开日记 · "+p.Title)),
                "The directory lists the same intersection even after the filter controls close.");
            var displayed=world.Pages.Where(p=>{
                try { sky.ProjectedPosition(p.Id); return true; } catch(System.Collections.Generic.KeyNotFoundException) { return false; }
            }).ToList();
            Check(displayed.Select(p=>p.Id).OrderBy(id=>id).SequenceEqual(choices.Select(p=>p.Id).OrderBy(id=>id)),
                "Only matching diary pages have points in the filtered sky.");
            var query=Find<TextBox>(w).Single(t=>AutomationProperties.GetName(t)=="查找日记"); query.Text="留学"; Pump(w);
            Check(Has(w,"等你的第一场雪") && !Has(w,"一枚月亮邮票"),"Search still works inside the filtered world.");
            Click(w,"筛选星图");
            var day=Find<DatePicker>(w).Single(); Click(w,"时间 · 北京时间 · 指定日期"); day.IsDropDownOpen=false;
            day.SelectedDate=new DateTime(2026,11,26); Pump(w); Check(Has(w,"0 / 37 篇"),"A different Beijing date excludes even the matching search.");
            day.SelectedDate=new DateTime(2026,11,27); Pump(w); Check(!Has(w,"0 / 37 篇"),"A matching Beijing date restores the searched page.");
            Click(w,"清除筛选"); Click(w,"完成"); Check(query.Text=="留学","Clearing filters preserves the typed search.");
            Click(w,"收起日记"); Click(w,"筛选星图"); Click(w,"笔记特征 · 旧手记");
            Check(Has(w,"1 / 37 篇"),"Legacy notes have a separate category.");
            Click(w,"记忆度 · 低于 50%"); Check(Has(w,"0 / 37 篇"),"An ungraded note does not yet belong to a numerical tier.");
            Click(w,"记忆度 · 待评"); Check(Has(w,"1 / 37 篇"),"Ungraded notebook entries can be found directly.");
            Click(w,"清除筛选"); Check(Has(w,"37 / 37 篇"),"Clearing restores the entire visible library.");
            Save(w,"diary-star-filters"); Click(w,"完成");
            // A revision belongs to the local Beijing day even when its UTC calendar date differs.
            var selectors=Find<DiaryWorldFilters>(w).Single(); day.SelectedDate=new DateTime(2026,11,28);
            var revised=new DiaryPage { UpdatedAtUtc="2026-11-20T08:00:00Z",Revisions=new List<DiaryRevision> {
                new DiaryRevision {AtUtc="2026-11-27T16:00:00Z"} } };
            Check(selectors.Includes(revised,new DateTime(2026,11,30),DateTime.UtcNow),"Remembering a revision matches its Beijing date.");
            day.SelectedDate=null;
            Click(w,"筛选星图"); Click(w,"时间 · 北京时间 · 近 7 天");
            Check(selectors.Includes(revised,new DateTime(2026,12,4),DateTime.UtcNow) && !selectors.Includes(revised,new DateTime(2026,12,5),DateTime.UtcNow),
                "The seven-day choice includes today and its six preceding Beijing dates.");
            Click(w,"清除筛选"); Click(w,"记忆度 · 50–70%");
            Check(new[]{49,50,70,71}.Select(s=>selectors.Includes(new DiaryPage {Strength=s},BeijingTime.Today,DateTime.UtcNow)).SequenceEqual(new[]{false,true,true,false}),
                "Both strength boundaries use the same tiers as the star map.");
            Click(w,"清除筛选"); Click(w,"相处约定 · 生效中"); Check(Has(w,"2 / 37 篇"),"Only two current agreements in this archive.");
            Click(w,"记忆度 · 低于 50%"); Check(Has(w,"1 / 37 篇"),"An active agreement can live in the outer region.");
            Click(w,"完成"); Click(w,"查找日记");
            Check(Has(w,"一枚月亮邮票") && !Has(w,"等你的第一场雪"),"A low-strength interest page with an agreement survives both filters.");
            Click(w,"翻开日记 · 一枚月亮邮票"); Check(Has(w,"约定生效中") && Has(w,"如今怎样相处") && Has(w,"平日相处"),"The diary heading shows that the agreement is still active.");
            Click(w,"收起日记"); Click(w,"筛选星图"); Click(w,"记忆度 · 不限"); Click(w,"相处约定 · 已结束或到期");
            Check(Has(w,"2 / 37 篇"),"Ended and expired agreements share an archive filter; pages without an agreement do not match.");
            Click(w,"完成"); Click(w,"查找日记");
            Check(Has(w,"夹在书里的蓝色") && Has(w,"雨天的旧车票"),"The archive returns the two actual historical agreements.");
            Click(w,"翻开日记 · 夹在书里的蓝色");
            Check(Has(w,"当时的约定") && (Has(w,"约定已结束") || Has(w,"约定已到期")) && !Has(w,"如今怎样相处"),"Historical agreements remain readable and display their status above the diary.");
            Click(w,"收起日记"); Click(w,"筛选星图"); Click(w,"相处约定 · 生效中"); Click(w,"笔记特征 · 承诺");
            Check(Has(w,"1 / 37 篇"),"A promise-category note alone does not count as a current agreement.");
            var deadline=new DateTime(2026,12,5,16,0,0,DateTimeKind.Utc);
            var dated=new DiaryPage { Kind="promise",Agreement=new LivingAgreement {Status="active",Until="2026-12-06 00:00"} };
            Check(selectors.Includes(dated,BeijingTime.Today,deadline.AddTicks(-1)) && !selectors.Includes(dated,BeijingTime.Today,deadline),
                "A dated agreement expires at the exact Beijing minute used for chat.");
            Click(w,"清除筛选"); Click(w,"完成");
        }
        private static void OpenPage(Window w,string title)
        {
            Click(w,"查找日记");
            Find<TextBox>(w).Single(t=>AutomationProperties.GetName(t)=="查找日记").Text=title;
            Pump(w); Click(w,"翻开日记 · "+title);
        }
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
                if(i>=36) continue;
                diary.Pages.Add(new DiaryPage { Id=id,Title=example ? titles[i] : "同行手札 · "+i,Text=i==0 ? "我问起雪，你说，等明年去了日本，真遇见一场，就回来讲给我听。我把这句话留在这儿。":
                    example ? questions[i]+" "+answers[i] : "我留下了出门时那一点小事。",Strength=example ? strengths[i] : 18+i*7%78,Kind=kinds[i%kinds.Length],State=i==0 ? "等一个后来":"记下了",
                    Reason=i==0 ? "是你亲口留给我的约定。":"那天的细节，我还记得。",
                    UpdatedAtUtc=time.ToString("o",CultureInfo.InvariantCulture),Aliases=new List<string> { i==0 ? "留学":"往事" },
                    EvidenceIds=new List<string> {u,a},Revisions=new List<DiaryRevision>() });
                if(i==1) diary.Pages[i].Traits=new List<string>{"experience","promise","preference"};
                if(i<4) diary.Pages[i].Agreement=new LivingAgreement {
                    Status=i==1 ? "ended" : "active",Scope=i==2 ? "daily" : "scene",Kind=i==2 ? "habit":"promise",
                    Duration=i==2 ? "ongoing":"once",Until=i==3 ? "2020-01-01 00:00":null,Speaker="user",
                    Line=questions[i],Scene=i==2 ? "" : titles[i],Reason="当时亲口说的。",
                    Quotes=new List<AgreementQuote> {new AgreementQuote {Id=u,Role="user",Quote=questions[i]}} };
            }
            foreach(var pair in new[]{ new[]{0,7}, new[]{7,3}, new[]{1,4}, new[]{2,6} }) {
                var from=diary.Pages[pair[0]]; var to=diary.Pages[pair[1]];
                diary.Links.Add(new DiaryLink { FromId=from.Id,ToId=to.Id,Kind="related",Reason="两次聊天都说到出门路上想记住的事。",
                    EvidenceIds=new List<string>{ from.EvidenceIds[0],to.EvidenceIds[0] } });
            }
            person.Memories.Add(new MemoryNode {Id="old-memo",Kind=MemoryKind.Interest,Text="收在抽屉里的半枚贝壳。",
                Topic="那枚贝壳",Source="主人主动要求记住",Pinned=true,UpdatedUtc=stamp,Evidence=new[]{"小时候留下的"}});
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
                Check(!service.IsAchievementUnlocked("world"),"Opening the chat alone does not visit the stars.");
                Click(panel,"打开她的世界"); var sky=panel.OwnedWindows.OfType<DiaryWorldWindow>().Single(); Pump(sky);
                Check(service.IsAchievementUnlocked("world"),"Opening the actual star map via the portrait registers the visit.");
                CheckFullWindow(sky,panel);
                Check(sky.Title=="她的世界" && !Find<TextBox>(sky).Any(x=>x.IsVisible) && !Has(sky,"第一篇日记"),"The sky opens without a drawer.");
                Check(Object.ReferenceEquals(Find<TextBlock>(sky).Single(x=>x.Text=="她的世界").FontFamily,Paper.TitleFace),"Rounded bundled display face.");
                Click(sky,"查找日记"); Check(Has(sky,"第一篇日记"),"The search drawer explains an empty sky.");
                Escape(sky); Check(sky.IsVisible && sky.ResizeMode==ResizeMode.CanResize && Has(sky,"第一篇日记"),"Esc restores a window while leaving its open drawer in place.");
                Escape(sky); Check(sky.IsVisible && Has(sky,"第一篇日记"),"A second Esc leaves the world open.");
                Click(sky,"进入全屏"); CheckFullWindow(sky,panel);
                Click(sky,"收起日记");
                Click(sky,"人设恒星"); Check(Has(sky,"我愿意等下一场雪。"),"The sun opens the actual persona."); Click(sky,"关闭她的世界");
                Check(!panel.OwnedWindows.OfType<DiaryWorldWindow>().Any(),"The top-right close button closes the fullscreen world.");
                Seed(dir,owner); Click(panel,"打开她的世界"); sky=panel.OwnedWindows.OfType<DiaryWorldWindow>().Single(); Pump(sky);
                CheckFullWindow(sky,panel); Escape(sky); CheckFilterPanel(sky,service,owner);
                var field=Find<DiarySky>(sky).Single();
                Check(!field.ShowLabels && field.ActualWidth>sky.ActualWidth*.97 && !Has(sky,"日记簿"),"Default sky fills the window with names and book closed.");
                Save(sky,"diary-universe");
                Click(sky,"显示星名"); Check(field.ShowLabels,"Eye switch reveals labels."); Click(sky,"隐藏星名");
                Check(!field.ShowLabels && Enumerable.Range(0,36).All(i=>!Double.IsNaN(field.ProjectedPosition("fixture-"+i).X)),
                    "Every page has its own projected point, beyond the first dozen.");
                Click(sky,"查找日记"); Check(Has(sky,"37 篇笔记"),"Live directory includes legacy notes and new diaries.");
                var sunButton=Find<Button>(sky).Single(b=>AutomationProperties.GetName(b)=="人设恒星");
                Click(sky,"下一页"); Check(Has(sky,"2 / 4"),"Only the searchable directory paginates."); Click(sky,"上一页");
                Check(ReferenceEquals(sunButton,Find<Button>(sky).Single(b=>AutomationProperties.GetName(b)=="人设恒星")),
                    "Paging the book leaves the same sky controls in place.");
                var lookup=Find<TextBox>(sky).Single(t=>AutomationProperties.GetName(t)=="查找日记");
                lookup.Text="往事"; Pump(sky);
                Check(Has(sky,"35 篇笔记") || Has(sky,"36 篇笔记") || Has(sky,"37 篇笔记"),
                    "The user can browse beyond the thirty results a model tool call is allowed to see.");
                lookup.Text="贝壳"; Pump(sky);
                var original=service.GetDiaryLibrary(owner).Pages.Single(p=>p.NotebookSource!=null);
                Click(sky,"翻开日记 · "+original.Title);
                Check(Has(sky,"收在抽屉里的半枚贝壳") && Has(sky,"小时候留下的") && Has(sky,"记录来源"),"A legacy note and its actual saved evidence remain in the world.");
                Check(!original.NotebookSource.Pinned && !Find<Button>(sky).Any(x=>x.IsVisible && AutomationProperties.GetName(x).Contains("固定")),
                    "The old pin is released and the sky has no action that silently reapplies it.");
                Click(sky,"收起日记");
                var snapshot=service.GetDiaryWorld(owner); var palette=DiarySky.ColorGroups(snapshot.Pages,snapshot.Links);
                Check(palette["fixture-0"]==palette["fixture-7"],"Connected memories share a colour.");
                Check(DiarySky.Band(70)=="中圈" && DiarySky.Band(50)=="中圈" && DiarySky.Band(49)=="外圈" &&
                    DiarySky.Intensity(49)<DiarySky.Intensity(92),"Band boundaries and brightness.");
                OpenPage(sky,"等你的第一场雪"); Check(Has(sky,"那我等你的消息。"),"Both parties' original visible lines can be read.");
                Save(sky,"diary-universe-page");
                Click(sky,"↗  海边的夜航"); Check(Has(sky,"为什么相连") && Has(sky,"连线的出处"),"A real edge opens its own reason and sources.");
                Click(sky,"‹  日记簿");
                var search=Find<TextBox>(sky).Single(t=>AutomationProperties.GetName(t)=="查找日记");
                search.Text="留学"; Pump(sky);
                var expected=service.SearchDiaryWorld(owner,"留学",30);
                Check(expected[0].Id=="fixture-0" && Has(sky,expected.Count+" 篇笔记") && expected.All(p=>!Double.IsNaN(field.ProjectedPosition(p.Id).X)),
                    "User and model share the alias and connection search.");
                search.Clear(); Pump(sky);
                var date=Find<DatePicker>(sky).Single(); date.SelectedDate=new DateTime(2026,11,26); Pump(sky);
                Check(Has(sky,"没有找到这条线索"),"Calendar filters on Beijing date."); date.SelectedDate=null; Pump(sky);
                sky.Width=420; Pump(sky); Click(sky,"收起日记");
                Check(field.ActualWidth>sky.ActualWidth*.97,"Narrow sky keeps the full viewport.");
                Click(sky,"筛选星图"); Click(sky,"进入全屏"); Escape(sky);
                Check(Math.Abs(sky.ActualWidth-420)<2 && Has(sky,"筛选星图") &&
                    Find<ScrollViewer>(sky).Where(v=>v.IsVisible).All(v=>v.ScrollableWidth==0),
                    "Returning to the user's narrow window retains its width and fits the filter panel.");
                Click(sky,"完成"); OpenPage(sky,"等你的第一场雪");
                Check(Has(sky,"当时的聊天") && Find<ScrollViewer>(sky).Where(v=>v.IsVisible).All(v=>v.ScrollableWidth==0),"Narrow book is fully readable.");
                Click(sky,"回到原话 · 那我等你的消息。"); Pump(panel);
                Check(!sky.IsVisible && Find<DockPanel>(panel).Any(x=>Equals(x.Tag,"fixture-0-a") && x.IsVisible),
                    "Returning to an old reply shows the correct chat bubble and puts the open world aside.");
                Click(panel,"打开她的世界"); Check(sky==panel.OwnedWindows.OfType<DiaryWorldWindow>().Single() && sky.IsVisible,
                    "The avatar restores the same world after visiting a quote."); Pump(sky); CheckFullWindow(sky,panel);
                OpenPage(sky,"一枚月亮邮票"); Click(sky,"忘记这一页"); Click(sky,"保留"); Check(Has(sky,"最近探访"),"Cancelling preserves a dark star.");
                Click(sky,"更正这一页"); var editor=Find<TextBox>(sky).Single(t=>AutomationProperties.GetName(t)=="日记正文");
                Check(editor.MaxLength==1600 && Find<TextBox>(sky).Single(t=>AutomationProperties.GetName(t)=="日记标题").MaxLength==120,"Edit limits match persistence.");
                editor.Text="我记得邮票上印的是弯月。"; Click(sky,"筛选星图"); Click(sky,"笔记特征 · 兴趣"); Click(sky,"清除筛选"); Click(sky,"完成");
                Check(editor.IsVisible && editor.Text=="我记得邮票上印的是弯月。","Temporarily filtering preserves a handwritten draft.");
                Click(sky,"保存更正");
                Check(Has(sky,"手记更正") && !Find<Button>(sky).Any(b=>AutomationProperties.GetName(b).StartsWith("回到原话 · ")),
                    "A handwritten correction is not presented as a chat message.");
                Click(sky,"忘记这一页"); Click(sky,"确认忘记"); Click(sky,"查找日记"); Check(Has(sky,"36 篇笔记"),"Forgotten star vanishes in the open world.");
                sky.Close(); CheckPresentation(panel,dir,owner);
                Console.WriteLine("Diary universe UI passed: monitor fullscreen, Esc/close, combined date-strength-category filtering, search, labels, retained notes, evidence, paging, narrow layout and forgetting.");
                return 0;
            } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { if(panel!=null) panel.ShutdownPanel(); app.Shutdown(); if(Directory.Exists(dir)) Directory.Delete(dir,true); }
        }
    }
}
