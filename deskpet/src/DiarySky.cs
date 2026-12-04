using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal sealed class DiarySky : Grid
    {
        internal const int PageSize=12; // Only the diary list is paged.
        internal const string SunId="@persona";
        private const double DefaultPitch=.40, DefaultYaw=-.33;
        private readonly Action<string> select;
        private readonly Action<DiaryLink> openLink;
        private readonly Canvas controls=new Canvas { ClipToBounds=true };
        private readonly Layer sky, disk, night;
        private readonly DispatcherTimer clock;
        private readonly Stopwatch elapsed=new Stopwatch();
        private readonly Dictionary<string,Star> byId=new Dictionary<string,Star>();
        private readonly List<Star> stars=new List<Star>();
        private Star[] depthOrder=new Star[0];
        private Edge[] edges=new Edge[0];
        private Window window;
        private double yaw=DefaultYaw,pitch=DefaultPitch,zoom=1,seconds;
        private bool labels,dragging,pressed;
        private Point pointerStart,lastPointer;
        private string selected,hovered,keyboard,visit;
        private int[] cells=new int[0];
        private int generation;
        private TranslateTransform sunControl;
        private static readonly Typeface LabelFace=new Typeface(Paper.TitleFace,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
        private static readonly Brush LabelInk=DiarySkyArt.Solid("#E2ECFF");
        private static readonly Brush LabelShade=DiarySkyArt.Solid("#BC0A1328");
        private static readonly Pen SunRing=new Pen(DiarySkyArt.Solid("#AAFFE6B7"),.85);
        private static readonly Pen ShipTrail=new Pen(DiarySkyArt.Solid("#A2B5EDFF"),.75);

        private sealed class Star
        {
            internal DiaryPage Page;
            internal DiaryOrbit Orbit;
            internal DiaryProjection View;
            internal int Color,Kind;
            internal double Size;
            internal bool OnScreen,Resolved;
            internal TranslateTransform ButtonLocation;
            internal FormattedText Label;
        }
        private sealed class Edge
        {
            internal Star A,B;
            internal DiaryLink Link;
            internal bool Visible;
        }
        private sealed class Layer : FrameworkElement
        {
            private readonly Action<DrawingContext> draw;
            internal Layer(Action<DrawingContext> draw) { this.draw=draw; IsHitTestVisible=false; }
            protected override void OnRender(DrawingContext dc) { draw(dc); }
        }
        internal DiarySky(Action<string> select,Action<DiaryLink> openLink)
        {
            this.select=select; this.openLink=openLink;
            ClipToBounds=true; Focusable=true; Background=Brushes.Transparent;
            Cursor=Cursors.SizeAll;
            AutomationProperties.SetName(this,"三维记忆星空");
            AutomationProperties.SetHelpText(this,"拖动或按方向键旋转，滚轮或加减键缩放。PageUp 和 PageDown 选星，回车翻开。Home 复位。");
            night=new Layer(DrawNight); Children.Add(night);
            disk=new Layer(DrawDisk); Children.Add(disk);
            sky=new Layer(DrawStars); Children.Add(sky); Children.Add(controls);
            clock=new DispatcherTimer(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(50) };
            clock.Tick+=delegate {
                double delta=elapsed.Elapsed.TotalSeconds; elapsed.Restart();
                if(pressed) return;
                seconds+=Math.Min(delta,.18); UpdateProjection();
            };
            Loaded+=delegate { window=Window.GetWindow(this); if(window!=null) window.StateChanged+=WindowStateChanged; AnimationState(); };
            Unloaded+=delegate { if(window!=null) window.StateChanged-=WindowStateChanged; window=null; clock.Stop(); elapsed.Reset(); };
            IsVisibleChanged+=delegate { AnimationState(); };
            SizeChanged+=delegate { night.InvalidateVisual(); UpdateView(); };
            LostMouseCapture+=delegate { pressed=dragging=false; };
            MouseLeave+=delegate { if(!pressed) SetHovered(null); };
            LostKeyboardFocus+=delegate { if(!IsKeyboardFocusWithin) { keyboard=null; sky.InvalidateVisual(); } };
        }
        private void WindowStateChanged(object sender,EventArgs e) { AnimationState(); }
        private void AnimationState()
        {
            if(window!=null && IsLoaded && IsVisible && window.WindowState!=WindowState.Minimized && SystemParameters.ClientAreaAnimation) {
                if(!clock.IsEnabled) { elapsed.Restart(); clock.Start(); }
            } else { clock.Stop(); elapsed.Reset(); }
        }
        internal bool ShowLabels { get { return labels; } set { labels=value; sky.InvalidateVisual(); } }
        internal bool Animating { get { return clock.IsEnabled; } }
        internal static int Hash(string id)
        {
            uint h=2166136261;
            unchecked { foreach(char c in id??"") h=(h^c)*16777619; h^=h>>16; h*=2246822519u; h^=h>>13; }
            return (int)(h&0x7fffffff);
        }
        internal static string KindLabel(string kind)
        {
            switch(kind) { case "promise":return "约定"; case "plan":return "计划"; case "interest":return "兴趣";
                case "preference":return "相处习惯"; case "reflection":return "感想"; default:return "经历"; }
        }
        internal static string Band(int strength) { return strength>70 ? "内圈" : strength>=50 ? "中圈" : "外圈"; }
        internal static double Intensity(int strength) { return .34+.66*Math.Max(0,Math.Min(100,strength))/100.0; }
        internal static Dictionary<string,int> ColorGroups(IList<DiaryPage> entries,IList<DiaryLink> paths)
        {
            var edges=entries.ToDictionary(p=>p.Id,p=>new List<string>(),StringComparer.Ordinal);
            foreach(var link in paths) if(edges.ContainsKey(link.FromId) && edges.ContainsKey(link.ToId)) {
                edges[link.FromId].Add(link.ToId); edges[link.ToId].Add(link.FromId);
            }
            var colors=new Dictionary<string,int>(StringComparer.Ordinal);
            foreach(var p in entries.OrderBy(x=>x.Id,StringComparer.Ordinal)) {
                if(colors.ContainsKey(p.Id)) continue;
                int color=Hash(p.Id)%DiarySkyArt.Palette.Length;
                var pending=new Stack<string>(); pending.Push(p.Id); colors.Add(p.Id,color);
                while(pending.Count>0) foreach(var id in edges[pending.Pop()]) if(!colors.ContainsKey(id)) {
                    colors.Add(id,color); pending.Push(id);
                }
            }
            return colors;
        }
        internal void Project(IList<DiaryPage> pages,IList<DiaryLink> paths,IDictionary<string,int> groups,string selectedId,string recentVisit)
        {
            selected=selectedId; visit=recentVisit; hovered=keyboard=null;
            controls.Children.Clear(); byId.Clear(); stars.Clear(); sunControl=Target(SunId,"人设恒星",36);
            foreach(var p in pages) {
                int color; groups.TryGetValue(p.Id,out color);
                var star=new Star { Page=p,Orbit=new DiaryOrbit(p.Id,p.Strength),Color=color%DiarySkyArt.Palette.Length,
                    Kind=DiarySkyArt.KindIndex(p.Kind) };
                if(pages.Count<=128) star.ButtonLocation=Target(p.Id,p.Title+" · "+p.Strength+"%",26);
                stars.Add(star); byId.Add(p.Id,star);
            }
            faint=stars.Where(s=>s.Page.Strength<50).OrderBy(s=>s.Page.Strength).FirstOrDefault();
            depthOrder=stars.ToArray();
            edges=paths.Where(e=>byId.ContainsKey(e.FromId) && byId.ContainsKey(e.ToId))
                .Select(e=>new Edge { A=byId[e.FromId],B=byId[e.ToId],Link=e }).ToArray();
            clock.Interval=TimeSpan.FromMilliseconds(pages.Count>2000 ? 100 : 50);
            UpdateView();
        }
        private TranslateTransform Target(string id,string label,double size)
        {
            // A compact sky exposes each projected position to keyboard and screen readers. Larger
            // skies use one keyboard navigator and the searchable, paged diary rather than thousands of controls.
            var move=new TranslateTransform();
            var b=DiaryWorldWindow.PlainButton(null,label,delegate { select(id); });
            b.Tag=id; b.Height=b.Width=size; b.RenderTransform=move; b.Opacity=0;
            b.GotKeyboardFocus+=delegate { keyboard=id; sky.InvalidateVisual(); };
            controls.Children.Add(b); return move;
        }
        private Size Viewport { get { return new Size(ActualWidth,ActualHeight); } }
        private DiaryCamera Camera { get { return new DiaryCamera(Viewport,yaw,pitch,zoom); } }
        private Point SunPosition { get { return new Point(ActualWidth*.5,ActualHeight*.5); } }
        private double SunRadius { get { return Math.Max(8,Math.Min(17,Math.Min(ActualWidth,ActualHeight)*.026))*Math.Sqrt(zoom); } }
        private void UpdateView() { disk.InvalidateVisual(); UpdateProjection(); }
        internal void Rotate(double dx,double dy)
        {
            yaw=(yaw+dx)%(Math.PI*2); pitch=Math.Max(-Math.PI*.494,Math.Min(Math.PI*.494,pitch+dy)); UpdateView();
        }
        internal void ZoomBy(double multiplier)
        { zoom=Math.Max(.48,Math.Min(3.2,zoom*multiplier)); UpdateView(); }
        private void UpdateProjection()
        {
            if(ActualWidth<=0 || ActualHeight<=0) return;
            var camera=Camera;
            if(sunControl!=null) { sunControl.X=SunPosition.X-18; sunControl.Y=SunPosition.Y-18; }
            bool dense=stars.Count>420; int cols=Math.Max(1,(int)Math.Ceiling(ActualWidth/5));
            int count=cols*Math.Max(1,(int)Math.Ceiling(ActualHeight/5));
            if(dense && cells.Length<count) cells=new int[count];
            generation++; if(generation==0) { Array.Clear(cells,0,cells.Length); generation=1; }
            foreach(var star in stars) {
                star.View=camera.Project(star.Orbit.At(seconds));
                var p=star.View.Pixel;
                star.OnScreen=p.X>=0 && p.Y>=0 && p.X<ActualWidth && p.Y<ActualHeight;
                star.Resolved=star.OnScreen;
                star.Size=(2.4+4.2*Intensity(star.Page.Strength))*star.View.Perspective*Math.Sqrt(zoom);
                if(stars.Count>60) star.Size*=.81;
                if(star.ButtonLocation!=null) { star.ButtonLocation.X=p.X-13; star.ButtonLocation.Y=p.Y-13; }
            }
            Array.Sort(depthOrder,CompareDepth);
            if(dense) for(int i=depthOrder.Length-1;i>=0;i--) {
                var s=depthOrder[i]; if(!s.OnScreen) continue;
                int cell=(int)(s.View.Pixel.Y/5)*cols+(int)(s.View.Pixel.X/5);
                s.Resolved=cells[cell]!=generation || Important(s); cells[cell]=generation;
            }
            sky.InvalidateVisual();
        }
        private static int CompareDepth(Star a,Star b) { return a.View.Depth.CompareTo(b.View.Depth); }
        private bool Important(Star s) { return s.Page.Id==selected || s.Page.Id==hovered || s.Page.Id==keyboard; }
        internal Point ProjectedPosition(string id)
        { return id==SunId ? SunPosition : byId[id].View.Pixel; }

        private void DrawNight(DrawingContext dc)
        {
            double w=ActualWidth,h=ActualHeight;
            if(w<1 || h<1) return;
            dc.DrawImage(DiarySkyArt.Nebula(),new Rect(0,0,w,h));
            var rng=new Random(4129);
            int count=(int)Math.Max(180,Math.Min(1300,w*h/810));
            for(int i=0;i<count;i++) {
                var p=new Point(rng.NextDouble()*w,rng.NextDouble()*h);
                double k=rng.NextDouble(); double size=.32+k*k*.69;
                dc.PushOpacity(.27+k*.55);
                dc.DrawEllipse(DiarySkyArt.Dust[i%4],null,p,size,size);
                if(k>.96 && i%4==0) {
                    dc.DrawLine(DiarySkyArt.Guide,new Point(p.X-2.5,p.Y),new Point(p.X+2.5,p.Y));
                    dc.DrawLine(DiarySkyArt.Guide,new Point(p.X,p.Y-3.6),new Point(p.X,p.Y+3.6));
                }
                dc.Pop();
            }
        }
        private void DrawDisk(DrawingContext dc)
        {
            if(ActualWidth<2 || ActualHeight<2) return;
            var camera=Camera;
            // Loose dust follows two spiral arms. Its sub-pixel grains remain visibly distinct from diary planets.
            var rng=new Random(81121);
            for(int i=0;i<1050;i++) {
                double r=.14+.86*Math.Pow(rng.NextDouble(),.76);
                double a=r*6.4+(i%2)*Math.PI+(rng.NextDouble()-.5)*2.2;
                var q=camera.Project(new Point3D(Math.Cos(a)*r,(rng.NextDouble()-.5)*(.025+r*.06),Math.Sin(a)*r));
                double k=rng.NextDouble(),size=(.26+k*.36)*q.Perspective*Math.Sqrt(zoom);
                dc.PushOpacity(.11+.48*k);
                dc.DrawEllipse(DiarySkyArt.Dust[(i%7==0 ? 2 : i%4)],null,q.Pixel,size,size);
                dc.Pop();
            }
            foreach(double r in new[]{.37,.66,.95}) {
                var ring=new StreamGeometry(); using(var g=ring.Open()) {
                    for(int i=0;i<=120;i++) {
                        double a=i*Math.PI/60; var p=camera.Project(new Point3D(r*Math.Cos(a),0,r*Math.Sin(a))).Pixel;
                        if(i==0) g.BeginFigure(p,false,false); else g.LineTo(p,true,true);
                    }
                }
                ring.Freeze(); dc.DrawGeometry(null,DiarySkyArt.Guide,ring);
            }
        }
        private void DrawStars(DrawingContext dc)
        {
            if(ActualWidth<2 || ActualHeight<2) return;
            int shown=0; int skip=Math.Max(1,(edges.Length+47)/48);
            foreach(var edge in edges) {
                bool important=Important(edge.A) || Important(edge.B);
                edge.Visible=edge.A.OnScreen && edge.B.OnScreen && (important || shown%skip==0);
                shown++; if(!edge.Visible) continue;
                dc.DrawLine(important ? DiarySkyArt.BrightThreads[edge.A.Color] : DiarySkyArt.Threads[edge.A.Color],
                    edge.A.View.Pixel,edge.B.View.Pixel);
            }
            bool sunDrawn=false;
            foreach(var s in depthOrder) {
                if(!sunDrawn && s.View.Depth>=0) { DrawSun(dc); sunDrawn=true; }
                if(!s.Resolved) continue;
                var point=s.View.Pixel; bool important=Important(s);
                if(stars.Count>420 && !important && (s.View.Depth<0 || stars.Count>1200)) {
                    double r=s.Size*.33;
                    dc.DrawEllipse(DiarySkyArt.Dots[s.Color],null,point,r,r); continue;
                }
                dc.PushOpacity(important ? 1 : (.59+.41*Intensity(s.Page.Strength))*(.9+.09*s.View.Depth));
                DiarySkyArt.Stamp(dc,DiarySkyArt.Body(s.Color,s.Kind),point,s.Size*3.8); dc.Pop();
                if(important) dc.DrawEllipse(null,DiarySkyArt.Focus,point,s.Size+4,s.Size+4);
            }
            if(!sunDrawn) DrawSun(dc);
            DrawShip(dc);
            if(labels) DrawLabels(dc);
        }
        private void DrawSun(DrawingContext dc)
        {
            var center=SunPosition; double r=SunRadius;
            DiarySkyArt.Stamp(dc,DiarySkyArt.Sun,center,r*6);
            if(selected==SunId || keyboard==SunId || hovered==SunId) dc.DrawEllipse(null,SunRing,center,r+6,r+6);
        }
        private void DrawShip(DrawingContext dc)
        {
            Star destination=null;
            if(visit!=null) byId.TryGetValue(visit,out destination);
            if(destination==null) destination=faint;
            var camera=Camera;
            var p=camera.Project(ShipPosition(seconds,destination)).Pixel;
            var prev=camera.Project(ShipPosition(seconds-.12,destination)).Pixel;
            double heading=Math.Atan2(p.Y-prev.Y,p.X-prev.X)*180/Math.PI;
            dc.PushTransform(new RotateTransform(heading,p.X,p.Y));
            dc.DrawLine(ShipTrail,new Point(p.X-15,p.Y),new Point(p.X-9,p.Y));
            dc.DrawRectangle(DiarySkyArt.Ship,null,new Rect(p.X-12,p.Y-6,21,12));
            dc.Pop();
        }
        private Star faint;
        private static Point3D ShipPosition(double time,Star destination)
        {
            double angle=time*.039+2.8;
            var p=new Point3D(Math.Cos(angle)*.56,.1*Math.Sin(angle*2),Math.Sin(angle)*.48);
            if(destination!=null) {
                double visitWeight=Math.Pow((1+Math.Cos(time*.039-Math.PI))*.5,7)*.94;
                p+=(destination.Orbit.At(time)-p)*visitWeight;
            }
            return p;
        }
        private void DrawLabels(DrawingContext dc)
        {
            var occupied=new List<Rect>();
            foreach(var s in stars.Where(Important).Concat(depthOrder.Reverse().Where(x=>!Important(x)))) {
                if(!s.Resolved) continue;
                if(s.Label==null) {
                    var label=s.Page.Title??"";
                    if(label.Length>13) label=label.Substring(0,12)+"…";
                    s.Label=new FormattedText(label,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,LabelFace,11,LabelInk,VisualTreeHelper.GetDpi(this).PixelsPerDip);
                }
                var p=s.View.Pixel; var text=s.Label;
                var box=new Rect(p.X-text.Width*.5-4,p.Y+s.Size+4,text.Width+8,text.Height+2);
                if(box.X<0 || box.Y<0 || box.Right>ActualWidth || box.Bottom>ActualHeight || occupied.Any(r=>r.IntersectsWith(box))) continue;
                dc.DrawRoundedRectangle(LabelShade,null,box,4,4); dc.DrawText(text,new Point(box.X+4,box.Y+1)); occupied.Add(box);
                if(occupied.Count>=Math.Max(10,Math.Min(65,ActualWidth*ActualHeight/6500))) break;
            }
        }
        private string HitStar(Point p)
        {
            double best=Double.MaxValue; string id=null;
            double sunDistance=(p-SunPosition).Length, sunRadius=SunRadius;
            foreach(var s in depthOrder) {
                if(!s.Resolved || (sunDistance<sunRadius && s.View.Depth<0)) continue;
                double distance=(p-s.View.Pixel).Length;
                double target=stars.Count>120 ? Math.Max(5,s.Size+3) : Math.Max(12,s.Size+3);
                if(distance<=target && distance<=best) { best=distance; id=s.Page.Id; }
            }
            if(sunDistance<=sunRadius+5 && sunDistance<best) return SunId;
            return id;
        }
        private Edge HitLink(Point p)
        {
            Edge nearest=null; double best=25;
            foreach(var e in edges) {
                if(!e.Visible) continue; var a=e.A.View.Pixel; var v=e.B.View.Pixel-a;
                if(v.LengthSquared<1) continue;
                double t=Vector.Multiply(p-a,v)/v.LengthSquared; if(t<0 || t>1) continue;
                double d=(p-(a+v*t)).LengthSquared;
                if(d<=best) { nearest=e; best=d; }
            }
            return nearest;
        }
        internal void ActivateAt(Point p)
        {
            string id=HitStar(p); if(id!=null) { select(id); return; }
            var edge=HitLink(p); if(edge!=null) openLink(edge.Link);
        }
        private void SetHovered(string id)
        { if(hovered!=id) { hovered=id; sky.InvalidateVisual(); } }
        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonDown(e); Focus();
            if(CaptureMouse()) BeginTrack(e.GetPosition(this));
            e.Handled=true;
        }
        internal void BeginTrack(Point point) { lastPointer=pointerStart=point; dragging=false; pressed=true; }
        protected override void OnPreviewMouseMove(MouseEventArgs e)
        {
            base.OnPreviewMouseMove(e); var p=e.GetPosition(this);
            if(!pressed) { string hit=HitStar(p); SetHovered(hit); Cursor=hit!=null || HitLink(p)!=null ? Cursors.Hand : Cursors.SizeAll; return; }
            Track(p); e.Handled=true;
        }
        internal void Track(Point p)
        {
            if(!pressed) return;
            if(!dragging && (Math.Abs(p.X-pointerStart.X)>=SystemParameters.MinimumHorizontalDragDistance ||
                Math.Abs(p.Y-pointerStart.Y)>=SystemParameters.MinimumVerticalDragDistance)) { dragging=true; SetHovered(null); }
            if(dragging) { Rotate((p.X-lastPointer.X)*.007,(p.Y-lastPointer.Y)*.007); lastPointer=p; Cursor=Cursors.SizeAll; }
        }
        protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonUp(e); if(!pressed) return;
            EndTrack(e.GetPosition(this)); if(IsMouseCaptured) ReleaseMouseCapture(); e.Handled=true;
        }
        internal void EndTrack(Point point)
        {
            bool click=pressed && !dragging; pressed=dragging=false;
            if(click) ActivateAt(point);
        }
        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        { base.OnPreviewMouseWheel(e); ZoomBy(Math.Pow(1.13,e.Delta/120.0)); e.Handled=true; }
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            switch(e.Key) {
                case Key.Left: Rotate(-.12,0); break; case Key.Right: Rotate(.12,0); break;
                case Key.Up: Rotate(0,.1); break; case Key.Down: Rotate(0,-.1); break;
                case Key.Add: case Key.OemPlus: ZoomBy(1.15); break;
                case Key.Subtract: case Key.OemMinus: ZoomBy(1/1.15); break;
                case Key.Home: pitch=DefaultPitch; yaw=DefaultYaw; zoom=1; UpdateView(); break;
                case Key.PageUp: case Key.PageDown:
                    int current=stars.FindIndex(x=>x.Page.Id==keyboard)+1;
                    int next=(current+(e.Key==Key.PageDown ? 1 : stars.Count))%(stars.Count+1);
                    keyboard=next==0 ? SunId : stars[next-1].Page.Id;
                    sky.InvalidateVisual(); break;
                case Key.Enter: case Key.Space:
                    if(keyboard==null) return;
                    select(keyboard); break;
                default:return;
            }
            e.Handled=true;
        }
    }
}
