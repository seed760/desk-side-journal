using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace ZhihuPet
{
    internal static class DesktopBalloon
    {
        // Only the stock is translucent. Keep the ink and interactive links fully legible.
        internal static readonly Brush Speech = Paper.ColorOf("#AAFFFEFA");
        internal static readonly Brush Knowledge = Paper.ColorOf("#ABEAF6FF");
        internal static readonly Brush Reminder = Paper.ColorOf("#AEFFF4DC");
        internal static readonly Brush Outline = Paper.ColorOf("#A58DAFC3");
        internal static readonly FontFamily Face = new FontFamily(
            System.IO.Packaging.PackUriHelper.Create(new Uri("application:///")),
            "./fonts/#NaikaiFont, ./fonts/#ChillRoundF, Microsoft YaHei UI, Segoe UI Emoji");

        internal static void Lettering(FrameworkElement element)
        {
            element.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, Face);
            element.SetValue(System.Windows.Documents.TextElement.FontWeightProperty, FontWeights.Light);
        }
        internal static void Frame(Border card, Brush fill, CornerRadius corners)
        {
            card.Background = fill; card.BorderBrush = Outline;
            card.BorderThickness = new Thickness(1); card.CornerRadius = corners;
            card.Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1,
                Color = Color.FromRgb(50,79,103), Opacity = .15 };
        }
    }
}
