using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class ReminderDisplayTests
    {
        private static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }

        private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root is T) yield return (T)root;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); ++i)
                foreach (var item in Find<T>(VisualTreeHelper.GetChild(root, i))) yield return item;
        }
        private static void Pump(PetWindow pet)
        {
            pet.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate {}));
            pet.UpdateLayout();
        }
        private static Button Receipt(DependencyObject root)
        { return Find<Button>(root).SingleOrDefault(b => AutomationProperties.GetAutomationId(b) == "ReadCurrentReminder"); }

        private static void Snapshot(PetWindow pet)
        {
            string path = Environment.GetEnvironmentVariable("ZHIHUDESKPET_REMINDER_PREVIEW");
            if (String.IsNullOrEmpty(path)) return;
            var scene = (FrameworkElement)pet.Content;
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(scene.ActualWidth), (int)Math.Ceiling(scene.ActualHeight),96,96,PixelFormats.Pbgra32);
            bmp.Render(scene); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            using (var file = File.Create(path)) png.Save(file);
        }

        [STAThread] public static int Main()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string dir = Path.Combine(Path.GetTempPath(), "ZhihuPet-reminder-display-" + Guid.NewGuid().ToString("N"));
            DeskPanel panel = null; PetWindow pet = null;
            long online = 0;
            var title = "交读书报告，附上本周整理的摘录和明天小组讨论要用的三份材料";
            var store = new AgendaStore(dir);
            var past = DateTimeOffset.Now.Date.AddDays(-2).AddHours(1);
            try
            {
                store.AddRange(new[] { title, "核对插画", "送交终稿" }.Select((t,i) =>
                    new AgendaDraft { Title = t, Due = past.AddMinutes(i) }), past.AddDays(-1));
                Action open = delegate {
                    panel = new DeskPanel(new CompanionService("test",dir));
                    pet = new PetWindow(panel, dir, delegate { return true; }, delegate { return true; }, () => online)
                        { Opacity = 0, ShowActivated = false };
                    pet.Show(); Pump(pet);
                };
                open();
                var first = Receipt(pet);
                Check(first != null && first.ActualWidth >= 23 && AutomationProperties.GetName(first) == "阅：" + title,
                    "Overnight deadlines open in order, including those older than the retention period.");
                var copy = Find<TextBlock>(pet).Single(t => AutomationProperties.GetAutomationId(t) == "CurrentReminderText");
                Check(copy.Text.EndsWith(title) && copy.ActualHeight >= 32 && copy.TextWrapping == TextWrapping.Wrap,
                    "The long original title wraps beside its own readable receipt.");
                Snapshot(pet);
                copy.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                    Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.Input.Mouse.MouseUpEvent });
                Check(AutomationProperties.GetName(Receipt(pet)) == "阅：核对插画" && store.Read().Count(i => i.NoticeViewed) == 1,
                    "One click acknowledges exactly one item and immediately presents the next.");
                first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(AutomationProperties.GetName(Receipt(pet)) == "阅：核对插画", "A queued click from the previous card cannot read the next.");
                online += TimeSpan.FromSeconds(13).Ticks;
                pet.Hide(); Pump(pet);
                var popup = app.Windows.OfType<Window>().Single(w => w.IsVisible && w.Title == "知乎娘提醒");
                Check(!popup.ShowActivated && AutomationProperties.GetName(Receipt(popup)) == "阅：核对插画", "Stowing transfers the same receipt to a non-activating popup.");
                pet.Cleanup(); panel.ShutdownPanel(); pet.Close();
                var saved = store.Read().Single(i => i.Title == "核对插画");
                Check(saved.NoticeDisplayTicksLeft == TimeSpan.FromSeconds(107).Ticks && !saved.NoticeViewed, "Exit checkpoints only online display time.");
                online = TimeSpan.FromDays(3).Ticks;
                open();
                Check(AutomationProperties.GetName(Receipt(pet)) == "阅：核对插画", "Offline days cannot consume remaining time.");
                online += TimeSpan.FromSeconds(106.999).Ticks;
                pet.SyncReminderQueue();
                Check(AutomationProperties.GetName(Receipt(pet)) == "阅：核对插画","Reminder visible through its last online millisecond.");
                online += TimeSpan.TicksPerMillisecond;
                pet.SyncReminderQueue();
                Check(AutomationProperties.GetName(Receipt(pet)) == "阅：送交终稿" &&
                    !store.Read().Single(i => i.Title == "核对插画").NoticeViewed, "Timeout advances the queue without marking read.");
                online += TimeSpan.FromSeconds(119).Ticks; pet.SyncReminderQueue();
                Check(AutomationProperties.GetName(Receipt(pet)) == "阅：送交终稿","A waiting item's two minutes start only when displayed.");
                pet.Hide(); Pump(pet);
                popup = app.Windows.OfType<Window>().Single(w => w.IsVisible && w.Title == "知乎娘提醒");
                var trayCopy = Find<TextBlock>(popup).Single(t => AutomationProperties.GetAutomationId(t) == "CurrentReminderText");
                trayCopy.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice,
                    Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.Input.Mouse.MouseUpEvent });
                Check(!popup.IsVisible && store.Read().Single(i => i.Title == "送交终稿").NoticeViewed, "The tray popup body acknowledges its task as well.");
                Check(Receipt(pet) == null, "After the last receipt, the reminder surface closes.");
                Console.WriteLine("Reminder display passed: catch-up past retention, individual receipt, 120 online seconds, tray, restart, and queue order.");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                if (pet != null) { pet.Cleanup(); pet.Hide(); }
                if (panel != null) panel.ShutdownPanel();
                app.Shutdown();
                if (Directory.Exists(dir)) Directory.Delete(dir,true);
            }
        }
    }
}
