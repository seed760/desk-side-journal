using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZhihuPet
{
    internal static class MinigameSticker
    {
        internal static Image Draw(string kind)
        {
            var art = new DrawingGroup();
            using (var d = art.Open())
            {
                var ink = new Pen(Paper.Ink, 1.5) { LineJoin = PenLineJoin.Round,
                    StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                var cloth = kind == "fight" || kind == "flowers" ? "#F8E5DF" :
                    kind == "run" || kind == "foxtail" ? "#E1EFE7" : kind == "coffee" || kind == "medal" ? "#F9ECD1" : "#DFEBF7";
                d.DrawRoundedRectangle(Paper.ColorOf(cloth), null, new Rect(0, 0, 44, 44), 11, 11);
                Action<string, Brush> shape = (path, fill) => d.DrawGeometry(fill, ink, Geometry.Parse(path));
                switch (kind)
                {
                    case "chess":
                        shape("M10,10 L33,10 Q35,10 35,13 L33,33 Q33,35 30,35 L10,33 Q8,33 8,30 Z", Paper.White);
                        shape("M18,11 L16,33 M27,11 L25,34 M9,18 L34,19 M9,26 L34,27 M20,20 L23,24 M24,20 L20,24", null);
                        d.DrawEllipse(null, ink, new Point(29,14.5), 2.1, 2.1);
                        break;
                    case "fight":
                        shape("M12,25 Q8,20 10,16 Q11,14 13,16 L15,18 L14,14 Q13,10 16,10 Q18,9 19,13 Q18,8 21,8 Q23,8 24,12 Q24,8 27,10 L30,15 Q31,13 33,15 Q36,20 32,26 L28,30 L19,32 Z", Paper.ColorOf("#EBAC9F"));
                        shape("M16,28 L28,26 L31,32 L19,36 Z", Paper.White);
                        shape("M12,17 Q13,20 18,22 M20,32 L25,31", null);
                        break;
                    case "run":
                        shape("M11,18 L17,16 Q19,21 23,20 L26,17 Q28,17 28,23 L34,25 Q37,26 36,30 L31,33 L12,32 Q8,31 10,27 Z", Paper.ColorOf("#B2D8C6"));
                        shape("M10,27 Q14,30 23,29 L35,27 M20,19 L18,22 M24,20 L22,23 M7,16 L11,15 M5,21 L8,20", null);
                        break;
                    case "foxtail":
                        shape("M14,35 Q23,27 27,12 M17,31 Q13,26 14,23 Q19,25 19,28 M20,26 Q26,22 29,23 Q26,27 21,28", Paper.ColorOf("#97BDA0"));
                        shape("M24,19 Q21,15 26,9 Q29,6 31,8 Q33,11 29,17 Q26,21 24,19 Z", Paper.ColorOf("#C6BB80"));
                        shape("M25,17 L28,13", null);
                        break;
                    case "flowers":
                        shape("M22,12 Q25,6 29,10 Q32,13 28,17 Q36,16 35,21 Q34,25 28,24 Q32,30 27,32 Q23,34 21,27 Q17,33 13,30 Q10,27 15,23 Q8,23 9,18 Q10,14 17,16 Q14,9 18,9 Q21,8 22,12 Z", Paper.ColorOf("#ECC2C7"));
                        d.DrawEllipse(Paper.ColorOf("#F4D38A"), ink, new Point(22,20), 4, 4);
                        break;
                    case "coffee":
                        shape("M28,17 Q38,14 35,22 Q34,25 29,25", Paper.White);
                        shape("M10,16 Q19,14 30,16 L28,26 Q26,31 20,31 Q13,31 12,26 Z", Paper.White);
                        shape("M10,33 Q22,36 32,32 M17,12 Q14,10 17,7 M23,12 Q20,9 24,6", null);
                        break;
                    case "medal":
                        shape("M15,23 L13,36 L19,33 L22,37 L24,23 M23,23 L28,36 L30,32 L35,32 L29,21", Paper.ColorOf("#AAC2DA"));
                        d.DrawEllipse(Paper.ColorOf("#F5D58F"), ink, new Point(22,18), 10, 10);
                        shape("M22,12 L24,16 L28,17 L25,20 L25,24 L21,22 L17,23 L18,19 L15,16 L20,16 Z", Paper.White);
                        break;
                }
            }
            art.Freeze();
            return new Image { Source = new DrawingImage(art), Width = 44, Height = 44, Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        }
    }
}
