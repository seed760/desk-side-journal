using System;
using System.Windows;
using System.Windows.Media;

namespace ZhihuPet
{
    // Paper inserts used on the timer and game pages. Their WPF controls sit above the drawing.
    internal static class NotebookInserts
    {
        internal static readonly DrawingBrush Ruled = RuleSheet();
        internal static readonly DrawingImage Board = DrawBoard();
        internal static readonly DrawingImage Cross = Mark(true), Circle = Mark(false);

        private static DrawingBrush RuleSheet()
        {
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                dc.DrawRectangle(Paper.White, null, new Rect(0, 0, 20, 25));
                dc.DrawLine(new Pen(Paper.ColorOf("#E2EAF0"), .7), new Point(0, 24.5), new Point(20, 24.5));
            }
            var brush = new DrawingBrush(group) { Viewport = new Rect(0, 0, 20, 25),
                ViewportUnits = BrushMappingMode.Absolute, TileMode = TileMode.Tile };
            brush.Freeze(); return brush;
        }

        private static DrawingImage DrawBoard()
        {
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                dc.DrawRoundedRectangle(Paper.White, null, new Rect(0, 0, 264, 264), 8, 8);
                var dot = Paper.ColorOf("#C6D7E7");
                for (int y = 9; y < 264; y += 13)
                    for (int x = 9; x < 264; x += 13) dc.DrawEllipse(dot, null, new Point(x,y), .7, .7);
                var pen = new Pen(Paper.ColorOf("#7899B4"), 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                foreach (string line in new[] { "M90,5 Q85,92 88,181 L86,258", "M176,6 Q173,170 178,257",
                    "M5,89 Q119,85 258,89", "M6,176 Q145,179 258,175" })
                    dc.DrawGeometry(null, pen, Geometry.Parse(line));
            }
            var image = new DrawingImage(group); image.Freeze(); return image;
        }
        private static DrawingImage Mark(bool cross)
        {
            var stroke = new Pen(cross ? Paper.Blue : Paper.Coral, 3.4) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var ink = Geometry.Parse(cross ? "M8,5 Q22,19 38,37 M37,6 Q20,22 6,37" :
                "M29,6 C15,1 4,12 5,25 C6,39 20,43 31,36 C44,27 41,10 28,6");
            var image = new DrawingImage(new GeometryDrawing(null, stroke, ink)); image.Freeze(); return image;
        }
    }

    internal sealed class TimerDial : FrameworkElement
    {
        private int seconds = -1, total;
        internal void SetTime(int remaining, int duration)
        {
            if (seconds == remaining && total == duration) return;
            seconds = remaining; total = duration; InvalidateVisual();
        }
        private static Point At(int step, double radius)
        {
            double angle = (step / 60.0) * Math.PI * 2 - Math.PI / 2;
            return new Point(106 + Math.Cos(angle) * radius, 106 + Math.Sin(angle) * radius);
        }
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            var rim = new Pen(Paper.Line, 1.2);
            dc.DrawEllipse(Paper.White, rim, new Point(106,106), 99, 99);
            dc.DrawEllipse(null, new Pen(Paper.BlueTint, 1), new Point(106,106), 83, 83);
            var dark = new Pen(Paper.Blue, 2.6);
            var faint = new Pen(Paper.Line, 1.6);
            var major = new Pen(Paper.Ink, 2.8);
            int ticks = total <= 0 ? 0 : (int)Math.Ceiling(60.0 * seconds / total);
            for (int i=0; i<60; i++) dc.DrawLine(i >= ticks ? faint : i % 5 == 0 ? major : dark,
                At(i, i % 5 == 0 ? 84 : 88), At(i, 94));
            dc.DrawEllipse(Paper.ColorOf("#CC8463"), null, At(ticks, 94), 3.7, 3.7);
        }
    }
}
