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
        internal Rect Leaf;
        internal readonly List<Rect> Surfaces = new List<Rect>();
        internal static ImageSource CaptureInk(FrameworkElement ink)
        {
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
                dc.DrawRectangle(SnapshotBrush(ink), null, new Rect(ink.RenderSize));
            return Raster(visual, ink.RenderSize);
        }

        internal static NotebookFrame Capture(Grid host, NotebookPage[] pages)
        {
            var frame = new NotebookFrame { Size = host.RenderSize };
            if (frame.Size.Width < 1 || frame.Size.Height < 1 || pages[0].Tab.ActualWidth < 1) return null;
            var front = new DrawingVisual(); var back = new DrawingVisual();
            using (var face = front.RenderOpen())
            using (var reverse = back.RenderOpen()) {
                for (int i = pages.Length - 1; i >= 0; i--) {
                    var page = pages[i]; var mark = (NotebookTab)page.Tab.Content;
                    var paper = Bounds(page.Body, host); var sticker = Bounds(mark, host);
                    frame.Leaf = paper;
                    frame.Surfaces.Add(paper); frame.Surfaces.Add(sticker);
                    face.DrawRectangle(SnapshotBrush(page.Body), null, paper);
                    face.DrawRectangle(SnapshotBrush(mark), null, sticker);
                    face.DrawRectangle(SnapshotBrush(page.Ink), null, paper);
                }
                // The back of the bottom sheet faces out when flipping a pair of sheets.
                foreach (var page in pages) {
                    var paper = Bounds(page.Body, host); var mark = (NotebookTab)page.Tab.Content;
                    var sticker = Bounds(mark, host);
                    reverse.PushTransform(new TranslateTransform(sticker.Left, sticker.Top));
                    reverse.DrawGeometry(mark.Tint, NotebookArt.Hair, NotebookTab.Shape(sticker.Width, sticker.Height));
                    reverse.Pop();
                    reverse.DrawRoundedRectangle(Paper.ColorOf("#F6F3E9"),NotebookArt.Hair,paper,5,5);
                    reverse.DrawRectangle(NotebookArt.Grain, null, paper);
                    reverse.PushOpacity(.075);
                    reverse.DrawRectangle(SnapshotBrush(page.Ink), null, paper);
                    reverse.Pop();
                }
            }
            frame.Front = Raster(front, frame.Size); frame.Back = Raster(back, frame.Size);
            return frame;
        }
        private static Rect Bounds(FrameworkElement element, Grid host)
        { return new Rect(element.TranslatePoint(new Point(), host), element.RenderSize); }
        private static VisualBrush SnapshotBrush(FrameworkElement element)
        { return new VisualBrush(element) { Stretch = Stretch.Fill }; }
        private static BitmapSource Raster(DrawingVisual drawing, Size size)
        {
            double scale = Math.Min(1.5, Math.Min(1260 / size.Width, 920 / size.Height));
            var bitmap = new RenderTargetBitmap(Math.Max(1,(int)Math.Ceiling(size.Width*scale)),
                Math.Max(1,(int)Math.Ceiling(size.Height*scale)),96*scale,96*scale,PixelFormats.Pbgra32);
            bitmap.Render(drawing); bitmap.Freeze(); return bitmap;
        }
    }

    // Cylinder bending keeps each bookmark on the same moving surface as the text and paper.
    internal sealed class NotebookTurn : Grid
    {
        private const int Across=44, Down=16;
        internal const int BindingLayer = 40;
        private static readonly DependencyProperty AmountProperty=DependencyProperty.Register("Amount",typeof(double),
            typeof(NotebookTurn), new FrameworkPropertyMetadata(0d,delegate(DependencyObject d,DependencyPropertyChangedEventArgs e) {
                ((NotebookTurn)d).Bend((double)e.NewValue);
            }));
        private MeshGeometry3D mesh;
        private NotebookFrame frame;
        private double[] columns, rows;
        private NotebookStitches binding;
        private Action<double> shiftStack;
        private Action settled;
        private int depth;
        private int generation;
        internal bool Running { get { return mesh!=null; } }
        internal bool Backward { get; private set; }

        internal NotebookTurn() { Visibility=Visibility.Collapsed; IsHitTestVisible=false; ClipToBounds=true; }

        internal void Play(NotebookFrame moving, bool backward, int bottomDepth, Action<double> shift, Action finish)
        {
            Stop();
            if (moving == null) return;
            frame=moving; Backward=backward; depth=bottomDepth; shiftStack=shift; settled=finish;
            double w=frame.Size.Width, h=frame.Size.Height;
            var view=new Viewport3D { IsHitTestVisible=false,
                Camera=new OrthographicCamera(new Point3D(w/2,-h/2,w+h),new Vector3D(0,0,-1),new Vector3D(0,1,0),w) };
            var scene=new Model3DGroup();
            scene.Children.Add(new AmbientLight(Color.FromRgb(190,195,201)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(76,76,72),new Vector3D(.45,-.4,-1)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(59,61,66),new Vector3D(-.6,.18,1)));
            // Only triangulate paper and its tab. Fully transparent triangles otherwise
            // write depth and can punch holes in the back face as it folds over itself.
            columns=GridLines(frame.Leaf.Left,frame.Leaf.Right,Across,frame.Surfaces.SelectMany(r=>new[]{r.Left,r.Right}));
            rows=GridLines(frame.Leaf.Top,frame.Leaf.Bottom,Down,frame.Surfaces.SelectMany(r=>new[]{r.Top,r.Bottom}));
            var uv=new PointCollection(); var faces=new Int32Collection();
            for (int j=0;j<rows.Length;j++)
                for (int i=0;i<columns.Length;i++) {
                    uv.Add(new Point(columns[i]/w,rows[j]/h));
                    if (j+1==rows.Length || i+1==columns.Length) continue;
                    var center=new Point((columns[i]+columns[i+1])/2,(rows[j]+rows[j+1])/2);
                    if (!frame.Surfaces.Any(rect=>rect.Contains(center))) continue;
                    int a=j*columns.Length+i, b=a+columns.Length;
                    faces.Add(a); faces.Add(b); faces.Add(a+1);
                    faces.Add(a+1); faces.Add(b); faces.Add(b+1);
                }
            uv.Freeze(); faces.Freeze();
            mesh=new MeshGeometry3D { TextureCoordinates=uv,TriangleIndices=faces };
            scene.Children.Add(new GeometryModel3D(mesh,Material(moving.Front)) { BackMaterial=Material(moving.Back) });
            view.Children.Add(new ModelVisual3D { Content=scene }); Children.Add(view);
            binding = new NotebookStitches { Width=30, HorizontalAlignment=HorizontalAlignment.Left };
            Children.Add(binding);
            Visibility=Visibility.Visible;
            SetValue(AmountProperty,0d); Bend(0);
            int active=generation;
            var animation=new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(680)) {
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

        private static double[] GridLines(double start, double end, int count, IEnumerable<double> edges)
        {
            var lines=new SortedSet<double>(edges);
            for (int i=0;i<=count;i++) lines.Add(start+(end-start)*i/count);
            return lines.ToArray();
        }

        private void Bend(double amount)
        {
            if (!Running) return;
            shiftStack(amount);
            // Travel over the binding and return under the remaining sheets, like a spiral notebook.
            // At the hand-off the bent paper projects entirely to the left of the book.
            double travel = Backward ? 1-amount : amount;
            const double handoff = .58;
            bool below = travel > handoff;
            Panel.SetZIndex(this, below ? 1 : BindingLayer + 1);
            binding.Visibility = below ? Visibility.Collapsed : Visibility.Visible;
            double curl = below ? Math.Pow((1-travel)/(1-handoff), 1.55) : travel/handoff;
            double dx = below ? depth*NotebookPage.EdgeX : 0, dy = below ? depth*NotebookPage.EdgeY : 0;
            double w=frame.Size.Width, h=frame.Size.Height;
            double radius=Math.Max(14,Math.Min(54,w*.075));
            const double slope=-.21;
            double length=Math.Sqrt(1+slope*slope), nx=1/length, ny=-slope/length;
            double start=w-slope*h+1, finish=frame.Leaf.Left-Math.PI*radius;
            double crease=start+(finish-start)*curl;
            var positions=new Point3DCollection(rows.Length*columns.Length); var normals=new Vector3DCollection(rows.Length*columns.Length);
            foreach (double y in rows)
                foreach (double x in columns) {
                    double s=Math.Max(0,(x-crease-slope*y)/length);
                    double angle=Math.Min(Math.PI,s/radius);
                    double z=radius*(1-Math.Cos(angle));
                    double near=radius*Math.Sin(angle)-Math.Max(0,s-Math.PI*radius);
                    positions.Add(new Point3D(x+nx*(near-s)+dx,-y-ny*(near-s)-dy,z));
                    normals.Add(new Vector3D(-nx*Math.Sin(angle),ny*Math.Sin(angle),Math.Cos(angle)));
                }
            positions.Freeze(); normals.Freeze();
            mesh.Positions=positions; mesh.Normals=normals;
            if (!below) MaskBinding(positions);
        }

        private void MaskBinding(Point3DCollection vertices)
        {
            // Flat paper lies beneath the rings. Only an elevated piece of paper may cover the wire.
            var raised = new StreamGeometry { FillRule = FillRule.Nonzero };
            bool crosses = false;
            using (var path = raised.Open()) {
                var indices = mesh.TriangleIndices;
                for (int i = 0; i < indices.Count; i += 3) {
                    var a = vertices[indices[i]]; var b = vertices[indices[i+1]]; var c = vertices[indices[i+2]];
                    if (Math.Min(a.X,Math.Min(b.X,c.X)) > 31 || Math.Max(a.X,Math.Max(b.X,c.X)) < 0 ||
                        Math.Max(a.Z,Math.Max(b.Z,c.Z)) < 2) continue;
                    var p = new Point(a.X,-a.Y); var q = new Point(b.X,-b.Y); var r = new Point(c.X,-c.Y);
                    if (Vector.CrossProduct(q-p,r-p)<0) { var swap=q; q=r; r=swap; }
                    path.BeginFigure(p,true,true); path.LineTo(q,true,false); path.LineTo(r,true,false);
                    crosses=true;
                }
            }
            binding.Clip = crosses ? Geometry.Combine(new RectangleGeometry(new Rect(0,0,30,frame.Size.Height)),
                raised, GeometryCombineMode.Exclude, null) : null;
        }

        internal void Stop()
        {
            if (!Running) return;
            generation++;
            mesh=null; frame=null; columns=null; rows=null;
            BeginAnimation(AmountProperty,null);
            Children.Clear(); Clip=null;
            binding=null; shiftStack=null;
            var finish=settled; settled=null; finish();
            Visibility=Visibility.Collapsed;
        }
    }
}
