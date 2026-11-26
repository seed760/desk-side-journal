using System;
using System.Windows;

namespace ZhihuPet
{
    public partial class DeskPanel
    {
        private bool raisedForNavigation;

        // Transfer focus while the clicked pocket still owns it. Hiding the pocket first
        // lets Windows activate the previous application before the journal is shown.
        internal void ShowJournal(Rect area, Point origin, bool placeAtOrigin, Action navigate)
        {
            if (quitting) return;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (WindowState == WindowState.Normal && !area.IsEmpty &&
                (placeAtOrigin || !area.IntersectsWith(new Rect(Left, Top, ActualWidth, ActualHeight))))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Width = Math.Min(Width, area.Width); Height = Math.Min(Height, area.Height);
                Left = Math.Max(area.Left, Math.Min(origin.X, area.Right - Width));
                Top = Math.Max(area.Top, Math.Min(origin.Y, area.Bottom - Height));
            }
            if (!Topmost)
            {
                raisedForNavigation = true;
                Topmost = true;
                Deactivated += ReleaseJournalPlacement;
                IsVisibleChanged += ReleaseHiddenJournal;
            }
            if (!IsVisible) Show();
            Activate();
            navigate();
            // WPF can reassign activation as the source window hides on navigation.
            if (IsVisible && !IsActive) Activate();
            if (currentPage == "chat" && composer != null && IsActive) composer.Focus();
            if (!IsActive) ReleaseJournalPlacement(this, EventArgs.Empty);
        }

        private void ReleaseHiddenJournal(object sender, DependencyPropertyChangedEventArgs args)
        {
            if (!IsVisible) ReleaseJournalPlacement(this, EventArgs.Empty);
        }

        private void ReleaseJournalPlacement(object sender, EventArgs args)
        {
            if (!raisedForNavigation) return;
            raisedForNavigation = false;
            Deactivated -= ReleaseJournalPlacement;
            IsVisibleChanged -= ReleaseHiddenJournal;
            Topmost = false;
        }
    }
}
