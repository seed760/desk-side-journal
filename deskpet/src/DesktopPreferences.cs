using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal enum UsageGrade { Off, Quick, Autonomous }

    internal sealed class DesktopPreferences
    {
        public double? Left { get; set; }
        public double? Top { get; set; }
        public double Size { get; set; }
        public bool Sleeping { get; set; }
        public bool CatMotionUnlocked { get; set; }
        public bool MuteKnowledge { get; set; }
        public bool MuteLetters { get; set; }
        public bool MuteAgendaLetters { get; set; }
        public bool MuteWeatherLetters { get; set; }
        public bool MuteTimeLetters { get; set; }
        public string LastJournalPage { get; set; }
        public bool MuteInterfaceSounds { get; set; }
        public bool MuteChatExpressions { get; set; }
        // v0.25.0 wrote this single flag. JavaScriptSerializer can read a write-only property
        // during migration and omits it on the next save.
        public bool QuickChatLookup { set { ModelSearch = ModelProfile = !value; } }
        public bool ModelSearch { get; set; }
        public bool ModelProfile { get; set; }
        public bool ModelImages { get; set; }
        // Older desktop.json files stored only the model choice. Their false means quick lookup.
        public bool DisablePublicSearch { get; set; }
        public bool DisableExternalImages { get; set; }
        public bool AllowPublicBrowsing { get; set; }
        internal UsageGrade SearchGrade {
            get { return Grade(!DisablePublicSearch, ModelSearch); }
            set { DisablePublicSearch = value == UsageGrade.Off; ModelSearch = value == UsageGrade.Autonomous; }
        }
        internal UsageGrade ImageGrade {
            get { return Grade(!DisableExternalImages, ModelImages); }
            set { DisableExternalImages = value == UsageGrade.Off; ModelImages = value == UsageGrade.Autonomous; }
        }
        internal UsageGrade ReadingGrade {
            get { return Grade(AllowZhihuReading, ModelReadingChoice); }
            set {
                AllowZhihuReading = value != UsageGrade.Off;
                if (AllowZhihuReading) ModelReadingChoice = value == UsageGrade.Autonomous;
            }
        }
        internal UsageGrade KnowledgeGrade {
            get { return Grade(!MuteKnowledge, ModelKnowledge); }
            set {
                MuteKnowledge = value == UsageGrade.Off;
                if (!MuteKnowledge) ModelKnowledge = value == UsageGrade.Autonomous;
            }
        }
        private static UsageGrade Grade(bool enabled, bool model)
        {
            if (!enabled) return UsageGrade.Off;
            return model ? UsageGrade.Autonomous : UsageGrade.Quick;
        }
        public bool ModelAgenda { get; set; }
        public bool IncludeChatWeather { get; set; }
        public bool IncludeChatAgenda { get; set; }
        public bool IncludeChatMemoryStars { get; set; }
        internal int ChatContextChoices {
            get { return (IncludeChatWeather ? 1 : 0) | (IncludeChatAgenda ? 2 : 0) | (IncludeChatMemoryStars ? 4 : 0); }
        }
        public bool ModelKnowledge { get; set; }
        public bool ModelBond { get; set; }
        public bool ModelInitiative { get; set; }
        public bool ModelReadingChoice { get; set; }
        internal static readonly int[] AgreementBudgets = { 480, 1200, 2400 };
        private int agreementBudgetTokens = AgreementBudgets[0];
        public int AgreementBudgetTokens {
            get { return agreementBudgetTokens; }
            set { agreementBudgetTokens = Array.IndexOf(AgreementBudgets, value) >= 0 ? value : AgreementBudgets[0]; }
        }
        // 0 leaves the round uncapped. -1 uses the user's saved page count.
        internal static readonly int[] DiaryReviewLimits = { 100, 300, 500, 0, -1 };
        private int diaryReviewLimit = 100, customDiaryReviewPages = 100;
        public int DiaryReviewLimit {
            get { return diaryReviewLimit; }
            set { diaryReviewLimit = Array.IndexOf(DiaryReviewLimits,value)>=0 ? value : 100; }
        }
        public int CustomDiaryReviewPages {
            get { return customDiaryReviewPages; }
            set { customDiaryReviewPages=value>0 ? value : 100; }
        }
        internal int ReviewPageBudget { get { return DiaryReviewLimit==-1 ? CustomDiaryReviewPages : DiaryReviewLimit; } }
        private string diaryReviewFrequency = "normal";
        public string DiaryReviewFrequency {
            get { return diaryReviewFrequency; }
            set { diaryReviewFrequency = value == "manual" || value == "fortnightly" || value == "light" || value == "frequent" ? value : "normal"; }
        }
        private int interfaceVolume = 100;
        private int? musicVolume;
        public int MusicVolumeScaleVersion { get; set; }
        public bool MusicEnabled { get; set; }
        public bool MusicWhenJournalOpen { get; set; }
        public bool MusicWhenPetVisible { get; set; }
        public int MusicVolume
        {
            get { return musicVolume ?? 25; }
            set { musicVolume = Math.Max(0, Math.Min(100, value)); }
        }
        public List<string> ExcludedMusic { get; set; }
        public Dictionary<string,int> TrackVolumes { get; set; }
        public int InterfaceVolume
        {
            get { return interfaceVolume; }
            set { interfaceVolume = Math.Max(0, Math.Min(100, value)); }
        }
        public bool AllowZhihuReading { get; set; }
        public int ReadingPace { get; set; }
        public long? SpeechRemainingTicks { get; set; }
        public long SpeechOnlineTicks { get; set; }
        public long? KnowledgeRemainingTicks { get; set; }
        public bool Topmost { get; set; }
        public DesktopPreferences()
        {
            Size = 1; Topmost = true; ReadingPace = 1;
            MusicWhenJournalOpen = MusicWhenPetVisible = true;
            ExcludedMusic = new List<string>();
            TrackVolumes = new Dictionary<string,int>();
            IncludeChatWeather = IncludeChatAgenda = IncludeChatMemoryStars = true;
            AllowPublicBrowsing = true;
            ModelSearch = ModelProfile = ModelImages = ModelAgenda = ModelKnowledge = true;
            ModelBond = ModelInitiative = ModelReadingChoice = true;
        }

        // A missing file means first launch. Existing files deserialize with the defaults of
        // their original schema, including music off and reading paused when those fields are absent.
        private static DesktopPreferences FirstLaunch()
        {
            return new DesktopPreferences {
                Size = 0.80, InterfaceVolume = 16, MusicEnabled = true, MusicVolume = 41,
                ExcludedMusic = new List<string> { "新叶替枝头醒来" },
                AllowZhihuReading = true, ReadingPace = 2, ModelKnowledge = false,
                DiaryReviewFrequency = "light", DiaryReviewLimit = 500
            };
        }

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
                if (result.MusicVolumeScaleVersion == 0 && result.musicVolume.HasValue) {
                    // The old 0-100 scale now occupies the first fifth of the slider.
                    int previous = result.MusicVolume;
                    result.MusicVolume = (previous + 2) / 5;
                }
                if (result.ExcludedMusic == null) result.ExcludedMusic = new List<string>();
                if (result.TrackVolumes == null) result.TrackVolumes = new Dictionary<string,int>();
                if (result.Size != 0.65 && result.Size != 0.80 && result.Size != 1.25) result.Size = 1;
                if (result.ReadingPace < 0 || result.ReadingPace > 2) result.ReadingPace = 1;
                if (result.SpeechRemainingTicks < 0 || result.SpeechRemainingTicks > TimeSpan.FromHours(2).Ticks)
                    result.SpeechRemainingTicks = null;
                if (result.KnowledgeRemainingTicks < 0 || result.KnowledgeRemainingTicks > TimeSpan.FromHours(2).Ticks)
                    result.KnowledgeRemainingTicks = null;
                return result;
            }
            catch (FileNotFoundException) { return FirstLaunch(); }
            catch (DirectoryNotFoundException) { return FirstLaunch(); }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }

        public void Save(string dir)
        {
            MusicVolumeScaleVersion = 1;
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "desktop.json");
            string temp = file + ".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
            if (File.Exists(file)) File.Replace(temp, file, null);
            else File.Move(temp, file);
        }

        // The pet and journal share this live instance. Publish the user's new choice
        // only after its complete combination (permission and mode) is safely on disk.
        internal void SaveChoice(string directory, Action<DesktopPreferences> change)
        {
            var next = (DesktopPreferences)MemberwiseClone();
            change(next);
            next.Save(directory);
            change(this);
        }
    }

    public sealed partial class CompanionService
    {
        internal bool AllowsOccasion(string kind)
        {
            return AllowsOccasion(kind,false);
        }

        internal bool AllowsOccasion(string kind,bool automatic)
        {
            var prefs = DesktopPreferences.Read(DataDirectory);
            if (prefs == null || prefs.MuteLetters) return false;
            switch (kind) {
                case "agenda": return !prefs.MuteAgendaLetters && (!automatic || prefs.IncludeChatAgenda);
                case "weather": return !prefs.MuteWeatherLetters && (!automatic || prefs.IncludeChatWeather);
                case "time": return !prefs.MuteTimeLetters;
                default: return false;
            }
        }
    }
}
