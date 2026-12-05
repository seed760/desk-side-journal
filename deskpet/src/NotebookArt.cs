using System;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ZhihuPet
{
    internal static class NotebookArt
    {
        internal const double TileSize = 24;
        internal static readonly LinearGradientBrush Cover = Fade("#7392B6", "#A2BBD3", "#6F90B3");
        internal static readonly LinearGradientBrush Stock = Fade("#F1EEE7", "#FFFEFA", "#FFFDF8", "#F8F6EE");
        internal static readonly DrawingBrush GridPattern = Grid();
        internal static readonly TimeSpan GridTravelTime = TimeSpan.FromSeconds(6.5);
        internal static readonly DrawingBrush Grain = Fibres();
        internal static readonly Brush Edge = Paper.ColorOf("#9FAEB8");
        internal static readonly Pen Hair = Stroke("#BCC7CD", .75), Line = Stroke("#D9E4EA", .7);
        internal static readonly Pen MarginPen = Stroke("#CAD9E0", .75);
        internal static readonly Brush TabInk = Paper.ColorOf("#344F69");

        internal static void ApplyMovingGrid(Window window, Grid surface, Action onPause = null)
        {
            var drift = new TranslateTransform();
            var ground = GridPattern.Clone();
            ground.Transform = drift; surface.Background = ground;
            Action update = delegate {
                if (!surface.IsLoaded || !window.IsVisible || window.WindowState == WindowState.Minimized || !SystemParameters.ClientAreaAnimation)
                {
                    if (onPause != null) onPause();
                    drift.BeginAnimation(TranslateTransform.XProperty, null);
                    drift.BeginAnimation(TranslateTransform.YProperty, null);
                }
                else if (!drift.HasAnimatedProperties)
                {
                    var tile = new DoubleAnimation(0, TileSize, GridTravelTime) { RepeatBehavior = RepeatBehavior.Forever };
                    drift.BeginAnimation(TranslateTransform.XProperty, tile);
                    drift.BeginAnimation(TranslateTransform.YProperty, tile);
                }
            };
            PropertyChangedEventHandler preference = delegate(object sender, PropertyChangedEventArgs e) {
                if (e.PropertyName == "ClientAreaAnimation") update();
            };
            DependencyPropertyChangedEventHandler visible = delegate { update(); };
            EventHandler state = delegate { update(); };
            surface.Loaded += delegate {
                SystemParameters.StaticPropertyChanged += preference; window.IsVisibleChanged += visible;
                window.StateChanged += state; update();
            };
            surface.Unloaded += delegate {
                SystemParameters.StaticPropertyChanged -= preference; window.IsVisibleChanged -= visible;
                window.StateChanged -= state; update();
            };
        }

        internal static LinearGradientBrush Fade(params string[] colors)
        {
            var brush = new LinearGradientBrush { StartPoint = new Point(0, .5), EndPoint = new Point(1, .5) };
            for (int i=0; i<colors.Length; i++)
                brush.GradientStops.Add(new GradientStop(Paper.ColorOf(colors[i]).Color, i / (double)(colors.Length-1)));
            brush.Freeze(); return brush;
        }

        internal static Pen Stroke(string color, double width)
        {
            var pen = new Pen(Paper.ColorOf(color), width) { StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            pen.Freeze(); return pen;
        }

        private static DrawingBrush Tile(DrawingGroup tile, int size)
        {
            var box = new Rect(0,0,size,size);
            var brush = new DrawingBrush(tile) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = box,
                ViewportUnits = BrushMappingMode.Absolute, Viewport = box, TileMode = TileMode.Tile };
            brush.Freeze(); return brush;
        }

        private static DrawingBrush Grid()
        {
            var drawing = new DrawingGroup();
            using (var dc = drawing.Open()) {
                dc.DrawRectangle(Paper.ColorOf("#E5EDF4"), null, new Rect(0,0,24,24));
                var fine = Stroke("#D9E5EF", .65);
                dc.DrawLine(fine, new Point(12,0), new Point(12,24)); dc.DrawLine(fine, new Point(0,12), new Point(24,12));
                var blue = Stroke("#C9D9E7", .9);
                dc.DrawLine(blue, new Point(.5,0), new Point(.5,24)); dc.DrawLine(blue, new Point(0,.5), new Point(24,.5));
                dc.DrawEllipse(Paper.ColorOf("#B7CCDF"), null, new Point(.8,.8), .7, .7);
            }
            return Tile(drawing,24);
        }

        private static DrawingBrush Fibres()
        {
            var drawing = new DrawingGroup();
            var random = new Random(182);
            var soft = Stroke("#0E78786E", .45);
            using (var dc = drawing.Open()) {
                for (int i=0; i<135; i++) {
                    double x = random.NextDouble()*80, y = random.NextDouble()*80;
                    dc.DrawLine(soft, new Point(x,y), new Point(x+random.NextDouble()*2.6,y+random.NextDouble()*.6-.3));
                }
            }
            return Tile(drawing,80);
        }
    }

    internal sealed class NotebookLeaf : FrameworkElement
    {
        private static readonly Pen Faint = NotebookArt.Stroke("#43C8D9E3", .65);
        private static readonly Pen Fold = NotebookArt.Stroke("#D3D5CD", .8);
        private static readonly Brush Back = Paper.ColorOf("#EAECE5");
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 30 || h < 30) return;
            var bounds = new Rect(.5,.5,w-1,h-1);
            dc.DrawRoundedRectangle(NotebookArt.Stock, NotebookArt.Hair, bounds, 6, 6);
            dc.PushClip(new RectangleGeometry(bounds, 6, 6));
            dc.DrawRectangle(NotebookArt.Grain, null, bounds);
            for (double y=68.5; y<h-14; y+=22)
                dc.DrawLine(Faint, new Point(19,y), new Point(w-14,y));
            dc.DrawLine(NotebookArt.MarginPen, new Point(18.5,9), new Point(18.5,h-8));
            dc.DrawLine(Faint, new Point(20.5,9), new Point(20.5,h-8));
            var fold = new StreamGeometry();
            using (var path = fold.Open()) {
                path.BeginFigure(new Point(w-15, h-.5), true, true);
                path.QuadraticBezierTo(new Point(w-5,h-4), new Point(w-1,h-15), true, true);
                path.LineTo(new Point(w-1,h-.5), true, true);
            }
            dc.DrawGeometry(Back, Fold, fold);
            dc.Pop();
        }
    }

    internal sealed class NotebookPage : Grid
    {
        internal const double EdgeX = 1.1, EdgeY = 1.55;
        internal readonly NotebookLeaf Body = new NotebookLeaf();
        internal readonly Grid Ink = new Grid { Background = Brushes.Transparent };
        internal readonly Button Tab;
        private readonly TranslateTransform offset = new TranslateTransform();
        internal NotebookPage(Button tab)
        {
            Tab = tab; RenderTransform = offset;
            Children.Add(Body); Children.Add(tab); Children.Add(Ink);
        }
        internal void SetDepth(double depth)
        {
            offset.X = depth * EdgeX; offset.Y = depth * EdgeY;
        }
    }

    internal sealed class NotebookStitches : FrameworkElement
    {
        private static readonly Pen Rim = NotebookArt.Stroke("#566E83", 3.3);
        private static readonly Pen Wire = NotebookArt.Stroke("#B6C4CA", 2.1);
        private static readonly Pen Glint = NotebookArt.Stroke("#F5F7F0", .8);
        private static readonly Brush Seat = Paper.ColorOf("#9BAAB4"), Hole = Paper.ColorOf("#536675");
        protected override void OnRender(DrawingContext dc)
        {
            double h = ActualHeight;
            if (h < 80) return;
            int pairs = h > 410 ? 4 : 3;
            for (int i=0; i<pairs; i++) {
                double top = 28 + (h-77)*i/(pairs-1);
                for (int j=0; j<2; j++) {
                    double y = top+j*8;
                    dc.DrawEllipse(Seat,null,new Point(20,y+1),3,3.4);
                    dc.DrawEllipse(Hole,null,new Point(20,y+.5),2,2.4);
                    var loop = new StreamGeometry();
                    using (var p=loop.Open()) {
                        p.BeginFigure(new Point(20,y+.4),false,false);
                        p.BezierTo(new Point(18,y-3), new Point(7,y-3), new Point(3,y), true,true);
                        p.QuadraticBezierTo(new Point(.5,y+2), new Point(2,y+5), true,true);
                    }
                    dc.DrawGeometry(null,Rim,loop); dc.DrawGeometry(null,Wire,loop);
                    dc.DrawLine(Glint,new Point(7,y-1.6),new Point(15,y-1.9));
                }
            }
        }
    }

    internal sealed class NotebookTab : FrameworkElement
    {
        private readonly int index;
        private readonly string label;
        internal readonly Brush Tint;
        internal bool Compact, Selected;
        private static readonly Geometry[] Icons = {
            Geometry.Parse("M1,2L13,2 13,10 8,10 5,13 5,10 1,10Z M4,5.5L10,5.5"),
            Geometry.Parse("M2,1L12,1 12,13 2,13Z M4,7L6,9 10,5"),
            Geometry.Parse("M5,1L9,1 M7,1L7,3 M2,8A5,5 0 1 1 12,8 A5,5 0 1 1 2,8 M7,5L7,8 9,9"),
            Geometry.Parse("M4,3 Q7,4 10,3 Q12,3 13,7 L14,11 Q14,13 12,12 L9,9 L5,9 L2,12 Q0,13 1,10 L2,5 Q2,3 4,3 Z M3,6 L6,6 M4.5,4.5 L4.5,7.5 M9,7 L9.5,7 M11,5.5 L11.5,5.5"),
            Geometry.Parse("M1,3L13,3 M1,8L13,8 M5,1L5,5 M10,6L10,10 M1,12L13,12 M4,10L4,14")
        };
        internal NotebookTab(int index, string label, Brush tint) { this.index=index; this.label=label; Tint=tint; }
        protected override Size MeasureOverride(Size constraint) { return new Size(Compact ? 108 : 132, Compact ? 26 : 30); }
        internal static StreamGeometry Shape(double w, double h)
        {
            var outline = new StreamGeometry();
            using (var p=outline.Open()) {
                p.BeginFigure(new Point(.5,2),true,true);
                p.LineTo(new Point(w-10,1),true,false);
                p.QuadraticBezierTo(new Point(w-6,1),new Point(w-4,5),true,true);
                p.LineTo(new Point(w-1.5,9),true,true); p.LineTo(new Point(w-1.5,h-6),true,true);
                p.QuadraticBezierTo(new Point(w-1.5,h-2),new Point(w-7,h-2),true,true);
                p.LineTo(new Point(.5,h-2),true,false);
            }
            return outline;
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w=ActualWidth,h=ActualHeight;
            if (w<20 || h<12) return;
            var silhouette = Shape(w,h);
            dc.PushTransform(new TranslateTransform(0,1.3));
            dc.DrawGeometry(Paper.ColorOf("#3D627B93"),null,silhouette); dc.Pop();
            dc.DrawGeometry(Tint, NotebookArt.Stroke("#94AABA", .8), silhouette);
            dc.PushClip(silhouette);
            dc.DrawRectangle(NotebookArt.Grain,null,new Rect(0,0,w,h));
            // A translucent adhesive root is visible only on the sheet at the top.
            dc.DrawRectangle(Paper.ColorOf("#9AFFFEF8"),null,new Rect(0,0,w/2,h));
            dc.DrawLine(NotebookArt.Stroke("#9CA4B6BF",.65),new Point(w/2,3),new Point(w/2,h-4));
            dc.DrawLine(NotebookArt.Stroke("#65FFFFFF",.85),new Point(3,3.5),new Point(w-9,3));
            var ink = NotebookArt.TabInk;
            var type = new Typeface(Paper.Face, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            var caption = new FormattedText(label, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                type,Compact ? 11 : 13, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            double iconScale = Compact ? .7 : .8, iconWidth = 14*iconScale;
            double left = w*.75 - (iconWidth + 3 + caption.Width)/2;
            dc.PushTransform(new TranslateTransform(left,(h-iconWidth)/2-.5));
            dc.PushTransform(new ScaleTransform(iconScale,iconScale));
            dc.DrawGeometry(null,new Pen(ink,1.2){LineJoin=PenLineJoin.Round, StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},Icons[index]); dc.Pop(); dc.Pop();
            dc.DrawText(caption,new Point(left+iconWidth+3,(h-caption.Height)/2-.5));
            dc.Pop();
        }
    }
}
