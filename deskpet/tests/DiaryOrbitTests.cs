using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace ZhihuPet
{
    internal static class DiaryOrbitTests
    {
        private static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
        private static void Layout(Window w)
        { w.UpdateLayout(); w.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate {})); w.UpdateLayout(); }
        private static void Preview(DiarySky sky,string name)
        {
            string path=Environment.GetEnvironmentVariable("ZHIHUDESKPET_ORBIT_PREVIEW");
            if(String.IsNullOrEmpty(path)) return;
            Directory.CreateDirectory(path);
            var image=new RenderTargetBitmap((int)Math.Ceiling(sky.ActualWidth),(int)Math.Ceiling(sky.ActualHeight),96,96,PixelFormats.Pbgra32);
            image.Render(sky);
            var png=new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(image));
            using(var output=File.Create(Path.Combine(path,name+".png"))) png.Save(output);
        }
        [STAThread] public static int Main()
        {
            var app=new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown }; Window window=null;
            try {
                var size=new Size(900,560); var camera=new DiaryCamera(size,.22,.41,1);
                var turned=new DiaryCamera(size,1.4,.41,1);
                var near=camera.Project(new Point3D(0,0,.9)); var far=camera.Project(new Point3D(0,0,-.9));
                Check(near.Perspective>far.Perspective && near.Depth>far.Depth,"Front and rear have different depth and scale.");
                Check((turned.Project(new Point3D(0,0,.9)).Pixel-near.Pixel).Length>20,"Rotating reveals another face.");
                var orbit=new DiaryOrbit("night",61); var repeat=new DiaryOrbit("night",61);
                Check(orbit.At(0)==repeat.At(0) && orbit.At(1)!=orbit.At(0) && orbit.At(2).Y!=orbit.At(0).Y,
                    "An actual tilted orbit advances and restarts in a stable orientation.");
                Check(new DiaryOrbit("outer",35).Radius>new DiaryOrbit("inner",95).Radius,"Recollection strength defines physical distance.");
                var pinned=Enumerable.Range(0,100).Select(i=>new DiaryOrbit("old-"+i,100).Radius).ToArray();
                Check(pinned.Max()-pinned.Min()>.10,"Older notes pinned at the same strength occupy different orbital lanes.");
                string opened=null; DiaryLink selectedLink=null;
                var sky=new DiarySky(id=>opened=id,e=>selectedLink=e);
                window=new Window {Content=sky,Width=960,Height=620,ShowActivated=false,ShowInTaskbar=false,
                    WindowStartupLocation=WindowStartupLocation.Manual,Left=-14000,Top=0};
                var pages=new List<DiaryPage>(); var links=new List<DiaryLink>();
                string[] kinds={"promise","experience","interest","preference","plan","reflection"};
                string[] titles={"等你的第一场雪","书里的蓝色","那天我们在海边","路边的橘猫","一起等天亮","车票的背面","风吹过窗台","散步的小路"};
                for(int i=0;i<24;i++) pages.Add(new DiaryPage {Id="orbital-"+i,Title=titles[i%8]+i,Kind=kinds[i%6],Strength=(i*27+43)%100});
                foreach(var pair in new[]{new[]{0,5},new[]{5,2},new[]{3,7},new[]{2,11},new[]{13,18},new[]{16,19}})
                    links.Add(new DiaryLink {FromId=pages[pair[0]].Id,ToId=pages[pair[1]].Id});
                sky.Project(pages,links,DiarySky.ColorGroups(pages,links),null,null); window.Show(); Layout(window);
                Check(!sky.ShowLabels,"New worlds start without captions.");
                var background=new RenderTargetBitmap(4,4,96,96,PixelFormats.Pbgra32); background.Render(sky);
                byte[] skyPixel=new byte[4]; background.CopyPixels(new Int32Rect(1,1,1,1),skyPixel,4,0);
                Check(skyPixel[3]==255 && skyPixel[0]>skyPixel[2],"The star field is backed by a painted dark-blue sky from its first frame.");
                Preview(sky,"orbit-wide");
                var middle=sky.ProjectedPosition(DiarySky.SunId);
                var page=pages.Where(x=>(sky.ProjectedPosition(x.Id)-middle).Length>50).OrderByDescending(x=>
                    pages.Where(y=>y!=x).Min(y=>(sky.ProjectedPosition(x.Id)-sky.ProjectedPosition(y.Id)).LengthSquared)).First();
                var point=sky.ProjectedPosition(page.Id); sky.BeginTrack(point); sky.EndTrack(point);
                Check(opened==page.Id,"A click picks the notebook that was actually drawn.");
                opened=null; sky.BeginTrack(point); sky.Track(point+new Vector(65,40)); sky.EndTrack(point+new Vector(65,40));
                Check(opened==null && (sky.ProjectedPosition(page.Id)-point).Length>3,"Dragging from a star rotates and does not open it.");
                var before=sky.ProjectedPosition(page.Id); sky.ZoomBy(1.3); var after=sky.ProjectedPosition(page.Id);
                Check((after-middle).Length>(before-middle).Length,"Zoom changes projected positions.");
                sky.ShowLabels=true; Layout(window); Check(sky.ShowLabels,"Eye state reaches the live renderer.");
                sky.ActivateAt(middle); Check(opened==DiarySky.SunId,"The fixed persona star can be opened.");
                sky.ZoomBy(1/1.3); opened=null;
                var pairPages=pages.Take(2).ToList();
                var onlyLink=new DiaryLink {FromId=pairPages[0].Id,ToId=pairPages[1].Id};
                var pairLinks=new List<DiaryLink>{onlyLink};
                sky.Project(pairPages,pairLinks,DiarySky.ColorGroups(pairPages,pairLinks),null,null); Layout(window);
                var a=sky.ProjectedPosition(onlyLink.FromId); var b=sky.ProjectedPosition(onlyLink.ToId);
                sky.ActivateAt(a+(b-a)*.45);
                Check(selectedLink==onlyLink,"Projected connection opens its own evidence.");
                for(int i=24;i<1600;i++) pages.Add(new DiaryPage {Id="orbital-"+i,Title="星 "+i,Strength=i%100});
                sky.Project(pages,links,DiarySky.ColorGroups(pages,links),null,null); Layout(window);
                var last=sky.ProjectedPosition("orbital-1599");
                Check(!Double.IsNaN(last.X) && ((Canvas)sky.Children[sky.Children.Count-1]).Children.Count<=128,
                    "A large universe retains every orbit without creating thousands of buttons.");
                sky.Visibility=Visibility.Hidden; Layout(window); Check(!sky.Animating,"A hidden universe releases the animation timer.");
                sky.Visibility=Visibility.Visible; Layout(window); window.Close(); Check(!sky.Animating,"Closing releases the animation timer.");
                Console.WriteLine("Orbital sky passed: stable 3D coordinates, parallax, motion, click/drag, zoom, identity, edge, captions, large world and timer lifetime.");
                return 0;
            } catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { if(window!=null && window.IsVisible) window.Close(); app.Shutdown(); }
        }
    }
}
