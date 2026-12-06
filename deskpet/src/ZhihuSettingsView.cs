using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private List<ZhihuFolder> zhihuFolders;
        private int zhihuFoldersRevision;

        private void BuildZhihuSettings(StackPanel form)
        {
            var account = service.Zhihu;
            bool connected = account.IsConnected;
            if (!connected || zhihuFoldersRevision != account.Revision) zhihuFolders = null;
            form.Children.Add(Paper.Text(connected ? "知乎已连接" : "连接我的知乎", 20, Paper.Ink, true));
            var intro = Paper.Text(connected ? "选好可以看的栏目，再和她一起翻你的主页。" :
                "在知乎开放平台个人中心复制 Access Secret，连接后可以逐项选择允许她查看的主页内容。", 13, Paper.Soft);
            intro.Margin = new Thickness(0, 5, 0, 2); form.Children.Add(intro);
            var credentials = new StackPanel { Visibility = connected ? Visibility.Collapsed : Visibility.Visible };
            var secret = Paper.Secret();
            Paper.Labelled(credentials, connected ? "新的 Access Secret" : "Access Secret", secret);
            var status = Paper.Text("", 12, Paper.Soft);
            status.Margin = new Thickness(0, 8, 0, 0); status.Visibility = Visibility.Collapsed;
            Action<string, bool> report = (message, error) => {
                status.Text = message; status.Foreground = error ? Paper.Coral : Paper.Soft;
                status.Visibility = Visibility.Visible;
            };

            // The service commits credentials only after validation. Cancel a request if this page is closed.
            var pageFeedback = settingsFeedback;
            CancellationTokenSource pending = null;
            form.Unloaded += delegate { if (pending != null) pending.Cancel(); secret.Clear(); };
            Action<bool> query = async replace => {
                if (pending != null) return;
                string draft = replace ? secret.Password.Trim() : null;
                if (replace && String.IsNullOrWhiteSpace(draft))
                {
                    report("请先填写知乎开放平台的 Access Secret。", true);
                    secret.Focus(); return;
                }
                var request = new CancellationTokenSource();
                pending = request; form.IsEnabled = false;
                report("正在向知乎读取公开收藏夹…", false);
                try
                {
                    var folders = replace ? await account.ConnectAsync(draft, request.Token)
                        : await account.ListFoldersAsync(request.Token);
                    if (request.IsCancellationRequested || quitting || currentPage != "settings" ||
                        settingsPart != "zhihu" || !Object.ReferenceEquals(pageFeedback, settingsFeedback)) return;
                    zhihuFolders = folders;
                    zhihuFoldersRevision = account.Revision;
                    secret.Clear();
                    settingsError = false;
                    settingsMessage = !account.ProfileAccess("favorites") ? "沿用已保存的知乎连接。收藏夹读取已关闭。" :
                        folders.Count > 0 ? "已从知乎读取 " + folders.Count + " 个公开收藏夹。" :
                        "知乎连接成功。本次没有返回公开收藏夹，仍可搜索知乎帖子。";
                    RefreshStage();
                }
                catch (OperationCanceledException) { if (!request.IsCancellationRequested) report("知乎请求超时，请重试。", true); }
                catch (Exception ex) { report(ex.Message, true); }
                finally { pending = null; request.Dispose(); form.IsEnabled = true; }
            };
            var login = Paper.Button(connected ? "验证并更换" : "连接知乎", delegate { query(true); }, true);
            var portal = Paper.Button("获取密钥 ↗", delegate {
                try { Process.Start(new ProcessStartInfo("https://developer.zhihu.com/profile") { UseShellExecute = true }); }
                catch (Exception) { report("请在浏览器打开 https://developer.zhihu.com/profile 获取 Access Secret。", true); }
            });
            portal.ToolTip = "打开知乎开放平台个人中心";
            var buttons = Paper.Buttons(login, portal);
            buttons.Margin = new Thickness(0, 10, 0, 0); credentials.Children.Add(buttons);
            form.Children.Add(credentials); form.Children.Add(status);
            var reading = Paper.Button("阅读手帐", delegate { OpenSettingsPart("reading"); });
            var shortcuts = connected ? Paper.Buttons(Paper.Button("查看我的主页内容", delegate { BuildZhihuReader(form); }, true), reading)
                : Paper.Buttons(reading);
            shortcuts.Margin = new Thickness(0, 8, 0, 6); form.Children.Add(shortcuts);
            AddWebsiteAccess(form,account,report);
            if (!connected) return;

            bool favoritesAllowed = account.ProfileAccess("favorites");
            AddProfilePermissions(form, account);
            if (favoritesAllowed)
            {
                var picker = Paper.Choice();
                var defaultChoice = new ComboBoxItem { Content = "最近收藏", Tag = null };
                picker.Items.Add(defaultChoice);
                var saved = account.SelectedFolderId;
                ComboBoxItem current = defaultChoice;
                if (zhihuFolders != null)
                {
                    foreach (var folder in zhihuFolders)
                    {
                        var item = new ComboBoxItem { Content = folder.Title, Tag = folder };
                        picker.Items.Add(item);
                        if (folder.Id == saved) current = item;
                    }
                }
                if (!String.IsNullOrEmpty(saved) && current == defaultChoice)
                {
                    current = new ComboBoxItem { Content = account.SelectedFolderTitle +
                        (zhihuFolders == null ? "" : "（本次列表未返回）"), IsEnabled = false };
                    picker.Items.Add(current);
                }
                picker.SelectedItem = current;
                picker.SelectionChanged += delegate {
                    var item = picker.SelectedItem as ComboBoxItem;
                    if (item == null || !item.IsEnabled) return;
                    var folder = item.Tag as ZhihuFolder;
                    try
                    {
                        account.SelectFolder(folder); zhihuFoldersRevision = account.Revision;
                        settingsMessage = "已选用「" + item.Content + "」。"; settingsError = false;
                    }
                    catch (Exception ex) { settingsMessage = ex.Message; settingsError = true; }
                    RefreshStage();
                };
                AutomationProperties.SetName(picker, "桌宠读取的收藏夹");
                var choose = new DockPanel();
                var refresh = Paper.Button("刷新列表", delegate { query(false); });
                secret.PasswordChanged += delegate { refresh.IsEnabled = secret.Password.Length == 0; };
                refresh.Margin = new Thickness(7, 0, 0, 0);
                DockPanel.SetDock(refresh, Dock.Right); choose.Children.Add(refresh); choose.Children.Add(picker);
                Paper.Labelled(form, "桌宠读取的收藏夹", choose);
                AddFavoritesSyncControls(form, account);
            }
            var chat = Paper.Button("去聊天", delegate { Navigate("chat"); });
            var change = Paper.Button("更换密钥", delegate {
                credentials.Visibility = Visibility.Visible; secret.Focus(); secret.BringIntoView();
            });
            var leave = Paper.Button("断开知乎", delegate {
                SettingAction(delegate { account.Disconnect(); zhihuFolders = null; secret.Clear(); }, "已断开知乎并移除本机保存的连接密钥。");
            });
            leave.Foreground = Paper.Coral;
            var connections = Paper.Buttons(chat, change, leave);
            connections.Margin = new Thickness(0, 8, 0, 0); form.Children.Add(connections);
        }

        private void AddWebsiteAccess(StackPanel form,ZhihuAccountService account,Action<string,bool> report)
        {
            var row=new StackPanel();
            var picker=Paper.Choice();
            picker.Items.Add("按已允许的栏目查看");
            picker.Items.Add("完整浏览已登录的知乎网站");
            picker.SelectedIndex=account.WebsiteBrowsingEnabled ? 1 : 0;
            Paper.Labelled(row,"聊天时的知乎网页权限",picker);
            AutomationProperties.SetName(picker,"聊天时的知乎网页权限");
            row.Children.Add(Paper.Text("按栏目可以读收藏、关注等条目。要让她在聊天里看你的知乎头像、昵称和主页 ID，请选「完整浏览已登录的知乎网站」。她会使用「一起看知乎」的登录账号。赞同、收藏、关注和发布前会问你。",12,Paper.Soft));
            if (!DesktopPrefs.ModelProfile)
                row.Children.Add(Paper.Button("聊天里的主页工具已关闭 · 打开用量设置",delegate { OpenSettingsPart("usage"); }));
            row.Children.Add(Paper.Button("打开一起看知乎",delegate { OpenReadingTogether(); }));
            var pending=new CancellationTokenSource();
            bool setting=false;
            form.Unloaded+=delegate { pending.Cancel(); };
            picker.SelectionChanged+=async delegate {
                if (setting) return;
                setting=true; picker.IsEnabled=false;
                try {
                    bool enabled=picker.SelectedIndex==1;
                    if (enabled) report("正在内置知乎里核对登录身份…",false);
                    await account.SetWebsiteBrowsingAsync(enabled,pending.Token);
                    if (!pending.IsCancellationRequested) report(enabled ? "已为当前登录账号开启整站浏览。" : "整站浏览已关闭。",false);
                } catch (OperationCanceledException) { }
                catch (Exception ex) { if (!pending.IsCancellationRequested) report(ex.Message,true); }
                finally {
                    picker.SelectedIndex=account.WebsiteBrowsingEnabled ? 1 : 0;
                    picker.IsEnabled=true; setting=false;
                }
            };
            var card=Paper.Card(row,new Thickness(12,9,10,9),Paper.White,Paper.Line,6);
            card.Margin=new Thickness(0,3,0,9); form.Children.Add(card);
        }

        private static void AddFavoritesSyncControls(StackPanel form, ZhihuAccountService account)
        {
            var label = Paper.Text("", 12, Paper.Soft);
            label.VerticalAlignment = VerticalAlignment.Center;
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var button = Paper.Button("立即同步", null);
            Action showStatus = delegate {
                var state = account.FavoritesSyncStatus;
                string scope = String.IsNullOrEmpty(account.SelectedFolderId) ? "近期公开收藏" :
                    (state.IsPartial ? "所选夹已读取" : "所选公开收藏夹");
                string last = state.HasSnapshot ? String.Format("{0} {1} 条 · {2:HH:mm} 更新",
                    scope, state.Count, BeijingTime.FromUtc(state.UpdatedUtc.Value)) : "";
                if (state.IsSyncing)
                    label.Text = state.HasSnapshot ? last + " · 正在同步…" : "正在同步收藏…";
                else if (!String.IsNullOrEmpty(state.Error))
                    label.Text = (state.HasSnapshot ? last + " · " : "") + state.Error;
                else label.Text = state.HasSnapshot ? last : "等待首次同步";
                label.Foreground = String.IsNullOrEmpty(state.Error) ? Paper.Soft : Paper.Coral;
                button.IsEnabled = account.IsConnected && !state.IsSyncing;
            };
            Action changed = delegate {
                var dispatcher = label.Dispatcher;
                if (!dispatcher.HasShutdownStarted)
                    dispatcher.BeginInvoke(new Action(delegate { if (label.IsLoaded) showStatus(); }));
            };
            label.Loaded += delegate { account.FavoritesSyncChanged += changed; showStatus(); };
            label.Unloaded += delegate { account.FavoritesSyncChanged -= changed; };
            button.Click += async delegate {
                button.IsEnabled = false;
                try { await account.SyncFavoritesNowAsync(CancellationToken.None); }
                catch (OperationCanceledException) { }
                catch (InvalidOperationException) { /* The service retains the error in its sync status. */ }
                finally { showStatus(); }
            };
            showStatus();
            AutomationProperties.SetName(label, "收藏同步状态");
            button.Margin = new Thickness(7, 0, 0, 0);
            DockPanel.SetDock(button, Dock.Right); row.Children.Add(button); row.Children.Add(label);
            form.Children.Add(row);
        }

        private void AddProfilePermissions(StackPanel form, ZhihuAccountService account)
        {
            var body = new StackPanel();
            body.Children.Add(Paper.Text("允许她查看", 16, Paper.Ink, true));
            var note = Paper.Text("这些开关用于栏目查询和后台自主阅读。聊天的整站浏览单独授权，开启后可以直接打开这些网页。赞同栏目每次最多抽看两条。", 12, Paper.Soft);
            note.Margin = new Thickness(0, 3, 0, 6); body.Children.Add(note);
            var choices = new WrapPanel();
            foreach (var source in ZhihuAccountService.ProfileSources)
            {
                var key = source.Key;
                var check = new CheckBox { Content = source.Label, IsChecked = account.ProfileAccess(key),
                    Width = 115, Margin = new Thickness(0, 4, 4, 4), Foreground = Paper.Ink,
                    FontFamily = Paper.Face, VerticalContentAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(check, "允许查看：" + source.Label);
                string channel = source.Web ? "通过「一起看知乎」中已登录的本人主页读取" : "通过已连接的知乎开放平台账号读取";
                check.ToolTip = channel;
                check.ToolTipOpening += delegate { check.ToolTip = channel + "\n" + account.ProfileSourceStatus(key); };
                check.Click += delegate {
                    try {
                        account.SetProfileAccess(key, check.IsChecked == true);
                        zhihuFoldersRevision = account.Revision;
                        if (key == "favorites") {
                            if (check.IsChecked != true) zhihuFolders = null;
                            RefreshStage();
                        }
                    }
                    catch (Exception ex) {
                        check.IsChecked = account.ProfileAccess(key);
                        ReadingFeedback(ex.Message);
                    }
                };
                choices.Children.Add(check);
            }
            body.Children.Add(choices);
            var enable = Paper.Button("全部开启", delegate {
                SettingAction(delegate { account.SetAllProfileAccess(true); zhihuFoldersRevision = account.Revision; }, "已允许查看全部主页栏目。");
            });
            var disable = Paper.Button("全部关闭", delegate {
                SettingAction(delegate {
                    account.SetAllProfileAccess(false); zhihuFolders = null; zhihuFoldersRevision = account.Revision;
                }, "已关闭全部主页栏目。");
            });
            var batch = Paper.Buttons(enable, disable);
            batch.Margin = new Thickness(0, 5, 0, 0); body.Children.Add(batch);
            var card = Paper.Card(body, new Thickness(12, 9, 10, 9), Paper.White, Paper.Line, 6);
            card.Margin = new Thickness(0, 3, 0, 9);
            form.Children.Add(card);
        }

        private void BuildZhihuReader(StackPanel form)
        {
            form.Children.Clear();
            settingsFeedback.Visibility = Visibility.Collapsed;
            var header = new DockPanel();
            var back = Paper.Button("返回设置", delegate { settingsMessage = ""; RefreshStage(); });
            DockPanel.SetDock(back, Dock.Right); header.Children.Add(back);
            header.Children.Add(Paper.Text("我的主页内容", 18, Paper.Ink, true));
            form.Children.Add(header);
            var account = service.Zhihu;
            var allowed = ZhihuAccountService.ProfileSources.Where(s => account.ProfileAccess(s.Key)).ToList();
            if (allowed.Count == 0) {
                form.Children.Add(Paper.Text("还没有开启栏目。返回设置，勾选你愿意让她看的内容。", 13, Paper.Soft));
                return;
            }
            var picker = Paper.Choice();
            foreach (var source in allowed) picker.Items.Add(new ComboBoxItem { Tag = source.Key, Content = source.Label });
            AutomationProperties.SetName(picker, "查看主页栏目");
            Paper.Labelled(form, "查看栏目", picker);
            var posts = new StackPanel { Margin = new Thickness(0, 10, 0, 4) };
            form.Children.Add(posts);
            var controls = new WrapPanel();
            form.Children.Add(controls);
            ZhihuReader paging = null;
            picker.SelectionChanged += delegate {
                if (paging != null) paging.Cancel();
                posts.Children.Clear(); controls.Children.Clear();
                var item = picker.SelectedItem as ComboBoxItem;
                if (item == null) return;
                paging = new ZhihuReader(this, posts, (string)item.Tag);
                controls.Children.Add(paging.Previous); controls.Children.Add(paging.Next);
                paging.Start();
            };
            form.Unloaded += delegate { if (paging != null) paging.Cancel(); };
            picker.SelectedIndex = Math.Max(0, allowed.FindIndex(s => s.Key == "favorites"));
        }

        private sealed class ZhihuReader
        {
            private const int PageSize = 4;
            private readonly StackPanel list;
            private readonly DeskPanel owner;
            private readonly int revision;
            private readonly string key;
            private readonly List<ZhihuPostPage> pages = new List<ZhihuPostPage>();
            private int index, start;
            private CancellationTokenSource request;
            internal readonly Button Previous, Next;

            internal ZhihuReader(DeskPanel owner, StackPanel list, string key)
            {
                this.owner = owner; this.list = list; this.key = key; revision = owner.service.Zhihu.Revision;
                Previous = Paper.Button("上一页", delegate {
                    if (start >= PageSize) start -= PageSize;
                    else if (index > 0)
                    {
                        index--;
                        start = Math.Max(0, pages[index].Items.Count - 1) / PageSize * PageSize;
                    }
                    Render();
                });
                Next = Paper.Button("下一页", async delegate {
                    if (pages.Count == 0) { await Load(null); return; }
                    var page = pages[index];
                    if (start + PageSize < page.Items.Count) { start += PageSize; Render(); }
                    else if (index + 1 < pages.Count) { index++; start = 0; Render(); }
                    else if (!page.IsEnd && page.NextOffset != null) await Load(page.NextOffset);
                });
            }

            internal void Cancel() { if (request != null) request.Cancel(); }
            internal async void Start() { await Load(null); }

            private async Task Load(string offset)
            {
                if (request != null) return;
                var loading = new CancellationTokenSource();
                request = loading; Previous.IsEnabled = Next.IsEnabled = false;
                var account = owner.service.Zhihu;
                var status = Paper.Text("正在读取这一栏…", 12, Paper.Soft); list.Children.Add(status);
                try
                {
                    var page = key == "favorites" ? await account.BrowseAsync(offset, loading.Token)
                        : new ZhihuPostPage { Items = await account.ReadProfileSourceAsync(key, loading.Token), IsEnd = true };
                    if (loading.IsCancellationRequested || account.Revision != revision || !account.ProfileAccess(key) || owner.quitting) return;
                    pages.Add(page); index = pages.Count - 1; start = 0; Render();
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (loading.IsCancellationRequested || account.Revision != revision || owner.quitting) return;
                    Render();
                    list.Children.Add(Paper.Text(ex.Message, 12, Paper.Coral));
                    if (ZhihuAccountService.ProfileSources.Any(s => s.Key == key && s.Web)) {
                        var open = Paper.Button("一起看知乎", owner.OpenReadingTogether);
                        open.HorizontalAlignment = HorizontalAlignment.Left; list.Children.Add(open);
                    }
                    if (pages.Count == 0) { Next.Content = "重新读取"; Next.IsEnabled = true; }
                }
                finally { request = null; loading.Dispose(); }
            }

            private void Render()
            {
                list.Children.Clear(); Previous.IsEnabled = index > 0 || start > 0;
                Next.IsEnabled = false; Next.Content = "下一页";
                if (pages.Count == 0) return;
                var page = pages[index];
                int end = Math.Min(start + PageSize, page.Items.Count);
                if (page.Items.Count == 0) list.Children.Add(Paper.Text("这一栏暂时没有读到内容。", 13, Paper.Soft));
                for (int i = start; i < end; i++)
                {
                    var post = page.Items[i];
                    var row = new StackPanel { Margin = new Thickness(0, 0, 0, 7) };
                    if (ZhihuOfficialClient.IsPostUrl(post.Url))
                        owner.AddSourceLinks(row, new List<ChatSource> { new ChatSource { Title = post.Title, Url = post.Url } });
                    else if (ZhihuBrowserWindow.Allowed(post.Url)) {
                        var link = Paper.Button("↗ " + post.Title, delegate { owner.OpenZhihuBrowser(post.Url); });
                        link.HorizontalAlignment = HorizontalAlignment.Left; row.Children.Add(link);
                    }
                    else row.Children.Add(Paper.Text(post.Title, 14, Paper.Ink, true));
                    if (!String.IsNullOrWhiteSpace(post.Author))
                        row.Children.Add(Paper.Text(post.Author, 12, Paper.Soft));
                    if (!String.IsNullOrWhiteSpace(post.Summary)) {
                        var excerpt = Paper.Text(post.Summary, 12, Paper.Soft);
                        excerpt.MaxHeight = 40;
                        excerpt.TextTrimming = TextTrimming.CharacterEllipsis;
                        row.Children.Add(excerpt);
                    }
                    list.Children.Add(row);
                }
                Next.IsEnabled = end < page.Items.Count || index + 1 < pages.Count || (!page.IsEnd && page.NextOffset != null);
                if (!page.IsEnd && !Next.IsEnabled)
                    list.Children.Add(Paper.Text("知乎暂未返回下一页的位置。", 12, Paper.Soft));
            }
        }
    }
}
