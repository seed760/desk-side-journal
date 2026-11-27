using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace ZhihuPet
{
    // Draw the notches in device-independent units so a short button and a wide one
    // have the same cut edge. The transparent areas reveal the actual sheet below.
    internal sealed class TicketLabel : Border
    {
        private static readonly Brush Shadow = Paper.ColorOf("#7191A5");
        private static readonly Brush Highlight = Paper.ColorOf("#65FFFFFF");
        private static readonly Pen Perforation = new Pen(Paper.ColorOf("#8795ADC0"), .9)
            { DashStyle = new DashStyle(new[] { 1.0, 2.0 }, 0) };
        private static readonly Pen Gleam = new Pen(Highlight, .8);
        public TicketLabel() { IsHitTestVisible = false; }

        private static StreamGeometry Outline(double w, double h, double cut)
        {
            var outline = new StreamGeometry();
            double mid = h / 2;
            using (var path = outline.Open())
            {
                path.BeginFigure(new Point(1,4), true, true);
                path.QuadraticBezierTo(new Point(1,1),new Point(4,1),true,true);
                path.LineTo(new Point(w-cut,1),true,false); path.LineTo(new Point(w-1,cut),true,false);
                path.LineTo(new Point(w-1,mid-2.3),true,false);
                path.QuadraticBezierTo(new Point(w-4.8,mid),new Point(w-1,mid+2.3),true,true);
                path.LineTo(new Point(w-1,h-3),true,false);
                path.QuadraticBezierTo(new Point(w-1,h-1),new Point(w-4,h-1),true,true);
                path.LineTo(new Point(cut,h-1),true,false); path.LineTo(new Point(1,h-cut),true,false);
                path.LineTo(new Point(1,mid+2.3),true,false);
                path.QuadraticBezierTo(new Point(4.8,mid),new Point(1,mid-2.3),true,true);
            }
            outline.Freeze(); return outline;
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 8 || h < 8) return;
            if (BorderThickness.Left == 0)
            {
                dc.DrawRoundedRectangle(Background, null, new Rect(0,0,w,h), 5,5);
                return;
            }
            w -= 1; h -= 2;
            var outline = Outline(w,h,Math.Min(5,h/4));
            dc.PushTransform(new TranslateTransform(1,2));
            dc.DrawGeometry(Shadow,null,outline); dc.Pop();
            dc.DrawGeometry(Background, new Pen(BorderBrush,1), outline);
            if (w < 38) return;
            dc.DrawLine(Perforation,new Point(7,4),new Point(7,h-4));
            dc.DrawLine(Perforation,new Point(w-7,4),new Point(w-7,h-4));
            dc.DrawLine(Gleam,new Point(10,3),new Point(w-10,3));
        }
        internal static ControlTemplate TemplateForButton()
        {
            var layout = new FrameworkElementFactory(typeof(Grid), "Layout");
            // Transparent fill keeps the cutaway corners inside the button's pointer target.
            layout.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            var face = new FrameworkElementFactory(typeof(TicketLabel), "Face");
            foreach (var dp in new[] { BackgroundProperty, BorderBrushProperty, BorderThicknessProperty })
                face.SetBinding(dp,new Binding(dp.Name) { RelativeSource = RelativeSource.TemplatedParent });
            layout.AppendChild(face);
            var text = new FrameworkElementFactory(typeof(ContentPresenter));
            text.SetValue(ContentPresenter.RecognizesAccessKeyProperty,true);
            text.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
            text.SetValue(HorizontalAlignmentProperty,HorizontalAlignment.Center);
            text.SetBinding(MarginProperty,new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
            layout.AppendChild(text);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = layout };
            foreach (var state in new[] { IsMouseOverProperty, IsKeyboardFocusedProperty }) {
                var active = new Trigger { Property = state, Value = true };
                active.Setters.Add(new Setter(BorderBrushProperty, Paper.Blue, "Face")); template.Triggers.Add(active);
            }
            var press = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            press.Setters.Add(new Setter(RenderTransformProperty,new TranslateTransform(0,1),"Layout"));
            template.Triggers.Add(press);
            var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(OpacityProperty,.48,"Layout")); template.Triggers.Add(disabled);
            return template;
        }
    }
}
