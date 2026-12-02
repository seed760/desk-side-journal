using System;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed class DesktopPreferences
    {
        public double? Left { get; set; }
        public double? Top { get; set; }
        public double Size { get; set; }
        public bool Sleeping { get; set; }
        public bool MuteKnowledge { get; set; }
        public bool MuteLetters { get; set; }
        public bool MuteAgendaLetters { get; set; }
        public bool MuteWeatherLetters { get; set; }
        public bool MuteTimeLetters { get; set; }
        public string LastJournalPage { get; set; }
        public bool MuteInterfaceSounds { get; set; }
        public bool MuteChatExpressions { get; set; }
        public bool QuickChatLookup { get; set; }
        private int interfaceVolume = 100;
        public int InterfaceVolume
        {
            get { return interfaceVolume; }
            set { interfaceVolume = Math.Max(0, Math.Min(100, value)); }
        }
        public bool AllowZhihuReading { get; set; }
        public int ReadingPace { get; set; }
        public long? SpeechRemainingTicks { get; set; }
        public long? KnowledgeRemainingTicks { get; set; }
        public bool Topmost { get; set; }
        public DesktopPreferences() { Size = 1; Topmost = true; ReadingPace = 1; }

        public static DesktopPreferences Load(string dir)
        {
            return Read(dir) ?? new DesktopPreferences();
        }

        // Optional letter sources pause when a saved preference cannot be read.
        internal static DesktopPreferences Read(string dir)
        {
            try {
                var result = new JavaScriptSerializer().Deserialize<DesktopPreferences>(File.ReadAllText(Path.Combine(dir, "desktop.json")));
                if (result == null) return null;
                if (result.Size != 0.80 && result.Size != 1.25) result.Size = 1;
                if (result.ReadingPace < 0 || result.ReadingPace > 2) result.ReadingPace = 1;
                if (result.SpeechRemainingTicks < 0 || result.SpeechRemainingTicks > TimeSpan.FromHours(2).Ticks)
                    result.SpeechRemainingTicks = null;
                if (result.KnowledgeRemainingTicks < 0 || result.KnowledgeRemainingTicks > TimeSpan.FromHours(2).Ticks)
                    result.KnowledgeRemainingTicks = null;
                return result;
            }
            catch (FileNotFoundException) { return new DesktopPreferences(); }
            catch (DirectoryNotFoundException) { return new DesktopPreferences(); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        public void Save(string dir)
        {
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "desktop.json");
            string temp = file + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }
    }

    public sealed partial class CompanionService
    {
        internal bool AllowsOccasion(string kind)
        {
            var prefs = DesktopPreferences.Read(DataDirectory);
            if (prefs == null || prefs.MuteLetters) return false;
            switch (kind) {
                case "agenda": return !prefs.MuteAgendaLetters;
                case "weather": return !prefs.MuteWeatherLetters;
                case "time": return !prefs.MuteTimeLetters;
                default: return false;
            }
        }
    }
}
