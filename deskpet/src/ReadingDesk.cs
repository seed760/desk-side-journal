using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        internal event Action ReadingPreferenceChanged;
        private ReadingResult lastReading;

        private void OnReadingBindingChanged()
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate {
                lastReading = null;
                if (!quitting && currentPage == "settings" && (settingsPart == "reading" || settingsPart == "memory"))
                    RefreshStage();
            }));
        }

        internal async Task<ReadingResult> ReadOneAsync(CancellationToken token)
        {
            var result = await Reader.ReadAsync(token);
            if (!quitting && Reader.IsCurrent(result)) lastReading = result;
            return result;
        }

        internal void OpenSettingsPart(string part)
        {
            bool alreadyOpen = currentPage == "settings" && !miniMode;
            settingsPart = part; settingsMessage = "";
            Navigate("settings");
            if (alreadyOpen) RefreshStage();
        }

        internal void SetReadingAllowed(bool allow)
        {
            if (DesktopPrefs.AllowZhihuReading == allow) return;
            DesktopPrefs.AllowZhihuReading = allow;
            try { DesktopPrefs.Save(service.DataDirectory); }
            catch { DesktopPrefs.AllowZhihuReading = !allow; throw; }
            Reader.SetEnabled(allow);
            var changed = ReadingPreferenceChanged;
            if (changed != null) changed();
            if (currentPage == "settings" && settingsPart == "reading") RefreshStage();
        }

        private void BuildReadingDesk(StackPanel form)
        {
            var owner = service.ActivePersona;
            bool allowed = DesktopPrefs.AllowZhihuReading;
            bool connected = ZhihuAccount.ReadingScope != null;
            int revision = ZhihuAccount.Revision;
            var page = settingsFeedback;
            Func<bool> current = () => !quitting && currentPage == "settings" && settingsPart == "reading"
                && Object.ReferenceEquals(page, settingsFeedback) && revision == ZhihuAccount.Revision
                && owner.Id == service.ActivePersona.Id;

            var heading = new DockPanel();
            var back = Paper.Button("知乎连接", delegate { OpenSettingsPart("zhihu"); });
            DockPanel.SetDock(back, Dock.Right); heading.Children.Add(back);
            heading.Children.Add(Paper.Text("阅读手帐", 23, Paper.Ink, true)); form.Children.Add(heading);
            var controls = new StackPanel();
            var allow = new CheckBox { Content = "允许她自己看知乎", IsChecked = allowed,
                FontSize = 16, FontFamily = Paper.Face, Foreground = Paper.Ink, VerticalContentAlignment = VerticalAlignment.Center };
            allow.Click += delegate {
                try { SetReadingAllowed(allow.IsChecked == true); }
                catch (Exception ex) { allow.IsChecked = DesktopPrefs.AllowZhihuReading; ReadingFeedback(ex.Message); }
            };
            controls.Children.Add(allow);
            System.Collections.Generic.List<ReadingEntry> history;
            int searches;
            try { history = Reader.Recent(); searches = Reader.SearchesToday; }
            catch (Exception ex)
            {
                form.Children.Add(controls);
                form.Children.Add(Paper.Text("阅读手帐暂时打不开。" + ex.Message, 13, Paper.Coral));
                return;
            }
            var budget = Paper.Text(String.Format("今日已用 {0} / {1} 次站内搜索 · 自主阅读消耗 0 个模型 token",
                searches, ZhihuReadingService.DailySearchLimit), 12, Paper.Green);
            budget.Margin = new Thickness(0, 7, 0, 3); controls.Children.Add(budget);
            controls.Children.Add(Paper.Text(!connected ? (ZhihuAccount.IsConnected ?
                "知乎授权已失效。请到「知乎连接」更新密钥。" : "先连接知乎，她就可以挑选公开帖子。") :
                allowed ? "她会在桌边安静时读一篇摘要。你也可以现在就让她读。" :
                "阅读已暂停。之前看过的帖子仍收在下面。", 12, Paper.Soft));
            var box = Paper.Card(controls, new Thickness(13, 11, 13, 11), Paper.Muted);
            box.Margin = new Thickness(0, 9, 0, 8); form.Children.Add(box);

            var read = Paper.Button("现在读一篇", null, true);
            var letter = Paper.Button("收一封来信", null);
            read.IsEnabled = allowed && connected;
            letter.IsEnabled = allowed && connected && Reader.PrepareShare(true) != null;
            var actions = new WrapPanel(); actions.Children.Add(read); actions.Children.Add(letter);
            var atlas = Paper.Button("记忆星图", delegate { OpenSettingsPart("memory"); });
            read.Margin = letter.Margin = new Thickness(0, 0, 7, 3);
            actions.Children.Add(atlas); form.Children.Add(actions);
            if (lastReading != null && Reader.IsCurrent(lastReading))
                form.Children.Add(Paper.Text(lastReading.Message, 12, Paper.Soft));
            var response = new StackPanel(); form.Children.Add(response);
            CancellationTokenSource pending = null;
            form.Unloaded += delegate { if (pending != null) pending.Cancel(); };
            read.Click += async delegate {
                if (pending != null || !current()) return;
                var request = new CancellationTokenSource(); pending = request; read.IsEnabled = false;
                read.Content = "正在翻阅…";
                try
                {
                    var result = await ReadOneAsync(request.Token);
                    if (request.IsCancellationRequested || !current() || !Reader.IsCurrent(result)) return;
                    RefreshStage();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { if (current()) ReadingFeedback(ex.Message); }
                finally { pending = null; request.Dispose(); read.Content = "现在读一篇"; read.IsEnabled = true; }
            };
            letter.Click += delegate {
                if (!current() || !IsVisible) return;
                try
                {
                    var share = Reader.PrepareShare(true);
                    if (share == null || !Reader.IsCurrent(share)) return;
                    response.Children.Clear();
                    var note = new StackPanel();
                    note.Children.Add(Paper.Text("知乎娘来信", 17, Paper.Coral, true));
                    var body = Paper.Text(share.Text, 14); body.Margin = new Thickness(0, 6, 0, 5);
                    note.Children.Add(body); note.Children.Add(ReadingLink(share.Entry.Title, share.Entry.Url));
                    var envelope = Paper.Card(note, new Thickness(13), Paper.Cream, Paper.Peach);
                    envelope.Margin = new Thickness(0, 8, 0, 0); response.Children.Add(envelope);
                    envelope.BringIntoView();
                    if (!Reader.MarkShown(share)) response.Children.Clear();
                    letter.IsEnabled = Reader.PrepareShare(true) != null;
                }
                catch (Exception ex) { ReadingFeedback(ex.Message); }
            };
            var recent = Paper.Text(owner.Name + "最近读过", 18, Paper.Ink, true);
            recent.Margin = new Thickness(0, 14, 0, 5); form.Children.Add(recent);
            if (history.Count == 0)
                form.Children.Add(Paper.Text("手帐还是空的。她读完第一篇后，这里会留下选题缘由、摘要和原帖。", 13, Paper.Soft));
            foreach (var entry in history)
            {
                var item = new StackPanel();
                item.Children.Add(ReadingLink(entry.Title, entry.Url));
                if (!String.IsNullOrWhiteSpace(entry.Summary)) item.Children.Add(Paper.Text(entry.Summary, 13));
                var why = Paper.Text(entry.ReadUtc.ToLocalTime().ToString("MM/dd HH:mm") + "  ·  " +
                    (String.IsNullOrWhiteSpace(entry.Author) ? "" : entry.Author + "  ·  ") + entry.Reason +
                    (entry.LetterShown ? "  ·  已寄过来信" : ""), 12, Paper.Soft);
                why.Margin = new Thickness(0, 4, 0, 0); item.Children.Add(why);
                var row = Paper.Card(item, new Thickness(10, 7, 10, 8), Paper.White);
                row.Margin = new Thickness(0, 3, 0, 3); form.Children.Add(row);
            }
        }

        private Button ReadingLink(string title, string url)
        {
            var link = Paper.Button("", delegate {
                if (!ZhihuOfficialClient.IsPostUrl(url)) return;
                try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
                catch (Win32Exception) { ReadingFeedback("请先设置默认浏览器，再打开知乎原帖。"); }
            });
            link.Content = Paper.Text("↗ " + title, 14, Paper.Blue, true);
            link.HorizontalAlignment = HorizontalAlignment.Left; link.Background = Brushes.Transparent;
            link.BorderThickness = new Thickness(0); link.MinHeight = 24; link.Padding = new Thickness(0, 2, 0, 2);
            AutomationProperties.SetName(link, "打开知乎原帖：" + title);
            return link;
        }

        private void ReadingFeedback(string message)
        {
            if (settingsFeedback == null) return;
            settingsFeedback.Text = message; settingsFeedback.Foreground = Paper.Coral;
            settingsFeedback.Visibility = Visibility.Visible;
        }
    }
}
