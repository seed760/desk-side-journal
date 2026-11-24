using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace ZhihuPet
{
    internal sealed partial class PetWindow
    {
        private readonly RotateTransform greetingTilt = new RotateTransform();
        private readonly TranslateTransform heartRise = new TranslateTransform();
        private readonly Path kanshanHeart = new Path();
        private bool requestedIdleFrames, idlePlaying;
        private ObjectAnimationUsingKeyFrames idleLoop;

        // The first paint and all tools can work from the still while WIC decodes
        // the embedded, silent frames. Only frozen WPF objects cross threads.
        private async void LoadIdleFrames()
        {
            requestedIdleFrames = true;
            var frames = await Task.Run(() => IdleMotion.Load()).ConfigureAwait(false);
            if (frames == null || Dispatcher.HasShutdownStarted) return;
            try
            {
                await Dispatcher.InvokeAsync(delegate {
                    if (cleaned) return;
                    idleLoop = frames;
                    RefreshFigureMotion();
                });
            }
            catch (TaskCanceledException) { /* The window dispatcher shut down during decoding. */ }
        }

        private void RefreshFigureMotion()
        {
            bool visible = IsVisible && !cleaned;
            bool awake = visible && !prefs.Sleeping;
            bool play = awake && idleLoop != null;
            if (play != idlePlaying)
            {
                figure.BeginAnimation(Image.SourceProperty, play ? idleLoop : null);
                idlePlaying = play;
            }
            if (!awake)
            {
                greetingTilt.BeginAnimation(RotateTransform.AngleProperty, null);
                kanshanHeart.BeginAnimation(OpacityProperty, null);
                heartRise.BeginAnimation(TranslateTransform.YProperty, null);
            }
            figure.Opacity = prefs.Sleeping ? .83 : 1;
            if (visible && prefs.Sleeping)
            {
                var breath = new DoubleAnimation(1, .978, TimeSpan.FromSeconds(2.3)) {
                    AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                stretch.BeginAnimation(ScaleTransform.ScaleYProperty, breath);
            }
            else stretch.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            if (awake && !requestedIdleFrames) LoadIdleFrames();
        }

        internal static bool HitsKanshan(Point point, Size size)
        {
            if (size.Width <= 0 || size.Height <= 0) return false;
            double x = (point.X / size.Width - .17) / .16;
            double y = (point.Y / size.Height - .76) / .235;
            return x * x + y * y < 1;
        }

        private void AddKanshanHeart()
        {
            kanshanHeart.Data = Geometry.Parse("M 8,14 C 5.5,12 1,8.7 1,5 C 1,1 5.8,0 8,3.7 C 10.2,0 15,1 15,5 C 15,8.7 10.5,12 8,14 Z");
            kanshanHeart.Fill = Paper.ColorOf("#EB94AA");
            kanshanHeart.Stroke = Paper.Cream; kanshanHeart.StrokeThickness = 1;
            kanshanHeart.Width = 17; kanshanHeart.Height = 16;
            kanshanHeart.HorizontalAlignment = HorizontalAlignment.Left;
            kanshanHeart.VerticalAlignment = VerticalAlignment.Bottom;
            kanshanHeart.Margin = new Thickness((scene.Width - figure.Width) / 2 + figure.Width * .16 - 8,
                0, 0, figure.Margin.Bottom + figure.Height * .48);
            kanshanHeart.RenderTransform = heartRise;
            kanshanHeart.IsHitTestVisible = false; kanshanHeart.Opacity = 0;
            scene.Children.Add(kanshanHeart);
        }

        internal void GreetKanshan()
        {
            if (!IsVisible || prefs.Sleeping || cleaned) return;
            var lean = new DoubleAnimation(0, -3.3, TimeSpan.FromMilliseconds(350)) {
                AutoReverse = true, FillBehavior = FillBehavior.Stop,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            greetingTilt.BeginAnimation(RotateTransform.AngleProperty, lean);
            var duration = TimeSpan.FromMilliseconds(920);
            heartRise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -12, duration) { FillBehavior = FillBehavior.Stop });
            var fade = new DoubleAnimationUsingKeyFrames { Duration = duration, FillBehavior = FillBehavior.Stop };
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, TimeSpan.Zero));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(130)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, TimeSpan.FromMilliseconds(480)));
            fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, duration));
            kanshanHeart.BeginAnimation(OpacityProperty, fade);
        }
    }
}
