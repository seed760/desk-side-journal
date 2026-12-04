using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    internal static class DiarySkyArt
    {
        internal static readonly string[] Palette={"#9FDFFA","#C2B7FF","#FFBE99","#A0BFFF","#F9ACCA","#94E2CA"};
        private static readonly Brush[,] bodies=new Brush[Palette.Length,6];
        internal static readonly Brush Sun;
        internal static readonly Brush Ship;
        internal static readonly Brush[] Dust={Solid("#5575A4"),Solid("#9E8BB3"),Solid("#C1A193"),Solid("#A0C7D8")};
        internal static readonly Brush[] Dots=new Brush[Palette.Length];
        internal static readonly Pen[] Threads=new Pen[Palette.Length],BrightThreads=new Pen[Palette.Length];
        internal static readonly Pen Focus=Stroke(Solid("#E7F7FF"),1);
        internal static readonly Pen Guide=Stroke(Solid("#426886A2"),.72);
        private static BitmapSource clouds;

        static DiarySkyArt()
        {
            for (int i=0;i<Palette.Length;i++) {
                var color=(Color)ColorConverter.ConvertFromString(Palette[i]);
                Dots[i]=Solid(color);
                Threads[i]=Stroke(Solid(Color.FromArgb(75,color.R,color.G,color.B)),.82);
                BrightThreads[i]=Stroke(Solid(Color.FromArgb(203,color.R,color.G,color.B)),1.25);
                for(int kind=0;kind<6;kind++) bodies[i,kind]=MakeBody(color,kind);
            }
            Sun=MakeSun();
            var drawing=new DrawingGroup();
            using(var d=drawing.Open()) {
                d.DrawGeometry(Solid("#A6E8F7"),null,Geometry.Parse("M-2,-1 L-13,-2 -7,1 -14,3 -2,2Z"));
                d.DrawGeometry(Solid("#E2F5FF"),Stroke(Solid("#98B2D4"),.55),Geometry.Parse("M-3,-4 L8,0 -5,5 -2,.7Z"));
                d.DrawGeometry(Solid("#7395BC"),null,Geometry.Parse("M8,0 L-5,5 -2,.7Z"));
            }
            Ship=Sprite(drawing,new Rect(-14,-7,24,14));
        }

        private static SolidColorBrush Solid(Color c) { var b=new SolidColorBrush(c); b.Freeze(); return b; }
        internal static SolidColorBrush Solid(string value) { return Solid((Color)ColorConverter.ConvertFromString(value)); }
        private static Pen Stroke(Brush b,double size) { var p=new Pen(b,size); p.Freeze(); return p; }
        private static Color Blend(Color a,Color b,double t)
        { return Color.FromRgb((byte)(a.R+(b.R-a.R)*t),(byte)(a.G+(b.G-a.G)*t),(byte)(a.B+(b.B-a.B)*t)); }
        private static Color Alpha(Color c,byte a) { return Color.FromArgb(a,c.R,c.G,c.B); }
        private static Brush Halo(Color color,byte alpha)
        {
            var b=new RadialGradientBrush();
            b.GradientStops.Add(new GradientStop(Alpha(color,alpha),0));
            b.GradientStops.Add(new GradientStop(Alpha(color,(byte)(alpha*.44)),.32));
            b.GradientStops.Add(new GradientStop(Alpha(color,(byte)(alpha*.09)),.68));
            b.GradientStops.Add(new GradientStop(Alpha(color,0),1)); b.Freeze(); return b;
        }
        private static Brush Sprite(DrawingGroup art,Rect bounds)
        {
            art.Freeze(); var b=new DrawingBrush(art) {ViewboxUnits=BrushMappingMode.Absolute,Viewbox=bounds,Stretch=Stretch.Fill};
            b.Freeze(); return b;
        }
        internal static int KindIndex(string kind)
        {
            switch(kind) { case "promise":return 1; case "preference":return 2; case "interest":return 3;
                case "plan":return 4; case "reflection":return 5; default:return 0; }
        }
        internal static Brush Body(int color,int kind) { return bodies[color,kind]; }
        private static Brush Sphere(Color color)
        {
            var b=new RadialGradientBrush {GradientOrigin=new Point(.32,.21),Center=new Point(.45,.35),RadiusX=.69,RadiusY=.75};
            b.GradientStops.Add(new GradientStop(Blend(color,Colors.White,.93),0));
            b.GradientStops.Add(new GradientStop(Blend(color,Colors.White,.46),.24));
            b.GradientStops.Add(new GradientStop(color,.55));
            b.GradientStops.Add(new GradientStop(Blend(color,Color.FromRgb(27,38,69),.76),1));
            b.Freeze(); return b;
        }
        private static Brush MakeBody(Color c,int kind)
        {
            var art=new DrawingGroup(); var origin=new Point(); var bright=Solid(Blend(c,Colors.White,.57));
            using(var d=art.Open()) {
                d.DrawEllipse(Halo(c,138),null,origin,3.8,3.8);
                if(kind==2 || kind==3) {
                    d.PushTransform(new RotateTransform(-23));
                    d.DrawEllipse(null,Stroke(Solid(Alpha(c,166)),.15),origin,1.9,.56); d.Pop();
                }
                if(kind==1 || kind==5) {
                    d.DrawGeometry(Solid(Alpha(c,140)),null,Geometry.Parse("M0,-2.4 Q.15,-.3 1.95,0 Q.22,.17 0,2.35 Q-.16,.29 -1.95,0 Q-.2,-.22 0,-2.4Z"));
                }
                d.DrawEllipse(Sphere(c),Stroke(Solid(Alpha(c,191)),.08),origin,1,1);
                if(kind==2 || kind==3) {
                    d.PushTransform(new RotateTransform(-23));
                    d.DrawGeometry(null,Stroke(bright,.14),Geometry.Parse("M-1.88,0 C-1.75,.72 1.68,.77 1.9,0"));
                    d.Pop();
                }
                if(kind==4) d.DrawEllipse(bright,null,new Point(1.39,-.82),.23,.23);
            }
            return Sprite(art,new Rect(-3.8,-3.8,7.6,7.6));
        }
        private static Brush MakeSun()
        {
            var art=new DrawingGroup(); var amber=Color.FromRgb(255,185,110); var origin=new Point();
            using(var d=art.Open()) {
                d.DrawEllipse(Halo(amber,139),null,origin,6,6);
                d.DrawEllipse(Halo(Color.FromRgb(255,213,156),173),null,origin,2.55,2.55);
                var flare=Solid("#72FFE4BB");
                d.PushTransform(new RotateTransform(-14));
                d.DrawEllipse(Halo(amber,112),null,origin,5.3,.72);
                d.DrawGeometry(flare,null,Geometry.Parse("M-4.7,0 C-.65,-.08 -.12,-.28 0,-2.82 C.1,-.34 .48,-.1 4.7,0 C.56,.1 .09,.26 0,2.82 C-.1,.33 -.58,.08 -4.7,0Z")); d.Pop();
                var surface=new RadialGradientBrush { GradientOrigin=new Point(.31,.31) };
                surface.GradientStops.Add(new GradientStop(Colors.White,0));
                surface.GradientStops.Add(new GradientStop(Color.FromRgb(255,247,209),.54));
                surface.GradientStops.Add(new GradientStop(Color.FromRgb(255,210,137),.9));
                surface.GradientStops.Add(new GradientStop(Color.FromRgb(255,187,114),1));
                d.DrawEllipse(surface,Stroke(Solid("#FAFFF2CA"),.055),origin,1,1);
                d.DrawEllipse(null,Stroke(Solid("#8AFFCE8F"),.035),origin,1.19,1.19);
                var rng=new Random(124);
                for(int i=0;i<55;i++) {
                    double a=rng.NextDouble()*Math.PI*2,r=Math.Sqrt(rng.NextDouble())*.93;
                    d.DrawEllipse(Solid(i%2==0 ? "#24DB945A" : "#39FFFDEA"),null,
                        new Point(Math.Cos(a)*r,Math.Sin(a)*r),.025+rng.NextDouble()*.035,.017+rng.NextDouble()*.025);
                }
            }
            return Sprite(art,new Rect(-6,-6,12,12));
        }
        internal static void Stamp(DrawingContext dc,Brush sprite,Point p,double radius)
        { dc.DrawRectangle(sprite,null,new Rect(p.X-radius,p.Y-radius,radius*2,radius*2)); }

        // Build the distant interstellar dust once. No external images or runtime downloads.
        private static double Noise(int x,int y)
        {
            unchecked { uint h=(uint)x*374761393u+(uint)y*668265263u+39097089u;
                h=(h^(h>>13))*1274126177u; return (h^(h>>16))*(1.0/UInt32.MaxValue); }
        }
        private static double Grain(double x,double y)
        {
            int i=(int)Math.Floor(x),j=(int)Math.Floor(y);
            double u=x-i,v=y-j; u=u*u*(3-2*u); v=v*v*(3-2*v);
            double a=Noise(i,j)*(1-u)+Noise(i+1,j)*u,b=Noise(i,j+1)*(1-u)+Noise(i+1,j+1)*u;
            return a+(b-a)*v;
        }
        internal static BitmapSource Nebula()
        {
            if(clouds!=null) return clouds;
            const int w=840,h=520; var pixels=new byte[w*h*4];
            for(int y=0,k=0;y<h;y++) for(int x=0;x<w;x++,k+=4) {
                double u=x/(double)w,v=y/(double)h;
                double coarse=Grain(u*5+13,v*4+25),mid=Grain(u*16+coarse*3,v*11+8-coarse*3);
                double fine=Grain(u*44+mid*3,v*31-mid*4),detail=Grain(u*102+3,v*72);
                double offset=v-(.90-.78*u+.075*Math.Sin(u*7+1))+.25*(coarse-.5)+.074*(mid-.5);
                double band=Math.Exp(-offset*offset*29),ridge=Math.Exp(-Math.Pow((offset-.08)*15,2));
                double cloud=band*(.18+coarse*.41+mid*.26+fine*.15);
                double gas=Math.Max(0,(coarse*.38+mid*.33+fine*.2+detail*.09-.39))*band;
                double lane=Math.Exp(-Math.Pow((offset+.005+.054*(fine-.5))*37,2))*(.2+.8*mid);
                double lavender=.2+.8*u,edge=1-.31*Math.Min(1,Math.Pow((u-.52)*1.6,2)+Math.Pow((v-.5)*1.4,2));
                double r=(5+cloud*(10+lavender*25)+gas*66+ridge*mid*6)*(1-lane*.55);
                double g=(10+cloud*(30-lavender*7)+gas*57+ridge*mid*9)*(1-lane*.48);
                double b=(25+cloud*(37+lavender*13)+gas*78+ridge*mid*11)*(1-lane*.39);
                double dither=(Noise(x,y)-.5)*2;
                pixels[k]=(byte)(b*edge+dither);pixels[k+1]=(byte)(g*edge+dither);pixels[k+2]=(byte)(r*edge+dither);pixels[k+3]=255;
            }
            clouds=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);clouds.Freeze();return clouds;
        }
    }
}
