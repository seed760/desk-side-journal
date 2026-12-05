using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed class ContextInkRing : Grid
    {
        private static readonly Pen Track = new Pen(Paper.ColorOf("#C5DBE9"), 1.8);
        private static readonly Pen Ink = new Pen(Paper.ColorOf("#3887BF"), 2.3) {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round
        };
        private readonly TextBlock label;
        private double fraction;

        internal ContextInkRing(bool compact)
        {
            Width = Height = compact ? 29 : 35;
            Margin = new Thickness(2, 0, compact ? 3 : 7, 0);
            Background = Brushes.Transparent;
            VerticalAlignment = VerticalAlignment.Center;
            label = new TextBlock {
                Text = "…", FontFamily = new FontFamily("Segoe UI"), FontSize = compact ? 8.5 : 10,
                FontWeight = FontWeights.SemiBold, Foreground = Paper.ColorOf("#295C83"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            Children.Add(new Viewbox { StretchDirection=StretchDirection.DownOnly, Margin=new Thickness(2.5,0,2.5,0), Child=label });
            AutomationProperties.SetName(this, "上下文用量");
        }

        internal void ShowUsage(ContextUsageSnapshot usage)
        {
            int used=usage.UsedTokens, capacity=usage.CapacityTokens;
            fraction = Math.Max(0, Math.Min(1, used / (double)capacity));
            double percent = 100.0 * used / capacity;
            string amount = percent > 100 ? ">100%" : percent > 0 && percent < .1 ? "<0.1%" :
                percent.ToString(percent < 10 ? "0.#" : "0", CultureInfo.InvariantCulture) + "%";
            label.Text = (usage.IsEstimated ? "≈" : "") + amount;
            string source = usage.IsEstimated ? (usage.IsSending ? "当前请求预计输入" : "下一次发送预计输入")
                : (usage.IsSending ? "当前回合最近一次接口实测" : "上次聊天最后一次接口实测");
            string hint=String.Format(CultureInfo.InvariantCulture,"{0} {1:N0} / {2:N0} token{3}",source,used,capacity,
                usage.CapacityIsEstimated ? "（容量按兼容接口默认值估算）" : "");
            if (usage.IsEstimated && usage.LastReplyTokens>0)
                hint+=String.Format(CultureInfo.InvariantCulture,"\n上次聊天最后一次接口实测 {0:N0} token。",usage.LastReplyTokens);
            hint+="\n"+(usage.CoveredRounds==0 ? "当前会话没有压缩摘要。" : "当前摘要已覆盖前 "+usage.CoveredRounds+" 轮聊天。")+
                "预计输入超过窗口的 85% 时会自动整理。点击圆环可预览手动压缩。";
            ToolTip=hint;
            AutomationProperties.SetHelpText(this, (string)ToolTip);
            InvalidateVisual();
        }

        internal void ShowUnavailable()
        {
            fraction = 0; label.Text = "—";
            ToolTip = "暂时读不到上下文用量";
            AutomationProperties.SetHelpText(this, (string)ToolTip);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            Point center = new Point(ActualWidth / 2, ActualHeight / 2);
            double radius = Math.Min(center.X, center.Y) - 1.7;
            if (radius <= 0) return;
            dc.DrawEllipse(null, Track, center, radius, radius);
            if (fraction <= 0) return;
            if (fraction >= 1) { dc.DrawEllipse(null, Ink, center, radius, radius); return; }
            double angle = 2 * Math.PI * fraction;
            var arc = new StreamGeometry();
            using (var path = arc.Open()) {
                path.BeginFigure(new Point(center.X, center.Y - radius), false, false);
                path.ArcTo(new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle)),
                    new Size(radius, radius), 0, fraction > .5, SweepDirection.Clockwise, true, false);
            }
            dc.DrawGeometry(null, Ink, arc);
        }
    }

    internal sealed class ContextQuill : FrameworkElement
    {
        private static readonly Pen Outline = new Pen(Paper.ColorOf("#447492"), 1.25) { LineJoin = PenLineJoin.Round };
        private static readonly Pen Barbs = new Pen(Paper.ColorOf("#79A1B8"), .9) { EndLineCap = PenLineCap.Round };
        private static readonly Pen Glint = new Pen(Brushes.White, 1.1);
        private static readonly Brush Plume = Paper.ColorOf("#E6F3F9"), Vane = Paper.ColorOf("#BBDDEB"), Glass = Paper.ColorOf("#35DAEFF6"),
            Liquid = Paper.ColorOf("#8CCDE9"), Gold = Paper.ColorOf("#EDCC8D");
        private static readonly Geometry Feather = Geometry.Parse("M13.7,15.2 Q8.4,14.9 7.7,10.9 L9.7,11.5 L7.9,9.4 Q7.9,7.9 8.8,6.7 L11,7.8 L9.7,5.3 Q13.6,1 19.7,.4 Q20.4,4.7 19.1,7.1 L16.8,8.4 L18.6,8.2 Q17.7,13.3 13.7,15.2Z");
        private static readonly Geometry ShadowVane = Geometry.Parse("M13.7,15.1 Q13.6,8 19.3,1.1 Q20,5.2 18.7,6.8 L16.2,8.6 L18.2,8.6 Q17.3,13.3 13.7,15.1Z");
        private static readonly Geometry Veins = Geometry.Parse("M13.6,15.4 Q13.6,8.2 18.9,1.8 M13.6,12.8 L10.3,9.4 M14.7,8.7 L12.1,5.6 M14.3,10.8 L17,8.4");
        private static readonly Geometry Barrel = new RectangleGeometry(new Rect(10.5, 14.3, 6.2, 14), 2.2, 2.2);
        private static readonly Geometry Nib = Geometry.Parse("M11,28 L16.2,28 L15.5,31.1 L13.1,35.8 L11.4,31.1Z");
        private static readonly RotateTransform Slant = new RotateTransform(25, 13.4, 18);
        internal double InkRemaining { get; private set; }

        internal ContextQuill(bool compact)
        {
            Width = compact ? 19 : 27; Height = compact ? 22 : 33;
            Margin = new Thickness(3, 0, 2, 0);
            VerticalAlignment = VerticalAlignment.Center;
            IsHitTestVisible = false;
        }

        internal void SetInk(double remaining)
        {
            InkRemaining = Math.Max(0, Math.Min(1, remaining));
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            dc.PushTransform(new ScaleTransform(ActualWidth / 27, ActualHeight / 37));
            dc.PushTransform(Slant);
            dc.DrawGeometry(Plume, Outline, Feather);
            dc.DrawGeometry(Vane, null, ShadowVane);
            dc.DrawGeometry(null, Barbs, Veins);
            dc.DrawGeometry(Glass, null, Barrel);
            dc.PushClip(Barrel);
            // Keep the surface level even though the glass tube leans to the right.
            dc.PushTransform((Transform)Slant.Inverse);
            Rect bounds = Slant.TransformBounds(Barrel.Bounds);
            double level = bounds.Bottom - bounds.Height * InkRemaining;
            if (InkRemaining > 0) {
                dc.DrawRectangle(Liquid, null, new Rect(bounds.Left, level, bounds.Width, bounds.Bottom - level));
                if (InkRemaining < 1) dc.DrawLine(Barbs, new Point(bounds.Left, level), new Point(bounds.Right, level));
            }
            dc.Pop(); dc.Pop();
            dc.DrawLine(Glint, new Point(12, 16), new Point(12, 23));
            dc.DrawGeometry(null, Outline, Barrel);
            dc.DrawGeometry(Gold, Outline, Nib);
            dc.DrawLine(Barbs, new Point(13.6, 30.2), new Point(13.1, 34.5));
            dc.Pop(); dc.Pop();
        }
    }

    public partial class DeskPanel
    {
        private ContextInkRing contextRing;
        private Button contextButton;
        private ContextCompactionWindow compactionWindow;
        private ContextQuill contextQuill;
        private DispatcherTimer contextTimer;
        private int contextRevision;
        private bool readingContext;

        private UIElement AddContextQuill(Grid writing, bool compact)
        {
            contextRing = new ContextInkRing(compact);
            contextButton = Paper.Button("", OpenContextCompaction);
            contextButton.Content = contextRing;
            contextButton.Template = Paper.ButtonSkin(16);
            contextButton.Background = Brushes.Transparent;
            contextButton.BorderThickness = contextButton.Padding = new Thickness(0);
            contextButton.MinHeight = 0;
            AutomationProperties.SetName(contextButton, "预览上下文压缩");
            contextButton.SetBinding(ToolTipProperty, new System.Windows.Data.Binding("ToolTip") { Source = contextRing });
            contextQuill = new ContextQuill(compact);
            var line = new Grid();
            line.ColumnDefinitions.Add(Paper.Col(true)); line.ColumnDefinitions.Add(Paper.Col());
            Paper.Put(line, writing); Paper.Put(line, contextQuill, 0, 1);
            composer.TextChanged += delegate { ScheduleContextRead(); };
            ScheduleContextRead();
            return line;
        }

        private void OpenContextCompaction()
        {
            if (compactionWindow != null) { compactionWindow.Activate(); return; }
            var owner = Window.GetWindow(contextButton);
            var window = new ContextCompactionWindow(service, composer.Tag as string) { Owner = owner };
            compactionWindow = window;
            window.Closed += delegate { compactionWindow = null; };
            window.Show();
        }

        private void ResetContextMeter()
        {
            ++contextRevision;
            if (contextTimer != null) contextTimer.Stop();
            if (compactionWindow != null) compactionWindow.Close();
            contextRing = null; contextButton = null; contextQuill = null;
        }

        private void OnContextUsageChanged()
        {
            if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(ScheduleContextRead));
        }

        private void ScheduleContextRead()
        {
            if (quitting || contextRing == null) return;
            ++contextRevision;
            if (contextTimer == null) {
                contextTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(120) };
                contextTimer.Tick += ReadContextMeter;
            }
            contextTimer.Stop(); contextTimer.Start();
        }

        private async void ReadContextMeter(object sender, EventArgs args)
        {
            contextTimer.Stop();
            if (readingContext || quitting || composer == null || contextRing == null) return;
            readingContext = true;
            int revision = contextRevision;
            string draft = composer.Text;
            bool hasImage=DraftImage()!=null;
            ChatDraft attached;
            string id=composer.Tag as string;
            string excerpt=id!=null && postDrafts.TryGetValue(id,out attached) && attached.Post!=null
                ? attached.Post.Title+" "+attached.Post.Summary : null;
            try {
                var usage = await Task.Run(() => service.PreviewContextUsage(draft,hasImage,excerpt));
                if (revision != contextRevision) return;
                if (usage == null || usage.CapacityTokens <= 0) { contextRing.ShowUnavailable(); return; }
                contextRing.ShowUsage(usage);
                contextQuill.SetInk(1 - usage.UsedTokens / (double)usage.CapacityTokens);
            }
            catch (IOException) { if (revision == contextRevision) contextRing.ShowUnavailable(); }
            catch (UnauthorizedAccessException) { if (revision == contextRevision) contextRing.ShowUnavailable(); }
            finally {
                readingContext = false;
                if (revision != contextRevision && !quitting && contextRing != null && !contextTimer.IsEnabled) contextTimer.Start();
            }
        }
    }
}
