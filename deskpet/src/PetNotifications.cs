using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed partial class PetWindow
    {
        private bool unreadLetter, unreadReminder, lastWasLetter, redPhase;
        private readonly DispatcherTimer unreadClock = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(850) };
        private Window notificationEntry;
        private ReadingShare bubbleLetter;
        private string[] letterParts;
        private int nextPart;
        private static readonly ImageSource RedDot = DrawUnreadDot();

        private static ImageSource DrawUnreadDot()
        {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open())
            {
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0,0,16,16));
                dc.DrawEllipse(Paper.ColorOf("#E33E44"), new Pen(Brushes.White,1.3), new Point(8,8),6.5,6.5);
            }
            var icon = new DrawingImage(drawing); icon.Freeze(); return icon;
        }

        private void ShowLetterNotification(ReadingShare share)
        {
            var parts = CompanionService.LetterSegments(share.Text);
            // A due-date reminder can arrive while a letter is being shown. Keep the
            // reminder's own viewing time and then display the letter on the desktop.
            if (!(bubble.IsVisible && bubbleOpensAgenda))
            {
                PaintLetterBubble(parts[0], parts.Length > 1);
                nextPart = 1;
            }
            else nextPart = 0;
            bubbleLetter = share; letterParts = parts;
            SetUnread(true);
        }

        private void PaintLetterBubble(string text, bool more)
        {
            ShowBubble(text, more ? 4 : 16, true);
            bubbleOpensHistory = true;
            bubble.ToolTip = "点开聊天，回她一句";
            AutomationProperties.SetName(bubble, "知乎娘来信，点开聊天");
        }

        private void NextLetterBubble()
        {
            var share = bubbleLetter; var parts = letterParts; int index = nextPart;
            StopLetterBubbles();
            if (parts == null || index >= parts.Length || prefs.MuteLetters || awakeSession == null || !panel.Reader.IsCurrent(share)) return;
            PaintLetterBubble(parts[index], index + 1 < parts.Length);
            bubbleLetter = share; letterParts = parts; nextPart = index + 1;
        }

        private void StopLetterBubbles() { letterParts = null; bubbleLetter = null; nextPart = 0; }

        private void SetUnread(bool letter)
        {
            if (letter) unreadLetter = !panel.ViewingLetters;
            else unreadReminder = !panel.ViewingReminders;
            lastWasLetter = letter;
            if (!unreadLetter && !unreadReminder) { StopUnreadAttention(); return; }
            if (!unreadClock.IsEnabled)
            {
                unreadClock.Tick += BlinkUnread;
                unreadClock.Start();
            }
            redPhase = true; UpdateAttention();
        }

        private void ClearViewedNotifications()
        {
            if (unreadLetter && panel.ViewingLetters) { unreadLetter = false; StopLetterBubbles(); }
            if (unreadReminder && panel.ViewingReminders) {
                unreadReminder = false;
                if (reminderPopup != null) reminderPopup.Close();
            }
            if (!unreadLetter && !unreadReminder && unreadClock.IsEnabled) StopUnreadAttention();
        }

        private void BlinkUnread(object sender, EventArgs e)
        {
            redPhase = !redPhase; UpdateAttention();
        }

        private void SyncTaskbarAttention(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (unreadClock.IsEnabled) UpdateAttention();
        }

        private void UpdateAttention()
        {
            tray.SetUnreadPhase(redPhase);
            // Explorer only draws an overlay for an actual taskbar window. Use the journal if visible,
            // its existing recovery entry if stowed, or a minimized non-activating notification entry.
            Window target;
            if (panel.IsVisible && panel.ShowInTaskbar) target = panel;
            else if (trayRecovery != null && trayRecovery.IsVisible) target = trayRecovery;
            else target = GetNotificationEntry();
            if (target != notificationEntry) CloseNotificationEntry();
            SetOverlay(panel, target == panel && redPhase);
            SetOverlay(trayRecovery, target == trayRecovery && redPhase);
            if (target != null)
            {
                if (target == notificationEntry) target.Title = lastWasLetter && unreadLetter || !unreadReminder ? "知乎娘来信" : "知乎娘提醒";
                SetOverlay(target, redPhase);
            }
        }

        private static void SetOverlay(Window target, bool highlighted)
        {
            if (target == null) return;
            if (target.TaskbarItemInfo == null)
            {
                if (!highlighted) return;
                target.TaskbarItemInfo = new TaskbarItemInfo();
            }
            target.TaskbarItemInfo.Overlay = highlighted ? RedDot : null;
        }

        private Window GetNotificationEntry()
        {
            if (notificationEntry != null) return notificationEntry;
            var entry = new Window { Title = lastWasLetter ? "知乎娘来信" : "知乎娘提醒", Icon = Icon,
                Width = 230, Height = 90, ShowInTaskbar = true, ShowActivated = false, WindowState = WindowState.Minimized,
                ResizeMode = ResizeMode.CanMinimize, WindowStartupLocation = WindowStartupLocation.CenterScreen };
            entry.Content = Paper.Button("查看消息", OpenNotificationOrRecall);
            entry.StateChanged += delegate {
                if (notificationEntry == entry && entry.WindowState != WindowState.Minimized)
                    Dispatcher.BeginInvoke(new Action(delegate { if (notificationEntry == entry) OpenNotificationOrRecall(); }));
            };
            entry.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                if (notificationEntry == entry && !cleaned && !exiting) {
                    e.Cancel = true;
                    Dispatcher.BeginInvoke(new Action(delegate { if (notificationEntry == entry) OpenNotificationOrRecall(); }));
                }
            };
            notificationEntry = entry;
            try { entry.Show(); }
            catch (System.ComponentModel.Win32Exception) { notificationEntry = null; }
            catch (InvalidOperationException) { notificationEntry = null; }
            return notificationEntry;
        }

        private void CloseNotificationEntry()
        {
            var old = notificationEntry; notificationEntry = null;
            if (old != null) old.Close();
        }

        private void OpenNotificationOrRecall()
        {
            if (cleaned || exiting) return;
            if (unreadLetter && (lastWasLetter || !unreadReminder)) OpenPage("history");
            else if (unreadReminder) OpenPage("notices");
            else Recall();
        }

        private void StopUnreadAttention()
        {
            unreadClock.Stop(); unreadClock.Tick -= BlinkUnread;
            unreadLetter = unreadReminder = redPhase = false;
            if (tray != null) tray.SetUnreadPhase(false);
            SetOverlay(panel, false); SetOverlay(trayRecovery, false);
            CloseNotificationEntry();
        }
    }
}
