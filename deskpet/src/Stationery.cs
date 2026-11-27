using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZhihuPet
{
    internal static class Stationery
    {
        internal const string ButtonKey = "Notebook.ActionButton";
        private static readonly Lazy<ResourceDictionary> styles = new Lazy<ResourceDictionary>(delegate {
            using (var stream = Art.Open("notebook.stationery.xaml"))
                return (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream);
        });
        internal static ResourceDictionary Resources { get { return styles.Value; } }
        private static readonly Lazy<ControlTemplate> ticket = new Lazy<ControlTemplate>(TicketLabel.TemplateForButton);
        private static FontFamily Embedded(string family)
        {
            return new FontFamily(System.IO.Packaging.PackUriHelper.Create(new Uri("application:///")),
                "./fonts/#" + family + ", ./fonts/#ChillRoundF, Microsoft YaHei UI, Segoe UI Emoji");
        }
        internal sealed class Lettering
        {
            internal readonly string Id, Label;
            internal readonly FontFamily Family;
            internal Lettering(string id, string label, FontFamily family)
            { Id = id; Label = label; Family = family; }
        }
        internal static readonly Lettering[] Fonts = {
            new Lettering("mixed", "课堂混排（原版）", null),
            new Lettering("wangxing", "猫啃忘形圆", Embedded("MaoKenWangXingYuan")),
            new Lettering("longcang", "寒蝉龙藏楷书", Embedded("ChillLongCangKaiShu")),
            new Lettering("smile", "喜脉喜欢体", Paper.Smile),
            new Lettering("zhuyuan", "猫啃珠圆体", Paper.Zhuyuan),
            new Lettering("round", "寒蝉全圆体", Paper.Round)
        };
        internal static FontFamily SelectedFont { get; private set; }
        internal static Lettering Font(string id)
        { return Array.Find(Fonts, f => f.Id == id) ?? Fonts[0]; }
        internal static ControlTemplate ButtonFace(string id)
        {
            return id == "ticket" && !SystemParameters.HighContrast
                ? ticket.Value : Paper.CommonButtonSkin;
        }
        internal static void Apply(DesktopPreferences preferences)
        {
            SelectedFont = Font(preferences.JournalFont).Family;
            var app = Application.Current;
            if (app == null) return;
            app.Resources["Notebook.Font.Title"] = Paper.TitleFace;
            app.Resources["Notebook.Font.Face"] = Paper.Face;
            app.Resources["Notebook.Font.Hand"] = Paper.Hand;
            app.Resources["Notebook.Font.Body"] = Paper.BodyFace;
            app.Resources[ButtonKey] = ButtonFace(preferences.JournalButtons);
        }
    }
}
