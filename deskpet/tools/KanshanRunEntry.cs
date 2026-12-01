using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

[assembly: AssemblyTitle("看山快跑")]
[assembly: AssemblyProduct("看山快跑")]
[assembly: AssemblyVersion(ZhihuPet.RunnerBuild.GameVersion)]
[assembly: AssemblyFileVersion(ZhihuPet.RunnerBuild.GameVersion + ".0")]
[assembly: AssemblyInformationalVersion(ZhihuPet.RunnerBuild.GameVersion)]

namespace ZhihuPet
{
    internal static class KanshanRunEntry
    {
        [STAThread]
        private static void Main()
        {
            string folder = AppDomain.CurrentDomain.BaseDirectory;
            string app = Path.Combine(folder, "ZhihuDeskPet.exe");
            if (!File.Exists(app)) app = Path.Combine(folder, "ZhihuDeskPet-v" + RunnerBuild.PetVersion + ".exe");
            try
            {
                using (Process.Start(new ProcessStartInfo(app, "--kanshan-run") {
                    UseShellExecute = false, WorkingDirectory = folder })) { }
            }
            catch (Win32Exception)
            {
                MessageBox.Show("无法启动桌宠程序，请将看山快跑和桌宠的 EXE 保存在同一目录。", "看山快跑");
            }
        }
    }
}
