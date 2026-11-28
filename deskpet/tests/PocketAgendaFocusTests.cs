using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml;

namespace ZhihuPet
{
    internal static class PocketAgendaFocusTests
    {
        private static void Check(bool pass, string message)
        {
            if (!pass) throw new Exception(message);
        }
        private static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
                foreach (var child in All<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
        }
        private static void Click(ButtonBase button)
        {
            button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        private static void Layout(Window window)
        {
            window.UpdateLayout();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            window.UpdateLayout();
        }
        private static void Build(DeskPanel panel, Window card, string method)
        {
            // A separate invisible WPF presentation source exercises Loaded/Unloaded and actual controls.
            var create = typeof(DeskPanel).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
            card.Content = create.Invoke(panel, null);
            Layout(card);
        }
        private static void Composition(TextBox input, RoutedEvent stage)
        {
            var args = new TextCompositionEventArgs(Keyboard.PrimaryDevice,
                new TextComposition(InputManager.Current, input, "")) { RoutedEvent = stage };
            input.RaiseEvent(args);
        }
        private static void Enter(TextBox input)
        {
            var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(input), 0, Key.Enter)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            input.RaiseEvent(args);
        }
        private static void Agenda(DeskPanel panel, Window card, string directory)
        {
            panel.Navigate("agenda");
            Layout(panel);
            var detailName = All<TextBox>(panel).Single(t => AutomationProperties.GetName(t) == "待办原文");
            detailName.Text = "完整手记里未提交的草稿";
            Build(panel, card, "BuildPocketAgenda");
            Check(All<TextBlock>(card).Any(t => t.Text == "还没有待办"), "Empty agenda");
            var editor = All<TextBox>(card).Single();
            var add = All<Button>(card).Single();
            var store = new AgendaStore(directory);
            Check(!add.IsEnabled, "Blank input cannot be added");
            editor.Text = "读完第二章";
            Composition(editor, TextCompositionManager.PreviewTextInputStartEvent);
            Enter(editor);
            Check(store.Read().Count == 0 && editor.Text == "读完第二章", "IME candidate confirmation never adds a task");
            Composition(editor, TextCompositionManager.PreviewTextInputEvent);
            Enter(editor);
            Layout(card);
            Layout(panel);
            Check(store.Read().Count == 0 && All<Button>(panel).Any(b => Equals(b.Content, "确认加入待办")),
                "Pocket opens review before any write");
            Click(All<Button>(panel).Single(b => Equals(b.Content, "确认加入待办")));
            Layout(card); Layout(panel);
            Check(editor.Text == "" && detailName.Text == "完整手记里未提交的草稿" &&
                store.Read().Single().Title == "读完第二章", "Shared quick add preserves the detailed draft");
            var toggle = All<CheckBox>(card).Single();
            toggle.IsChecked = true; Click(toggle); Layout(panel);
            Check(All<CheckBox>(panel).Any(c => AutomationProperties.GetName(c) == "重新打开：读完第二章" &&
                c.IsChecked == true), "Pocket completion updates full notebook");
            editor.Text = "继续写轻窗草稿";
            var detailCheck = All<CheckBox>(panel).Single(c => AutomationProperties.GetName(c) == "重新打开：读完第二章");
            detailCheck.IsChecked = false; Click(detailCheck);
            detailName.Text = "整理资料";
            Click(All<Button>(panel).Single(b => Object.Equals(b.Content, "整理成待办")));
            Layout(panel); Click(All<Button>(panel).Single(b => Equals(b.Content, "确认加入待办"))); Layout(panel);
            Layout(card);
            Check(All<CheckBox>(card).Count() == 2 && All<CheckBox>(card).All(c => c.IsChecked == false) &&
                Object.ReferenceEquals(editor, All<TextBox>(card).Single()) && editor.Text == "继续写轻窗草稿",
                "Changes from notebook update rows without rebuilding quick input");
            Click(add); Layout(panel);
            using (File.Open(Path.Combine(directory, "agenda.json.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Click(All<Button>(panel).Single(b => Equals(b.Content, "确认加入待办")));
                Check(editor.Text == "继续写轻窗草稿" && All<TextBlock>(card).Any(t => t.Text.Contains("无法读写待办")),
                    "Failed write keeps draft and explains error");
            }
            Build(panel, card, "BuildPocketFocus");
            Build(panel, card, "BuildPocketAgenda");
            Check(All<TextBox>(card).Single().Text == "继续写轻窗草稿", "Draft survives switching cards");
            Click(All<Button>(panel).Single(b => Equals(b.Content, "确认加入待办"))); Layout(card);
            Check(store.Read().Count == 3 && All<CheckBox>(card).Count() == 2 &&
                All<TextBox>(card).Single().Text.Length == 0, "Retry succeeds and row count stays bounded");
        }
        private static void Focus(DeskPanel panel, Window card, string directory)
        {
            panel.Navigate("focus"); Layout(panel);
            var title = All<TextBox>(panel).Single(t => t.MaxLength == 96);
            title.Text = "读完第二章";
            SetTime(panel, "1", "02", "03");
            Build(panel, card, "BuildPocketFocus");
            var time = All<TextBlock>(card).Single(t => AutomationProperties.GetName(t) == "剩余专注时间");
            var toggle = ActionButton(card, "开始");
            Check(time.Text == "01:02:03" && All<TextBlock>(card).Any(t => t.Text == title.Text), "Custom duration and task from journal");
            DurationField(card, "分钟").Text = "60";
            Check(!toggle.IsEnabled && !ActionButton(panel, "开始专注").IsEnabled && DurationField(panel,"分钟").Text == "60" &&
                All<TextBlock>(card).Any(t => t.Text == "分钟请填 0–59"), "Range errors reach both windows");
            Click(toggle);
            Check(!panel.FocusSessionRunning, "Invalid input cannot start a stale timer");
            DurationField(card, "小时").Text = "x";
            panel.Navigate("game"); panel.Navigate("focus"); Layout(panel);
            Check(DurationField(panel, "小时").Text == "x" && !ActionButton(panel, "开始专注").IsEnabled,
                "Non-numeric draft survives switching surfaces");
            SetTime(card, "00", "00", "00");
            Check(!toggle.IsEnabled && All<TextBlock>(panel).Any(t => t.Text == "至少填 1 秒"), "Reject all-zero time");
            DurationField(card, "秒").Text = "3";
            var notices = new List<string>(); panel.CompanionNotice += notices.Add;
            Click(toggle); Layout(panel);
            Check(panel.FocusSessionRunning && time.Text == "00:03" && !DurationField(panel,"秒").IsEnabled,
                "Three seconds start from the pocket with editing locked");
            var timeout = DateTime.UtcNow.AddSeconds(7);
            while (panel.FocusSessionRunning && DateTime.UtcNow < timeout)
            {
                Layout(card); System.Threading.Thread.Sleep(30);
            }
            Layout(panel);
            Check(notices.Count == 1 && notices[0].Contains("读完第二章") && time.Text == "00:00" &&
                DurationField(panel,"秒").IsEnabled, "Short timer finishes once and unlocks both editors");
            panel.CompanionNotice -= notices.Add;
            Click(ActionButton(card, "重置")); Layout(panel);
            Check(time.Text == "00:03" && ActionButton(card, "重置").Visibility == Visibility.Collapsed,
                "Pocket reset restores the configured seconds");
            SetTime(card, "1", "02", "03");
            Click(toggle); Layout(panel);
            Check(panel.FocusSessionRunning && Object.Equals(toggle.Content, "暂停") &&
                All<Button>(panel).Any(b => Object.Equals(b.Content, "暂停")), "Start is reflected in both windows");
            Click(All<Button>(panel).Single(b => Object.Equals(b.Content, "暂停")));
            Check(!panel.FocusSessionRunning && Object.Equals(toggle.Content, "继续"), "Journal pause reaches pocket");
            var saved = new XmlDocument();
            saved.Load(Path.Combine(directory, "focus.xml"));
            Check(saved.DocumentElement.GetAttribute("state") == "paused" &&
                saved.DocumentElement.GetAttribute("title") == "读完第二章" && saved.DocumentElement.GetAttribute("seconds") == "3723",
                "Pocket and journal share second-precision persisted progress");
            panel.Navigate("settings"); Layout(panel);
            var unsaved = All<TextBox>(panel).First();
            unsaved.Text = "未保存的设置草稿";
            Click(toggle);
            Check(panel.FocusSessionRunning && Object.ReferenceEquals(unsaved, All<TextBox>(panel).First()) &&
                unsaved.Text == "未保存的设置草稿", "Pocket actions keep unrelated notebook form intact");
            card.Content = null; Layout(card);
            Check(panel.FocusSessionRunning, "Closing the pocket keeps the timer running");
        }
        private static TextBox DurationField(Window window, string unit)
        {
            return All<TextBox>(window).Single(t => AutomationProperties.GetName(t) == "专注时长" + unit);
        }
        private static Button ActionButton(Window window, string name)
        {
            return All<Button>(window).Single(b => Object.Equals(b.Content, name));
        }
        private static void SetTime(Window window, string hours, string minutes, string seconds)
        {
            DurationField(window, "小时").Text = hours;
            DurationField(window, "分钟").Text = minutes;
            DurationField(window, "秒").Text = seconds;
        }
        [STAThread]
        public static int Main()
        {
            try { Run(); return 0; }
            catch (Exception ex)
            {
                for (var error = ex; error != null; error = error.InnerException)
                {
                    Console.Error.WriteLine(error.GetType().FullName + " 0x" + error.HResult.ToString("X"));
                    Console.Error.WriteLine(error.Message);
                    Console.Error.WriteLine(error.StackTrace);
                }
                return 1;
            }
        }

        private static void Run()
        {
            string directory = Path.Combine(Path.GetTempPath(), "ZhihuPet-pocket-tools-" + Guid.NewGuid().ToString("N"));
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            DeskPanel panel = null;
            var card = new Window { Width = 240, SizeToContent = SizeToContent.Height, Opacity = 0,
                IsHitTestVisible = false, ShowActivated = false, ShowInTaskbar = false };
            try
            {
                var service = new CompanionService("测试", directory);
                panel = new DeskPanel(service) { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
                panel.Show(); card.Show();
                Agenda(panel, card, directory);
                Focus(panel, card, directory);
                panel.ShutdownPanel();
                panel = new DeskPanel(service);
                Build(panel, card, "BuildPocketFocus");
                Check(panel.FocusSessionRunning && ActionButton(card, "暂停").IsEnabled &&
                    DurationField(card, "小时").Text == "01" && DurationField(card,"秒").Text == "03", "Restored custom timer");
                panel.ShutdownPanel();
                var expired = new XmlDocument(); expired.Load(Path.Combine(directory, "focus.xml"));
                expired.DocumentElement.SetAttribute("until", DateTime.UtcNow.AddMinutes(-1).ToString("o", CultureInfo.InvariantCulture));
                expired.Save(Path.Combine(directory, "focus.xml"));
                panel = new DeskPanel(service);
                var notices = new List<string>(); panel.CompanionNotice += notices.Add;
                Build(panel, card, "BuildPocketFocus");
                if (panel.FocusSessionRunning) Click(ActionButton(card,"暂停"));
                Check(notices.Count == 1 && notices[0].Contains("读完第二章") && !panel.FocusSessionRunning &&
                    All<TextBlock>(card).Any(t => t.Text == "00:00:00"), "Expired pocket completes once and emits shared notification");
                panel.ShutdownPanel();
                string path = Path.Combine(directory, "focus.xml");
                File.WriteAllText(path, "<focus state='paused' minutes='5' title='旧计时' left='137'/>");
                panel = new DeskPanel(service); Build(panel, card, "BuildPocketFocus");
                Check(ActionButton(card, "继续").IsEnabled && All<TextBlock>(card).Any(t => t.Text == "02:17") &&
                    DurationField(card,"分钟").Text == "05", "Old paused session preserves duration and remaining seconds");
                Click(ActionButton(card, "继续")); Click(ActionButton(card, "暂停"));
                var migrated = new XmlDocument(); migrated.Load(path);
                Check(migrated.DocumentElement.GetAttribute("seconds") == "300" && migrated.DocumentElement.GetAttribute("left") == "137" &&
                    migrated.DocumentElement.GetAttribute("title") == "旧计时", "Legacy session migrates on next save");
                Console.WriteLine("Agenda/focus pockets passed: shared tasks and drafts, custom hours/minutes/seconds, validation, pause, reset, notification and legacy restore.");
            }
            finally
            {
                card.Close();
                if (panel != null) panel.ShutdownPanel();
                app.Shutdown();
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}
