using System;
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
        internal event Action KnowledgePreferenceChanged;
        private ReadingResult lastReading;
        private TextBlock letterCheckStatus;
        private int archivePageNumber=1;
        private string archiveOwner,archiveAccount,archiveQuery="";
        internal void NoteDesktopInput() { service.NoteDesktopInput(DateTime.UtcNow); }
        internal string LetterPersonaId { get { return service.ActivePersona.Id; } }
        internal void NoteLetterCheck(string persona, LetterOutcome outcome)
        {
            service.RecordLetterCheck(persona,DateTime.UtcNow,outcome);
            RefreshLetterCheck();
        }
        internal void SetLetterTimerPause(string reason)
        {
            if (service.LetterTimerPause == reason) return;
            service.LetterTimerPause = reason;
            RefreshLetterCheck();
        }
        private void RefreshLetterCheck()
        {
            if (letterCheckStatus != null && letterCheckStatus.IsLoaded && !quitting && currentPage == "settings" && settingsPart == "reading")
                letterCheckStatus.Text = service.LastLetterSummary(service.ActivePersona.Id);
        }
        private ZhihuBrowserWindow zhihuBrowser;
        internal bool IsBrowsingZhihu { get { return zhihuBrowser != null && zhihuBrowser.IsVisible; } }

        private void OpenReadingTogether()
        {
            if (quitting) return;
            if (zhihuBrowser == null) OpenZhihuBrowser(ZhihuBrowserWindow.HomeUrl);
            else RevealBrowser();
        }

        private void RevealBrowser()
        {
            if (!zhihuBrowser.IsVisible) zhihuBrowser.Show();
            if (zhihuBrowser.WindowState == WindowState.Minimized) zhihuBrowser.WindowState = WindowState.Normal;
            zhihuBrowser.Activate();
        }

        internal void OpenZhihuBrowser(string url)
        {
            if (quitting || !ZhihuBrowserWindow.Allowed(url)) return;
            if (zhihuBrowser != null)
            {
                zhihuBrowser.Navigate(url);
                RevealBrowser();
                return;
            }
            int revision = ZhihuAccount.Revision;
            zhihuBrowser = new ZhihuBrowserWindow(ZhihuAccount.BrowserDataDirectory, url,
                cards => Knowledge.AcceptHotPage(cards), cards => {
                    if (DesktopPrefs.AllowZhihuReading) Reader.SetPageRecommendations(cards, revision);
                });
            zhihuBrowser.Closed += delegate { zhihuBrowser = null; };
            zhihuBrowser.BrowserReady += core=>core.NavigationStarting+=(sender,e)=>ZhihuAccount.ObserveWebsiteNavigation(e.Uri);
            zhihuBrowser.DiscussionRequested += DiscussPostInJournal;
            zhihuBrowser.DiscussionBinding = () => service.ActivePersona.Id + "/" + ZhihuAccount.Revision;
            zhihuBrowser.Show();
        }

        internal void CloseZhihuBrowser() { if (zhihuBrowser != null) zhihuBrowser.Close(); }

        private void OnReadingBindingChanged()
        {
            if (Dispatcher.HasShutdownStarted) return;
            Dispatcher.BeginInvoke(new Action(delegate {
                lastReading = null;
                ExpirePostDrafts();
                if (!quitting && currentPage == "settings" && (settingsPart == "reading" || settingsPart == "relationship"))
                    RefreshStage();
            }));
        }

        private bool readingInProgress;
        private string readingIssue = "";
        internal event Action ReadingPaceChanged;

        internal async Task<ReadingResult> ReadOneAsync(CancellationToken token)
        {
            readingInProgress = true; readingIssue = ""; RefreshReadingDesk();
            try
            {
                var result = await Reader.ReadAsync(token);
                if (!quitting && Reader.IsCurrent(result)) lastReading = result;
                return result;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { readingIssue = ex.Message; throw; }
            finally { readingInProgress = false; RefreshReadingDesk(); }
        }

        internal void RefreshReadingDesk()
        {
            if (!quitting && currentPage == "settings" && settingsPart == "reading") RefreshStage();
        }
        internal void OpenSettingsPart(string part)
        {
            bool alreadyOpen = currentPage == "settings" && !miniMode;
            settingsPart = part; settingsMessage = "";
            if (miniMode) {
                ShowJournalFromMini("settings",miniArea,new Point(miniWindow.Left,miniWindow.Top));
                return;
            }
            Navigate("settings");
            if (alreadyOpen) RefreshStage();
        }

        internal void SetReadingAllowed(bool allow)
        {
            if (DesktopPrefs.AllowZhihuReading == allow) return;
            DesktopPrefs.SaveChoice(service.DataDirectory, p => p.AllowZhihuReading = allow);
            ReadingChoiceSaved(false);
            if (currentPage == "settings" && (settingsPart == "reading" || settingsPart == "usage")) RefreshStage();
        }

        private void ReadingChoiceSaved(bool modeChanged)
        {
            Reader.SetEnabled(DesktopPrefs.AllowZhihuReading, modeChanged);
            var changed = ReadingPreferenceChanged;
            if (changed != null) changed();
        }

        internal void SetKnowledgeAllowed(bool allow)
        {
            if (DesktopPrefs.MuteKnowledge == !allow) return;
            DesktopPrefs.SaveChoice(service.DataDirectory, p => p.MuteKnowledge = !allow);
            NotifyKnowledgeChoice();
            if (currentPage == "settings" && settingsPart == "usage") RefreshStage();
        }

        private void NotifyKnowledgeChoice()
        {
            var changed = KnowledgePreferenceChanged;
            if (changed != null) changed();
        }

        private void SetReadingPace(int pace)
        {
            int previous = DesktopPrefs.ReadingPace;
            if (pace < 0 || pace > 2 || pace == previous) return;
            DesktopPrefs.ReadingPace = pace;
            try { DesktopPrefs.Save(service.DataDirectory); }
            catch { DesktopPrefs.ReadingPace = previous; throw; }
            Reader.SetPace(pace);
            var changed = ReadingPaceChanged;
            if (changed != null) changed();
            RefreshReadingDesk();
        }

        private CheckBox LetterSource(string caption, string tip, Func<bool> muted, Action<bool> setMuted)
        {
            var check = new CheckBox { Content = caption, IsChecked = !muted(), ToolTip = tip,
                FontSize = 13, FontFamily = Paper.Face, Foreground = Paper.Soft, Margin = new Thickness(0, 0, 14, 3) };
            AutomationProperties.SetName(check, "来信话题：" + caption);
            check.Click += delegate {
                bool previous = muted();
                setMuted(check.IsChecked != true);
                try { DesktopPrefs.Save(service.DataDirectory); }
                catch (Exception ex) { setMuted(previous); check.IsChecked = !previous; ReadingFeedback(ex.Message); }
            };
            return check;
        }

        private void BuildReadingDesk(StackPanel form)
        {
            bool allowed = DesktopPrefs.AllowZhihuReading;
            var heading = new StackPanel();
            var back = Paper.Button("知乎连接", delegate { OpenSettingsPart("zhihu"); });
            var browser = Paper.Button("打开知乎热榜", delegate { OpenZhihuBrowser(ZhihuBrowserWindow.HotUrl); });
            heading.Children.Add(Paper.Text("阅读手帐", 23, Paper.Ink, true));
            heading.Children.Add(Paper.Buttons(browser, back));
            form.Children.Add(heading);
            var controls = new StackPanel();
            var allow = new CheckBox { Content = "允许她自己看知乎", IsChecked = allowed,
                FontSize = 16, FontFamily = Paper.Face, Foreground = Paper.Ink, VerticalContentAlignment = VerticalAlignment.Center };
            allow.Click += delegate {
                try { SetReadingAllowed(allow.IsChecked == true); }
                catch (Exception ex) { allow.IsChecked = DesktopPrefs.AllowZhihuReading; ReadingFeedback(ex.Message); }
            };
            controls.Children.Add(allow);
            var letters = new CheckBox { Content = "允许她偶尔来信", IsChecked = !DesktopPrefs.MuteLetters && DesktopPrefs.ModelInitiative,
                FontSize = 14, FontFamily = Paper.Face, Foreground = Paper.Ink, Margin = new Thickness(0,6,0,0) };
            letters.ToolTip = "来信和看山小知识分别累计 10–45 个在线分钟。她可以只说一句、分成 2–10 个短气泡，也可以保持安静。休息、专注、收起或退出会暂停，下次接着算。";
            var occasions = new WrapPanel { Margin = new Thickness(18, 5, 0, 0), IsEnabled = letters.IsChecked == true };
            var topics = Paper.Text("来信可以聊", 13, Paper.Ink);
            topics.Margin = new Thickness(0, 0, 12, 3); occasions.Children.Add(topics);
            occasions.Children.Add(LetterSource("待办", "偶尔提起手记中的安排。截止提醒仍在提醒栏单独显示。",
                () => DesktopPrefs.MuteAgendaLetters, v => DesktopPrefs.MuteAgendaLetters = v));
            occasions.Children.Add(LetterSource("北京时间", "按北京日历找话题。",
                () => DesktopPrefs.MuteTimeLetters, v => DesktopPrefs.MuteTimeLetters = v));
            occasions.Children.Add(LetterSource("天气", "让她知道天气页的地点和近期观测，也可以自己刷新。",
                () => DesktopPrefs.MuteWeatherLetters, v => DesktopPrefs.MuteWeatherLetters = v));
            letters.Click += delegate {
                bool enabled = letters.IsChecked == true;
                try { DesktopPrefs.SaveChoice(service.DataDirectory, p => { p.ModelInitiative = enabled; p.MuteLetters = !enabled; }); }
                catch (Exception ex) { letters.IsChecked = !DesktopPrefs.MuteLetters && DesktopPrefs.ModelInitiative; ReadingFeedback(ex.Message); }
                occasions.IsEnabled = letters.IsChecked == true;
                Reader.SetInitiativeEnabled(DesktopPrefs.ModelInitiative);
                RefreshLetterCheck();
            };
            controls.Children.Add(letters);
            controls.Children.Add(occasions);
            letterCheckStatus = Paper.Text(service.LastLetterSummary(service.ActivePersona.Id),12,Paper.Soft);
            letterCheckStatus.Margin = new Thickness(18,3,0,3);
            AutomationProperties.SetName(letterCheckStatus,"上次来信机会");
            controls.Children.Add(letterCheckStatus);
            var paceRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            var label = Paper.Text("阅读效率", 13, Paper.Soft); label.Margin = new Thickness(0, 0, 10, 0); paceRow.Children.Add(label);
            var pace = Paper.Choice();
            AutomationProperties.SetName(pace, "阅读效率");
            pace.ToolTip = "选项中的时间是两次阅读之间的随机间隔。开启阅读并连接后，她会尽快读第一篇。";
            pace.Items.Add("慢读 · 40–65 分钟"); pace.Items.Add("日常 · 18–35 分钟"); pace.Items.Add("活跃 · 6–14 分钟");
            pace.SelectedIndex = DesktopPrefs.ReadingPace;
            pace.SelectionChanged += delegate {
                try { SetReadingPace(pace.SelectedIndex); }
                catch (Exception ex) { pace.SelectedIndex = DesktopPrefs.ReadingPace; ReadingFeedback(ex.Message); }
            };
            paceRow.Children.Add(pace); controls.Children.Add(paceRow);
            form.Children.Add(Paper.Card(controls, new Thickness(12, 9, 12, 9), Paper.Muted));
            var owner=service.ActivePersona;
            string account=ZhihuAccount.ReadingScope;
            if (archiveOwner!=owner.Id || archiveAccount!=account) {
                archivePageNumber=1; archiveQuery=""; archiveOwner=owner.Id; archiveAccount=account;
            }
            ReadingArchivePage history;
            try
            {
                history = Reader.ArchivePage(archiveQuery,page:archivePageNumber,size:8);
                archivePageNumber=history.Page;
                var budget = Paper.Text(String.Format("今天的阅读用量　取页／取帖 {0}/{1} 次 · 模型选读／读页后决定 {2}/{3} 次 · 心得 {4}/{5} 次",
                    Reader.SearchesToday, Reader.SearchLimit, Reader.ChoiceCallsToday, Reader.ChoiceLimit, Reader.ModelCallsToday, Reader.ModelLimit), 12, Paper.Green);
                budget.Margin = new Thickness(0, 7, 0, 0); controls.Children.Add(budget);
            }
            catch (Exception ex) { form.Children.Add(Paper.Text("阅读手帐暂时打不开。" + ex.Message, 13, Paper.Coral)); return; }

            string status;
            if (!allowed) status = "自主阅读已暂停。";
            else if (ZhihuAccount.ReadingScope == null) status = ZhihuAccount.IsConnected ? "请更新知乎授权后继续阅读。" : "请先在「知乎连接」绑定账号。";
            else if (!Reader.ModelAvailable) status = "请在「接口」配置聊天模型，她会用它写阅读心得。";
            else if (readingInProgress) status = "正在选帖、读摘要和写心得…";
            else if (readingIssue.Length > 0) status = "这次阅读未能完成。" + readingIssue;
            else if (lastReading != null && Reader.IsCurrent(lastReading)) status = lastReading.Message;
            else status = "她会翻推荐，也会按兴趣找帖子。读完的心得会收在这里。";
            var state = Paper.Text(status, 12, Paper.Soft); state.Margin = new Thickness(0,8,0,8); form.Children.Add(state);

            var recent = Paper.Text(owner.Name + "的阅读档案", 18, Paper.Ink, true);
            recent.Margin = new Thickness(0, 5, 0, 4); form.Children.Add(recent);
            var query=new TextBox {Text=archiveQuery,FontFamily=Paper.Face,FontSize=14,MinWidth=90,
                VerticalContentAlignment=VerticalAlignment.Center,MaxLength=160,ToolTip="按标题、作者、摘录或心得查找"};
            AutomationProperties.SetName(query,"查找阅读档案");
            Action find=delegate { archiveQuery=query.Text.Trim(); archivePageNumber=1; RefreshReadingDesk(); };
            query.KeyDown+=delegate(object sender,System.Windows.Input.KeyEventArgs e) {
                if (e.Key==System.Windows.Input.Key.Enter) { e.Handled=true; find(); }
            };
            var searchRow=new DockPanel();
            var findButton=Paper.Button("查找",find); DockPanel.SetDock(findButton,Dock.Right);
            searchRow.Children.Add(findButton); searchRow.Children.Add(query); form.Children.Add(searchRow);
            if (history.Total==0)
                form.Children.Add(Paper.Text(archiveQuery.Length==0 ? "她读完的第一篇帖子和心得会出现在这里。" : "还没找到相符的帖子。",13,Paper.Soft));
            foreach (var entry in history.Entries)
            {
                var item = new StackPanel();
                item.Children.Add(ReadingLink(entry.Title, entry.Url));
                if (!String.IsNullOrWhiteSpace(entry.Reflection))
                {
                    var headingText = Paper.Text("她的心得", 12, Paper.Green, true);
                    headingText.Margin = new Thickness(0,5,0,2); item.Children.Add(headingText);
                    item.Children.Add(Paper.Text(entry.Reflection, 14, Paper.Ink));
                }
                var why = Paper.Text(BeijingTime.FromUtc(entry.ReadUtc).ToString("MM/dd HH:mm") + "  ·  " + entry.Reason +
                    "  ·  " + entry.ReflectionStatusLabel, 12, Paper.Soft);
                why.Margin = new Thickness(0,4,0,2); item.Children.Add(why);
                if (!entry.OnlyTitle)
                {
                    var excerpt = new Expander { Header = String.IsNullOrWhiteSpace(entry.Author) ? "原帖摘要" : "原帖摘要 · " + entry.Author,
                        FontSize = 12, Foreground = Paper.Soft, IsExpanded = false };
                    var copy = Paper.Text(entry.Summary, 13); copy.Margin = new Thickness(3,5,3,2); excerpt.Content = copy; item.Children.Add(excerpt);
                }
                var row = Paper.Card(item, new Thickness(10,7,10,8), Paper.White);
                row.Margin = new Thickness(0,3,0,3); form.Children.Add(row);
            }
            if (history.Total>0) {
                int lastPage=(history.Total-1)/8+1;
                var navigation=new WrapPanel {VerticalAlignment=VerticalAlignment.Center};
                var previous=Paper.Button("上一页",delegate { archivePageNumber--; RefreshReadingDesk(); });
                var next=Paper.Button("下一页",delegate { archivePageNumber++; RefreshReadingDesk(); });
                previous.IsEnabled=archivePageNumber>1; next.IsEnabled=archivePageNumber<lastPage;
                navigation.Children.Add(previous);
                navigation.Children.Add(Paper.Text(archivePageNumber+" / "+lastPage+" 页 · "+history.Total+" 篇",12,Paper.Soft));
                navigation.Children.Add(next);
                var firstRead=Paper.Button("最早一页",delegate { archivePageNumber=lastPage; RefreshReadingDesk(); });
                firstRead.IsEnabled=next.IsEnabled; navigation.Children.Add(firstRead); form.Children.Add(navigation);
                var clear=Paper.Button("清理阅读档案",delegate {
                    if (!Confirm("清理「"+owner.Name+"」在当前知乎账号下可查看的全部读帖记录和心得？")) return;
                    try { Reader.ClearArchive(owner.Id,account); archiveQuery=""; archivePageNumber=1; RefreshReadingDesk(); }
                    catch (Exception ex) { ReadingFeedback(ex.Message); }
                });
                clear.HorizontalAlignment=HorizontalAlignment.Right; form.Children.Add(clear);
            }
        }
        private Button ReadingLink(string title, string url)
        {
            var link = Paper.Button("", delegate {
                if (!ZhihuOfficialClient.IsPostUrl(url)) return;
                OpenZhihuBrowser(url);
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
