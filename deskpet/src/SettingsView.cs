using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private string settingsPart = "api", selectedApi, selectedPersona, settingsMessage = "";
        private int newApiTemplate;
        private bool newApi, newPersona, settingsError;
        private TextBlock settingsFeedback;
        private void SettingAction(Action operation, string message)
        {
            try { operation(); unreadLetters = null; settingsError = false; settingsMessage = message; chatError = ""; RefreshStage(); }
            catch (Exception ex)
            {
                settingsError = true; settingsMessage = ex.Message;
                if (settingsFeedback != null)
                { settingsFeedback.Text = settingsMessage; settingsFeedback.Foreground = Paper.Coral; settingsFeedback.Visibility = Visibility.Visible; }
            }
        }
        private bool Confirm(string message)
        { return MessageBox.Show(this, message, "桌边手记", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes; }
        private UIElement SettingsView()
        {
            var page = new Grid();
            page.RowDefinitions.Add(Paper.Row()); page.RowDefinitions.Add(Paper.Row()); page.RowDefinitions.Add(Paper.Row(true));
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var tabs = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            DockPanel.SetDock(tabs, Dock.Right); head.Children.Add(tabs);
            head.SizeChanged += delegate {
                DockPanel.SetDock(tabs, head.ActualWidth < 455 ? Dock.Bottom : Dock.Right);
            };
            foreach (var id in new[] { "api", "usage", "zhihu", "persona", "relationship", "sound" })
            {
                var tab = id;
                var b = Paper.Button(tab == "api" ? "接口" : tab == "usage" ? "用量" : tab == "zhihu" ? "知乎" : tab == "persona" ? "人设" : tab == "relationship" ? "相处" : "声音",
                    delegate { settingsPart = tab; settingsMessage = ""; RefreshStage(); });
                JournalFeedback.UseButtonSound(b);
                bool active = id == settingsPart || (id == "zhihu" && settingsPart == "reading");
                b.Template = Paper.ButtonSkin(3);
                b.Background = active ? Paper.BlueTint : Brushes.Transparent;
                b.BorderBrush = active ? Paper.Blue : Paper.Line;
                b.Foreground = active ? Paper.Blue : Paper.Soft;
                b.BorderThickness = new Thickness(0, 0, 0, active ? 2 : 1);
                b.Padding = new Thickness(9, 6, 9, 6); b.Margin = new Thickness(4, 0, 0, 0); tabs.Children.Add(b);
            }
            head.Children.Add(Paper.Text("设置", 26, Paper.Ink, true)); Paper.Put(page, head);
            settingsFeedback = Paper.Text(settingsMessage, 12, settingsError ? Paper.Coral : Paper.Green);
            settingsFeedback.Margin = new Thickness(0, 0, 0, 7);
            if (settingsMessage.Length == 0) settingsFeedback.Visibility = Visibility.Collapsed;
            Paper.Put(page, settingsFeedback, 1);
            var form = new StackPanel();
            if (settingsPart == "api") {
                var meeting=Paper.Button("回顾与她的初识",delegate {
                    var window=new FirstMeetingWindow(service,this,LaunchPublicPage);
                    if (window.ShowDialog()==true && window.Greeted && FirstMeetingFinished!=null) FirstMeetingFinished();
                    RefreshStage();
                });
                meeting.HorizontalAlignment=HorizontalAlignment.Left;
                form.Children.Add(meeting);
                BuildApiSettings(form);
            }
            else if (settingsPart == "usage") BuildUsageSettings(form);
            else if (settingsPart == "zhihu") BuildZhihuSettings(form);
            else if (settingsPart == "reading") BuildReadingDesk(form);
            else if (settingsPart == "persona") BuildPersonaSettings(form);
            else if (settingsPart == "sound") BuildSoundSettings(form);
            else if (settingsPart == "relationship") BuildRelationshipSettings(form);
            var scroll = Paper.Scroll(form); scroll.Padding = new Thickness(0, 0, 4, 0);
            Paper.Put(page, Paper.Card(scroll, new Thickness(15, 9, 10, 11), NotebookInserts.Ruled, Paper.Line, 5), 2); return page;
        }
        private void BuildSoundSettings(StackPanel form)
        {
            var body = new StackPanel();
            var heading = new DockPanel();
            var percent = Paper.Text(DesktopPrefs.InterfaceVolume + "%", 18, Paper.Blue, true);
            DockPanel.SetDock(percent, Dock.Right);
            heading.Children.Add(percent);
            heading.Children.Add(Paper.Text("界面音量", 18, Paper.Ink, true));
            body.Children.Add(heading);
            const string scope = "按钮、空白处点击和翻页的声音";
            var detail = Paper.Text(scope, 12, Paper.Soft);
            detail.Margin = new Thickness(0, 4, 0, 8); body.Children.Add(detail);

            var slider = new Slider { Minimum = 0, Maximum = 100, Value = DesktopPrefs.InterfaceVolume, Height = 30,
                SmallChange = 1, LargeChange = 10, TickFrequency = 1, IsSnapToTickEnabled = true, IsMoveToPointEnabled = true };
            if (!SystemParameters.HighContrast) slider.Template = (ControlTemplate)Stationery.Resources["VolumeTrack"];
            AutomationProperties.SetName(slider, "界面音量");
            body.Children.Add(slider);
            var scale = new DockPanel();
            var full = Paper.Text("原始音量", 11, Paper.Soft);
            DockPanel.SetDock(full, Dock.Right); scale.Children.Add(full);
            scale.Children.Add(Paper.Text("无声", 11, Paper.Soft)); body.Children.Add(scale);
            var card = Paper.Card(body, new Thickness(14, 12, 14, 12), Paper.White, Paper.Line, 6);
            card.Margin = new Thickness(0, 6, 0, 6); form.Children.Add(card);

            // Changes apply instantly. Save and play one sample after a drag or a burst of arrow keys.
            var settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            bool pending = false;
            Action<bool> finish = delegate(bool preview) {
                settle.Stop();
                if (!pending) return;
                pending = false;
                try { DesktopPrefs.Save(service.DataDirectory); }
                catch (Exception ex) {
                    if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    detail.Text = "当前音量已生效，保存失败。"; detail.Foreground = Paper.Coral;
                    return;
                }
                detail.Text = scope; detail.Foreground = Paper.Soft;
                if (preview) JournalFeedback.Play("mouse-click");
            };
            settle.Tick += delegate { finish(slider.IsVisible); };
            slider.ValueChanged += delegate {
                DesktopPrefs.InterfaceVolume = (int)Math.Round(slider.Value);
                percent.Text = DesktopPrefs.InterfaceVolume + "%"; pending = true;
                settle.Stop(); settle.Start();
            };
            slider.Unloaded += delegate { finish(false); };
            slider.IsVisibleChanged += delegate { if (!slider.IsVisible) finish(false); };
        }
        private static void PickerRow(Panel form, string heading, ComboBox select, Action add)
        {
            var top = new DockPanel();
            var right = Paper.Button("＋ 新建", add); right.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(right, Dock.Right); top.Children.Add(right); top.Children.Add(select);
            Paper.Labelled(form, heading, top);
            System.Windows.Automation.AutomationProperties.SetName(select, heading);
        }
        private static TextBox SettingField(Panel form, string name, string value, int limit)
        {
            var input = Paper.Input(); input.MaxLength = limit; input.Text = value ?? "";
            Paper.Labelled(form, name, input); return input;
        }
        private static Button DeleteButton(Action delete)
        {
            var b = Paper.Button("删除", delete); b.Foreground = Paper.Coral; return b;
        }
        private static Uri FormEndpoint(string address)
        {
            Uri uri;
            return Uri.TryCreate(address == null ? null : address.Trim(), UriKind.Absolute, out uri) &&
                (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) ? uri : null;
        }
        private static string ProviderDescription(Uri endpoint)
        {
            if (endpoint.Host.Equals("api.deepseek.com", StringComparison.OrdinalIgnoreCase)) return CompanionService.DeepSeekName;
            if (endpoint.Host.Equals("developer.zhihu.com", StringComparison.OrdinalIgnoreCase)) return "知乎直答";
            return "自定义兼容服务";
        }
        private void BuildApiSettings(StackPanel form)
        {
            var entries = service.Profiles; var active = service.ActiveProfile;
            var pick = newApi ? null : (entries.Find(p => p.Id == selectedApi) ?? active);
            var select = Paper.Choice();
            foreach (var p in entries)
                select.Items.Add(new ComboBoxItem { Content = p.Name + (p.Id == active.Id ? "  ·  使用中" : ""), Tag = p.Id });
            if (pick != null) select.SelectedIndex = entries.FindIndex(p => p.Id == pick.Id);
            else { select.Items.Add(new ComboBoxItem { Content = "新接口配置", Tag = null }); select.SelectedIndex = entries.Count; }
            select.SelectionChanged += delegate {
                var item = select.SelectedItem as ComboBoxItem;
                if (item == null || item.Tag == null) return; selectedApi = (string)item.Tag; newApi = false; settingsMessage = ""; RefreshStage();
            };
            PickerRow(form, "接口配置", select, delegate { newApi = true; newApiTemplate = 1; settingsMessage = ""; RefreshStage(); });
            ComboBox templates = null;
            if (newApi)
            {
                templates = Paper.Choice();
                templates.Items.Add("自定义兼容接口");
                templates.Items.Add(CompanionService.DeepSeekName);
                templates.Items.Add("知乎直答");
                templates.SelectedIndex = newApiTemplate;
                Paper.Labelled(form, "从模板填写", templates);
            }
            var name = SettingField(form, "配置名称", pick == null ? "" : pick.Name, 64);
            var endpoint = SettingField(form, "服务地址（Base URL）", pick == null ? "" : pick.BaseUrl, 2048);
            var model = SettingField(form, "模型名称", pick == null ? "" : pick.Model, 160);
            var windowSize = SettingField(form, "上下文窗口（token，可留空）", pick == null || pick.ContextWindowTokens==0 ? "" : pick.ContextWindowTokens.ToString(), 8);
            form.Children.Add(Paper.Text("自动按官方 DeepSeek 的 100 万计算；其他接口默认按 32,768 估算，可填服务商公布的窗口。",12,Paper.Soft));
            var thinkingRow=new StackPanel();
            var modes=new[]{"off","low","high","max"};
            var thinking=Paper.Choice();
            foreach (var label in new[]{"关闭","低","高（默认）","最高"}) thinking.Items.Add(label);
            thinking.SelectedIndex=Array.IndexOf(modes,DeepSeekThinking.Mode(pick==null ? null : pick.ThinkingMode));
            Paper.Labelled(thinkingRow,"聊天、搜索总结与来信的思考强度",thinking);
            System.Windows.Automation.AutomationProperties.SetName(thinking,"DeepSeek 思考强度");
            var savedMode = thinking.SelectedIndex;
            var thinkingNote = Paper.Text(pick == null ? "首次保存接口时生效。" : "选中后自动保存，下次请求生效。", 11, Paper.Soft);
            thinkingRow.Children.Add(thinkingNote);
            thinking.SelectionChanged += delegate {
                int index = thinking.SelectedIndex;
                if (pick == null || index < 0 || index == savedMode) return;
                try {
                    service.SetThinkingMode(pick.Id, modes[index]);
                    savedMode = index;
                    thinkingNote.Text = "已保存到「" + pick.Name + "」。";
                    thinkingNote.Foreground = Paper.Soft;
                } catch (Exception ex) {
                    if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidOperationException)) throw;
                    thinking.SelectedIndex = savedMode;
                    thinkingNote.Text = "思考强度未保存：" + ex.Message;
                    thinkingNote.Foreground = Paper.Coral;
                }
            };
            form.Children.Add(thinkingRow);
            Action showThinking=delegate { thinkingRow.Visibility=DeepSeekThinking.Supported(FormEndpoint(endpoint.Text),model.Text)
                ? Visibility.Visible : Visibility.Collapsed; };
            model.TextChanged += delegate { showThinking(); };
            endpoint.TextChanged += delegate { showThinking(); };
            showThinking();
            bool hasKey = pick != null && pick.HasKey;
            var key = Paper.Secret();
            var keyCaption = Paper.Text("", 12, Paper.Soft, true);
            keyCaption.Margin = new Thickness(0, 12, 0, 5);
            System.Windows.Automation.AutomationProperties.SetLabeledBy(key, keyCaption);
            form.Children.Add(keyCaption); form.Children.Add(key);
            Uri originalEndpoint = pick == null ? null : FormEndpoint(pick.BaseUrl);
            Uri destination = FormEndpoint(endpoint.Text);
            Action updateDestination = delegate
            {
                var updated = FormEndpoint(endpoint.Text);
                if (destination == null || updated == null ||
                    Uri.Compare(destination, updated, UriComponents.SchemeAndServer, UriFormat.SafeUnescaped,
                        StringComparison.OrdinalIgnoreCase) != 0) key.Clear();
                destination = updated;
                if (destination == null) { keyCaption.Text = "API Key（请先填写服务地址）"; return; }
                string credential = destination.Host.Equals("developer.zhihu.com", StringComparison.OrdinalIgnoreCase) ?
                    "Access Secret" : "API Key";
                keyCaption.Text = ProviderDescription(destination) + " " + credential + "（" + destination.Authority;
                if (hasKey)
                    keyCaption.Text += Uri.Compare(originalEndpoint, destination, UriComponents.SchemeAndServer,
                        UriFormat.SafeUnescaped, StringComparison.OrdinalIgnoreCase) == 0 ?
                        "，已保存，留空保留" : "，请填写新服务的密钥";
                keyCaption.Text += "）";
            };
            endpoint.TextChanged += delegate { updateDestination(); };
            if (templates != null)
            {
                Action fillTemplate = delegate {
                    newApiTemplate = templates.SelectedIndex;
                    name.Text = newApiTemplate == 1 ? CompanionService.DeepSeekName : newApiTemplate == 2 ? "知乎直答" : "";
                    endpoint.Text = newApiTemplate == 1 ? CompanionService.DeepSeekBaseUrl :
                        newApiTemplate == 2 ? "https://developer.zhihu.com/v1" : "";
                    model.Text = newApiTemplate == 1 ? CompanionService.DeepSeekModel : newApiTemplate == 2 ? "zhida-fast-1p5" : "";
                    key.Clear();
                };
                fillTemplate();
                templates.SelectionChanged += delegate { fillTemplate(); };
            }
            updateDestination();
            var forget = new CheckBox { Content = "清除已保存的密钥", Foreground = Paper.Soft, FontSize = 12, Margin = new Thickness(0, 7, 0, 0),
                Visibility = hasKey ? Visibility.Visible : Visibility.Collapsed };
            forget.Checked += delegate { key.Clear(); key.IsEnabled = false; }; forget.Unchecked += delegate { key.IsEnabled = true; };
            form.Children.Add(forget);
            Func<string> inputKey = () => forget.IsChecked == true ? "" : key.Password.Length == 0 ? null : key.Password;
            var save = Paper.Button("保存并使用", delegate {
                SettingAction(delegate {
                    int capacity=0;
                    if (!String.IsNullOrWhiteSpace(windowSize.Text) && !Int32.TryParse(windowSize.Text.Trim(),out capacity))
                        throw new ArgumentException("上下文窗口请填写整数，或留空自动选择。");
                    selectedApi = service.SaveProfileWithThinking(pick == null ? null : pick.Id, name.Text, endpoint.Text, model.Text, inputKey(), true,
                        thinkingRow.Visibility==Visibility.Visible ? modes[thinking.SelectedIndex] : null,capacity);
                    newApi = false;
                }, "接口配置已保存，下一条消息将发往 " + (destination == null ? "" : destination.Authority) + "。");
            }, true);
            var probeStatus = Paper.Text("", 12, Paper.Soft);
            probeStatus.Visibility = Visibility.Collapsed;
            Button probe = null;
            probe = Paper.Button("试聊一句", async delegate {
                probe.IsEnabled = false;
                string testedModel = model.Text.Trim();
                string testedHost = destination == null ? "" : destination.Authority;
                probeStatus.Text = "正在等待 " + testedModel + "（" + testedHost + "）回复…";
                probeStatus.Foreground = Paper.Soft;
                probeStatus.Visibility = Visibility.Visible;
                try
                {
                    string reply = await service.TestConnectionAsync(pick == null ? null : pick.Id, endpoint.Text,
                        testedModel, inputKey(), CancellationToken.None);
                    probeStatus.Text = testedHost + " · " + testedModel + " 已回复：" + (reply.Length > 80 ? reply.Substring(0, 80) + "…" : reply);
                    probeStatus.Foreground = Paper.Green;
                }
                catch (Exception ex)
                {
                    probeStatus.Text = ex.Message;
                    probeStatus.Foreground = Paper.Coral;
                }
                finally { probe.IsEnabled = true; }
            });
            probe.ToolTip = "用表单中的配置发一条固定短消息，按服务商标准计费。";
            var row = Paper.Buttons(save, probe);
            if (pick != null && entries.Count > 1)
                row.Children.Add(DeleteButton(delegate {
                    if (Confirm("删除接口「" + pick.Name + "」及其密钥？"))
                        SettingAction(delegate { service.DeleteProfile(pick.Id); selectedApi = null; }, "接口配置已删除。");
                }));
            row.Margin = new Thickness(0, 16, 0, 0); form.Children.Add(row);
            probeStatus.Margin = new Thickness(0, 7, 0, 0); form.Children.Add(probeStatus);
            var location = Paper.Text("接口与聊天记录保存目录：" + service.ChatDataDirectory, 11, Paper.Soft);
            location.Margin = new Thickness(0, 9, 0, 0); form.Children.Add(location);
            var devices = new StackPanel();
            PermissionChoice(devices, DeviceFeature.Location, "天气定位");
            PermissionChoice(devices, DeviceFeature.Microphone, "语音输入");
            form.Children.Add(new Expander { Header = "设备权限", Content = devices, Margin = new Thickness(0,12,0,0) });
        }

        private void PermissionChoice(Panel panel, DeviceFeature feature, string label)
        {
            var choice = Paper.Choice();
            choice.Items.Add("使用时询问"); choice.Items.Add("允许"); choice.Items.Add(feature == DeviceFeature.Location ? "手动选城" : "仅用键盘");
            bool? saved;
            try { saved = Permissions.Get(feature); }
            catch (Exception ex)
            {
                if (!(ex is System.IO.IOException || ex is UnauthorizedAccessException)) throw;
                panel.Children.Add(Paper.Text(label + "权限暂时无法读取。", 12, Paper.Coral)); return;
            }
            choice.SelectedIndex = !saved.HasValue ? 0 : saved.Value ? 1 : 2;
            System.Windows.Automation.AutomationProperties.SetName(choice, label + "权限");
            choice.SelectionChanged += delegate {
                int index = choice.SelectedIndex;
                SettingAction(delegate { Permissions.Set(feature, index == 0 ? (bool?)null : index == 1); }, label + "偏好已保存。");
            };
            Paper.Labelled(panel,label,choice);
        }
        private void BuildPersonaSettings(StackPanel form)
        {
            var entries = service.Personas; var active = service.ActivePersona;
            var pick = newPersona ? null : (entries.Find(p => p.Id == selectedPersona) ?? active);
            var select = Paper.Choice();
            foreach (var p in entries)
                select.Items.Add(new ComboBoxItem { Content = p.Name + (p.Id == active.Id ? "  ·  使用中" : ""), Tag = p.Id });
            if (pick != null) select.SelectedIndex = entries.FindIndex(p => p.Id == pick.Id);
            else { select.Items.Add(new ComboBoxItem { Content = "新人设", Tag = null }); select.SelectedIndex = entries.Count; }
            select.SelectionChanged += delegate {
                var item = select.SelectedItem as ComboBoxItem;
                if (item == null || item.Tag == null) return; selectedPersona = (string)item.Tag; newPersona = false; settingsMessage = ""; RefreshStage();
            };
            PickerRow(form, "人物设定", select, delegate { newPersona = true; settingsMessage = ""; RefreshStage(); });
            var name = SettingField(form, "人设名称", pick == null ? "" : pick.Name, 64);
            var prompt = Paper.Input(true); prompt.MaxLength = 16000; prompt.Height = 180; prompt.Text = pick == null ? "" : pick.Prompt;
            Paper.Labelled(form, "人物设定与说话方式", prompt);
            var loadCard = Paper.Button("从文件读入草稿", delegate {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = "读入人设卡", Filter = "人设卡|*.md;*.txt|所有文件|*.*",
                    CheckFileExists = true };
                if (picker.ShowDialog(this) != true) return;
                try {
                    LoadPersonaDraft(prompt, picker.FileName);
                    settingsFeedback.Foreground = Paper.Green;
                    settingsFeedback.Text = "人设卡已读入，点「保存并使用」后生效。";
                } catch (Exception ex) {
                    if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)) throw;
                    settingsFeedback.Foreground = Paper.Coral;
                    settingsFeedback.Text = ex.Message;
                }
                settingsFeedback.Visibility = Visibility.Visible;
            });
            var row = Paper.Buttons(Paper.Button("保存并使用", delegate {
                SettingAction(delegate {
                    selectedPersona = service.SavePersona(pick == null ? null : pick.Id, name.Text, prompt.Text);
                    service.SelectPersona(selectedPersona); newPersona = false;
                }, "已启用这份人设，聊天记忆随人设切换。");
            }, true));
            row.Children.Add(loadCard);
            if (pick != null && entries.Count > 1)
                row.Children.Add(DeleteButton(delegate {
                    if (Confirm("删除人设「" + pick.Name + "」和它的所有聊天记忆？"))
                        SettingAction(delegate { service.DeletePersona(pick.Id); DiscardChatDraft(pick.Id); selectedPersona = null; }, "人设及其记忆已删除。");
                }));
            row.Margin = new Thickness(0, 16, 0, 0); form.Children.Add(row);
            if (pick != null)
                form.Children.Add(new VoiceWorkshopView(service, pick.Id) { Margin = new Thickness(0, 16, 0, 0) });
            var motions = new CheckBox { Content = "让她在回复时自己选动作", IsChecked = !DesktopPrefs.MuteChatExpressions,
                Margin = new Thickness(0, 12, 0, 4), FontFamily = Paper.Face, Foreground = Paper.Ink,
                ToolTip = "聊天、看图和共读时都可以选一个动作，也可以只说话。适用于所有人设。" };
            AutomationProperties.SetName(motions, "让她在回复时自己选动作");
            motions.Click += delegate {
                bool prior = DesktopPrefs.MuteChatExpressions;
                DesktopPrefs.MuteChatExpressions = motions.IsChecked != true;
                try { DesktopPrefs.Save(service.DataDirectory); service.MuteChatExpressions = DesktopPrefs.MuteChatExpressions; }
                catch (Exception error) {
                    if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                    DesktopPrefs.MuteChatExpressions = prior; motions.IsChecked = !prior;
                    settingsFeedback.Text = "没能保存动作设置。"; settingsFeedback.Foreground = Paper.Coral; settingsFeedback.Visibility = Visibility.Visible;
                }
            };
            form.Children.Add(motions);
        }
        internal static void LoadPersonaDraft(TextBox editor, string path)
        {
            // Decode fully before touching the draft. UTF-8 is the project format; StreamReader also recognizes BOMs.
            using (var stream = File.OpenRead(path)) {
                if (stream.Length > editor.MaxLength * 4L + 4) throw new InvalidDataException("人设卡超过了可保存的长度。");
                using (var reader = new StreamReader(stream, new System.Text.UTF8Encoding(false, true), true)) {
                    var card = reader.ReadToEnd();
                    if (String.IsNullOrWhiteSpace(card) || card.IndexOf('\0') >= 0 || card.Length > editor.MaxLength)
                        throw new InvalidDataException("请使用 1 到 " + editor.MaxLength + " 字符的文本人设卡。");
                    editor.Text = card;
                    editor.CaretIndex = 0;
                    editor.ScrollToHome();
                }
            }
        }
        private void BuildRelationshipSettings(StackPanel form)
        {
            var who = service.ActivePersona; var history = service.History;
            var mood = new MoodJournalCard(service, who.Id,
                enabled => SettingAction(delegate { service.SetEmotionalContinuity(who.Id, enabled); },
                    enabled ? "已开启心情延续。" : "已放下心情和待续话头。"),
                delegate { SettingAction(delegate { service.ClearExperience(who.Id); }, "已放下此刻的心情和待续话头。"); });
            form.Children.Add(mood);
            form.Children.Add(new RelationshipJournalCard(service,who.Id,Confirm));
            var journal = Paper.Text("聊天记录", 17, Paper.Ink, true);
            journal.Margin = new Thickness(0, 16, 0, 0); form.Children.Add(journal);
            var detail = Paper.Text("这份人设在本机保存了 " + (history.Count / 2) + " 轮问答。聊天会从上次接着走，窗口快满时整理较早的内容，原话仍可在手记中查到。", 12, Paper.Soft);
            detail.Margin = new Thickness(0, 8, 0, 14); form.Children.Add(detail);
            var actions = Paper.Buttons(Paper.Button("查看聊天", delegate { Navigate("chat"); }));
            var clear = Paper.Button("清除聊天记录", delegate {
                if (Confirm("清除「" + who.Name + "」在这台电脑上的全部聊天、来信和由这些原话写成的日记？清除后无法恢复。"))
                    SettingAction(delegate { service.ClearHistory(); DiscardChatDraft(who.Id); }, "这份人设的聊天记录已清除。");
            });
            clear.Foreground = Paper.Coral; clear.IsEnabled = service.HasStoredConversation; actions.Children.Add(clear); form.Children.Add(actions);
        }
    }
}
