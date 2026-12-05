using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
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
    internal static class ReadingDeskUiTests
    {
        private static class OfficialFixture
        {
            internal static int Searches;
            internal static Task<string> Get(Uri uri, string key, CancellationToken token)
            {
                token.ThrowIfCancellationRequested();
                if (uri.AbsolutePath == "/api/v1/user/favlists" || uri.AbsolutePath == "/api/v1/user/collections")
                    return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
                if (uri.AbsolutePath == "/api/v1/user/question_recommendations")
                    return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[]}}");
                Check(uri.AbsolutePath == "/api/v1/content/zhihu_search", "Unexpected request: " + uri.AbsolutePath);
                Searches++;
                var titles = new[] {"第一次观星，该从哪里开始？","怎样拍摄星空？","为什么星星有不同的颜色？"};
                var details = new[] {"观星可以先从月亮旁边最亮的那颗星开始，慢慢熟悉夜空。","星空摄影可以先找一个视野开阔的地方。","不同的表面温度会让恒星呈现不同的颜色。"};
                var rows = titles.Select((title,i) => new { Title = title, ContentText = details[i], AuthorName = "观星手记",
                    Url = "https://www.zhihu.com/question/123/answer/" + (456+i) }).ToArray();
                return Task.FromResult(new JavaScriptSerializer().Serialize(new { Code = 0, Data = new { Items = rows } }));
            }
        }
        private sealed class ReadingModel : IDisposable
        {
            private readonly System.Net.Sockets.TcpListener listener =
                new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
            internal const string Thought = "她教我先认月亮旁边的亮星，比一下子背一张星图亲切多了。";
            internal const string FirstLine = "今晚要不要试着认一颗星？";
            internal const string SecondLine = "看山觉得月亮旁边那颗好找。";
            internal const string Letter = FirstLine + "\n" + SecondLine;
            internal string Url { get; private set; }
            internal ReadingModel()
            {
                listener.Start();
                Url = "http://127.0.0.1:" + ((System.Net.IPEndPoint)listener.LocalEndpoint).Port + "/v1";
            }
            internal Task Reply(bool share)
            {
                return ReplyText(new JavaScriptSerializer().Serialize(new { reflection = Thought, remember = share, share = share, letter = share ? Letter : "" }));
            }
            internal async Task ReplyThen(string first, string second)
            {
                await ReplyText(first).ConfigureAwait(false);
                await ReplyText(second).ConfigureAwait(false);
            }
            internal Task ReplyText(string content, Action beforeReply = null)
            {
                return Task.Run(delegate {
                    using (var socket = listener.AcceptTcpClient())
                    using (var stream = socket.GetStream())
                    {
                        stream.ReadTimeout = 8000;
                        var bytes = new List<byte>();
                        string ending = "\r\n\r\n";
                        for (int matched = 0; matched < ending.Length;)
                        {
                            int next = stream.ReadByte();
                            Check(next >= 0 && bytes.Count < 16384,"Incomplete request headers.");
                            bytes.Add((byte)next);
                            matched = next == ending[matched] ? matched + 1 : next == '\r' ? 1 : 0;
                        }
                        string headers = System.Text.Encoding.ASCII.GetString(bytes.ToArray());
                        if (headers.IndexOf("Expect: 100-continue",StringComparison.OrdinalIgnoreCase) >= 0)
                            Write(stream,"HTTP/1.1 100 Continue\r\n\r\n");
                        string field = headers.Split('\n').First(x => x.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase));
                        int length = Int32.Parse(field.Substring(field.IndexOf(':')+1));
                        Check(length > 0 && length < 100000,"Expected a bounded model request.");
                        using (var payload = new BinaryReader(stream,System.Text.Encoding.UTF8,true))
                            Check(payload.ReadBytes(length).Length == length,"Incomplete request.");
                        if (beforeReply != null) beforeReply();
                        var serializer = new JavaScriptSerializer();
                        var body = serializer.Serialize(new { choices = new[] { new { message = new { content = content } } } });
                        Write(stream,"HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nConnection: close\r\nContent-Length: " +
                            System.Text.Encoding.UTF8.GetByteCount(body) + "\r\n\r\n" + body);
                    }
                });
            }
            private static void Write(Stream stream,string message)
            {
                var bytes = System.Text.Encoding.UTF8.GetBytes(message);
                stream.Write(bytes,0,bytes.Length);
            }
            public void Dispose() { listener.Stop(); }
        }
        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i=0; i<VisualTreeHelper.GetChildrenCount(root); ++i)
                foreach (T value in Find<T>(VisualTreeHelper.GetChild(root,i))) yield return value;
        }
        private static void Check(bool value,string message) { if (!value) throw new InvalidOperationException(message); }
        private static void Pump(Window window)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {}));
            window.UpdateLayout();
        }
        private static void Until(Window window,Func<bool> reached,string failure)
        {
            var timer = Stopwatch.StartNew();
            while (!reached() && timer.ElapsedMilliseconds < 5000) { Pump(window); Thread.Sleep(5); }
            Check(reached(),failure);
        }
        private static Button Button(Window w,string text)
        { return Find<Button>(w).Single(b => b.IsVisible && (Equals(b.Content,text) || AutomationProperties.GetName(b) == text)); }
        private static void Click(Window w,string text)
        {
            var b = Button(w,text); Check(b.IsEnabled,text + " disabled");
            b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Pump(w);
        }
        private static void Toggle(DeskPanel panel)
        {
            var b = Find<CheckBox>(panel).Single(x => Equals(x.Content,"允许她自己看知乎"));
            // Run the genuine ToggleButton path (toggles IsChecked before raising Click).
            typeof(ToggleButton).GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(b,null); Pump(panel);
        }
        private static FieldInfo PetField(string name)
        { return typeof(PetWindow).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance); }
        private static void Due(PetWindow pet, bool read)
        {
            PetField("nextIdleCard").SetValue(pet,TimeSpan.Zero);
            if (!read) PetField("nextSpeech").SetValue(pet,TimeSpan.Zero);
            PetField("nextRead").SetValue(pet,read ? TimeSpan.Zero : TimeSpan.MaxValue);
            pet.OnReadingClock(); Pump(pet);
        }
        private static void DueFact(PetWindow pet)
        {
            PetField("nextIdleCard").SetValue(pet,TimeSpan.Zero);
            PetField("nextKnowledge").SetValue(pet,TimeSpan.Zero);
            pet.OnReadingClock(); Pump(pet);
        }

        private static Button ShowDueReminder(PetWindow pet, DeskPanel panel, string dir, string title)
        {
            var now = DateTimeOffset.Now;
            Func<List<AgendaItem>> add = () => new AgendaStore(dir).Add(title, now.AddMinutes(-1), now.AddMinutes(-3));
            typeof(AgendaView).GetMethod("TryUpdate", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(panel.Reminders, new object[] { add, false });
            panel.Reminders.CheckReminders(); pet.UpdateLayout();
            return Find<Button>(pet).Single(b => b.IsVisible && AutomationProperties.GetAutomationId(b) == "ReadCurrentReminder");
        }
        private static TimeSpan SpeechWait(PetWindow pet, bool fact = false)
        {
            return (TimeSpan)PetField(fact ? "nextKnowledge" : "nextSpeech").GetValue(pet) - Elapsed(pet);
        }
        private static TimeSpan Elapsed(PetWindow pet)
        {
            return ((Stopwatch)PetField("knowledgeTime").GetValue(pet)).Elapsed;
        }
        private static void RemainingNear(TimeSpan actual, TimeSpan expected, string action)
        {
            Check((actual - expected).Duration() < TimeSpan.FromSeconds(3),
                action + " should leave " + expected + ", got " + actual);
        }
        private static void StoredWait(string dir, TimeSpan expected, string action)
        {
            var ticks = DesktopPreferences.Load(dir).SpeechRemainingTicks;
            Check(ticks.HasValue, action + " should save the remaining wait.");
            RemainingNear(TimeSpan.FromTicks(ticks.Value), expected, action);
        }
        private static void CheckNewWait(PetWindow pet)
        {
            double minutes = SpeechWait(pet).TotalMinutes;
            Check(minutes >= 9.8 && minutes <= 45, "Personal-letter opportunity is within 10–45 minutes.");
        }
        private static void SleepOrWake(PetWindow pet)
        {
            typeof(PetWindow).GetMethod("ToggleSleep",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(pet,null); Pump(pet);
        }
        private static void Power(PetWindow pet, int broadcast)
        {
            typeof(PetWindow).GetMethod("OnPowerMessage",BindingFlags.NonPublic|BindingFlags.Instance)
                .Invoke(pet,new object[] {IntPtr.Zero,0x0218,new IntPtr(broadcast),IntPtr.Zero,false});
        }

        private static void FrozenSchedule(string dir)
        {
            var twenty = TimeSpan.FromMinutes(20);
            var seven = TimeSpan.FromMinutes(7);
            var prefs = new DesktopPreferences { MuteLetters = true, MuteKnowledge = true, SpeechRemainingTicks = twenty.Ticks,
                KnowledgeRemainingTicks = TimeSpan.FromMinutes(61.3).Ticks };
            prefs.Save(dir);
            DeskPanel panel = null;
            PetWindow pet = null;
            try
            {
                panel = new DeskPanel(new CompanionService("测试",dir)) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
                pet = new PetWindow(panel,dir,delegate { return true; },delegate { return true; }) { Opacity = 0, ShowActivated = false };
                pet.Show(); Pump(pet);
                RemainingNear(SpeechWait(pet),twenty,"Existing twenty-minute interval");
                RemainingNear(SpeechWait(pet,true),TimeSpan.FromMinutes(45),"Limit the old knowledge wait to the new maximum");
                PetField("nextKnowledge").SetValue(pet,Elapsed(pet)+TimeSpan.FromMinutes(4));
                // Move its deadline thirteen minutes closer, as if thirteen awake minutes had passed.
                var deadline = (TimeSpan)PetField("nextSpeech").GetValue(pet) - TimeSpan.FromMinutes(13);
                PetField("nextSpeech").SetValue(pet,deadline);
                PetField("nextSpeechCheckpoint").SetValue(pet,TimeSpan.Zero);
                pet.OnReadingClock();
                StoredWait(dir,seven,"Periodic checkpoint");

                SleepOrWake(pet);
                Check(panel.DesktopPrefs.Sleeping, "Rest mode is active.");
                pet.OnReadingClock();
                StoredWait(dir,seven,"Rest");
                SleepOrWake(pet);
                RemainingNear(SpeechWait(pet),seven,"Wake");
                RemainingNear(SpeechWait(pet,true),TimeSpan.FromMinutes(4),"Preserve accrued knowledge progress, even below the new minimum");

                panel.Navigate("focus"); panel.Show(); Pump(panel); Click(panel,"开始专注");
                pet.OnReadingClock();
                StoredWait(dir,seven,"Focus");
                // Two simultaneous reasons to pause must not resume either timer prematurely.
                typeof(PetWindow).GetMethod("HideToTray",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(pet,null);
                Check(!pet.IsVisible && panel.FocusSessionRunning,"Tray stow during focus");
                pet.Recall(); Pump(pet);
                Check(PetField("awakeSession").GetValue(pet) == null,"Restoring from tray while focus is running stays frozen");
                panel.Show(); Pump(panel); Click(panel,"暂停");
                RemainingNear(SpeechWait(pet),seven,"Pausing focus after recall");

                Power(pet,4);
                pet.OnReadingClock();
                Check(PetField("awakeSession").GetValue(pet) == null,"System suspend freezes the schedule");
                StoredWait(dir,seven,"System suspend");
                Power(pet,18);
                RemainingNear(SpeechWait(pet),seven,"System resume");
                // Simulate a sleep that advanced the monotonic clock eight hours before a broadcast arrived.
                var oldTick = Elapsed(pet) - TimeSpan.FromHours(8);
                PetField("lastSpeechTick").SetValue(pet,oldTick);
                PetField("nextSpeech").SetValue(pet,oldTick + seven);
                pet.OnReadingClock();
                RemainingNear(SpeechWait(pet),seven,"Long system suspension");

                // Exit normally with the pet still visible, then load its files in fresh application objects.
                pet.Cleanup(); pet.Hide(); panel.ShutdownPanel(); pet = null; panel = null;
                StoredWait(dir,seven,"Exit");
                File.SetLastWriteTimeUtc(Path.Combine(dir,"desktop.json"),DateTime.UtcNow.AddDays(-3));
                panel = new DeskPanel(new CompanionService("测试",dir)) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
                pet = new PetWindow(panel,dir,delegate { return true; },delegate { return true; }) { Opacity = 0, ShowActivated = false };
                pet.Show(); Pump(pet);
                RemainingNear(SpeechWait(pet),seven,"Restart");
                var oneMinute = TimeSpan.FromMinutes(1);
                PetField("nextSpeech").SetValue(pet,Elapsed(pet) + oneMinute);
                pet.OnReadingClock();
                RemainingNear(SpeechWait(pet),oneMinute,"Checking before the saved deadline");
                Due(pet,false);
                CheckNewWait(pet);
                Check(!panel.DesktopPrefs.Sleeping && !panel.FocusSessionRunning, "Clean restart is awake.");
            }
            finally
            {
                if (pet != null) { pet.Cleanup(); pet.Hide(); }
                if (panel != null) panel.ShutdownPanel();
            }
        }
        private static void LetterSourceSwitches(DeskPanel panel, CompanionService service)
        {
            string[] keys = { "agenda", "time", "weather" };
            string[] labels = { "待办", "北京时间", "天气" };
            var boxes = Find<CheckBox>(panel).ToList();
            for (int i = 0; i < keys.Length; i++) {
                var box = boxes.Single(b => AutomationProperties.GetName(b) == "来信话题：" + labels[i]);
                Check(box.IsChecked == true && service.AllowsOccasion(keys[i]), "Saved older preferences allow " + keys[i]);
                box.IsChecked = false; box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(!service.AllowsOccasion(keys[i]) && service.AllowsOccasion(keys[(i+1)%keys.Length]), "Only this source is muted");
                box.IsChecked = true; box.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            var letters = boxes.Single(b => Equals(b.Content, "允许她偶尔来信"));
            var weather = boxes.Single(b => Equals(b.Content, "天气"));
            letters.IsChecked = false; letters.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(!weather.IsEnabled && keys.All(k => !service.AllowsOccasion(k)), "Muting all letters keeps individual choices");
            Check(Find<TextBlock>(panel).Single(t=>AutomationProperties.GetName(t)=="上次来信机会").Text.Contains("来信已关闭"),
                "The public switch has a truthful explanation while the journal is open");
            letters.IsChecked = true; letters.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(weather.IsEnabled && keys.All(service.AllowsOccasion), "Unmuting letters restores individual choices");
        }

        private static void AgendaLetterAtDesk(string directory)
        {
            var prefs = new DesktopPreferences { MuteTimeLetters = true, MuteWeatherLetters = true, MuteKnowledge = true };
            prefs.Save(directory);
            var service = new CompanionService("喜欢剪纸。", directory);
            var now = DateTimeOffset.UtcNow;
            new AgendaStore(directory).Add("校对纸鹤图样", now.AddHours(2), now);
            DeskPanel panel = null;
            PetWindow pet = null;
            using (var model = new ReadingModel()) {
                try {
                    service.SaveProfile(null, "桌边来信测试", model.Url, "test-reader", "", true);
                    panel = new DeskPanel(service) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
                    panel.Show(); panel.Navigate("chat"); Pump(panel);
                    pet = new PetWindow(panel, directory) { Opacity = 0, IsHitTestVisible = false, ShowActivated = false };
                    pet.Show(); Pump(pet);
                    string[] parts = {"校对纸鹤图样。","我想留一张。","夹进本子里。","就这儿。","留点空白。","嗯。","靠近页脚。","像个小书签。","不用贴胶带。","这样我喜欢。"};
                    var received = model.ReplyText(new JavaScriptSerializer().Serialize(new {choice="continue",text=String.Join("\n",parts)}));
                    Due(pet, false);
                    Until(pet, () => service.Transcript.Any(t => t.Role == "letter" && t.Content.Contains("校对纸鹤图样")),
                        "The normal pet timer must publish a real agenda-based letter without a Zhihu account.");
                    received.GetAwaiter().GetResult();
                    Until(panel, () => Find<TextBox>(panel).Any(t => t.IsReadOnly && t.IsVisible && t.Text.Contains("校对纸鹤图样")),
                        "The open notebook must receive the local agenda fact.");
                    var bubble = (Border)PetField("bubble").GetValue(pet);
                    var text = (TextBlock)PetField("bubbleText").GetValue(pet);
                    Check(bubble.IsVisible && text.Text.Contains("校对纸鹤图样"), "A voluntary desk letter reaches the pet bubble.");
                    var advance = typeof(PetWindow).GetMethod("NextLetterBubble",BindingFlags.Instance|BindingFlags.NonPublic);
                    foreach (var next in parts.Skip(1)) {
                        advance.Invoke(pet,null);
                        Check(text.Text==next, "Next desktop letter bubble should read "+next);
                    }
                    Check(service.Transcript.Count(t=>t.Role=="letter")==10 &&
                        service.GetMemoryNodes(service.ActivePersona.Id).Count(n=>n.Kind==MemoryKind.Letter)==1,"Ten short messages share one letter memory");
                    // Advance the first letter's cooldown without waiting ten real minutes.
                    var file=Path.Combine(directory,"companion.json");
                    var state=CompanionService.ReadState(file);
                    state.LastLetterUtcTicks=DateTime.UtcNow.AddMinutes(-15).Ticks;
                    File.WriteAllText(file,new JavaScriptSerializer().Serialize(state));
                    string[] follow={"窗台那只燕子。","又绕回来一圈。","这次停住了。"};
                    received=model.ReplyText(new JavaScriptSerializer().Serialize(new {choice="continue",response="unknown",
                        mood=(string)null,keep_waiting=false,text=String.Join("\n",follow)}));
                    Due(pet,false);
                    Until(pet,()=>text.Text==follow[0],"The first desktop bubble of a response to an earlier unanswered letter");
                    received.GetAwaiter().GetResult();
                    var delivered=(ReadingShare)PetField("bubbleLetter").GetValue(pet);
                    Check(delivered.Seed.WaitingDecision!=null && !panel.Reader.IsCurrent(delivered) && panel.Reader.CanContinueLetter(delivered),
                        "The settled wait invalidates the old draft but the committed letter is eligible for display");
                    advance.Invoke(pet,null);
                    Check(text.Text==follow[1],"The second bubble uses the saved follow-up after the old wait ended");
                    service.ClearHistory();
                    advance.Invoke(pet,null);
                    Check(text.Text!=follow[2] && !panel.Reader.CanContinueLetter(delivered) &&
                        PetField("bubbleLetter").GetValue(pet)==null,"Clearing the stored letter suppresses its final queued bubble");
                }
                finally {
                    if (pet != null) { pet.Cleanup(); pet.Hide(); }
                    if (panel != null) panel.ShutdownPanel();
                }
            }
        }

        private static void QuietLetterAtDesk(string directory)
        {
            var prefs = new DesktopPreferences {MuteTimeLetters=true, MuteWeatherLetters=true, MuteAgendaLetters=true, MuteKnowledge=true};
            prefs.Save(directory);
            var service = new CompanionService("说话很安静。",directory);
            DeskPanel panel=null; PetWindow pet=null;
            try {
                panel=new DeskPanel(service) {Opacity=0, ShowActivated=false, ShowInTaskbar=false};
                panel.Show(); panel.OpenSettingsPart("reading"); Pump(panel);
                pet=new PetWindow(panel,directory) {Opacity=0, ShowActivated=false, IsHitTestVisible=false};
                pet.Show(); Pump(pet);
                Func<string> status=()=>Find<TextBlock>(panel).Single(t=>AutomationProperties.GetName(t)=="上次来信机会").Text;
                Due(pet,false);
                Check(status().Contains("还没配置好"),"Unconfigured model has its own reason");
                using(var model=new ReadingModel()) {
                    service.SaveProfile(null,"测试",model.Url,"local-status","",true);
                    var response=model.ReplyThen("{\"choice\":\"quiet\"}","{\"mood\":null,\"rapport\":null}"); Due(pet,false);
                    Until(pet,()=>status().Contains("选择了沉默"),"Model silence was never recorded in the reading desk");
                    response.GetAwaiter().GetResult();
                    var report=service.LetterStatusForChat("今天怎么不主动说话啦 不开心吗",service.ActivePersona.Id);
                    Check(report.Contains(status()) && !report.Contains("检查封面") && !service.Transcript.Any(t=>t.Role=="letter"),
                        "Chat can cite the actual UI result, without task text or a made-up letter");
                    SleepOrWake(pet);
                    Check(service.LastLetterSummary(service.ActivePersona.Id).Contains("桌宠正在休息"),"Pet rest appears as a current pause");
                }
            }
            finally { if(pet!=null) { pet.Cleanup(); pet.Hide(); } if(panel!=null) panel.ShutdownPanel(); }
        }

        private static void Snapshot(Window panel)
        {
            string output = Environment.GetEnvironmentVariable("ZHIHUDESKPET_READING_PREVIEW");
            if (String.IsNullOrWhiteSpace(output)) return;
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(panel.ActualWidth),(int)Math.Ceiling(panel.ActualHeight),96,96,PixelFormats.Pbgra32);
            bmp.Render((Visual)panel.Content); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            using (var file = File.Create(output)) png.Save(file);
        }

        private static void ArchivePages(string folder)
        {
            var account=new ZhihuAccountService(folder,new ZhihuOfficialClient(OfficialFixture.Get));
            account.ConnectAsync("paper-fixture",CancellationToken.None).GetAwaiter().GetResult();
            var service=new CompanionService("爱看纸张",folder,account);
            var rows=Enumerable.Range(1,18).Select(i=>new ReadingEntry {Scope=account.ReadingScope+"."+service.ActivePersona.Id,
                Url="https://www.zhihu.com/question/30/answer/"+(100+i),Title="第"+i+"篇读帖",Summary="纸样",Topic="纸",
                Reason="好奇",ReadUtc=new DateTime(2026,11,i,0,0,0,DateTimeKind.Utc),Reflection="折痕"+i}).ToArray();
            File.WriteAllText(Path.Combine(folder,"zhihu-reading.json"),new JavaScriptSerializer().Serialize(new {Entries=rows}));
            var panel=new DeskPanel(service) {Opacity=0,ShowActivated=false,ShowInTaskbar=false};
            try {
                panel.Show(); panel.OpenSettingsPart("reading"); Pump(panel);
                Func<string,bool> shown=t=>Find<TextBlock>(panel).Any(w=>w.IsVisible && w.Text==t);
                Check(shown("1 / 3 页 · 18 篇") && shown("折痕18") && !shown("折痕1"),"Only one archive page is rendered.");
                Click(panel,"最早一页");
                Check(shown("3 / 3 页 · 18 篇") && shown("折痕1") && !shown("折痕18"),"Earliest page opens in the real notebook.");
                Click(panel,"上一页");
                Check(shown("2 / 3 页 · 18 篇"),"The previous page remains accessible.");
                var search=Find<TextBox>(panel).Single(b=>AutomationProperties.GetName(b)=="查找阅读档案");
                search.Text="第11篇"; Click(panel,"查找");
                Check(shown("1 / 1 页 · 1 篇") && shown("折痕11"),"Searching across all pages while autonomous reading is off.");
            } finally { panel.ShutdownPanel(); account.StopFavoritesSync(); }
        }

        [STAThread]
        internal static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var temp = Path.Combine(Path.GetTempPath(),"ZhihuDeskPet-reading-ui-" + Guid.NewGuid().ToString("N"));
            PetWindow pet = null; DeskPanel panel = null;
            try
            {
                ArchivePages(Path.Combine(temp,"archive-pages"));
                FrozenSchedule(Path.Combine(temp,"freeze"));
                QuietLetterAtDesk(Path.Combine(temp,"quiet-desk"));
                AgendaLetterAtDesk(Path.Combine(temp,"desk-letter"));
                new DesktopPreferences { ModelReadingChoice=false }.Save(temp);
                var account = new ZhihuAccountService(temp,new ZhihuOfficialClient(OfficialFixture.Get));
                account.ConnectAsync("reading-ui-fixture",CancellationToken.None).GetAwaiter().GetResult();
                var service = new CompanionService("你喜欢天文。",temp,account);
                var persona = service.ActivePersona.Id;
                panel = new DeskPanel(service) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
                panel.Show(); Pump(panel);
                var input = Find<TextBox>(panel).Single(x => !x.IsReadOnly);
                input.Text = "记住：我喜欢天文学"; Click(panel,"发送");
                Until(panel,() => service.GetMemoryNodes(persona).Any(n => n.Kind == MemoryKind.Interest),"No-key chat did not store the explicit memory.");
                panel.Navigate("settings"); Pump(panel); Click(panel,"知乎"); Click(panel,"阅读手帐");
                Check(!Find<Button>(panel).Any(b => Equals(b.Content,"现在读一篇") || Equals(b.Content,"收一封来信")) &&
                    !DesktopPreferences.Load(temp).AllowZhihuReading && OfficialFixture.Searches == 0,"Starts paused, without manual read or claim actions.");
                LetterSourceSwitches(panel,service);
                using (var model = new ReadingModel())
                {
                    service.SaveProfile(null,"阅读测试",model.Url,"test-reader","",true);
                    pet = new PetWindow(panel,temp) { Opacity = 0, IsHitTestVisible = false, ShowActivated = false };
                    pet.Show(); Pump(pet);
                    ((Border)PetField("bubble").GetValue(pet)).Visibility = Visibility.Hidden;
                    // Force a plain-letter opportunity while the journal is open, then let its model finish after rest.
                    using (var received = new ManualResetEventSlim())
                    using (var release = new ManualResetEventSlim())
                    {
                        var lateReply = model.ReplyText("刚才想到那颗星了。", delegate { received.Set(); release.Wait(4000); });
                        Due(pet,false);
                        Until(pet, () => received.IsSet, "A plain-letter proposal should reach the model.");
                        SleepOrWake(pet);
                        release.Set();
                        Until(pet, () => lateReply.IsCompleted, "Rest should release the pending letter request.");
                        try { lateReply.GetAwaiter().GetResult(); } catch (IOException) { }
                        Pump(pet);
                        Check(panel.DesktopPrefs.Sleeping && !service.Transcript.Any(t => t.Role == "letter") &&
                            !service.GetMemoryNodes(persona).Any(n => n.Kind == MemoryKind.Letter),
                            "A model's late letter cannot be added to chat or memory during rest.");
                        SleepOrWake(pet);
                        RemainingNear(SpeechWait(pet),TimeSpan.Zero,"Cancelled letter is due again on wake");
                        // Advance through a silent opportunity before testing the separate reading clock.
                        panel.DesktopPrefs.MuteLetters = true;
                        pet.OnReadingClock();
                        panel.DesktopPrefs.MuteLetters = false;
                        CheckNewWait(pet);
                    }
                    Toggle(panel);
                    Check(DesktopPreferences.Load(temp).AllowZhihuReading,"Opt-in persists.");
                    var pace = Find<ComboBox>(panel).Single(c => AutomationProperties.GetName(c) == "阅读效率");
                    pace.SelectedIndex = 2; Pump(panel);
                    Check(DesktopPreferences.Load(temp).ReadingPace == 2 && panel.Reader.ModelLimit == 24,"Changing pace updates persisted budget.");
                    var server = model.Reply(true);
                    Until(panel,() => Find<TextBlock>(panel).Any(t => t.Text == ReadingModel.Thought),
                        "Normal timer must read and render a reflection while the reading desk stays open.");
                    server.GetAwaiter().GetResult();
                    var entry = panel.Reader.Recent().Single();
                    Check(entry.WantsToShare && OfficialFixture.Searches == 1 && panel.Reader.ModelCallsToday == 1,"Model decided on first letter.");
                    var span = (TimeSpan)PetField("nextRead").GetValue(pet) - ((Stopwatch)PetField("knowledgeTime").GetValue(pet)).Elapsed;
                    Check(span.TotalMinutes > 5 && span.TotalMinutes <= 14,"Fast mode actually changes reading time.");
                    pace = Find<ComboBox>(panel).Single(c => AutomationProperties.GetName(c) == "阅读效率");
                    pace.SelectedIndex = 0; Pump(panel);
                    span = (TimeSpan)PetField("nextRead").GetValue(pet) - ((Stopwatch)PetField("knowledgeTime").GetValue(pet)).Elapsed;
                    Check(span.TotalMinutes > 39 && span.TotalMinutes <= 65 && panel.Reader.SearchLimit == 6,"Slow mode reschedules and changes budget.");
                    var prepared = panel.Reader.PrepareShare(true);
                    Check(prepared != null && !service.GetMemoryNodes(persona).Any(n => n.Kind == MemoryKind.Letter),"Drafting is not delivery.");
                    panel.Navigate("chat"); Pump(panel);
                    Find<TextBox>(panel).Single(t => !t.IsReadOnly).Text = "我正在写的草稿";
                    CheckNewWait(pet);
                    server=model.ReplyText(new JavaScriptSerializer().Serialize(new {choice="continue",text=ReadingModel.Letter}));
                    Due(pet,false);
                    Until(pet,()=>service.Transcript.Any(t=>t.Role=="letter"),"The normal pet timer must wait for the model to select the read post.");
                    server.GetAwaiter().GetResult();
                    CheckNewWait(pet);
                    Check(service.Transcript.Where(t => t.Role == "letter").Select(t => t.Content)
                        .SequenceEqual(new[] { ReadingModel.FirstLine, ReadingModel.SecondLine }) &&
                        service.GetMemoryNodes(persona).Count(n => n.Kind == MemoryKind.Letter) == 1 &&
                        !panel.Reader.MarkShown(prepared),"Automatic silent delivery writes one real chat letter and one memory.");
                    Until(panel,() => Find<TextBox>(panel).Any(t => t.IsReadOnly && t.IsVisible && t.Text == ReadingModel.SecondLine),
                        "An already-open chat didn't receive the independently delivered letter.");
                    Check(Find<TextBox>(panel).Single(t => !t.IsReadOnly).Text == "我正在写的草稿" &&
                        !service.Transcript.Where(t=>t.Role=="letter").Any(t=>t.Sources!=null),
                        "Live delivery keeps the draft and respects a text-only letter.");
                    var letterBubble = (Border)PetField("bubble").GetValue(pet);
                    var bubbleText = (TextBlock)PetField("bubbleText").GetValue(pet);
                    Check(letterBubble.IsVisible && bubbleText.Text == ReadingModel.FirstLine &&
                        AutomationProperties.GetName(letterBubble) == "知乎娘来信，点开聊天", "First short message appears at the pet.");
                    var nowDue = DateTimeOffset.Now;
                    Func<List<AgendaItem>> addDue = () => new AgendaStore(temp).Add("交读书报告", nowDue.AddMinutes(-1), nowDue.AddMinutes(-3));
                    typeof(AgendaView).GetMethod("TryUpdate", BindingFlags.NonPublic | BindingFlags.Instance)
                        .Invoke(panel.Reminders, new object[] { addDue, false });
                    panel.Reminders.CheckReminders(); pet.UpdateLayout();
                    var readDue = Find<Button>(pet).Single(b => AutomationProperties.GetAutomationId(b) == "ReadCurrentReminder");
                    Check(AutomationProperties.GetName(readDue).Contains("交读书报告"), "Due reminder gets its own bubble during a burst of messages.");
                    typeof(PetWindow).GetMethod("NextLetterBubble", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(pet, null);
                    Check(readDue.IsVisible, "A letter timer cannot replace the active reminder.");
                    readDue.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    Check(bubbleText.Text == ReadingModel.SecondLine, "The next short letter message resumes when the reminder has been read.");
                    panel.OpenSettingsPart("reading"); Pump(panel);
                    Snapshot(panel);
                    panel.Navigate("focus"); Pump(panel); Click(panel,"开始专注"); panel.Hide(); Pump(panel);
                    Due(pet,true); Check(panel.Reader.Recent().Count == 1,"Focus protects the reading budget.");
                    panel.Show(); Pump(panel); Click(panel,"暂停");
                    panel.Navigate("chat"); Pump(panel);
                    server = model.Reply(false);
                    Due(pet,true); Until(panel,() => panel.Reader.Recent().Any(e => e.Url != entry.Url && e.Reflection == ReadingModel.Thought),
                        "Second reflection was not written while chatting.");
                    server.GetAwaiter().GetResult();
                    Check(panel.Reader.PrepareShare(true) == null,"A private model reflection creates no letter.");
                    PetField("typingUntil").SetValue(pet,Elapsed(pet) + TimeSpan.FromSeconds(5));
                    DueFact(pet);
                    Check(SpeechWait(pet,true)<=TimeSpan.Zero,"A knowledge opportunity waits while the user is typing.");
                    PetField("typingUntil").SetValue(pet,TimeSpan.Zero);
                    var memories = service.GetMemoryNodes(persona).Select(n => n.Id).ToArray();
                    var historyCount = service.Transcript.Count;
                    panel.Knowledge.AcceptHotPage(new[] { new ZhihuKnowledgeCard { Title = "夜空中为什么会有流星？", Author = "看星星",
                        Text = "流星体进入大气层时，会形成一道可见的光迹。", Url = "https://www.zhihu.com/question/991" } });
                    panel.SetReadingAllowed(false);
                    panel.DesktopPrefs.MuteLetters = true;
                    ((Border)PetField("bubble").GetValue(pet)).Visibility = Visibility.Hidden; // Finish the wake greeting before the next idle opportunity.
                    using (var received = new ManualResetEventSlim())
                    using (var release = new ManualResetEventSlim())
                    {
                        server = model.ReplyText("分享",delegate { received.Set(); release.Wait(4000); });
                        DueFact(pet); Until(pet,() => received.IsSet,"Kanshan decision did not reach the model.");
                        SleepOrWake(pet);
                        Check(panel.DesktopPrefs.Sleeping, "Rest command immediately suspends speech.");
                        SleepOrWake(pet);
                        release.Set();
                        try { server.GetAwaiter().GetResult(); } catch (IOException) { } // HTTP cancellation may close the socket before the server replies.
                        Pump(pet);
                        RemainingNear(SpeechWait(pet,true),TimeSpan.Zero,"Cancelled knowledge decision is due again on wake");
                        Check(!Find<TextBlock>(pet).Any(t => t.IsVisible && t.Text == "看山小知识") && service.Transcript.Count == historyCount,
                            "Sleeping then waking invalidates an in-flight decision and leaves chat untouched.");
                    }
                    ((Border)PetField("bubble").GetValue(pet)).Visibility = Visibility.Hidden;
                    using (var received = new ManualResetEventSlim())
                    using (var release = new ManualResetEventSlim())
                    {
                        server = model.ReplyText("分享",delegate { received.Set(); release.Wait(4000); });
                        DueFact(pet); Until(pet,() => received.IsSet,"Second decision was not started.");
                        PetField("lastSpeechTick").SetValue(pet, TimeSpan.FromHours(-1));
                        release.Set();
                        Until(pet,() => server.IsCompleted && SpeechWait(pet,true) < TimeSpan.FromHours(3),
                            "After a system pause, the first callback must discard the old session.");
                        RemainingNear(SpeechWait(pet,true),TimeSpan.Zero,"Suspended decision preserves its due state");
                        Check(!Find<TextBlock>(pet).Any(t => t.IsVisible && t.Text == "看山小知识"),
                            "A decision completed during suspension is discarded even if the reply arrives ahead of the next timer tick.");
                    }
                    server = model.ReplyText("沉默");
                    DueFact(pet);
                    Until(pet,() => server.IsCompleted && SpeechWait(pet,true) < TimeSpan.FromHours(3),"A silent opportunity did not finish.");
                    server.GetAwaiter().GetResult(); Check(SpeechWait(pet,true).TotalMinutes >= 9.8 && SpeechWait(pet,true).TotalMinutes <= 45, "Knowledge gets its own 10–45 minute interval.");
                    Check(!Find<TextBlock>(pet).Any(t => t.IsVisible && t.Text == "看山小知识") && service.Transcript.Count == historyCount,
                        "Model can decline even when knowledge is the only enabled channel.");
                    panel.Knowledge.AcceptHotPage(new[] { new ZhihuKnowledgeCard { Title = "流星为什么有不同颜色？", Author = "看星星",
                        Text = "发光时的化学元素会影响流星在夜空中的颜色。", Url = "https://www.zhihu.com/question/992" } });
                    var tip = (Border)PetField("knowledgeCard").GetValue(pet);
                    using (var received = new ManualResetEventSlim())
                    using (var release = new ManualResetEventSlim())
                    {
                        server = model.ReplyText("分享", delegate { received.Set(); release.Wait(4000); });
                        DueFact(pet);
                        Until(pet, () => received.IsSet, "With the journal open an idle card can still be chosen.");
                        var receipt = ShowDueReminder(pet, panel, temp, "截稿");
                        release.Set();
                        Until(pet, () => server.IsCompleted && SpeechWait(pet, true) <= TimeSpan.Zero,
                            "A reminder that arrives during the model call keeps the approved card due.");
                        Check(!tip.IsVisible && receipt.IsVisible, "The reminder wins the desktop without losing the approved result.");
                        receipt.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                        PetField("nextIdleCard").SetValue(pet, TimeSpan.Zero);
                        pet.OnReadingClock(); Pump(pet);
                        Check(panel.IsVisible && tip.IsVisible, "Releasing the desktop displays the already approved card without another model answer.");
                    }
                    Check(Find<Button>(pet).Any(b => b.IsVisible && Equals(b.Tag,"https://www.zhihu.com/question/992")) &&
                        service.Transcript.Count == historyCount && service.GetMemoryNodes(persona).Select(n => n.Id).SequenceEqual(memories),
                        "Kanshan uses the public hot page and never writes letters, chat or memory.");

                    var shownCard = (Button)PetField("originalLink").GetValue(pet);
                    var firstUrl = shownCard.Tag;
                    var interrupted = ShowDueReminder(pet, panel, temp, "交插画");
                    Check(!tip.IsVisible && interrupted.IsVisible, "An arrived deadline interrupts the card.");
                    interrupted.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    PetField("nextIdleCard").SetValue(pet, TimeSpan.Zero);
                    pet.OnReadingClock(); Pump(pet);
                    Check(tip.IsVisible && Equals(shownCard.Tag, firstUrl),
                        "The same knowledge card resumes after the deadline even when the next automatic opportunity is far away.");
                    var hideCard = Find<Button>(tip).Single(b => Equals(b.Content, "×"));
                    hideCard.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    var prefs = panel.DesktopPrefs;
                    prefs.SaveChoice(temp, p => p.KnowledgeGrade = UsageGrade.Quick);
                    panel.Knowledge.AcceptHotPage(new[] { new ZhihuKnowledgeCard { Title = "第一次观星看哪里？", Author = "看星星",
                        Text = "先从月亮旁边最亮的那颗星开始，慢慢认识夜空。", Url = "https://www.zhihu.com/question/993" } });
                    DueFact(pet);
                    Until(pet, () => tip.IsVisible && Equals(shownCard.Tag, "https://www.zhihu.com/question/993"),
                        "Local interest matching displays a card with no model listener answering.");
                    panel.SetKnowledgeAllowed(false);
                    Check(!tip.IsVisible, "Turning off automatic cards cancels automatic display.");
                    DueFact(pet); Check(!tip.IsVisible, "Off leaves automatic cards out of the chat and desktop.");
                    panel.Knowledge.AcceptHotPage(new[] { new ZhihuKnowledgeCard { Title = "怎样辨认海鸥？", Author = "看鸟",
                        Text = "还可以比较嘴的形状和翅膀上的不同斑纹。", Url = "https://www.zhihu.com/question/994" } });
                    pet.RequestKnowledge(true);
                    Until(pet, () => tip.IsVisible && Equals(shownCard.Tag,"https://www.zhihu.com/question/994"),
                        "A manual tap can request a new card when automatic knowledge is off.");
                    var journal = new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(temp,"zhihu-knowledge.json")));
                    var marks = ((System.Collections.IEnumerable)journal["Events"]).Cast<Dictionary<string,object>>().ToArray();
                    Check(marks.Count(m => Equals(m["Url"],firstUrl) && Equals(m["Outcome"],"已显示") && Equals(m["Manual"],false)) == 1 &&
                        marks.Any(m => Equals(m["Outcome"],"等空位")) && marks.Any(m => Equals(m["Outcome"],"略过")) &&
                        marks.Any(m => Equals(m["Outcome"],"已显示") && Equals(m["Manual"],true)),
                        "History distinguishes waiting, editorial silence, manual and automatic delivery, and counts resuming only once.");
                    panel.SetReadingAllowed(true);
                    panel.DesktopPrefs.Sleeping = true;
                    Due(pet,true); Check(panel.Reader.Recent().Count == 2,"Sleep suppresses reading.");
                    panel.DesktopPrefs.Sleeping = false;
                    pet.Hide(); Due(pet,true); Check(panel.Reader.Recent().Count == 2,"Hidden pet stays quiet.");
                    // The hidden-state probe deliberately made reading due. Park that deadline while
                    // reopening the UI so a legitimate enabled tick cannot race the opt-out click.
                    PetField("nextRead").SetValue(pet,TimeSpan.MaxValue);
                    pet.Show(); Pump(pet); CheckNewWait(pet);
                    panel.Show(); panel.OpenSettingsPart("reading"); Pump(panel); Toggle(panel);
                    Check(!DesktopPreferences.Load(temp).AllowZhihuReading && !pet.PresentShare(prepared),"Disabling invalidates prepared share.");
                    int beforeReads = panel.Reader.Recent().Count, beforeLetters = service.Transcript.Count(t => t.Role == "letter");
                    int beforeSearches = OfficialFixture.Searches;
                    Due(pet,true); Check(panel.Reader.Recent().Count == beforeReads && service.Transcript.Count(t => t.Role == "letter") == beforeLetters &&
                        OfficialFixture.Searches == beforeSearches,
                        "No more reading or letters after opt-out.");
                }
                Console.WriteLine("Reading desk UI passed (frozen speech across rest, focus, tray, system sleep and restart, model silence and in-flight cancellation)."); return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally
            {
                if (pet != null) { pet.Hide(); pet.Cleanup(); }
                if (panel != null) panel.ShutdownPanel(); app.Shutdown();
                if (Directory.Exists(temp)) Directory.Delete(temp,true);
            }
        }
    }
}
