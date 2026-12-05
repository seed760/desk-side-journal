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
        internal const string SunId="@persona";
        private const double DefaultPitch=.40, DefaultYaw=-.33;
        private readonly Action<string> select;
        private readonly Action<DiaryLink> openLink;
        private readonly Canvas controls=new Canvas { ClipToBounds=true };
        private readonly Layer sky;
        private readonly DiarySkyArt raster=new DiarySkyArt();
        private readonly Point3D[] dust=BuildDust();
        private readonly DispatcherTimer clock;
        private readonly Stopwatch elapsed=new Stopwatch();
        private readonly Dictionary<string,Star> byId=new Dictionary<string,Star>();
        private readonly List<Star> stars=new List<Star>();
        private bool projectionDirty=true;
        private Edge[] edges=new Edge[0];
        private Window window;
        private double yaw=DefaultYaw,pitch=DefaultPitch,zoom=1,seconds,positionsAt=Double.NaN;
        private bool labels,dragging,pressed;
        private Point pointerStart,lastPointer;
        private string selected,hovered,keyboard,visit;
        private int[] cells=new int[0], occupiedBy=new int[0];
        private int generation;
        private TranslateTransform sunControl;
        private static readonly Typeface LabelFace=new Typeface(Paper.TitleFace,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal);
        private static readonly Brush LabelInk=Brushes.AliceBlue;
        private static readonly Brush LabelShade=new SolidColorBrush(Color.FromArgb(190,10,13,30));
        private static readonly Pen FocusRing=new Pen(new SolidColorBrush(Color.FromRgb(165,212,225)),.8);
        private static readonly Pen ShipPen=new Pen(new SolidColorBrush(Color.FromRgb(157,177,211)),.85);

        private sealed class Star
        {
            internal DiaryPage Page;
            internal DiaryOrbit Orbit;
            internal Point3D Position;
            internal DiaryProjection View;
            internal int Color,Level,LightSize;
            internal double Size;
            internal bool OnScreen,Resolved,Agreement;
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
            RenderOptions.SetBitmapScalingMode(this,BitmapScalingMode.LowQuality);
            sky=new Layer(DrawStars); Children.Add(sky); Children.Add(controls);
            clock=new DispatcherTimer(DispatcherPriority.Background) { Interval=TimeSpan.FromMilliseconds(50) };
            clock.Tick+=delegate {
                double delta=elapsed.Elapsed.TotalSeconds; elapsed.Restart();
                if(pressed || hovered!=null) return;
                seconds+=Math.Min(delta,.2); UpdateView();
            };
            Loaded+=delegate { window=Window.GetWindow(this); if(window!=null) window.StateChanged+=WindowStateChanged; AnimationState(); };
            Unloaded+=delegate { if(window!=null) window.StateChanged-=WindowStateChanged; window=null; clock.Stop(); elapsed.Reset(); };
            IsVisibleChanged+=delegate { AnimationState(); };
            SizeChanged+=delegate { UpdateView(); };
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
        internal void SelectStar(string id)
        { if(selected!=id) { selected=id; UpdateView(); } }
        internal void Project(IList<DiaryPage> pages,IList<DiaryLink> paths,IDictionary<string,int> groups,string selectedId,string recentVisit,DateTime asOfUtc)
        {
            selected=selectedId; visit=recentVisit; hovered=keyboard=null;
            byId.Clear(); stars.Clear(); positionsAt=Double.NaN;
            if(sunControl==null) sunControl=Target(SunId,"人设恒星",36);
            foreach(var p in pages) {
                int color; groups.TryGetValue(p.Id,out color);
                var star=new Star { Page=p,Orbit=new DiaryOrbit(p.Id,p.Strength),Color=color%DiarySkyArt.Palette.Length,
                    Agreement=p.Agreement!=null && p.Agreement.InForce(asOfUtc) };
                stars.Add(star); byId.Add(p.Id,star);
            }
            faint=stars.Where(s=>s.Page.Strength<50).OrderBy(s=>s.Page.Strength).FirstOrDefault();
            edges=paths.Where(e=>byId.ContainsKey(e.FromId) && byId.ContainsKey(e.ToId))
                .Select(e=>new Edge { A=byId[e.FromId],B=byId[e.ToId],Link=e }).ToArray();
            clock.Interval=TimeSpan.FromMilliseconds(pages.Count>2000 ? 100 : 50);
            UpdateView();
        }
        private TranslateTransform Target(string id,string label,double size)
        {
            // The searchable diary and arrow-key navigation expose individual notes at every density.
            var move=new TranslateTransform();
            var b=DiaryWorldWindow.PlainButton(null,label,delegate { select(id); });
            b.Tag=id; b.Height=b.Width=size; b.RenderTransform=move; b.Opacity=0;
            b.GotKeyboardFocus+=delegate { keyboard=id; sky.InvalidateVisual(); };
            controls.Children.Add(b); return move;
        }
        private Size Viewport { get { return new Size(ActualWidth,ActualHeight); } }
        private DiaryCamera Camera { get { return new DiaryCamera(Viewport,yaw,pitch,zoom); } }
        private Point SunPosition { get { return new Point(ActualWidth*.5,ActualHeight*.5); } }
        private double SunRadius { get { return 6; } }
        private void UpdateView()
        { projectionDirty=true; sky.InvalidateVisual(); }

        internal void Rotate(double dx,double dy)
        {
            yaw=(yaw+dx)%(Math.PI*2); pitch=Math.Max(-Math.PI*.498,Math.Min(Math.PI*.498,pitch+dy));
            UpdateView();
        }
        internal void ZoomBy(double multiplier)
        { zoom=Math.Max(.48,Math.Min(3.2,zoom*multiplier)); UpdateView(); }
        private void UpdateProjection()
        {
            if(!projectionDirty || ActualWidth<1 || ActualHeight<1) return;
            projectionDirty=false;
            var camera=Camera;
            if(sunControl!=null) { sunControl.X=SunPosition.X-18; sunControl.Y=SunPosition.Y-18; }
            bool dense=stars.Count>1400; int cols=Math.Max(1,(int)Math.Ceiling(ActualWidth/4));
            int count=cols*Math.Max(1,(int)Math.Ceiling(ActualHeight/4));
            if(dense && cells.Length<count) { cells=new int[count]; occupiedBy=new int[count]; }
            generation++; if(generation==0) { Array.Clear(cells,0,cells.Length); generation=1; }
            bool moved=positionsAt!=seconds; positionsAt=seconds;
            for(int i=0;i<stars.Count;i++) {
                var star=stars[i];
                if(moved) star.Position=star.Orbit.At(seconds);
                star.View=camera.Project(star.Position); var p=star.View.Pixel;
                star.OnScreen=p.X>=0 && p.Y>=0 && p.X<ActualWidth && p.Y<ActualHeight;
                star.Resolved=star.OnScreen;
                if(!star.OnScreen) continue;
                double depth=Math.Max(0,Math.Min(1,(star.View.Depth+1)*.5));
                double light=depth*3.8+.9*Intensity(star.Page.Strength);
                star.Level=Math.Min(5,(int)(light+.55));
                star.LightSize=Math.Max(0,Math.Min(3,(int)(depth*2+star.Page.Strength*.007+(stars.Count<220 ? .45 : -.25)+(zoom-1)*.6)));
                star.Size=2+star.LightSize;
                if(!dense) continue;
                int cell=(int)(p.Y/4)*cols+(int)(p.X/4);
                if(cells[cell]==generation) {
                    var old=stars[occupiedBy[cell]];
                    if(star.View.Depth<=old.View.Depth) { star.Resolved=Important(star); continue; }
                    old.Resolved=Important(old);
                }
                occupiedBy[cell]=i; cells[cell]=generation;
            }
        }
        private bool Important(Star s) { return s.Page.Id==selected || s.Page.Id==hovered || s.Page.Id==keyboard; }
        internal Point ProjectedPosition(string id)
        { UpdateProjection(); return id==SunId ? SunPosition : byId[id].View.Pixel; }

        private static Point3D[] BuildDust()
        {
            var points=new Point3D[800]; var rng=new Random(12791);
            for(int i=0;i<points.Length;i++) {
                double y=2*rng.NextDouble()-1,a=rng.NextDouble()*Math.PI*2,plane=Math.Sqrt(1-y*y);
                double r=.09+Math.Pow(rng.NextDouble(),.49)*.87;
                points[i]=new Point3D(r*plane*Math.Cos(a),r*y,r*plane*Math.Sin(a));
            }
            return points;
        }
        private void DrawStars(DrawingContext dc)
        {
            if(ActualWidth<1 || ActualHeight<1) return;
            UpdateProjection();
            raster.Begin(ActualWidth,ActualHeight);
            var camera=Camera;
            // Fine, noninteractive dust gives the volume depth. Only saved pages get a luminous core.
            int grains=Math.Min(dust.Length,stars.Count*4);
            for(int i=0;i<grains;i++) {
                var grain=camera.Project(dust[i]);
                int value=(int)(12+(grain.Depth+1)*9)+(i%11);
                raster.Dust(grain.Pixel,(value<<16)|((value+5)<<8)|(value+14));
            }
            int skip=Math.Max(1,(edges.Length+149)/150);
            for(int i=0;i<edges.Length;i++) {
                var edge=edges[i]; bool important=Important(edge.A) || Important(edge.B);
                edge.Visible=(important || i%skip==0) && (edge.A.OnScreen || edge.B.OnScreen);
                if(edge.Visible) raster.Thread(edge.A.View.Pixel,edge.B.View.Pixel,edge.A.Color,important);
            }
            foreach(var star in stars) if(star.Resolved)
                raster.Dot(star.View.Pixel,star.Color,star.Level,star.LightSize,star.Agreement);
            raster.Sun(SunPosition);
            raster.Finish(); dc.DrawImage(raster.Image,new Rect(Viewport));
            if(labels) DrawLabels(dc);
            FocusStar(dc,selected); FocusStar(dc,hovered); FocusStar(dc,keyboard);
            DrawShip(dc);
        }
        private void FocusStar(DrawingContext dc,string id)
        {
            if(id==null) return;
            Star s;
            if(id==SunId) dc.DrawEllipse(null,FocusRing,SunPosition,9,9);
            else if(byId.TryGetValue(id,out s) && s.Resolved)
                dc.DrawEllipse(null,FocusRing,s.View.Pixel,s.Size+4,s.Size+4);
        }
        private void DrawShip(DrawingContext dc)
        {
            if(stars.Count==0) return;
            Star destination=null;
            if(visit!=null) byId.TryGetValue(visit,out destination);
            if(destination==null) destination=faint;
            var camera=Camera;
            Point p=camera.Project(ShipPosition(seconds,destination)).Pixel;
            Vector axis=p-camera.Project(ShipPosition(seconds-.12,destination)).Pixel;
            if(axis.LengthSquared<.000001) return;
            axis.Normalize(); Vector side=new Vector(-axis.Y,axis.X);
            dc.DrawLine(ShipPen,p+axis*4,p-axis*3+side*2.2);
            dc.DrawLine(ShipPen,p+axis*4,p-axis*3-side*2.2);
            dc.DrawLine(ShipPen,p-axis*4,p-axis*7);
        }
        private Star faint;
        private readonly List<Rect> labelBounds=new List<Rect>(40);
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
            labelBounds.Clear();
            Star current;
            if(selected!=null && byId.TryGetValue(selected,out current)) DrawTitle(dc,current);
            if(keyboard!=null && keyboard!=selected && byId.TryGetValue(keyboard,out current)) DrawTitle(dc,current);
            if(hovered!=null && hovered!=selected && hovered!=keyboard && byId.TryGetValue(hovered,out current)) DrawTitle(dc,current);
            // Labels need screen space. Bound text shaping even when thousands of notes project close together.
            int stride=Math.Max(1,(stars.Count+239)/240);
            int budget=(int)Math.Max(10,Math.Min(40,ActualWidth*ActualHeight/9000));
            for(int i=0;i<stars.Count && labelBounds.Count<budget;i+=stride) {
                var s=stars[i];
                if(!Important(s)) DrawTitle(dc,s);
            }
        }
        private void DrawTitle(DrawingContext dc,Star s)
        {
            if(!s.Resolved) return;
            if(s.Label==null) {
                string label=s.Page.Title??"";
                if(label.Length>13) label=label.Substring(0,12)+"…";
                s.Label=new FormattedText(label,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,LabelFace,11,LabelInk,VisualTreeHelper.GetDpi(this).PixelsPerDip);
            }
            Point p=s.View.Pixel; var text=s.Label;
            var box=new Rect(p.X-text.Width*.5-4,p.Y+s.Size+4,text.Width+8,text.Height+2);
            if(box.X<0 || box.Y<0 || box.Right>ActualWidth || box.Bottom>ActualHeight) return;
            foreach(var occupied in labelBounds) if(occupied.IntersectsWith(box)) return;
            dc.DrawRoundedRectangle(LabelShade,null,box,4,4);
            dc.DrawText(text,new Point(box.X+4,box.Y+1)); labelBounds.Add(box);
        }
        private string HitStar(Point p)
        {
            UpdateProjection();
            double best=Double.MaxValue, nearestDepth=Double.MinValue; string id=null;
            double sunDistance=(p-SunPosition).Length, sunRadius=SunRadius;
            foreach(var s in stars) {
                if(!s.Resolved || (sunDistance<sunRadius && s.View.Depth<0)) continue;
                double distance=(p-s.View.Pixel).Length;
                double target=stars.Count>120 ? Math.Max(5,s.Size+3) : Math.Max(12,s.Size+3);
                if(distance<=target && (distance<best || distance==best && s.View.Depth>nearestDepth)) { best=distance; nearestDepth=s.View.Depth; id=s.Page.Id; }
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
