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

    [STAThread]
    public static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-templates-" + Guid.NewGuid().ToString("N"));
        DeskPanel panel = null;
        try
        {
            var service = new CompanionService("初始人设测试", dir);
            string original = service.ActiveProfile.Id;
            var zhihu = service.Profiles.Single(p => p.BaseUrl == "https://developer.zhihu.com/v1");
            service.SaveProfile(zhihu.Id, "我的直答", zhihu.BaseUrl, zhihu.Model, "dummy-zhihu-key");
            panel = new DeskPanel(service);
            panel.Navigate("settings");
            var root = (FrameworkElement)panel.Content;
            root.Measure(new Size(700, 680)); root.Arrange(new Rect(0, 0, 700, 680)); root.UpdateLayout();
            Check(Controls<TextBox>(root).Any(t => t.Text == CompanionService.DeepSeekBaseUrl) &&
                VisibleMessage(root, "DeepSeek", "API Key", "api.deepseek.com") &&
                VisibleMessage(root, service.ChatDataDirectory), "first open is the active DeepSeek profile and shows the real data path");
            var lookupMode = Controls<ComboBox>(root).Single(c => AutomationProperties.GetName(c) == "聊天里的搜索与知乎主页");
            Check(lookupMode.SelectedIndex == 0 && !DesktopPreferences.Load(dir).QuickChatLookup, "Default to model-selected tools");
            lookupMode.SelectedIndex = 1;
            Check(DesktopPreferences.Load(dir).QuickChatLookup && VisibleMessage(root, "在知乎搜柯南"), "Changing the lookup mode persists immediately");
            lookupMode.SelectedIndex = 0;
            Check(!DesktopPreferences.Load(dir).QuickChatLookup && VisibleMessage(root, "选择工具"), "Can return to autonomous lookup");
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
            Check((string)thinking.SelectedItem=="高（默认）","Existing and new official profiles default to high reasoning");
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
