using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace ZhihuPet
{
    internal static class TrayTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static T Find<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null || root is T) return root as T;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var match = Find<T>(VisualTreeHelper.GetChild(root, i));
                if (match != null) return match;
            }
            return null;
        }

        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;

        private static void StowUsingMenu(PetWindow pet)
        {
            typeof(PetWindow).GetMethod("OpenMenu", PrivateInstance).Invoke(pet, null);
            pet.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            var menu = PresentationSource.CurrentSources.Cast<PresentationSource>()
                .Select(source => Find<ContextMenu>(source.RootVisual)).First(m => m != null && m.IsOpen);
            var item = menu.Items.OfType<MenuItem>().Single(m =>
                Convert.ToString(m.Header).StartsWith("暂时收起到托盘", StringComparison.Ordinal));
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
        }

        // Raise the same WinForms event that Explorer's notification-area click delivers.
        private static void ClickIcon(Forms.NotifyIcon icon, Forms.MouseButtons button)
        {
            var click = typeof(Forms.NotifyIcon).GetMethod("OnMouseClick", PrivateInstance);
            click.Invoke(icon, new object[] { new Forms.MouseEventArgs(button, 1, 0, 0, 0) });
        }

        [STAThread]
        internal static void Main()
        {
            try { Run(); }
            catch (Exception error)
            {
                for (; error != null; error = error.InnerException)
                    Console.Error.WriteLine(error.GetType().Name + ": " + error.Message + Environment.NewLine + error.StackTrace);
                Environment.ExitCode = 1;
            }
        }

        private static void Run()
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            string data = Path.Combine(Path.GetTempPath(), "ZhihuPet-tray-" + Guid.NewGuid().ToString("N"));
            var panel = new DeskPanel(new CompanionService("test", data))
                { Opacity = 0, ShowActivated = false, ShowInTaskbar = false };
            var pet = new PetWindow(panel, data) { Opacity = 0, ShowActivated = false, IsHitTestVisible = false };
            var icon = (Forms.NotifyIcon)typeof(PetWindow).GetField("tray", PrivateInstance).GetValue(pet);
            try
            {
                pet.Show();
                StowUsingMenu(pet);
                Check(!pet.IsVisible && icon.Visible && !app.Dispatcher.HasShutdownStarted,
                    "Stow should keep the application and notification icon alive");
                ClickIcon(icon, Forms.MouseButtons.Right);
                Check(!pet.IsVisible, "Right-click should leave the pet hidden until a command is chosen");
                ClickIcon(icon, Forms.MouseButtons.Left);
                Check(pet.IsVisible, "A single left-click on the tray icon should restore the pet");

                panel.Show();
                StowUsingMenu(pet);
                Check(!panel.IsVisible && !pet.IsVisible, "Stow should hide the notebook as well");
                icon.ContextMenuStrip.Items.Cast<Forms.ToolStripItem>()
                    .Single(i => i.Text == "叫她回来").PerformClick();
                Check(pet.IsVisible && !panel.IsVisible, "The tray menu should restore the companion alone");
                pet.Close();
                pet.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
                Check(!pet.IsVisible && icon.Visible, "Closing the pet should stow it without exiting");
                pet.Recall();
                Check(pet.IsVisible, "The second-launch recall path should also restore a hidden pet");
                pet.WindowState = WindowState.Minimized;
                ClickIcon(icon, Forms.MouseButtons.Left);
                Check(pet.WindowState == WindowState.Normal, "The tray should also restore a minimized companion");
                pet.Hide();
                pet.Cleanup();
                pet.Recall();
                Check(!pet.IsVisible && !icon.Visible, "A queued recall must not resurrect an exiting companion");
                Console.WriteLine("Tray tests passed: menu stow, single-click, context menu, recall, and shutdown.");
            }
            finally
            {
                pet.Cleanup();
                panel.ShutdownPanel();
                app.Shutdown();
                if (Directory.Exists(data)) Directory.Delete(data, true);
            }
        }
    }
}
