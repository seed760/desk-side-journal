using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed class AchievementNotices : IDisposable
    {
        private readonly CompanionService service;
        private readonly Func<Rect> screen;
        private readonly Dispatcher dispatcher;
        private readonly DispatcherTimer timer;
        private Window toast;
        private bool disposed;

        internal AchievementNotices(CompanionService service,Dispatcher dispatcher,Func<Rect> screen)
        {
            this.service=service; this.dispatcher=dispatcher; this.screen=screen;
            timer=new DispatcherTimer(DispatcherPriority.Normal,dispatcher);
            timer.Tick+=Advance;
            service.AchievementsChanged+=Wake;
            Wake();
        }

        private void Wake()
        {
            if (!dispatcher.HasShutdownStarted)
                dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(ShowNext));
        }

        private void ShowNext()
        {
            if (disposed || toast!=null || timer.IsEnabled) return;
            Achievement item;
            try { item=service.TakeAchievementNotice(); }
            catch (Exception ex) {
                if (!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                // Leave the award pending if the store is busy. Do not rely on another unlock to wake us.
                timer.Interval=TimeSpan.FromSeconds(4); timer.Start(); return;
            }
            if (item==null) return;
            var work=screen();
            double width=Math.Min(326,work.Width);
            var row=new DockPanel();
            var medallion=AchievementArt.Badge(item,true,48);
            medallion.Margin=new Thickness(0,0,13,0); DockPanel.SetDock(medallion,Dock.Left); row.Children.Add(medallion);
            var text=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            text.Children.Add(Paper.Text("成就解锁",12,Paper.ColorOf(item.Color),true));
            text.Children.Add(Paper.Text(item.Name,20,Paper.Ink,true));
            row.Children.Add(text);
            var card=Paper.Card(row,new Thickness(18,9,15,9),Paper.ColorOf("#FFFDF6"),Paper.ColorOf(item.Color),14);
            AutomationProperties.SetName(card,"成就解锁 · "+item.Name);
            toast=new Window {Title="成就解锁 · "+item.Name,Content=card,Width=width,SizeToContent=SizeToContent.Height,
                WindowStyle=WindowStyle.None,AllowsTransparency=true,Background=Brushes.Transparent,ShowInTaskbar=false,
                Topmost=true,ResizeMode=ResizeMode.NoResize,ShowActivated=false,Focusable=false,IsHitTestVisible=false,
                WindowStartupLocation=WindowStartupLocation.Manual,Left=work.Left+(work.Width-width)/2,Top=work.Top+12};
            toast.SourceInitialized+=MakeClickThrough;
            toast.Show();
            if (SystemParameters.ClientAreaAnimation) {
                var fade=new DoubleAnimationUsingKeyFrames();
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(0,TimeSpan.Zero));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(1,TimeSpan.FromMilliseconds(180)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(1,TimeSpan.FromMilliseconds(3460)));
                fade.KeyFrames.Add(new LinearDoubleKeyFrame(0,TimeSpan.FromMilliseconds(3730)));
                card.BeginAnimation(UIElement.OpacityProperty,fade);
            }
            JournalFeedback.Play("achievement");
            timer.Interval=TimeSpan.FromMilliseconds(3750);
            timer.Start();
        }

        private void Advance(object sender,EventArgs e)
        {
            timer.Stop();
            if (toast!=null) { toast.Close(); toast=null; }
            ShowNext();
        }

        private static void MakeClickThrough(object sender,EventArgs args)
        {
            var handle=new WindowInteropHelper((Window)sender).Handle;
            const int exStyle=-20, noActivate=0x08000000, transparent=0x20, toolWindow=0x80;
            SetWindowLong(handle,exStyle,GetWindowLong(handle,exStyle)|noActivate|transparent|toolWindow);
        }

        [DllImport("user32.dll",EntryPoint="GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr handle,int index);
        [DllImport("user32.dll",EntryPoint="SetWindowLongW")]
        private static extern int SetWindowLong(IntPtr handle,int index,int value);

        public void Dispose()
        {
            disposed=true;
            service.AchievementsChanged-=Wake;
            timer.Stop(); timer.Tick-=Advance;
            if (toast!=null) {toast.Close(); toast=null;}
        }
    }

    public partial class DeskPanel
    {
        internal AchievementNotices StartAchievementNotices(Func<Rect> screen)
        {
            service.ImportExistingMilestones();
            return new AchievementNotices(service,Dispatcher,screen);
        }
    }
}
