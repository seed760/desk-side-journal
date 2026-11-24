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

    [STAThread]
    public static void Main()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-templates-" + Guid.NewGuid().ToString("N"));
        DeskPanel panel = null;
        try
        {
            var service = new CompanionService("初始人设测试", dir);
            string original = service.ActiveProfile.Id;
            service.SaveProfile(original, "我的直答", service.ActiveProfile.BaseUrl, service.ActiveProfile.Model, "dummy-origin-key");
            panel = new DeskPanel(service);
            panel.Navigate("settings");
            var root = (FrameworkElement)panel.Content;
            root.Measure(new Size(700, 680)); root.Arrange(new Rect(0, 0, 700, 680)); root.UpdateLayout();
            Press(root, "＋ 新建");
            var preset = Controls<ComboBox>(root).Single(c => c.Items.Contains("DeepSeek 官方"));
            preset.SelectedItem = "DeepSeek 官方";
            var fields = Controls<TextBox>(root).ToList();
            Check(fields.Any(t => t.Text == "https://api.deepseek.com") && fields.Any(t => t.Text == "deepseek-flash"), "official template values");
            var key = Controls<PasswordBox>(root).Single();
            Check(key.Password.Length == 0, "new provider must not inherit the original secret");
            Press(root, "试聊一句");
            Check(Controls<TextBlock>(root).Any(t => t.Text.Contains("请填写当前接口的 API Key")) &&
                service.ActiveProfile.Id == original && service.History.Count == 0, "probe reports missing credential in place");
            key.Password = "dummy-local-test";
            preset.SelectedItem = "自定义兼容接口";
            Check(key.Password.Length == 0, "changing destination should clear the drafted secret");
            preset.SelectedItem = "DeepSeek 官方";
            fields.Single(t => t.Text == "deepseek-flash").Text = "my-account-model";
            key.Password = "dummy-new-key";
            Press(root, "保存并使用");
            var restarted = new CompanionService("changed test", dir);
            Check(restarted.ActiveProfile.Name == "DeepSeek" && restarted.ActiveProfile.HasKey &&
                restarted.ActiveProfile.Model == "my-account-model", "saved editable provider");
            Check(restarted.Profiles.Count == 2 && restarted.Profiles.Any(p => p.Id == original && p.HasKey), "existing provider survives");
            Console.WriteLine("API template tests passed: editable DeepSeek template, key isolation, custom settings and restart.");
        }
        finally
        {
            if (panel != null) panel.ShutdownPanel();
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }
}
