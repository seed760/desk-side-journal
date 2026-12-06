using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class ZhihuSettingsTests
    {
        private static IEnumerable<T> Find<T>(DependencyObject node) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is T) yield return (T)child;
                foreach (var item in Find<T>(child)) yield return item;
            }
        }

        private static void Click(FrameworkElement root, string label)
        {
            var button = Find<Button>(root).Single(b => Object.Equals(b.Content, label));
            Check(button.IsEnabled, label + " should be available");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            root.UpdateLayout();
        }

        private static void Wait(FrameworkElement root, Func<bool> ready, string reason)
        {
            var timer = Stopwatch.StartNew();
            while (!ready() && timer.Elapsed.TotalSeconds < 5)
            {
                root.Dispatcher.Invoke(() => {}, DispatcherPriority.Background);
                root.UpdateLayout(); Thread.Sleep(10);
            }
            Check(ready(), reason);
        }

        private static void Check(bool passed, string reason)
        { if (!passed) throw new InvalidOperationException(reason); }

        private static ComboBox Picker(FrameworkElement root)
        { return Find<ComboBox>(root).Single(c => AutomationProperties.GetName(c) == "桌宠读取的收藏夹"); }

        private static void ToggleSource(FrameworkElement root, string label)
        {
            var check = Find<CheckBox>(root).Single(c => AutomationProperties.GetName(c) == "允许查看：" + label);
            check.IsChecked = check.IsChecked != true;
            check.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            root.UpdateLayout();
        }

        private static bool Message(FrameworkElement root, string value)
        { return Find<TextBlock>(root).Any(t => t.Visibility == Visibility.Visible && t.Text.Contains(value)); }

        [STAThread]
        internal static void Main()
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
            string directory = Path.Combine(Path.GetTempPath(), "ZhihuPet-zhihu-settings-" + Guid.NewGuid().ToString("N"));
            DeskPanel panel = null;
            try
            {
                const string secret = "settings-test-secret";
                const string folders = "{\"Code\":0,\"Data\":{\"Items\":[{\"UrlToken\":32,\"IsPublic\":true,\"Title\":\"学习手记\"}]}}";
                const string empty = "{\"Code\":0,\"Data\":{\"Items\":[]}}";
                var requests = new List<string>();
                var posts = new List<string>();
                Func<int, string> post = id => "{\"Title\":\"收藏条目" + id + "\",\"Author\":{\"Name\":\"作者" + id +
                    "\"},\"Url\":\"https://www.zhihu.com/question/" + id + "\"}";
                var client = new ZhihuOfficialClient((uri, key, ct) => {
                    if (uri.AbsolutePath == "/api/v1/user/contents") {
                        Check(uri.Query.Contains("ContentType=answer"), "The chosen profile tab requests only answers");
                        return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[{\"ContentType\":\"answer\",\"Title\":\"一篇回答\",\"Summary\":\"个人主页的回答摘要\",\"Url\":\"https://www.zhihu.com/question/12/answer/34\"}]}}");
                    }
                    if (uri.AbsolutePath == "/api/v1/user/collections")
                    {
                        posts.Add(uri.PathAndQuery);
                        return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[" + post(9) + "]}}");
                    }
                    if (uri.AbsolutePath == "/api/v1/user/favlist_contents")
                    {
                        posts.Add(uri.PathAndQuery);
                        bool last = uri.Query.Contains("Offset=52");
                        string rows = last ? post(6) : String.Join(",", Enumerable.Range(1, 5).Select(post));
                        string paging = last ? "\"IsEnd\":true" : "\"IsEnd\":false,\"NextOffset\":\"52\"";
                        return Task.FromResult("{\"Code\":0,\"Data\":{\"Items\":[" + rows + "],\"Paging\":{" + paging + "}}}");
                    }
                    Check(uri.AbsolutePath == "/api/v1/user/favlists", "Testing or refreshing uses only the folder list");
                    requests.Add(key);
                    return Task.FromResult(key == secret ? folders : key == "settings-empty-secret" ? empty :
                        "{\"Code\":20001,\"Message\":\"unauthorized\"}");
                });
                var gateway = new ZhihuAccountService(directory, client);
                var service = new CompanionService("人设", directory, gateway);
                string statePath=Path.Combine(directory,"companion.json");
                var state=CompanionService.ReadState(statePath);
                var owner=state.Character(state.PersonaId);
                owner.Turns.Add(new ChatEntry{Role="user",Content="我知乎主页的头像和id看的到吗",SentAtUtc=DateTime.UtcNow});
                owner.Turns.Add(new ChatEntry{Role="assistant",Content="这次没有拿到头像。",ZhihuRead=ZhihuReadOutcome.WebsiteOff,SentAtUtc=DateTime.UtcNow});
                owner.CompletedRounds=1;
                File.WriteAllText(statePath,new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(state));
                string openedPortal=null;
                panel = new DeskPanel(service,null,launchPublicPage:url=>openedPortal=url);
                string api = service.ActiveProfile.Id;
                panel.Navigate("chat");
                var root = (FrameworkElement)panel.Content;
                root.Measure(new Size(450, 480)); root.Arrange(new Rect(0, 0, 450, 480)); root.UpdateLayout();
                Click(root,"本人网页未授权 · 打开知乎设置");
                Click(root,"获取密钥 ↗");
                Check(openedPortal=="https://developer.zhihu.com/profile" && requests.Count==0 && !gateway.IsConnected,
                    "The settings button launches the official credential portal without reading the account.");
                var mode=Find<ComboBox>(root).Single(c=>AutomationProperties.GetName(c)=="聊天时的知乎网页权限");
                Check(mode.SelectedIndex==0 && Message(root,"要让她在聊天里看你的知乎头像") && (string)mode.Items[1]=="完整浏览已登录的知乎网站",
                    "Chat receipt opens the actual website permission control without granting access");
                gateway.WebsiteRead=(d,o,u,p,a,t)=>Task.FromResult(new WebsitePage{Owner="https://www.zhihu.com/people/website-fixture"});
                mode.SelectedIndex=1;
                Wait(root,()=>gateway.WebsiteBrowsingEnabled,"Choose the signed-in website mode in the actual settings");
                mode.SelectedIndex=0;
                Wait(root,()=>!gateway.WebsiteBrowsingEnabled,"Withdraw the website mode with the same picker");
                Click(root, "连接知乎");
                Check(!gateway.IsConnected && requests.Count == 0 && Message(root, "请先填写"), "Empty input is local");
                Find<PasswordBox>(root).Single().Password = secret; Click(root, "连接知乎");
                Wait(root, () => Message(root, "知乎已连接"), "The verified account appears in the settings");
                var picker = Picker(root);
                Check(((ComboBoxItem)picker.SelectedItem).Content.Equals("最近收藏") &&
                    Find<PasswordBox>(root).Single().Password.Length == 0, "Connected with recent favorites and a cleared input");
                var permissions = Find<CheckBox>(root).Where(c => AutomationProperties.GetName(c).StartsWith("允许查看：")).ToList();
                Check(permissions.Count == ZhihuAccountService.ProfileSources.Length && permissions.Count(c => c.IsChecked == true) == 1,
                    "New sources have individual switches, with the existing favorites grant retained");
                Click(root, "查看我的主页内容");
                Wait(root, () => Message(root, "↗ 收藏条目9"), "Open recent favorites from settings without a chat key");
                Check(Message(root, "作者9") && !Find<Button>(root).Single(b => Object.Equals(b.Content, "下一页")).IsEnabled,
                    "The recent feed has a trusted link and author but no further page");
                Click(root, "返回设置"); picker = Picker(root);
                picker.SelectedItem = picker.Items.OfType<ComboBoxItem>().Single(i => Object.Equals(i.Content, "学习手记"));
                root.UpdateLayout();
                Check(gateway.SelectedFolderId == "32" && gateway.SelectedFolderTitle == "学习手记", "Folder selection stored");
                Click(root, "查看我的主页内容");
                Wait(root, () => Message(root, "↗ 收藏条目4"), "Selected folder displays its own first four links");
                Check(!Message(root, "收藏条目9") && !Message(root, "收藏条目5"), "Old account scope and next group hidden");
                Click(root, "下一页");
                Check(Message(root, "↗ 收藏条目5") && posts.Count == 2, "Next display group reuses data already downloaded");
                Click(root, "下一页");
                Wait(root, () => Message(root, "↗ 收藏条目6"), "Official next page cursor loads more results");
                Check(posts.Count == 3 && posts.Last().Contains("Offset=52") &&
                    !Find<Button>(root).Single(b => Object.Equals(b.Content, "下一页")).IsEnabled, "End of selected folder reached");
                Click(root, "上一页"); Check(Message(root, "↗ 收藏条目5"), "Returns to the last group in prior official page");
                Click(root, "上一页"); Check(Message(root, "↗ 收藏条目1") && posts.Count == 3, "Previous group incurs no new request");
                Click(root, "返回设置");
                Click(root, "去聊天");
                Check(Message(root, "桌边聊天") && service.ActiveProfile.Id == api, "Return to chat without switching its provider");
                panel.Navigate("settings"); root.UpdateLayout();
                Check(((ComboBoxItem)Picker(root).SelectedItem).Content.Equals("学习手记") && requests.Count == 1,
                    "Reopening settings restores the selection without spending another call");
                Click(root, "立即同步");
                Wait(root, () => Message(root, "所选公开收藏夹 6 条"), "Manual sync shows distinct count for the selected folder");
                Click(root, "刷新列表");
                Wait(root, () => requests.Count == 2 && Message(root, "已从知乎读取"), "The saved credential refreshes the list");
                Check(requests[1] == secret, "Refresh uses the saved secret");
                Click(root, "更换密钥");
                Find<PasswordBox>(root).Single().Password = "settings-invalid-secret"; Click(root, "验证并更换");
                Wait(root, () => requests.Count == 3 && Find<Button>(root).Single(b => Object.Equals(b.Content, "验证并更换")).IsEnabled,
                    "Failed replacement releases the submit button");
                Check(gateway.IsConnected && gateway.SelectedFolderId == "32", "Invalid replacement preserves the previous account");
                Find<PasswordBox>(root).Single().Password = "settings-empty-secret"; Click(root, "验证并更换");
                Wait(root, () => Message(root, "没有返回公开收藏夹"), "Valid empty account is accepted");
                Check(String.IsNullOrEmpty(gateway.SelectedFolderId) && Picker(root).Items.Count == 1, "New account drops the old folder");
                ToggleSource(root, "收藏");
                Check(!gateway.ProfileAccess("favorites") && !Find<Button>(root).Any(b => Equals(b.Content, "立即同步")),
                    "Turning off favorites removes its sync and browsing controls");
                Click(root, "查看我的主页内容");
                Check(Message(root, "还没有开启栏目") && !Find<ComboBox>(root).Any(),
                    "A profile with no permissions does not open any feed");
                Click(root, "返回设置");
                ToggleSource(root, "回答"); ToggleSource(root, "赞同");
                Check(gateway.ProfileAccess("answer") && gateway.ProfileAccess("votes") && !gateway.ProfileAccess("activities"),
                    "Answers and approvals can be enabled independently of the activity feed");
                var reopened = new ZhihuAccountService(directory, client);
                Check(reopened.ProfileAccess("answer") && reopened.ProfileAccess("votes") && !reopened.ProfileAccess("favorites"),
                    "Consent settings persist under the current account");
                Click(root, "查看我的主页内容");
                var sourcePicker = Find<ComboBox>(root).Single(c => AutomationProperties.GetName(c) == "查看主页栏目");
                Wait(root, () => Message(root, "个人主页的回答摘要"), "The profile reader displays a real result from the selected source");
                Check(sourcePicker.Items.Cast<ComboBoxItem>().Select(i => (string)i.Content).SequenceEqual(new[] { "回答", "赞同" }),
                    "The profile reader lists only the enabled sources");
                Click(root, "返回设置");
                Click(root, "全部开启");
                Check(ZhihuAccountService.ProfileSources.All(s => gateway.ProfileAccess(s.Key)), "Enable the complete homepage in one click");
                ToggleSource(root, "赞同");
                Check(ZhihuAccountService.ProfileSources.Where(s => s.Key != "votes").All(s => gateway.ProfileAccess(s.Key)) &&
                    !gateway.ProfileAccess("votes"), "After bulk enable one source can still be turned off");
                Click(root, "全部关闭");
                Check(ZhihuAccountService.ProfileSources.All(s => !gateway.ProfileAccess(s.Key)), "Revoke every homepage permission together");
                Click(root, "断开知乎");
                Check(!gateway.IsConnected && Message(root, "已断开知乎") && Find<ComboBox>(root).All(c=>AutomationProperties.GetName(c)=="聊天时的知乎网页权限"),
                    "Disconnect removes the folder and preserves the independent option to use a signed-in website");
                Console.WriteLine("Zhihu settings tests passed: individual profile grants, persisted settings, permitted sources, answers, favorites paging, account replacement and disconnect.");
            }
            finally
            {
                if (panel != null) panel.ShutdownPanel();
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}
