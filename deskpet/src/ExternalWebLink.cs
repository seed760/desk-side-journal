using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace ZhihuPet
{
    internal static class ExternalWebLink
    {
        private sealed class Handoff
        {
            internal string Address;
            internal readonly Stopwatch Age = Stopwatch.StartNew();
        }

        private static readonly DependencyProperty LastHandoff = DependencyProperty.RegisterAttached(
            "LastHandoff", typeof(Handoff), typeof(ExternalWebLink), new PropertyMetadata(null));

        internal static void Bind(Button link, string url, string directory, Action<string> launch = null)
        {
            SetOptions(link, url, directory);
            link.Click += delegate { Open(Window.GetWindow(link), url, directory, launch); };
        }

        internal static void Bind(Hyperlink link, string url, string directory, Action<string> launch = null)
        {
            SetOptions(link, url, directory);
            link.Click += delegate(object sender, RoutedEventArgs e) {
                e.Handled = true;
                Open(Window.GetWindow(link), url, directory, launch);
            };
        }

        private static void SetOptions(DependencyObject link, string url, string directory)
        {
            string address = ZhihuOutboundLink.Destination(url);
            if (!PublicWebsiteAddress.Allowed(address)) return;
            var menu = new ContextMenu();
            var here = new MenuItem { Header = "在手记中打开" };
            here.Click += delegate { OpenHere(Window.GetWindow(link), address, directory); };
            menu.Items.Add(here);
            var copy = new MenuItem { Header = "复制网址" };
            copy.Click += delegate {
                try { Clipboard.SetText(address); }
                catch (ExternalException) { OpenHere(Window.GetWindow(link), address, directory); }
            };
            menu.Items.Add(copy);
            ContextMenuService.SetContextMenu(link, menu);
            ToolTipService.SetToolTip(link, address + "\n若浏览器没有出现，再点一次可在手记中打开。右键可复制网址。");
        }

        internal static void Open(Window owner, string url, string directory, Action<string> launch = null)
        {
            string address = ZhihuOutboundLink.Destination(url);
            if (!PublicWebsiteAddress.Allowed(address)) return;
            var prior = owner == null ? null : owner.GetValue(LastHandoff) as Handoff;
            if (prior != null && prior.Address == address && prior.Age.Elapsed < TimeSpan.FromSeconds(30)) {
                OpenHere(owner, address, directory);
                return;
            }
            try {
                if (owner != null) owner.SetValue(LastHandoff, new Handoff { Address = address });
                if (launch != null) launch(address);
                else OpenSystem(address);
            }
            catch (Exception ex) {
                if (!(ex is Win32Exception || ex is InvalidOperationException || ex is System.IO.IOException ||
                    ex is UnauthorizedAccessException || ex is System.Security.SecurityException)) throw;
                OpenHere(owner, address, directory);
            }
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int AssocQueryStringW(uint flags, uint value, string association, string extra,
            StringBuilder output, ref uint length);

        internal static void OpenSystem(string address)
        {
            if (!PublicWebsiteAddress.Allowed(address)) throw new ArgumentException("需要有效的公开网页地址。");
            // OpenWith can accept a shell request even when no browser handles the protocol.
            const uint isProtocol = 0x1000, progId = 20;
            var id = new StringBuilder(512);
            uint size = (uint)id.Capacity;
            int hr = AssocQueryStringW(isProtocol, progId, new Uri(address).Scheme, null, id, ref size);
            if (hr == unchecked((int)0x80070483) || (hr == 0 && id.ToString().Equals("Undecided", StringComparison.OrdinalIgnoreCase)))
                throw new Win32Exception(1155);
            using (Process.Start(new ProcessStartInfo(new Uri(address).AbsoluteUri) { UseShellExecute = true })) { }
        }

        internal static void OpenHere(Window owner, string url, string directory)
        {
            string address = ZhihuOutboundLink.Destination(url);
            if (!PublicWebsiteAddress.Allowed(address)) return;
            var existing = Application.Current.Windows.OfType<ExternalWebWindow>()
                .FirstOrDefault(w => w.Owner == owner && w.InitialAddress == address);
            if (existing != null) {
                if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
                existing.Activate();
                return;
            }
            var page = new ExternalWebWindow(directory, address);
            if (owner != null && owner.IsVisible) page.Owner = owner;
            page.Show();
            page.Activate();
        }
    }
}
