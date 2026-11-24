using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace ZhihuPet
{
    internal static class FontTests
    {
        private const string Sample = "说点什么…读书笔记，语音设置、专注与天气。";

        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        private static IEnumerable<GlyphRunDrawing> GlyphRuns(Drawing drawing)
        {
            var run = drawing as GlyphRunDrawing;
            if (run != null) yield return run;
            var group = drawing as DrawingGroup;
            if (group != null)
                foreach (var child in group.Children)
                    foreach (var item in GlyphRuns(child)) yield return item;
        }

        [STAThread]
        public static void Main()
        {
            // This runs from a standalone test EXE in a temporary folder with no font sidecar.
            var app = new Application();
            try
            {
                var face = new Typeface(Paper.Face, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
                GlyphTypeface glyphs;
                Check(face.TryGetGlyphTypeface(out glyphs) && glyphs.FontUri.Scheme == "pack" &&
                    glyphs.FontUri.AbsolutePath.EndsWith("/fonts/chillroundf.ttf", StringComparison.OrdinalIgnoreCase),
                    "Chat face must resolve inside the running binary");
                Check(Sample.All(ch => glyphs.CharacterToGlyphMap.ContainsKey(ch)),
                    "Every character in the chat sample must be present");
                var formatted = new FormattedText(Sample, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                    face, 16, Brushes.Black, 1.0);
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen()) context.DrawText(formatted, new Point(0, 0));
                var runs = GlyphRuns(visual.Drawing).ToList();
                Check(runs.Count > 0 && runs.All(r => r.GlyphRun.GlyphTypeface.FontUri == glyphs.FontUri),
                    "WPF must draw the simplified Chinese sample with the bundled face");
                using (var license = new StreamReader(Art.Open("ChillRound.LICENSE.txt")))
                {
                    var text = license.ReadToEnd();
                    Check(text.Contains("ChillType") && text.Contains("SIL OPEN FONT LICENSE Version 1.1"),
                        "Portable EXE must include upstream font copyright and license");
                }
                Console.WriteLine("Font tests passed: embedded ChillRoundF, actual simplified Chinese glyph runs and upstream OFL.");
            }
            finally { app.Shutdown(); }
        }
    }
}
