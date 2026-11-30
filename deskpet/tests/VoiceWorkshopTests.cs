using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ZhihuPet;

internal static class VoiceWorkshopTests
{
    const string Good = "{\"options\":[{\"line\":\"湖蓝色，像雨停后的天。\",\"habit\":\"选一件，说出细节。\"}," +
        "{\"line\":\"轮到我就留墨绿。\",\"habit\":\"第一句就表态。\"},{\"line\":\"我想把绿的搁在窗边。\",\"habit\":\"借具体场景说自己的想法。\"}]}";

    static void Check(bool ok, string detail) { if (!ok) throw new Exception(detail); }

    static void WaitFor(Func<bool> ready, string detail)
    {
        var watch = Stopwatch.StartNew();
        while (!ready() && watch.Elapsed < TimeSpan.FromSeconds(9))
        { Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {})); Thread.Sleep(10); }
        Check(ready(), detail);
    }

    static IEnumerable<T> Controls<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T) yield return (T)child;
            foreach (var found in Controls<T>(child)) yield return found;
        }
    }

    static void Click(FrameworkElement root, string label)
    {
        var button = Controls<Button>(root).Single(b => Object.Equals(b.Content,label) || AutomationProperties.GetName(b) == label);
        Check(button.IsEnabled,"Button disabled: " + label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); root.UpdateLayout();
    }

    static Task<string> Model(TcpListener server, string answer, Action received = null)
    {
        return Task.Run(delegate {
            using (var client = server.AcceptTcpClient())
            using (var stream = client.GetStream())
            using (var header = new MemoryStream())
            {
                stream.ReadTimeout = 5000;
                for (int marker = 0; marker < 4;)
                {
                    int b = stream.ReadByte();
                    if (b < 0 || header.Length > 12000) throw new InvalidDataException();
                    header.WriteByte((byte)b); marker = b == "\r\n\r\n"[marker] ? marker + 1 : b == '\r' ? 1 : 0;
                }
                string headers = Encoding.ASCII.GetString(header.ToArray());
                if (headers.IndexOf("100-continue",StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    byte[] go = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); stream.Write(go,0,go.Length);
                }
                string len = headers.Split('\n').First(line => line.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase));
                byte[] request = new byte[int.Parse(len.Substring(len.IndexOf(':') + 1))];
                for (int at = 0; at < request.Length;)
                {
                    int n = stream.Read(request, at, request.Length - at);
                    if (n == 0) throw new EndOfStreamException(); at += n;
                }
                if (received != null) received();
                byte[] body = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new {
                    choices = new[] { new { message = new { content = answer } } }
                }));
                byte[] prefix = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " +
                    body.Length + "\r\n\r\n");
                try { stream.Write(prefix,0,prefix.Length); stream.Write(body,0,body.Length); }
                catch (IOException) { if (received == null) throw; }
                return Encoding.UTF8.GetString(request);
            }
        });
    }

    static string SystemFor(CompanionService service, string persona, string user, bool post = false)
    {
        var owner = CompanionService.ReadState(Path.Combine(service.ChatDataDirectory,"companion.json")).Character(persona);
        bool used;
        return service.Context(owner, user, false, null, new List<MemoryNode>(), out used, post)[0]["content"];
    }

    static void Exercise(CompanionService service, string directory, TcpListener server)
    {
        string persona = service.ActivePersona.Id;
        string second = service.SavePersona(null,"另一个人设","SECOND-REHEARSAL-PERSONA");
        int stars = service.GetMemoryNodes(persona).Count;
        var mock = Model(server, Good);
        var options = service.TryWorkshopSceneAsync(second,"closing", CancellationToken.None).GetAwaiter().GetResult();
        string request = mock.GetAwaiter().GetResult();
        Check(options.Length == 3 && request.Contains("SECOND-REHEARSAL-PERSONA") && !request.Contains("PRIMARY-PERSONA") &&
            request.Contains("今天先不复盘") && request.Contains("voice-model") && service.ActivePersona.Id == persona,
            "Only the selected persona and current model see a rehearsal");
        mock = Model(server,Good, () => service.SavePersona(second,"另一个人设","EDITED-SECOND-PERSONA"));
        try { service.TryWorkshopSceneAsync(second,"closing",CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Stale rehearsal accepted"); }
        catch (OperationCanceledException) { }
        mock.GetAwaiter().GetResult();
        var panel = new DeskPanel(service) { Opacity = 0, ShowInTaskbar = false, ShowActivated = false };
        try
        {
            panel.Show(); panel.Navigate("settings"); panel.UpdateLayout(); Click(panel,"人设");
            var view = Controls<VoiceWorkshopView>(panel).Single();
            view.IsExpanded = true; panel.UpdateLayout();
            var picker = Controls<ComboBox>(view).Single();
            var sample = Controls<TextBox>(view).Single(t => AutomationProperties.GetName(t) == "自写试演回答");
            var habit = Controls<TextBox>(view).Single(t => AutomationProperties.GetName(t) == "表达习惯预览");
            var generate = Controls<Button>(view).Single(b => Object.Equals(b.Content, "生成三种说法"));
            Check(picker.Items.Count == 7, "Missing scene");
            mock = Model(server,"```json\n" + Good + "\n```");
            Click(view,"生成三种说法");
            WaitFor(() => generate.IsEnabled, "Audition did not finish");
            Check(Controls<Button>(view).Count(b => AutomationProperties.GetName(b).StartsWith("选用：")) == 3,
                "Did not display three real choices: " + String.Join(" / ", Controls<TextBlock>(view).Select(t => t.Text)));
            request = mock.GetAwaiter().GetResult(); Check(request.Contains("PRIMARY-PERSONA") && request.Contains("湖蓝"), "Incorrect workshop prompt");
            Check(request.Contains("每句单独拿出来都要完整回应") && request.Contains("每个候选都亲自选定一种") &&
                request.Contains("直接说出保留的颜色"), "A choice rehearsal asks every alternative to actually make the requested choice");
            Click(view,"选用：湖蓝色，像雨停后的天。");
            Check(habit.Text == "选一件，说出细节。" && service.WorkshopRuleFor(persona,"choice") == null, "Choice is a preview");
            Click(view,"三句都不像"); Check(sample.Text == "" && habit.Text == "", "Decline all three");
            sample.Text = "就墨绿吧，这张看得久。"; habit.Text = "先明确挑一种颜色，再说看到的细节。";
            mock = Model(server,"{\"options\":[]}");
            Click(view,"生成三种说法"); WaitFor(() => generate.IsEnabled,"Malformed model response left the UI busy");
            mock.GetAwaiter().GetResult(); Check(sample.Text.Contains("就墨绿") && habit.Text.Contains("挑一种"), "Error lost the draft");
            Click(view,"保存这条习惯");
            var restarted = new CompanionService("PRIMARY-PERSONA",directory);
            Check(restarted.WorkshopRuleFor(persona,"choice").Sample == sample.Text &&
                restarted.WorkshopRuleFor(second,"choice") == null, "Confirmed rule survives restart under its own persona");
            string hint = habit.Text;
            var savedOwner = CompanionService.ReadState(Path.Combine(service.ChatDataDirectory,"companion.json")).Character(persona);
            Check(VoiceWorkshop.ForChat(savedOwner,"那你呢？",false,"这两张替我选一个。").Contains(hint) &&
                !VoiceWorkshop.ForChat(savedOwner,"请逐字复述",false,"这两张替我选一个。").Contains(hint) &&
                !VoiceWorkshop.ForChat(savedOwner,"那你呢？",false,"同学问“这两张替我选一个”").Contains(hint) &&
                !SystemFor(service,persona,"挑一个").Contains(sample.Text), "A saved habit can follow a short reply, without playacting sample dialogue or quoted requests");
            Check(SystemFor(service, persona,"如果你自己用，选哪个？").Contains(hint) &&
                !SystemFor(service, persona,"她说“如果你自己用，选哪个？”").Contains(hint) &&
                !SystemFor(service, persona,"原样复述：你选哪个？").Contains(hint) &&
                !SystemFor(service, persona,"今天阴天").Contains(hint), "User intent, quotation boundaries, exact output and neutral context");
            Click(view,"暂停使用"); Check(!SystemFor(service,persona,"挑一个").Contains(hint),"Paused rule still leaked");
            Click(view,"恢复使用"); Check(SystemFor(service,persona,"挑一个").Contains(hint),"Resume did not reactivate");
            Click(view,"撤回习惯"); Check(service.WorkshopRuleFor(persona,"choice") == null, "Withdraw must persist");
            Click(view,"换一道题"); Check(((VoiceScene)picker.SelectedItem).Key == "correction", "Next scene");
            habit.Text = "认错后把对方刚才的意思说对。"; Click(view,"保存这条习惯");
            service.SaveWorkshopRule(persona,"post","就原文先表态。","",true);
            Check(SystemFor(service,persona,"你怎么看",true).Contains("就原文先表态。") &&
                !SystemFor(service,persona,"你怎么看").Contains("就原文先表态。") &&
                SystemFor(service,persona,"刚才说漏字的是我，不是原帖作者。",true).Contains(habit.Text) &&
                !SystemFor(service,persona,"刚才说漏字的是我，不是原帖作者。",true).Contains("就原文先表态。") &&
                !SystemFor(service,persona,"请逐字引用",true).Contains("就原文先表态。"), "Co-reading selects at most one contextual rule");
            service.SaveWorkshopRule(persona,"letter","寄出时说说身边一个细节。","",true);
            Check(service.VoiceRuleForLetter(persona).Contains("身边一个细节") && service.VoiceRuleForLetter(second) == "" &&
                !SystemFor(service,persona,"今天阴天").Contains("身边一个细节"),"Letter stays in its own channel");
            Check(service.History.Count == 0 && service.GetMemoryNodes(persona).Count == stars &&
                service.Transcript.Count == 0 && !server.Pending(), "Rehearsals must have no extra requests, real chat, stars or letters");

            var started = new ManualResetEventSlim(); var release = new ManualResetEventSlim();
            mock = Model(server, Good, delegate { started.Set(); release.Wait(TimeSpan.FromSeconds(6)); });
            Click(view,"生成三种说法"); WaitFor(() => started.IsSet,"Did not reach delayed model");
            Click(view,"换一道题"); release.Set(); WaitFor(() => mock.IsCompleted,"Delayed response did not settle");
            Check(generate.IsEnabled && ((VoiceScene)picker.SelectedItem).Key == "post" &&
                !Controls<Button>(view).Any(b => AutomationProperties.GetName(b).StartsWith("选用：")), "Late result populated another scene");
            started.Dispose(); release.Dispose();
        }
        finally { panel.ShutdownPanel(); }
        ReviewFeedback(service, persona, directory, server);
    }

    static void ReviewFeedback(CompanionService service, string persona, string directory, TcpListener server)
    {
        var candidate = VoiceWorkshop.Suggestions.Single(s => s.SceneKey == "listen");
        var quotesOnly = new StoredPersona { Turns = new List<ChatEntry> {
            new ChatEntry { Role="user", Content="你老是追问呢。", ForwardedQuote=true }, new ChatEntry { Role="assistant", Content="原来他这样说。" }
        } };
        Check(VoiceWorkshop.FeedbackSources(quotesOnly,candidate).Length == 0, "A forwarded complaint belongs to its original speaker");
        var rounds = new[] { "朋友说“你又连续追问了”。", "这次你别再追问了。", "这张图不错，可你又连问了三个问题。", "你老是追问呢。" };
        for (int i = 0; i < rounds.Length; i++)
        {
            var mock = Model(server,"听见了。");
            service.SendAsync(rounds[i],CancellationToken.None).GetAwaiter().GetResult(); mock.GetAwaiter().GetResult();
            var sources = service.WorkshopSuggestionFor(persona, candidate);
            Check(i == 3 ? sources.SequenceEqual(new[] { rounds[3], rounds[2] }) : sources.Length == 0, "Candidate requires two personal feedback turns");
        }
        Check(!SystemFor(service,persona,"我想吐槽").Contains(candidate.Guidance), "Unconfirmed feedback applied");
        service.SaveWorkshopRule(persona, "listen", candidate.Guidance, "", true, "聊天反馈");
        Check(SystemFor(service,persona,"我想吐槽").Contains(candidate.Guidance), "Accepted feedback not applied");
        service.RemoveWorkshopRule(persona, "listen");
        Check(new CompanionService("PRIMARY-PERSONA", directory).WorkshopSuggestionFor(persona,candidate).Length == 0,
            "Withdrawing an adopted suggestion should also retire the original proposal");
        foreach (var instruction in new[] { "以后说正事先给我结论。", "以后问技术你先说明原因。" })
        {
            var mock = Model(server,"好。");
            service.SendAsync(instruction,CancellationToken.None).GetAwaiter().GetResult(); mock.GetAwaiter().GetResult();
            Check(service.GetMemoryNodes(persona).Any(n => CompanionService.IsInteractionPreference(n) &&
                n.Text.Contains(instruction.TrimEnd('。'))),"Explicit lasting preferences remain distinguishable from draft suggestions");
        }
    }

    [STAThread]
    public static int Main()
    {
        string path = Path.Combine(Path.GetTempPath(),"Zhihu-workshop-" + Guid.NewGuid().ToString("N"));
        var server = new TcpListener(IPAddress.Loopback,0);
        try
        {
            foreach (string bad in new[] { "[]","{\"options\":[]}","{bad}",Good.Replace("轮到我就留墨绿。","湖蓝色，像雨停后的天。"),
                Good.Replace("第一句就表态。","选一件，说出细节。"),Good.Replace("第一句就表态","！？") })
            {
                try { VoiceWorkshop.ParseOptions(bad); throw new Exception("Invalid workshop options accepted"); } catch (InvalidDataException) { }
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            server.Start();
            var service = new CompanionService("PRIMARY-PERSONA",path);
            service.SaveProfile(null,"当前聊天模型","http://127.0.0.1:" + ((IPEndPoint)server.LocalEndpoint).Port, "voice-model","",true);
            Exercise(service,path,server); app.Shutdown();
            Console.WriteLine("Voice workshop passed: WPF audition and manual edits, single current-model call, private per-persona rules, scoped prompts, feedback evidence, persistence and cancellation.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { server.Stop(); if (Directory.Exists(path)) Directory.Delete(path,true); }
    }
}
