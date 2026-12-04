using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace ZhihuPet
{
    // The star field is scenery. Only these keyboard-focusable controls represent saved pages.
    internal sealed class DiarySky : Grid
    {
        private static readonly string[] Palette = { "#9DE5EE", "#C6B1FB", "#F7C69D", "#A8CCFF", "#F2B4CC", "#A2DDC8" };
        private readonly Canvas chart = new Canvas { ClipToBounds = true };
        private readonly Action<string> select;
        private readonly Action<DiaryLink> openLink;
        private IList<DiaryPage> pages = new List<DiaryPage>();
        private IList<DiaryLink> links = new List<DiaryLink>();
        private IDictionary<string, int> groups = new Dictionary<string, int>();
        private string selection, flyTo;
        internal const int PageSize = 12;
        internal DiarySky(Action<string> select, Action<DiaryLink> openLink)
        {
            this.select = select; this.openLink = openLink; ClipToBounds = true;
            Children.Add(new NightField()); Children.Add(chart);
            SizeChanged += delegate { Paint(); };
        }

        internal static int Hash(string id)
        {
            uint n = 2166136261;
            unchecked { foreach (char c in id ?? "") n = (n ^ c) * 16777619; }
            return (int)(n & 0x7fffffff);
        }
        internal static string KindLabel(string kind)
        {
            switch (kind) {
                case "promise": return "约定"; case "plan": return "计划"; case "interest": return "兴趣";
                case "preference": return "相处习惯"; case "reflection": return "感想"; default: return "经历";
            }
        }
        internal static string Band(int strength)
        { return strength > 70 ? "内圈" : strength >= 50 ? "中圈" : "外圈"; }
        internal static double Intensity(int strength)
        { return .35 + .65 * Math.Max(0, Math.Min(100, strength)) / 100.0; }

        // Connected pages share a colour even across pages of the map. Shape still encodes kind.
        internal static Dictionary<string, int> ColorGroups(IList<DiaryPage> entries, IList<DiaryLink> paths)
        {
            var edges = entries.ToDictionary(p => p.Id, p => new List<string>(), StringComparer.Ordinal);
            foreach (var link in paths) if (edges.ContainsKey(link.FromId) && edges.ContainsKey(link.ToId)) {
                edges[link.FromId].Add(link.ToId); edges[link.ToId].Add(link.FromId);
            }
            var colors = new Dictionary<string,int>(StringComparer.Ordinal);
            foreach (var p in entries.OrderBy(x => x.Id, StringComparer.Ordinal)) {
                if (colors.ContainsKey(p.Id)) continue;
                int color = Hash(p.Id) % Palette.Length;
                var pending = new Stack<string>(); pending.Push(p.Id); colors.Add(p.Id,color);
                while (pending.Count > 0) {
                    foreach (var id in edges[pending.Pop()]) if (!colors.ContainsKey(id)) {
                        colors.Add(id,color); pending.Push(id);
                    }
                }
            }
            return colors;
        }
        internal void Project(IList<DiaryPage> visible, IList<DiaryLink> paths, IDictionary<string,int> colorGroups,
            string selectedId, string recentVisit)
        {
            pages = visible; links = paths; groups = colorGroups; selection = selectedId; flyTo = recentVisit; Paint();
        }
        internal static Dictionary<string,Point> Positions(IList<DiaryPage> entries, Size size)
        {
            var result = new Dictionary<string,Point>(StringComparer.Ordinal);
            double rx = Math.Max(10, size.Width / 2 - 24), ry = Math.Max(10, size.Height / 2 - 28);
            var center = new Point(size.Width / 2, size.Height / 2);
            foreach (var group in entries.GroupBy(p => Band(p.Strength))) {
                var ordered = group.OrderBy(p => Hash(p.Id)).ThenBy(p => p.Id,StringComparer.Ordinal).ToList();
                // Even angular spacing keeps nearby targets selectable at the minimum window size.
                double phase = group.Key == "内圈" ? -.75 : group.Key == "中圈" ? 1.25 : -2.45;
                for (int i = 0; i < ordered.Count; i++) {
                    var page = ordered[i]; double angle = phase + Math.PI * 2 * i / ordered.Count;
                    double r = page.Strength > 70 ? .29 + (100 - page.Strength) * .006 :
                        page.Strength >= 50 ? .56 + (70 - page.Strength) * .007 : .81 + (50 - page.Strength) * .0034;
                    result[page.Id] = new Point(center.X + rx * r * Math.Cos(angle), center.Y + ry * r * Math.Sin(angle));
                }
            }
            return result;
        }
        private static Brush Ink(string hex) { return DiaryWorldWindow.Ink(hex); }
        private static Geometry Icon(string kind)
        {
            switch (kind) {
                case "promise": return Geometry.Parse("M0,-7 L5,0 0,7 -5,0 Z");
                case "plan": return Geometry.Parse("M0,-6 L5.8,4 -5.8,4 Z");
                case "interest": return new EllipseGeometry(new Point(0,0),4.5,4.5);
                case "preference": return Geometry.Parse("M-4,-4.5 L4,-4.5 6,0 4,4.5 -4,4.5 -6,0 Z");
                case "reflection": return Geometry.Parse("M0,-6 Q1,-1 5,0 Q1,1 0,6 Q-1,1 -5,0 Q-1,-1 0,-6 Z");
                default: return Geometry.Parse("M0,-5 L2,-2 5,0 2,2 0,5 -2,2 -5,0 -2,-2 Z");
            }
        }
        private static Path Shape(Geometry geometry, Brush fill, Brush stroke, double width)
        { return new Path { Data = geometry, Fill = fill, Stroke = stroke, StrokeThickness = width }; }
        private static void At(Canvas canvas, UIElement child, double x, double y)
        { Canvas.SetLeft(child,x); Canvas.SetTop(child,y); canvas.Children.Add(child); }

        private void Paint()
        {
            int w = (int)ActualWidth, h = (int)ActualHeight;
            if (w < 40 || h < 40) return;
            chart.Children.Clear();
            var where = Positions(pages,new Size(w,h));
            foreach (var link in links) {
                Point a,b;
                if (!where.TryGetValue(link.FromId,out a) || !where.TryGetValue(link.ToId,out b)) continue;
                var path = new LineGeometry(a,b);
                var line = Shape(path,null,Ink("#6685A6"),1); line.Opacity = .8; line.IsHitTestVisible = false;
                chart.Children.Add(line);
                var target = Shape(path,null,Brushes.Transparent,9); target.Cursor = Cursors.Hand;
                DiaryLink selectedLink = link; target.MouseLeftButtonUp += delegate { openLink(selectedLink); };
                target.ToolTip = link.Reason; chart.Children.Add(target);
            }
            var center = new Point(w*.5,h*.5);
            AddStar(null,center,Ink("#FFDBA0"));
            var occupied = new List<Rect> { new Rect(center.X-38,center.Y+20,76,24) };
            foreach (var p in pages.OrderByDescending(x => x.Id == selection).ThenByDescending(x => x.Strength)) {
                int color; groups.TryGetValue(p.Id,out color); Brush ink = Ink(Palette[color % Palette.Length]);
                Point at = where[p.Id]; AddStar(p,at,ink);
                if (occupied.Count >= 6 && p.Id != selection) continue;
                var title = DiaryWorldWindow.Words(p.Title,11,p.Id == selection ? "#F3F5FF" : "#BAC9DC");
                title.TextWrapping = TextWrapping.NoWrap; title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.MaxWidth = 94; title.Measure(new Size(94,22));
                double tw = Math.Min(94,title.DesiredSize.Width + 2);
                double tx = Math.Max(3,Math.Min(w-tw-3,at.X-tw*.5));
                double ty = at.Y + 12;
                var box = new Rect(tx,ty,tw,17);
                if (ty+17 > h || occupied.Any(r => r.IntersectsWith(box)) ||
                    where.Any(kv => kv.Key != p.Id && box.IntersectsWith(new Rect(kv.Value.X-10,kv.Value.Y-10,20,20)))) continue;
                title.Width = tw; title.TextAlignment = TextAlignment.Center; title.IsHitTestVisible = false;
                At(chart,title,tx,ty); occupied.Add(box);
            }
            Point stop;
            bool passesStar=where.TryGetValue(flyTo ?? "",out stop);
            if(!passesStar) {
                var faint=pages.Where(p=>p.Strength<50).OrderBy(p=>p.Strength).FirstOrDefault();
                passesStar=faint!=null;
                stop=passesStar ? where[faint.Id] : new Point(w*.74,h*.66);
            }
            AddVoyager(w,h,stop,passesStar);
        }
        private void AddStar(DiaryPage p, Point point, Brush ink)
        {
            bool sun = p == null, current = sun ? selection == "@persona" : p.Id == selection;
            double size = sun ? 48 : 30, mid = size/2;
            var mark = new Canvas { Width = size, Height = size, IsHitTestVisible = false };
            double halo = sun ? 48 : current ? 30 : 20;
            Color color = ((SolidColorBrush)ink).Color;
            var glow = new RadialGradientBrush(Color.FromArgb(sun ? (byte)140 : (byte)100,color.R,color.G,color.B),Color.FromArgb(0,color.R,color.G,color.B));
            At(mark,new Ellipse { Width = halo, Height = halo, Fill = glow },mid-halo/2,mid-halo/2);
            if (sun || current) {
                double ring = sun ? 29 : 22;
                At(mark,new Ellipse { Width = ring, Height = ring, Stroke = ink, StrokeThickness = .8, Opacity = .8 },mid-ring/2,mid-ring/2);
            }
            var shape = Shape(sun ? Geometry.Parse("M0,-13 Q1,-2 10,0 Q2,1 0,13 Q-1,2 -10,0 Q-2,-1 0,-13 Z") : Icon(p.Kind),ink,ink,.6);
            At(mark,shape,mid,mid); if (!sun) mark.Opacity = Intensity(p.Strength);
            string label = sun ? "人设恒星" : p.Title + " · " + p.Strength + "%";
            var button = DiaryWorldWindow.PlainButton(mark,label,delegate { select(sun ? "@persona" : p.Id); });
            button.Width = button.Height = size; button.ToolTip = label; button.Tag = sun ? "@persona" : p.Id;
            At(chart,button,point.X-mid,point.Y-mid);
            if (sun) {
                var caption = DiaryWorldWindow.Words("人设恒星",11,"#F2D5A4"); caption.Width=76;
                caption.TextAlignment = TextAlignment.Center; caption.IsHitTestVisible = false;
                At(chart,caption,point.X-38,point.Y+20);
            }
        }
        private void AddVoyager(double w, double h, Point stop,bool passesStar)
        {
            var ship = new Canvas { Width = 21, Height = 20, IsHitTestVisible = false };
            At(ship,Shape(Geometry.Parse("M1,13 L17,4 12,16 8,11 1,13 Z"),Ink("#BDD0EF"),Ink("#E4F2FF"),.8),0,0);
            At(ship,Shape(Geometry.Parse("M8,11 L17,4 10,13"),null,Ink("#607BA1"),.7),0,0);
            var flame = Shape(Geometry.Parse("M6,13 L1,17 M8,14 L5,18"),null,Ink("#85C6E1"),1); At(ship,flame,0,0);
            var move = new TranslateTransform(); ship.RenderTransform = move;
            chart.Children.Add(ship);
            double x = w*.30, y = h*.68;
            if (!SystemParameters.ClientAreaAnimation) { move.X=x; move.Y=y; return; }
            // It travels inside most of the time and arcs into the faint outer band once each circuit.
            var figure = new PathFigure { StartPoint = new Point(x,y) };
            figure.Segments.Add(new BezierSegment(new Point(w*.38,h*.27),new Point(w*.69,h*.31),stop,true));
            figure.Segments.Add(new BezierSegment(new Point(w*.85,h*.84),new Point(w*.80,h*.16),new Point(w*.18,h*.22),true));
            figure.Segments.Add(new BezierSegment(new Point(w*.09,h*.28),new Point(w*.21,h*.82),new Point(x,y),true));
            var path = new PathGeometry(); path.Figures.Add(figure); path.Freeze();
            if(passesStar) {
                // Only the ship's lamp brightens. Rendering must never promote a page in storage.
                double nearest=0, distance=Double.MaxValue;
                for(int i=1;i<90;i++) {
                    Point at,tangent; path.GetPointAtFractionLength(i/100.0,out at,out tangent);
                    double d=(at-stop).LengthSquared; if(d<distance) { nearest=i/100.0; distance=d; }
                }
                var light=new Ellipse { Width=40, Height=40, IsHitTestVisible=false, Opacity=0,
                    Fill=new RadialGradientBrush(Color.FromArgb(144,168,221,255),Color.FromArgb(0,168,221,255)) };
                At(chart,light,stop.X-20,stop.Y-20);
                var pulse=new DoubleAnimationUsingKeyFrames { Duration=TimeSpan.FromSeconds(86),RepeatBehavior=RepeatBehavior.Forever };
                pulse.KeyFrames.Add(new LinearDoubleKeyFrame(0,KeyTime.FromPercent(Math.Max(0,nearest-.045))));
                pulse.KeyFrames.Add(new LinearDoubleKeyFrame(.85,KeyTime.FromPercent(nearest)));
                pulse.KeyFrames.Add(new LinearDoubleKeyFrame(0,KeyTime.FromPercent(Math.Min(1,nearest+.055))));
                light.BeginAnimation(OpacityProperty,pulse);
            }
            foreach (bool horizontal in new[] {true,false}) {
                var travel = new DoubleAnimationUsingPath { PathGeometry = path,
                    Source = horizontal ? PathAnimationSource.X : PathAnimationSource.Y,
                    Duration = TimeSpan.FromSeconds(86), RepeatBehavior = RepeatBehavior.Forever };
                move.BeginAnimation(horizontal ? TranslateTransform.XProperty : TranslateTransform.YProperty,travel);
            }
        }
        private sealed class NightField : FrameworkElement
        {
            protected override void OnRender(DrawingContext dc)
            {
                double w=ActualWidth, h=ActualHeight;
                var bounds = new Rect(0,0,w,h); if (bounds.IsEmpty || w<2 || h<2) return;
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(13,23,46),Color.FromRgb(9,15,32),75),null,bounds);
                var rand = new Random(36511);
                for (int i=0;i<8;i++) {
                    var cloud = new RadialGradientBrush(Color.FromArgb(24,75,108,165),Color.FromArgb(0,49,67,112));
                    double t = i/7.0;
                    dc.DrawEllipse(cloud,null,new Point(w*(.08 + .82*t),h*(.86-.70*t+rand.NextDouble()*.12)),w*.24,h*.19);
                }
                for (int i=0;i<210;i++) {
                    double x = rand.NextDouble()*w,y = rand.NextDouble()*h, r = rand.NextDouble();
                    var st = new SolidColorBrush(Color.FromArgb((byte)(45+r*115),191,214,247));
                    dc.DrawEllipse(st,null,new Point(x,y),.38+r*.64,.38+r*.64);
                    if (i % 47 == 0) {
                        var pen = new Pen(st,.65); dc.DrawLine(pen,new Point(x-2.6,y),new Point(x+2.6,y));
                        dc.DrawLine(pen,new Point(x,y-3.4),new Point(x,y+3.4));
                    }
                }
                var mid = new Point(w/2,h/2); double rx = Math.Max(1,w/2-24), ry = Math.Max(1,h/2-28);
                foreach (double band in new[] {.49,.75,.99}) {
                    var pen = new Pen(Ink("#455673"),.65); pen.Brush = new SolidColorBrush(Color.FromArgb(99,97,118,155));
                    pen.DashStyle = new DashStyle(new[] {2.0,5.0},0); dc.DrawEllipse(null,pen,mid,rx*band,ry*band);
                }
                var sun = new RadialGradientBrush(Color.FromArgb(48,195,144,91),Color.FromArgb(0,183,141,83));
                dc.DrawEllipse(sun,null,mid,44,44);
            }
        }
    }
}
