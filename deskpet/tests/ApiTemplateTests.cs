using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ZhihuPet;

internal static class ApiTemplateTests
{
    private static IEnumerable<T> Controls<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var item = VisualTreeHelper.GetChild(root, i);
            if (item is T) yield return (T)item;
            foreach (T child in Controls<T>(item)) yield return child;
        }
    }

    private static void Press(FrameworkElement root, string text)
    {
        var button = Controls<Button>(root).Single(b => Object.Equals(b.Content, text));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        root.UpdateLayout();
    }

    private static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    private static RadioButton Usage(FrameworkElement root, string feature, string grade)
    {
        root.UpdateLayout();
        string name = feature + " · " + grade;
        var button = Controls<RadioButton>(root).SingleOrDefault(r => AutomationProperties.GetName(r) == name);
        if (button == null) throw new InvalidOperationException("Missing usage control: " + name);
        return button;
    }

    private static void SelectProfile(FrameworkElement root, string id)
    {
        var picker = Controls<ComboBox>(root).Single(c => AutomationProperties.GetName(c) == "接口配置");
        picker.SelectedItem = picker.Items.OfType<ComboBoxItem>().Single(i => Object.Equals(i.Tag, id));
        root.UpdateLayout();
    }

    private static bool VisibleMessage(FrameworkElement root, params string[] fragments)
    {
        return Controls<TextBlock>(root).Any(t => t.Visibility == Visibility.Visible &&
            fragments.All(f => t.Text.Contains(f)));
    }

    private static void CheckUsageLedger(FrameworkElement root,string dir)
    {
        DateTime day=BeijingTime.Today.AddDays(-3);
        using (ModelUsageLedger.Begin(dir,"巡检旧日记")) {
            var row=ModelUsageLedger.Start("fixture","首次整理");
            row.StartedUtc=BeijingTime.FromWall(day.AddHours(9).AddMinutes(15)).UtcDateTime;
            ModelUsageLedger.Finish(row,200,"{\"usage\":{\"prompt_tokens\":1200,\"completion_tokens\":59}}");
        }
        var ledger=Controls<Expander>(root).Single(x=>x.Header is TextBlock && ((TextBlock)x.Header).Text=="模型用量明细");
        ledger.IsExpanded=true; root.UpdateLayout();
        var date=Controls<DatePicker>(ledger).Single();
        var hour=Controls<ComboBox>(ledger).Single(c=>AutomationProperties.GetName(c)=="用量时段（北京时间）");
        date.SelectedDate=day; hour.SelectedIndex=10; root.UpdateLayout();
        var group=Controls<Expander>(ledger).Single();
        group.IsExpanded=true; root.UpdateLayout();
        Check(VisibleMessage(ledger,"首次整理","fixture") && VisibleMessage(ledger,"1,200","命中 —","输出 59","思考 —"),
            "Usage settings show the selected hour, task, actual counts and missing details");
        hour.SelectedIndex=11; root.UpdateLayout();
        Check(VisibleMessage(ledger,"这个时段还没有请求记录"),"An adjacent hour does not reuse old totals");
        ledger.IsExpanded=false; root.UpdateLayout();
    }

    [STAThread]
    public static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-templates-" + Guid.NewGuid().ToString("N"));
        DeskPanel panel = null;
        try
        {
            var service = new CompanionService("初始人设测试", dir);
            var fresh = DesktopPreferences.Load(dir);
            Check(fresh.Size==.80 && fresh.Topmost && fresh.ReadingPace==2 && fresh.InterfaceVolume==16 &&
                fresh.MusicEnabled && fresh.MusicVolume==41 && fresh.MusicWhenJournalOpen && fresh.MusicWhenPetVisible &&
                fresh.ExcludedMusic.SequenceEqual(new[]{"新叶替枝头醒来"}) && fresh.TrackVolumes.Count==0 &&
                fresh.KnowledgeGrade==UsageGrade.Quick && fresh.ReadingGrade==UsageGrade.Autonomous &&
                fresh.AgreementBudgetTokens==480 && !fresh.Sleeping && !fresh.CatMotionUnlocked && !fresh.Left.HasValue,
                "New notebook inherits presentation and usage choices without progress or desktop coordinates.");
            string original = service.ActiveProfile.Id;
            var migratedDir = Path.Combine(dir,"legacy");
            Directory.CreateDirectory(migratedDir);
            File.WriteAllText(Path.Combine(migratedDir,"desktop.json"),"{\"QuickChatLookup\":true,\"MuteKnowledge\":true}");
            var migrated = DesktopPreferences.Load(migratedDir);
            Check(migrated.IncludeChatWeather && migrated.IncludeChatAgenda && migrated.IncludeChatMemoryStars,
                "Before context controls, all three optional chat attachments were enabled");
            Check(migrated.AgreementBudgetTokens == 480, "A notebook from before agreement budgets keeps 480 tokens");
            migrated.AgreementBudgetTokens = -1;
            Check(migrated.AgreementBudgetTokens == 480, "Unsupported agreement budgets use the visible default");
            Check(migrated.DiaryReviewFrequency == "normal", "An existing notebook starts with daily diary review");
            migrated.DiaryReviewFrequency = "unknown";
            Check(migrated.DiaryReviewFrequency == "normal", "Unknown review modes use the visible default");
            Check(!migrated.ModelProfile && migrated.SearchGrade == UsageGrade.Quick && migrated.ImageGrade == UsageGrade.Autonomous &&
                migrated.KnowledgeGrade == UsageGrade.Off && migrated.ReadingGrade == UsageGrade.Off && migrated.AllowPublicBrowsing,
                "A v0.25 quick preference migrates the two original choices only");
            migrated.ModelSearch = true; migrated.Save(migratedDir);
            migrated = DesktopPreferences.Load(migratedDir);
            Check(!File.ReadAllText(Path.Combine(migratedDir,"desktop.json")).Contains("QuickChatLookup") &&
                migrated.ModelSearch && !migrated.ModelProfile && migrated.ModelImages && migrated.MuteKnowledge,
                "A split preference survives migration and a save/restart");
            File.WriteAllText(Path.Combine(migratedDir, "desktop.json"),
                "{\"ModelSearch\":true,\"ModelImages\":false,\"AllowZhihuReading\":true,\"ModelReadingChoice\":false,\"ModelKnowledge\":false,\"ModelLearning\":false}");
            migrated = DesktopPreferences.Load(migratedDir);
            Check(migrated.SearchGrade == UsageGrade.Autonomous && migrated.ImageGrade == UsageGrade.Quick &&
                migrated.ReadingGrade == UsageGrade.Quick && migrated.KnowledgeGrade == UsageGrade.Quick, "v0.27 enabled, fast and local modes migrate");
            migrated.AllowZhihuReading = false; migrated.MuteKnowledge = true;
            migrated.AllowZhihuReading = true; migrated.MuteKnowledge = false; migrated.Save(migratedDir);
            Check(migrated.ReadingGrade == UsageGrade.Quick && migrated.KnowledgeGrade == UsageGrade.Quick &&
                !File.ReadAllText(Path.Combine(migratedDir, "desktop.json")).Contains("ModelLearning"),
                "Older pause/resume controls preserve their selected methods, retired memory switch drops from next save");
            var zhihu = service.Profiles.Single(p => p.BaseUrl == "https://developer.zhihu.com/v1");
            service.SaveProfile(zhihu.Id, "我的直答", zhihu.BaseUrl, zhihu.Model, "dummy-zhihu-key");
            panel = new DeskPanel(service);
            panel.Navigate("settings");
            var root = (FrameworkElement)panel.Content;
            root.Measure(new Size(700, 680)); root.Arrange(new Rect(0, 0, 700, 680)); root.UpdateLayout();
            Check(Controls<TextBox>(root).Any(t => t.Text == CompanionService.DeepSeekBaseUrl) &&
                VisibleMessage(root, "DeepSeek", "API Key", "api.deepseek.com") &&
                VisibleMessage(root, service.ChatDataDirectory), "first open is the active DeepSeek profile and shows the real data path");
            Press(root, "用量");
            CheckUsageLedger(root,dir);
            Check(Usage(root, "回看旧日记", "每周").IsChecked == true, "Weekly review is selected for new notebooks");
            Usage(root, "回看旧日记", "每两周").IsChecked = true;
            Check(DesktopPreferences.Load(dir).DiaryReviewFrequency == "fortnightly", "Two-week review survives reloading preferences");
            Usage(root, "回看旧日记", "仅手动").IsChecked = true;
            Check(DesktopPreferences.Load(dir).DiaryReviewFrequency == "manual", "Manual review persists without pausing new diary writing");
            Check(migrated.ReviewPageBudget==100 && Usage(root,"每轮巡检上限","500 页").IsChecked==true,"New notebooks use 500 pages and migrated settings retain 100");
            foreach (int size in new[]{300,500,0}) {
                Usage(root,"每轮巡检上限",size==0?"无上限":size+" 页").IsChecked=true;
                Check(DesktopPreferences.Load(dir).ReviewPageBudget==size,"Preset saved");
            }
            Usage(root,"每轮巡检上限","手动输入").IsChecked=true;
            var pages=Controls<TextBox>(root).Single(box=>AutomationProperties.GetName(box)=="自定义巡检页数");
            pages.Text="7"; Press(root,"保存页数");
            pages.Text="0"; Press(root,"保存页数");
            Check(DesktopPreferences.Load(dir).DiaryReviewLimit==-1 && DesktopPreferences.Load(dir).ReviewPageBudget==7,
                "A custom size persists. Invalid input cannot turn on an unlimited sweep.");
            Usage(root,"每轮巡检上限","100 页").IsChecked=true;
            Usage(root,"每轮巡检上限","手动输入").IsChecked=true;
            Check(DesktopPreferences.Load(dir).ReviewPageBudget==7,"Returning to custom restores its saved value");
            Check(Usage(root, "公开搜索", "她自己查").IsChecked == true && Usage(root, "她自己看知乎", "自主阅读").IsChecked == true &&
                Usage(root, "公开网页", "允许浏览").IsChecked == true,
                "Graded controls show current defaults");
            Check(VisibleMessage(root, "旧手记", "分批重读", "频率") &&
                Controls<Button>(root).Any(b=>Object.Equals(b.Content,"补查旧约定")) &&
                !Controls<RadioButton>(root).Any(r => AutomationProperties.GetName(r).StartsWith("记忆整理 · ", StringComparison.Ordinal)),
                "The usage page explains initial notebook grading independently of the diary review frequency, without a memory toggle");
            Usage(root, "公开搜索", "快速查询").IsChecked = true;
            Usage(root, "搜图与发图", "关闭").IsChecked = true;
            Usage(root, "她自己看知乎", "自主阅读").IsChecked = true;
            Check(VisibleMessage(root, "翻页", "公开访客页", "知乎接口"), "Autonomous reading explains navigation and the fallback when browser access is off");
            Usage(root, "她自己看知乎", "半自动").IsChecked = true;
            Usage(root, "看山小知识", "本机挑").IsChecked = true;
            Usage(root, "公开网页", "关闭").IsChecked = true;
            Usage(root, "对话亲密度", "暂停变化").IsChecked = true;
            Usage(root, "主动来信", "暂停").IsChecked = true;
            foreach (string source in new[]{"天气","待办清单","内圈记忆星"}) {
                Check(Usage(root,source,"自动带入").IsChecked==true,"Default source attachment: "+source);
                Usage(root,source,"不自动带入").IsChecked=true;
            }
            Check(Usage(root, "每轮约定篇幅", "轻量 · 480").IsChecked == true, "The agreement budget starts at its compatible default");
            Usage(root, "每轮约定篇幅", "均衡 · 1200").IsChecked = true;
            Check(DesktopPreferences.Load(dir).AgreementBudgetTokens == 1200, "The middle budget persists immediately");
            Usage(root, "每轮约定篇幅", "宽裕 · 2400").IsChecked = true;
            var saved = DesktopPreferences.Load(dir);
            Check(!saved.IncludeChatWeather && !saved.IncludeChatAgenda && !saved.IncludeChatMemoryStars,
                "Independent source choices saved from the usage page");
            Check(saved.SearchGrade == UsageGrade.Quick && saved.ImageGrade == UsageGrade.Off && saved.ModelProfile && !saved.AllowPublicBrowsing &&
                saved.KnowledgeGrade == UsageGrade.Quick && saved.ReadingGrade == UsageGrade.Quick && saved.ModelAgenda && !saved.ModelBond &&
                !saved.ModelInitiative && saved.MuteLetters, "Each independently selected grade and its existing behavior persist immediately");
            panel.SetReadingAllowed(false); panel.SetKnowledgeAllowed(false);
            Check(Usage(root, "她自己看知乎", "不主动看").IsChecked == true && Usage(root, "看山小知识", "不自动弹").IsChecked == true,
                "Other notebook and desktop entry points update an already open usage view");
            panel.SetReadingAllowed(true); panel.SetKnowledgeAllowed(true);
            Usage(root, "公开搜索", "关闭").IsChecked = true;
            Press(root, "接口"); Press(root, "用量");
            Check(saved.AgreementBudgetTokens == 2400 && Usage(root, "每轮约定篇幅", "宽裕 · 2400").IsChecked == true,
                "The selected budget survives rebuilding the settings page and reading it from another instance");
            Check(Usage(root, "回看旧日记", "仅手动").IsChecked == true, "Review frequency survives reopening the panel");
            Check(Usage(root, "公开搜索", "关闭").IsChecked == true && Usage(root, "她自己看知乎", "半自动").IsChecked == true &&
                Usage(root, "搜图与发图", "关闭").IsChecked == true && Usage(root, "看山小知识", "本机挑").IsChecked == true &&
                DesktopPreferences.Load(dir).SearchGrade == UsageGrade.Off, "Reopening the settings retains the three-way preferences");
            using (var locked = new FileStream(Path.Combine(dir, "desktop.json.tmp"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)) {
                Usage(root, "她自己看知乎", "自主阅读").IsChecked = true;
                Check(Usage(root, "她自己看知乎", "半自动").IsChecked == true && VisibleMessage(root, "保存失败") &&
                    panel.DesktopPrefs.ReadingGrade == UsageGrade.Quick && DesktopPreferences.Load(dir).ReadingGrade == UsageGrade.Quick,
                    "A failed choice write restores the selected control and keeps live and persisted reading preferences intact");
            }
            Press(root, "接口");
            Press(root, "试聊一句");
            Check(VisibleMessage(root, "请填写", "API Key") && service.History.Count == 0 && !service.ActiveProfile.HasKey,
                "probe does not reuse a saved key from Zhihu");

            SelectProfile(root, zhihu.Id);
            Check(VisibleMessage(root, "知乎直答", "Access Secret", "developer.zhihu.com", "已保存"), "Zhihu labels its own stored key");
            Controls<TextBox>(root).Single(t => t.Text == zhihu.Model).Text = CompanionService.DeepSeekModel;
            var zhihuKey = Controls<PasswordBox>(root).Single();
            zhihuKey.Password = "dummy-typed-for-wrong-provider";
            Press(root, "试聊一句");
            Check(VisibleMessage(root, "developer.zhihu.com", "DeepSeek", "接口配置"),
                "the screenshot's mismatched probe returns the provider-switch instruction immediately");
            Press(root, "保存并使用");
            Check(VisibleMessage(root, "developer.zhihu.com", "DeepSeek", "接口配置") &&
                service.Profiles.Single(p => p.Id == zhihu.Id).Model == zhihu.Model && service.ActiveProfile.Id == original,
                "reject mismatched save without editing the stored profile");
            Controls<TextBox>(root).Single(t => t.Text == zhihu.BaseUrl).Text = "https://gateway.example/v1";
            Check(zhihuKey.Password.Length == 0 && VisibleMessage(root, "gateway.example", "请填写新服务的密钥"),
                "manual host change clears draft credentials and never advertises an old key at the new host");

            SelectProfile(root, original);
            var thinking=Controls<ComboBox>(root).Single(c=>AutomationProperties.GetName(c)=="DeepSeek 思考强度");
            Check((string)thinking.SelectedItem=="最高","The factory DeepSeek profile starts at maximum reasoning");
            var nameDraft = Controls<TextBox>(root).Single(t => t.Text == service.ActiveProfile.Name);
            nameDraft.Text = "尚未保存的接口名字";
            Controls<PasswordBox>(root).Single().Password = "key-still-in-form";
            thinking.SelectedItem="低";
            var freshService = new CompanionService("测试", dir);
            Check(freshService.ActiveProfile.ThinkingMode == "low" && !freshService.ActiveProfile.HasKey &&
                freshService.ActiveProfile.Name == CompanionService.DeepSeekName && nameDraft.Text.Contains("尚未") &&
                Controls<PasswordBox>(root).Single().Password=="key-still-in-form", "Reasoning saves only that preference, without submitting or clearing other form drafts");
            panel.ShutdownPanel();
            panel = new DeskPanel(freshService);
            panel.Navigate("settings");
            root = (FrameworkElement)panel.Content;
            root.Measure(new Size(700,680)); root.Arrange(new Rect(0,0,700,680)); root.UpdateLayout();
            thinking=Controls<ComboBox>(root).Single(c=>AutomationProperties.GetName(c)=="DeepSeek 思考强度");
            Check((string)thinking.SelectedItem=="低","Closing and recreating the notebook restores the auto-saved selection");
            thinking.SelectedItem="最高";
            Controls<PasswordBox>(root).Single().Password = "dummy-local-test";
            Press(root, "保存并使用");
            Check(service.ActiveProfile.Id == original && service.ActiveProfile.HasKey && service.ActiveProfile.ThinkingMode=="max" &&
                VisibleMessage(root, "下一条消息", "api.deepseek.com"), "can save the default DeepSeek profile without adding one");
            Press(root, "＋ 新建");
            var preset = Controls<ComboBox>(root).Single(c => c.Items.Contains(CompanionService.DeepSeekName));
            Check(Object.Equals(preset.SelectedItem, CompanionService.DeepSeekName) &&
                Controls<TextBox>(root).Any(t => t.Text == CompanionService.DeepSeekModel), "new DeepSeek template");
            var key = Controls<PasswordBox>(root).Single();
            Check(key.Password.Length == 0, "new provider must not inherit the original secret");
            key.Password = "dummy-draft";
            preset.SelectedItem = "自定义兼容接口";
            Check(key.Password.Length == 0, "changing destination should clear the drafted secret");
            foreach (var field in Controls<TextBox>(root))
            {
                var label = (TextBlock)AutomationProperties.GetLabeledBy(field);
                if (label.Text == "配置名称") field.Text = "我的兼容服务";
                if (label.Text == "服务地址（Base URL）") field.Text = "https://gateway.example/v1";
                if (label.Text == "模型名称") field.Text = CompanionService.DeepSeekModel;
            }
            Check(VisibleMessage(root, "自定义兼容服务", "gateway.example"), "custom endpoint remains explicit and editable");
            key.Password = "dummy-new-key";
            Press(root, "保存并使用");
            var restarted = new CompanionService("changed test", dir);
            Check(restarted.ActiveProfile.Name == "我的兼容服务" && restarted.ActiveProfile.HasKey &&
                restarted.ActiveProfile.Model == CompanionService.DeepSeekModel && restarted.ActiveProfile.BaseUrl == "https://gateway.example/v1",
                "custom provider persists on restart");
            Check(restarted.Profiles.Count == 3 && restarted.Profiles.Any(p => p.Id == original && p.HasKey && p.ThinkingMode=="max") &&
                restarted.Profiles.Any(p => p.Id == zhihu.Id && p.HasKey), "credentials remain isolated per profile");
            Console.WriteLine("API template tests passed: active DeepSeek on open, mismatch on probe/save, isolated keys and custom gateway restart.");
        }
        finally
        {
            if (panel != null) panel.ShutdownPanel();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
