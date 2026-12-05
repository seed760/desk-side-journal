using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    // A whole cloud is one WPF image. All frames reuse the same background, point kernels and pixel buffer.
    internal sealed class DiarySkyArt
    {
        internal static readonly Color[] Palette={
            Color.FromRgb(102,226,235), Color.FromRgb(114,173,254), Color.FromRgb(246,154,197),
            Color.FromRgb(137,240,204), Color.FromRgb(184,161,251), Color.FromRgb(244,192,151)
        };
        private const int LightLevels=6, Sizes=4;
        private static readonly PixelLight[,,] lights=new PixelLight[Palette.Length,LightLevels,Sizes];
        private static readonly PixelLight[,,] agreementLights=new PixelLight[Palette.Length,LightLevels,Sizes];
        private static readonly PixelLight sun=new PixelLight(Color.FromRgb(255,205,147),1.15,3.45,16);

        static DiarySkyArt()
        {
            for(int c=0;c<Palette.Length;c++)
                for(int level=0;level<LightLevels;level++)
                    for(int s=0;s<Sizes;s++) {
                        lights[c,level,s]=new PixelLight(Palette[c],.38+.20*level,.88+.43*s,4+s*2);
                        agreementLights[c,level,s]=new PixelLight(Palette[c],.72+.14*level,.78+.24*s,8+s*2,true);
                    }
        }

        private sealed class PixelLight
        {
            internal readonly int Radius,Size;
            internal readonly int[] Values;
            internal PixelLight(Color color,double gain,double core,int radius,bool cross=false)
            {
                Radius=radius; Size=radius*2+1; Values=new int[Size*Size];
                for(int y=-radius;y<=radius;y++) for(int x=-radius;x<=radius;x++) {
                    double d=x*x+y*y;
                    double center=Math.Exp(-d/(core*core*.95));
                    double halo=.33*Math.Exp(-d/(core*core*4.2))+.075*Math.Exp(-d/(core*core*15));
                    double tinted=gain*(center*.85+halo), white=gain*center*.25;
                    if(cross) {
                        // Each ray tapers to one pixel at the tip. Keep the hue of its connected stars.
                        double along=Math.Max(Math.Abs(x),Math.Abs(y)), across=Math.Min(Math.Abs(x),Math.Abs(y));
                        double taper=1-along/(radius+1);
                        double ray=taper*taper*Math.Exp(-across*across/(.25+.7*taper*taper));
                        tinted+=gain*ray*.92; white+=gain*ray*.26;
                    }
                    int r=(int)Math.Min(255,tinted*color.R+white*255);
                    int g=(int)Math.Min(255,tinted*color.G+white*255);
                    int b=(int)Math.Min(255,tinted*color.B+white*255);
                    Values[(y+radius)*Size+x+radius]=(r<<16)|(g<<8)|b;
                }
            }
        }
        private int[] background, pixels;
        private int width,height;
        private double scaleX,scaleY;
        internal WriteableBitmap Image { get; private set; }

        internal void Begin(double viewWidth,double viewHeight)
        {
            // One working pixel per DIP at a normal window size; cap the buffer on very large monitors.
            double density=Math.Min(1,Math.Min(1200/viewWidth,900/viewHeight));
            int w=Math.Max(1,(int)Math.Round(viewWidth*density)),h=Math.Max(1,(int)Math.Round(viewHeight*density));
            scaleX=w/viewWidth; scaleY=h/viewHeight;
            if(width!=w || height!=h) {
                width=w; height=h; pixels=new int[w*h]; background=new int[w*h];
                Image=new WriteableBitmap(w,h,96,96,PixelFormats.Bgr32,null);
                MakeNight();
            }
            Array.Copy(background,pixels,pixels.Length);
        }
        private void MakeNight()
        {
            int seed=2136281;
            for(int y=0,k=0;y<height;y++) {
                double dy=(y-height*.5)/Math.Min(width,height);
                for(int x=0;x<width;x++,k++) {
                    double dx=(x-width*.5)/Math.Min(width,height);
                    double bloom=Math.Max(0,1-4.1*(dx*dx+dy*dy));
                    bloom=bloom*bloom;
                    seed=unchecked(seed*1664525+1013904223);
                    double grain=((uint)seed>>30)*.29;
                    int r=(int)(7+5*bloom+grain),g=(int)(8+7*bloom+grain),b=(int)(22+16*bloom+grain);
                    background[k]=(r<<16)|(g<<8)|b;
                }
            }
            var random=new Random(62452);
            for(int i=0;i<width*height/2700;i++) {
                int pixel=random.Next(background.Length),brightness=random.Next(10,28);
                background[pixel]+=brightness*0x010101;
            }
        }
        private static int Add(int destination,int light)
        {
            int r=Math.Min(255,(destination>>16)+(light>>16));
            int g=Math.Min(255,((destination>>8)&255)+((light>>8)&255));
            int b=Math.Min(255,(destination&255)+(light&255));
            return (r<<16)|(g<<8)|b;
        }
        private void Stamp(Point p,PixelLight light)
        {
            int left=(int)Math.Round(p.X*scaleX)-light.Radius,top=(int)Math.Round(p.Y*scaleY)-light.Radius;
            int x0=Math.Max(0,-left),x1=Math.Min(light.Size,width-left);
            int y0=Math.Max(0,-top),y1=Math.Min(light.Size,height-top);
            if(x1<=x0) return;
            for(int y=y0;y<y1;y++) {
                int target=(top+y)*width+left+x0,source=y*light.Size+x0;
                for(int x=x0;x<x1;x++,source++,target++) {
                    int color=light.Values[source];
                    if(color!=0) pixels[target]=Add(pixels[target],color);
                }
            }
        }
        internal void Dot(Point p,int color,int level,int size,bool agreement)
        { Stamp(p,agreement ? agreementLights[color,level,size] : lights[color,level,size]); }
        internal void Sun(Point p) { Stamp(p,sun); }
        internal void Dust(Point p,int light)
        {
            int x=(int)(p.X*scaleX), y=(int)(p.Y*scaleY);
            if((uint)x<(uint)width && (uint)y<(uint)height) pixels[y*width+x]=Add(pixels[y*width+x],light);
        }
        internal void Thread(Point from,Point to,int color,bool emphasis)
        {
            double x=from.X*scaleX,y=from.Y*scaleY,dx=to.X*scaleX-x,dy=to.Y*scaleY-y;
            double start=0,end=1;
            if(!Clip(-dx,x,ref start,ref end)||!Clip(dx,width-1-x,ref start,ref end)||
               !Clip(-dy,y,ref start,ref end)||!Clip(dy,height-1-y,ref start,ref end)) return;
            int steps=(int)Math.Ceiling(Math.Max(Math.Abs(dx),Math.Abs(dy))*(end-start));
            if(steps<1) return;
            x+=dx*start; y+=dy*start; dx*= (end-start)/steps; dy*= (end-start)/steps;
            int weight=emphasis ? 3 : 11;
            var c=Palette[color]; int ink=((c.R/weight)<<16)|((c.G/weight)<<8)|(c.B/weight);
            for(int i=0;i<=steps;i++) {
                int ix=(int)(x+.5),iy=(int)(y+.5);
                if((uint)ix<(uint)width && (uint)iy<(uint)height) {
                    int at=iy*width+ix;
                    pixels[at]=Add(pixels[at],ink);
                }
                x+=dx; y+=dy;
            }
        }
        private static bool Clip(double p,double q,ref double start,ref double end)
        {
            if(p==0) return q>=0;
            double r=q/p;
            if(p<0) start=Math.Max(r,start); else end=Math.Min(r,end);
            return start<=end;
        }
        internal void Finish()
        { Image.WritePixels(new Int32Rect(0,0,width,height),pixels,width*4,0); }
    }
}
