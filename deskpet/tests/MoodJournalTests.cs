using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using ZhihuPet;

internal static class MoodJournalTests
{
    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++) {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T) yield return (T)child;
            foreach (var item in Find<T>(child)) yield return item;
        }
    }

    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

    [STAThread]
    public static void Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        string path = Path.Combine(Path.GetTempPath(), "ZhihuPet-mood-card-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        try {
            var service = new CompanionService("说话安静，喜欢了解事情的来由。", path);
            string id = service.ActivePersona.Id;
            string store = Path.Combine(path, "companion.json");
            var state = CompanionService.ReadState(store);
            // A real pre-0.18 store contains one attributed feeling and no numeric ledger.
            const string quote = "我给那盏陶灯烧出了第一抹天青色";
            state.Character(id).Feeling = new CharacterFeeling { AtUtc = DateTime.UtcNow.AddMinutes(-3),
                First = "好奇", Second = "开心", Quote = quote, TurnId = "synthetic-turn" };
            File.WriteAllText(store, new JavaScriptSerializer().Serialize(state), new UTF8Encoding(false));
            var journal = new DeskPanel(service);
            try {
                journal.OpenSettingsPart("memory"); journal.Show(); journal.UpdateLayout();
                var card = Find<MoodJournalCard>(journal).Single();
                var labels = Find<TextBlock>(card).Select(AutomationProperties.GetName).ToArray();
                var snapshot = service.AffectFor(id, DateTime.UtcNow);
                Check(labels.Contains("好奇 " + snapshot.Curiosity + " / 100") && snapshot.Curiosity > 45 &&
                    labels.Count(v => v.EndsWith(" / 100")) == 5, "All five visible levels match the current character.");
                Check(Find<TextBlock>(card).Any(b => b.Text.Contains(quote)), "The journal shows the original evidence.");
                var clear = Find<Button>(card).Single(b => Equals(b.Content, "把这页暂时放下"));
                Check(clear.IsVisible, "A prior verified feeling can be cleared.");
                clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); journal.UpdateLayout();
                card = Find<MoodJournalCard>(journal).Single();
                Check(!service.AffectFor(id, DateTime.UtcNow).CanClear &&
                    Find<TextBlock>(card).All(b => !b.Text.Contains(quote)), "Clear removes the source and its effect.");
                var toggle = Find<CheckBox>(card).Single();
                toggle.IsChecked = false; toggle.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent)); journal.UpdateLayout();
                card = Find<MoodJournalCard>(journal).Single();
                Check(!service.AffectFor(id, DateTime.UtcNow).Enabled &&
                    Find<TextBlock>(card).All(b => !AutomationProperties.GetName(b).EndsWith(" / 100")), "Pause hides the numeric gauges.");
                journal.OpenSettingsPart("persona"); journal.UpdateLayout();
                var editor = Find<TextBox>(journal).Single(b => b.MaxLength == 16000);
                Check(Find<Button>(journal).Any(b => Equals(b.Content, "从文件读入草稿")), "The persona editor has a file entry point.");
                string file = Path.Combine(path, "new-card.md");
                string original = service.ActivePersona.Prompt;
                const string rewritten = "我是收藏蓝色玻璃的小工匠。\n高兴时先说我最喜欢哪里。";
                File.WriteAllText(file, rewritten, new UTF8Encoding(false));
                DeskPanel.LoadPersonaDraft(editor, file);
                Check(editor.Text.Replace("\r\n", "\n") == rewritten && service.ActivePersona.Prompt == original, "Reading a card prepares an unsaved draft.");
                File.WriteAllText(file, new string('字', 16001));
                try { DeskPanel.LoadPersonaDraft(editor, file); throw new Exception("Overlong card accepted."); }
                catch (InvalidDataException) { }
                Check(editor.Text.Replace("\r\n", "\n") == rewritten, "An invalid card preserves the draft.");
                Find<Button>(journal).Single(b => Equals(b.Content, "保存并使用")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(service.ActivePersona.Id == id && service.ActivePersona.Prompt.Replace("\r\n", "\n") == rewritten,
                    "Save updates the same persona and keeps its settings.");
            } finally { journal.ShutdownPanel(); }
            Console.WriteLine("Mood journal passed: five accessible values, legacy evidence, reset, pause and persona card drafts.");
        } finally { app.Shutdown(); Directory.Delete(path, true); }
    }
}
