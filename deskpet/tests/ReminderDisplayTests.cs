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
            CompanionService service=null;
            long online = 0;
            var title = "交读书报告，附上本周整理的摘录和明天小组讨论要用的三份材料";
            var store = new AgendaStore(dir);
            var past = DateTimeOffset.Now.Date.AddDays(-2).AddHours(1);
            try
            {
                store.AddRange(new[] { title, "核对插画", "送交终稿" }.Select((t,i) =>
                    new AgendaDraft { Title = t, Due = past.AddMinutes(i) }), past.AddDays(-1));
                Action open = delegate {
                    service = new CompanionService("test",dir);
                    panel = new DeskPanel(service);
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
                // An upgraded save can meet her through Settings while a reminder is already on screen.
                panel.Navigate("settings"); panel.Show(); panel.UpdateLayout();
                Exception meetingError=null;
                panel.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate {
                    var meeting=app.Windows.OfType<FirstMeetingWindow>().Single();
                    try {
                        foreach (var label in new[]{"稍后设置","稍后设置","先和她见面"}) {
                            meeting.UpdateLayout();
                            Find<Button>(meeting).Single(b=>Equals(b.Content,label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        }
                    } catch (Exception error) { meetingError=error; meeting.Close(); }
                }));
                Find<Button>(panel).Single(b=>Equals(b.Content,"回顾与她的初识")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                if (meetingError!=null) throw meetingError;
                Check(service.PendingFirstGreeting(false) && Receipt(pet)==first,"A first meeting from Settings waits behind the due reminder.");
                panel.Hide();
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
                Check(service.PendingFirstGreeting(false), "A greeting still waits while the character is in the tray.");
                pet.Recall(); Pump(pet);
                Check(!service.PendingFirstGreeting(false) && Find<TextBlock>(pet).Any(t=>t.IsVisible && t.Text==CompanionService.FirstGreeting),
                    "After a restart and tray recall, the deferred greeting gets the next visible bubble.");
                pet.Cleanup(); panel.ShutdownPanel(); pet.Close(); open();
                Check(!Find<TextBlock>(pet).Any(t=>t.IsVisible && t.Text==CompanionService.FirstGreeting)
                    && service.Transcript.Count(t=>t.Content==CompanionService.FirstGreeting)==1,
                    "A subsequent restart never displays or records the consumed greeting again.");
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
