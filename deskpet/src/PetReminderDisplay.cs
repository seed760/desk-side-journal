using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed partial class PetWindow
    {
        private AgendaItem activeReminder;
        private readonly Func<long> reminderClock;
        private readonly DispatcherTimer reminderTimer = new DispatcherTimer();
        private long reminderBudget, reminderStarted, lastCheckpoint;
        private bool reminderReady, reminderRunning, syncingReminder;

        // Unbiased interrupt time is monotonic and excludes Windows sleep and hibernation.
        [DllImport("kernel32.dll")] private static extern bool QueryUnbiasedInterruptTime(out long ticks);
        private static long OnlineTicks()
        {
            long ticks;
            if (!QueryUnbiasedInterruptTime(out ticks)) throw new System.ComponentModel.Win32Exception();
            return ticks;
        }

        private void InitializeReminders()
        {
            reminderTimer.Tick += delegate { SyncReminderQueue(); };
            Loaded += delegate {
                reminderReady = true;
                panel.Reminders.CheckReminders();
                SyncReminderQueue();
            };
            IsVisibleChanged += delegate { SyncReminderQueue(); };
        }

        private long RemainingReminderTicks()
        {
            return Math.Max(0L, reminderBudget - (reminderRunning ? reminderClock() - reminderStarted : 0L));
        }

        internal void SyncReminderQueue()
        {
            if (!reminderReady || cleaned || exiting || syncingReminder) return;
            syncingReminder = true;
            try
            {
                var next = panel.Reminders.NextDisplay(activeReminder);
                bool replace = activeReminder != null && !AgendaStore.SameNotice(next, activeReminder);
                long left = RemainingReminderTicks();
                if (activeReminder != null && !replace && left == 0)
                {
                    if (!panel.Reminders.RecordDisplay(activeReminder, 0, false)) { ScheduleReminder(TimeSpan.TicksPerSecond); return; }
                    next = panel.Reminders.NextDisplay(null);
                    replace = true;
                }
                if (replace)
                {
                    reminderRunning = false;
                    ClearReminderSurface();
                    activeReminder = null;
                }
                if (next == null)
                {
                    reminderTimer.Stop();
                    bool greeted=TryFirstGreeting();
                    if (replace)
                    {
                        FitOverlaysToWorkArea(CurrentWorkArea());
                        if (!greeted) NextLetterBubble();
                    }
                    return;
                }
                if (activeReminder == null)
                {
                    activeReminder = next;
                    reminderBudget = Math.Min(AgendaStore.NoticeDisplayTicks, next.NoticeDisplayTicksLeft.GetValueOrDefault(AgendaStore.NoticeDisplayTicks));
                    lastCheckpoint = left = reminderBudget;
                }
                if (systemSuspended)
                {
                    reminderBudget = left; reminderRunning = false; reminderTimer.Stop();
                    panel.Reminders.RecordDisplay(activeReminder, left, false);
                    return;
                }
                if (IsVisible)
                {
                    CloseReminderPopup();
                    if (bubble.Child == bubbleText) PaintReminder();
                }
                else if (reminderPopup == null)
                {
                    ClearReminderSurface();
                    ShowReminderPopup();
                }
                if (!reminderRunning)
                {
                    reminderStarted = reminderClock();
                    reminderRunning = true;
                }
                left = RemainingReminderTicks();
                if (lastCheckpoint - left >= TimeSpan.TicksPerSecond * 10 &&
                    panel.Reminders.RecordDisplay(activeReminder, left, false)) lastCheckpoint = left;
                ScheduleReminder(Math.Min(left, TimeSpan.TicksPerSecond * 10));
            }
            finally { syncingReminder = false; }
        }

        private void ScheduleReminder(long ticks)
        {
            reminderTimer.Stop();
            reminderTimer.Interval = TimeSpan.FromTicks(Math.Max(TimeSpan.TicksPerMillisecond, ticks));
            reminderTimer.Start();
        }

        private UIElement ReminderContent(AgendaItem item)
        {
            var row = new Grid { Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand };
            row.ColumnDefinitions.Add(Paper.Col(true));
            row.ColumnDefinitions.Add(Paper.Col());
            var label = Paper.Text(AgendaView.NoticeLabel(item) + " · " + item.Title, 14, Paper.Ink);
            DesktopBalloon.Lettering(label);
            label.TextWrapping = TextWrapping.Wrap; label.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetAutomationId(label, "CurrentReminderText");
            row.Children.Add(label);
            Action markRead = delegate {
                if (AgendaStore.SameNotice(activeReminder, item)) panel.Reminders.RecordDisplay(item, 0, true);
            };
            row.MouseLeftButtonUp += delegate(object sender, System.Windows.Input.MouseButtonEventArgs e) {
                e.Handled = true;
                markRead();
            };
            var read = Paper.Button("阅", markRead);
            read.FontSize = 12; read.MinHeight = 23; read.MinWidth = 25;
            read.Padding = new Thickness(4, 1, 4, 1); read.Margin = new Thickness(6, 0, 0, 0);
            read.VerticalAlignment = VerticalAlignment.Center; read.Foreground = Paper.Blue;
            read.Background = Paper.ColorOf("#CCF5F9FC"); read.BorderBrush = DesktopBalloon.Outline;
            read.ToolTip = "将这条提醒标为已读"; AutomationProperties.SetName(read,"阅：" + item.Title);
            AutomationProperties.SetAutomationId(read, "ReadCurrentReminder");
            Paper.Put(row, read, 0, 1);
            return row;
        }

        private void PaintReminder()
        {
            InterruptKnowledge(); bubbleTimer.Stop(); bubbleOpensHistory = false;
            bubble.Background = DesktopBalloon.Reminder;
            bubble.Child = ReminderContent(activeReminder); bubble.Cursor = System.Windows.Input.Cursors.Arrow;
            bubble.ToolTip = activeReminder.Title;
            AutomationProperties.SetName(bubble, "知乎娘提醒");
            FitOverlaysToWorkArea(CurrentWorkArea());
            bubble.Visibility = Visibility.Visible;
        }

        private void ClearReminderSurface()
        {
            CloseReminderPopup();
            if (bubble.Child == bubbleText) return;
            bubble.Child = bubbleText; bubble.Visibility = Visibility.Hidden;
            bubble.Cursor = System.Windows.Input.Cursors.Hand; bubble.Background = DesktopBalloon.Speech;
        }

        private void CloseReminderPopup()
        {
            var popup = reminderPopup;
            reminderPopup = null;
            if (popup != null) popup.Close();
        }

        private void ShowReminderPopup()
        {
            var window = new Window { Title = "知乎娘提醒", Width = 268, SizeToContent = SizeToContent.Height,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
                AllowsTransparency = true, Background = Brushes.Transparent,
                Topmost = true, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            window.Content = Paper.Card(ReminderContent(activeReminder), new Thickness(12, 8, 12, 8),
                DesktopBalloon.Reminder, DesktopBalloon.Outline, 12);
            var area = CurrentWorkArea();
            window.ContentRendered += delegate { window.Left = area.Right - window.ActualWidth - 10; window.Top = area.Bottom - window.ActualHeight - 10; };
            window.Left = area.Right - window.Width - 10; window.Top = area.Bottom - 125;
            window.Closed += delegate { if (reminderPopup == window) reminderPopup = null; };
            reminderPopup = window; window.Show();
        }

        private void StopReminders()
        {
            reminderReady = false; reminderTimer.Stop();
            if (activeReminder != null) panel.Reminders.RecordDisplay(activeReminder, RemainingReminderTicks(), false);
            reminderRunning = false; activeReminder = null;
            CloseReminderPopup();
        }
    }
}
