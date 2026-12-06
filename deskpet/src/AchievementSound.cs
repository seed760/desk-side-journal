using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using Microsoft.Win32;

namespace ZhihuPet
{
    internal static class AchievementSound
    {
        internal static IEnumerable<string> SteamDirectories()
        {
            var paths=new List<string>();
            foreach (var key in new[]{"HKEY_CURRENT_USER\\Software\\Valve\\Steam",
                "HKEY_LOCAL_MACHINE\\Software\\WOW6432Node\\Valve\\Steam","HKEY_LOCAL_MACHINE\\Software\\Valve\\Steam"}) {
                try {paths.Add(Registry.GetValue(key,key.StartsWith("HKEY_CURRENT_USER") ? "SteamPath" : "InstallPath",null) as string);}
                catch (SecurityException) {} catch (UnauthorizedAccessException) {} catch (IOException) {}
            }
            string programFiles=Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!String.IsNullOrEmpty(programFiles)) paths.Add(Path.Combine(programFiles,"Steam"));
            return paths.Where(path=>!String.IsNullOrWhiteSpace(path)).Distinct(StringComparer.OrdinalIgnoreCase);
        }

        internal static InterfaceAudio.Clip Load(IEnumerable<string> directories)
        {
            foreach (var dir in directories) {
                try {
                    if (!Path.IsPathRooted(dir)) continue;
                    string path=Path.GetFullPath(Path.Combine(dir,"steamui","sounds","deck_ui_achievement_toast.wav"));
                    if (path.StartsWith(@"\\",StringComparison.Ordinal) || !File.Exists(path)) continue;
                    using (var source=File.OpenRead(path)) return InterfaceAudio.ReadPcm(source);
                }
                catch (Exception ex) {
                    if (!(ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException ||
                        ex is ArgumentException || ex is NotSupportedException || ex is SecurityException)) throw;
                }
            }
            // A short original bell arpeggio for installations without Steam's desktop cue.
            const int rate=22050;
            var notes=new[]{659.25,830.61,987.77};
            var data=new byte[rate*2];
            for (int i=0;i<rate;i++) {
                double time=(double)i/rate, sample=0;
                for (int n=0;n<notes.Length;n++) {
                    double age=time-.13*n;
                    if (age<0) continue;
                    double phase=2*Math.PI*notes[n]*age;
                    sample+=Math.Min(1,age/.008)*Math.Exp(-age*8)*(Math.Sin(phase)+.18*Math.Sin(2*phase));
                }
                short value=(short)(sample*5500*Math.Min(1,(1-time)/.04));
                data[2*i]=(byte)value; data[2*i+1]=(byte)(value>>8);
            }
            return new InterfaceAudio.Clip(data,1,rate);
        }
    }
}
