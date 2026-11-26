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
            var duration = All<ComboBox>(panel).Single();
            duration.SelectedItem = "5 分钟";
            Build(panel, card, "BuildPocketFocus");
            var time = All<TextBlock>(card).Single(t => AutomationProperties.GetName(t) == "剩余专注时间");
            var toggle = All<Button>(card).Single();
            Check(time.Text == "05:00" && All<TextBlock>(card).Any(t => t.Text == title.Text), "Duration and task from journal");
            Click(toggle); Layout(panel);
            Check(panel.FocusSessionRunning && Object.Equals(toggle.Content, "暂停") &&
                All<Button>(panel).Any(b => Object.Equals(b.Content, "暂停")), "Start is reflected in both windows");
            Click(All<Button>(panel).Single(b => Object.Equals(b.Content, "暂停")));
            Check(!panel.FocusSessionRunning && Object.Equals(toggle.Content, "继续"), "Journal pause reaches pocket");
            var saved = new XmlDocument();
            saved.Load(Path.Combine(directory, "focus.xml"));
            Check(saved.DocumentElement.GetAttribute("state") == "paused" &&
                saved.DocumentElement.GetAttribute("title") == "读完第二章", "Pocket and journal share persisted progress");
            panel.Navigate("settings"); Layout(panel);
            var unsaved = All<TextBox>(panel).First();
            unsaved.Text = "未保存的设置草稿";
            Click(toggle);
            Check(panel.FocusSessionRunning && Object.ReferenceEquals(unsaved, All<TextBox>(panel).First()) &&
                unsaved.Text == "未保存的设置草稿", "Pocket actions keep unrelated notebook form intact");
            card.Content = null; Layout(card);
            Check(panel.FocusSessionRunning, "Closing the pocket keeps the timer running");
        }
        [STAThread]
        public static void Main()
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
                Check(panel.FocusSessionRunning && All<Button>(card).Single().Content.Equals("暂停"), "Restored timer");
                panel.ShutdownPanel();
                var expired = new XmlDocument(); expired.Load(Path.Combine(directory, "focus.xml"));
                expired.DocumentElement.SetAttribute("until", DateTime.UtcNow.AddMinutes(-1).ToString("o", CultureInfo.InvariantCulture));
                expired.Save(Path.Combine(directory, "focus.xml"));
                panel = new DeskPanel(service);
                var notices = new List<string>(); panel.CompanionNotice += notices.Add;
                Build(panel, card, "BuildPocketFocus");
                Click(All<Button>(card).Single());
                Check(notices.Count == 1 && notices[0].Contains("读完第二章") && !panel.FocusSessionRunning &&
                    All<TextBlock>(card).Any(t => t.Text == "00:00"), "Expired pocket completes once and emits shared notification");
                Console.WriteLine("Agenda/focus pocket tests passed: shared rows, drafts, retry, compact limits, timer sync, restore and notification.");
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
