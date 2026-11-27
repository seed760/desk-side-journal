using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ZhihuPet
{
    internal static class Stationery
    {
        private static readonly Lazy<ResourceDictionary> styles = new Lazy<ResourceDictionary>(delegate {
            using (var stream = Art.Open("notebook.stationery.xaml"))
                return (ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream);
        });
        internal static ResourceDictionary Resources { get { return styles.Value; } }
        private static readonly Lazy<ControlTemplate> ticket = new Lazy<ControlTemplate>(TicketLabel.TemplateForButton);
        internal static ControlTemplate ActionButton
        {
            get { return SystemParameters.HighContrast ? Paper.CommonButtonSkin : ticket.Value; }
        }
    }
}
