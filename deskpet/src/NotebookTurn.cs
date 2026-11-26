using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace ZhihuPet
{
    // A snapshot belongs only to the duration of a turn. Interactive controls stay on the actual page.
    internal sealed class NotebookFrame
    {
        internal ImageSource Front, Back;
        internal Size Size;
        internal Rect Leaf, Tab;
        internal static NotebookFrame Capture(Grid host, FrameworkElement leaf, Button bookmark)
        {
            var mark = (NotebookTab)bookmark.Content;
            var result = new NotebookFrame { Size = host.RenderSize,
                Leaf = new Rect(leaf.TranslatePoint(new Point(),host),leaf.RenderSize),
                Tab = new Rect(mark.TranslatePoint(new Point(),host),mark.RenderSize) };
            if (result.Size.Width < 1 || result.Size.Height < 1 || result.Tab.Width < 1) return null;
            // A maximized 4K window still animates with at most a pair of modest-sized textures.
            double scale = Math.Min(1.5,Math.Min(1260 / result.Size.Width, 920 / result.Size.Height));
            var drawing = new DrawingVisual();
            using (var dc=drawing.RenderOpen()) {
                dc.DrawRectangle(SnapshotBrush(mark),null,result.Tab);
                dc.DrawRectangle(SnapshotBrush(leaf),null,result.Leaf);
            }
            result.Front = Raster(drawing,result.Size,scale);
            using (var dc=drawing.RenderOpen()) {
                dc.PushTransform(new TranslateTransform(result.Tab.Left,result.Tab.Top));
                dc.DrawGeometry(mark.Tint,NotebookArt.Hair,NotebookTab.Shape(result.Tab.Width,result.Tab.Height));
                dc.Pop();
                dc.DrawRoundedRectangle(Paper.ColorOf("#F9F7EE"),NotebookArt.Hair,result.Leaf,5,5);
                dc.PushOpacity(.09);
                dc.DrawImage(result.Front,new Rect(result.Size)); dc.Pop();
            }
            result.Back = Raster(drawing,result.Size,scale);
            return result;
        }

        private static VisualBrush SnapshotBrush(FrameworkElement element)
        {
            // Relative bounds strip the live element's layout offset, including the leaf's margin.
            return new VisualBrush(element) { Stretch=Stretch.Fill };
        }

        private static BitmapSource Raster(DrawingVisual drawing, Size size, double scale)
        {
            var bitmap = new RenderTargetBitmap(Math.Max(1,(int)Math.Ceiling(size.Width*scale)),
                Math.Max(1,(int)Math.Ceiling(size.Height*scale)),96*scale,96*scale,PixelFormats.Pbgra32);
            bitmap.Render(drawing); bitmap.Freeze(); return bitmap;
        }
    }

    // Cylinder bending keeps each bookmark on the same moving surface as the text and paper.
    internal sealed class NotebookTurn : Grid
    {
        private const int Across=44, Down=16;
        private static readonly DependencyProperty AmountProperty=DependencyProperty.Register("Amount",typeof(double),
            typeof(NotebookTurn), new FrameworkPropertyMetadata(0d,delegate(DependencyObject d,DependencyPropertyChangedEventArgs e) {
                ((NotebookTurn)d).Bend((double)e.NewValue);
            }));
        private MeshGeometry3D mesh;
        private NotebookFrame frame;
        private double[] columns, rows;
        private Button hiddenTab;
        private NotebookTab arrivingTab;
        private int generation;
        internal bool Running { get { return mesh!=null; } }
        internal bool Backward { get; private set; }

        internal NotebookTurn() { Visibility=Visibility.Collapsed; IsHitTestVisible=false; ClipToBounds=true; }

        internal void Play(NotebookFrame moving, NotebookFrame underneath, bool backward, Button tab, NotebookTab destination)
        {
            Stop();
            if (moving == null) return;
            frame=moving; Backward=backward;
            double w=frame.Size.Width, h=frame.Size.Height;
            Clip=new RectangleGeometry(new Rect(frame.Leaf.Left,0,w-frame.Leaf.Left,h));
            if (underneath!=null) Children.Add(new Image { Source=underneath.Front, Stretch=Stretch.Fill });
            var view=new Viewport3D { IsHitTestVisible=false,
                Camera=new OrthographicCamera(new Point3D(w/2,-h/2,w+h),new Vector3D(0,0,-1),new Vector3D(0,1,0),w) };
            var scene=new Model3DGroup();
            scene.Children.Add(new AmbientLight(Color.FromRgb(190,195,201)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(76,76,72),new Vector3D(.45,-.4,-1)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(59,61,66),new Vector3D(-.6,.18,1)));
            // Only triangulate paper and its tab. Fully transparent triangles otherwise
            // write depth and can punch holes in the back face as it folds over itself.
            columns=GridLines(frame.Leaf.Left,frame.Leaf.Right,Across,frame.Tab.Left,frame.Tab.Right);
            rows=GridLines(frame.Leaf.Top,frame.Leaf.Bottom,Down,frame.Tab.Top,frame.Tab.Bottom);
            var uv=new PointCollection(); var faces=new Int32Collection();
            for (int j=0;j<rows.Length;j++)
                for (int i=0;i<columns.Length;i++) {
                    uv.Add(new Point(columns[i]/w,rows[j]/h));
                    if (j+1==rows.Length || i+1==columns.Length) continue;
                    var center=new Point((columns[i]+columns[i+1])/2,(rows[j]+rows[j+1])/2);
                    if (!frame.Leaf.Contains(center) && !frame.Tab.Contains(center)) continue;
                    int a=j*columns.Length+i, b=a+columns.Length;
                    faces.Add(a); faces.Add(b); faces.Add(a+1);
                    faces.Add(a+1); faces.Add(b); faces.Add(b+1);
                }
            uv.Freeze(); faces.Freeze();
            mesh=new MeshGeometry3D { TextureCoordinates=uv,TriangleIndices=faces };
            scene.Children.Add(new GeometryModel3D(mesh,Material(moving.Front)) { BackMaterial=Material(moving.Back) });
            view.Children.Add(new ModelVisual3D { Content=scene }); Children.Add(view);
            hiddenTab=tab; hiddenTab.Opacity=0;
            if (!backward) {
                // The destination becomes the exposed bookmark as the old sheet leaves the stack.
                arrivingTab=destination; arrivingTab.Selected=false; arrivingTab.InvalidateVisual();
            }
            Visibility=Visibility.Visible;
            double start=Backward ? 1 : 0, end=1-start;
            SetValue(AmountProperty,start); Bend(start);
            int active=generation;
            var animation=new DoubleAnimation(start,end,TimeSpan.FromMilliseconds(480)) {
                EasingFunction=new SineEase { EasingMode=EasingMode.EaseInOut } };
            animation.Completed+=delegate { if (active==generation) Stop(); };
            BeginAnimation(AmountProperty,animation);
        }

        private static Material Material(ImageSource image)
        {
            var brush=new ImageBrush(image) { Stretch=Stretch.Fill, ViewportUnits=BrushMappingMode.Absolute,
                Viewport=new Rect(0,0,1,1) };
            brush.Freeze();
            var fill=new DiffuseMaterial(brush); fill.Freeze(); return fill;
        }

        private static double[] GridLines(double start, double end, int count, double tabStart, double tabEnd)
        {
            var lines=new SortedSet<double> { tabStart, tabEnd };
            for (int i=0;i<=count;i++) lines.Add(start+(end-start)*i/count);
            return lines.ToArray();
        }

        private void Bend(double amount)
        {
            if (!Running) return;
            double w=frame.Size.Width, h=frame.Size.Height;
            double radius=Math.Max(14,Math.Min(54,w*.075));
            const double slope=-.21;
            double length=Math.Sqrt(1+slope*slope), nx=1/length, ny=-slope/length;
            double start=w-slope*h+1, finish=frame.Leaf.Left-Math.PI*radius;
            double crease=start+(finish-start)*amount;
            var positions=new Point3DCollection(rows.Length*columns.Length); var normals=new Vector3DCollection(rows.Length*columns.Length);
            foreach (double y in rows)
                foreach (double x in columns) {
                    double s=Math.Max(0,(x-crease-slope*y)/length);
                    double angle=Math.Min(Math.PI,s/radius);
                    double z=radius*(1-Math.Cos(angle));
                    double near=radius*Math.Sin(angle)-Math.Max(0,s-Math.PI*radius);
                    positions.Add(new Point3D(x+nx*(near-s),-y-ny*(near-s),z));
                    normals.Add(new Vector3D(-nx*Math.Sin(angle),ny*Math.Sin(angle),Math.Cos(angle)));
                }
            positions.Freeze(); normals.Freeze();
            mesh.Positions=positions; mesh.Normals=normals;
        }

        internal void Stop()
        {
            if (!Running) return;
            generation++;
            mesh=null; frame=null; columns=null; rows=null;
            BeginAnimation(AmountProperty,null);
            Children.Clear(); Clip=null;
            hiddenTab.Opacity=1; hiddenTab=null;
            if (arrivingTab!=null) {
                arrivingTab.Selected=true; arrivingTab.InvalidateVisual(); arrivingTab=null;
            }
            Visibility=Visibility.Collapsed;
        }
    }
}
