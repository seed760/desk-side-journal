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
        public string LastJournalPage { get; set; }
        public bool MuteInterfaceSounds { get; set; }
        public bool MuteChatExpressions { get; set; }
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
            string file = Path.Combine(dir, "desktop.json");
            if (!File.Exists(file)) return new DesktopPreferences();
            try
            {
                var result = new JavaScriptSerializer().Deserialize<DesktopPreferences>(File.ReadAllText(file));
                if (result == null) return new DesktopPreferences();
                if (result.Size != 0.80 && result.Size != 1.25) result.Size = 1;
                if (result.ReadingPace < 0 || result.ReadingPace > 2) result.ReadingPace = 1;
                if (result.SpeechRemainingTicks < 0 || result.SpeechRemainingTicks > TimeSpan.FromHours(2).Ticks)
                    result.SpeechRemainingTicks = null;
                if (result.KnowledgeRemainingTicks < 0 || result.KnowledgeRemainingTicks > TimeSpan.FromHours(2).Ticks)
                    result.KnowledgeRemainingTicks = null;
                return result;
            }
            catch (IOException) { return new DesktopPreferences(); }
            catch (ArgumentException) { return new DesktopPreferences(); }
            catch (InvalidOperationException) { return new DesktopPreferences(); }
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
}
