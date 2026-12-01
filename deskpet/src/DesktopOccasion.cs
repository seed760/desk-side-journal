using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    // Store only a source key and time for attempts, even when she decides to stay quiet.
    internal sealed class OccasionAttempt
    {
        public string Key { get; set; }
        public DateTime AtUtc { get; set; }
    }

    internal sealed class DesktopOccasion
    {
        internal string Kind, Key, Fact, Memory, Binding, Cue;
        internal Dictionary<string,string> AgendaRow;
        internal ZhihuPost Post;
        internal ReadingAccess Access;
        internal int AccountRevision;
        internal const string Marker = "【这一处】";
        internal static readonly Regex Receipt = new Regex(@"\Aoccasion:(agenda|time|weather|profile):[0-9a-f]{64}\z");
        private static readonly Regex CalendarDetail = new Regex(@"(?:星期|礼拜|周)\s*(?:[一二三四五六七日天末]|工作日)|工作日|月初|月底|清晨|黎明|黄昏|正午|天亮|天黑|夜深");
        private static readonly Regex WeatherDetail = new Regex(@"雨|雪|晴|阴天|多云|雾|霜|冰雹|雷|刮风|起风|大风|放晴|阳光|气温|降温|升温");
        // A weather word can describe her taste. Only admit a personal, non-observational
        // clause in that case; a second clause claiming local conditions must still pass independently.
        private static readonly Regex WeatherPreference = new Regex(@"\A我(?:倒|也|还|挺|很|尤其|特别)?(?:喜欢|偏爱|想听)(?:听|看)?(?:细雨|小雨|大雨|雨声|雨点|雪花|雪景|晴天|雾气|雷声|阳光)(?:的声音|的样子|的味道)?\z");

        internal DesktopOccasion(string kind, string evidenceId, string fact, string memory)
        {
            Kind = kind; Fact = fact; Memory = memory;
            Key = MakeKey(kind,evidenceId);
        }

        private static string MakeKey(string kind,string id)
        {
            using (var sha = SHA256.Create())
                return "occasion:" + kind + ":" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id))).Replace("-","").ToLowerInvariant();
        }

        internal static string ProfileKey(string binding,string url)
        { return MakeKey("profile",binding+"|"+(ZhihuOfficialClient.PostKey(url) ?? url)); }

        internal static string ShortLabel(string label, int limit)
        {
            if (String.IsNullOrWhiteSpace(label) || !CompanionService.LetterMaterial(label) ||
                Regex.IsMatch(label, @"[\p{C}<>{}\[\]【】]|https?://",RegexOptions.IgnoreCase)) return null;
            return new StringInfo(label.Trim()).LengthInTextElements <= limit ? label.Trim() :
                new StringInfo(label.Trim()).SubstringByTextElements(0,limit-1) + "…";
        }

        internal string Render(string draft)
        {
            if (String.IsNullOrWhiteSpace(draft)) return null;
            int first = draft.IndexOf(Marker,StringComparison.Ordinal);
            if (first < 0 || first != draft.LastIndexOf(Marker,StringComparison.Ordinal)) return null;
            string wording = draft.Replace(Marker,"").Trim();
            // All dates, times, local conditions and task facts come from the local slot.
            // Guessed routines and reminders have no place in a voluntary letter.
            if (CalendarDetail.IsMatch(wording) ||
                Regex.IsMatch(wording,@"[0-9〇零℃°]|[一二两三四五六七八九十百]+\s*(?:[点时分度号日月]|小时)|凌晨|上午|中午|下午|晚上|深夜|半夜|早上|早晨|傍晚|午夜|今天|明天|昨天|熬夜|还醒|睡[了着觉]|没睡|早睡|晚安|起床|该睡|催|进度|做完|完成了|记得|别忘|抓紧|赶紧|快去|出门|带伞|读完|看完|刚发|刚赞|刚收藏")) return null;
            if (Regex.Split(wording,@"[，,。.!！?？；;、\r\n]+").Select(part=>part.Trim())
                .Any(part=>WeatherDetail.IsMatch(part) && !WeatherPreference.IsMatch(part))) return null;
            return CompanionService.LetterDraft(draft.Replace(Marker,Fact));
        }

        internal static List<DesktopOccasion> FromDesk(CompanionService pet, DateTime now)
        {
            var occasions = new List<DesktopOccasion>();
            if (pet.AllowsOccasion("agenda")) {
                try {
                    if (File.Exists(Path.Combine(pet.DataDirectory,"agenda.json"))) {
                        var stamp = new DateTimeOffset(now.ToUniversalTime());
                        var rows = new AgendaStore(pet.DataDirectory).Read().Where(i => !i.Done && i.DueUtc != null)
                            .OrderBy(i => i.DueUtc,StringComparer.Ordinal);
                        foreach (var item in rows) {
                            var due = AgendaStore.Parse(item.DueUtc);
                            if (due <= stamp.AddMinutes(5) || due > stamp.AddHours(24)) continue;
                            string title = ShortLabel(item.Title,22);
                            if (title == null) continue;
                            var wall = BeijingTime.At(due);
                            string day = wall.Date == BeijingTime.At(stamp).Date ? "今天" : "明天";
                            occasions.Add(new DesktopOccasion("agenda",item.Id,"手记上的「"+title+"」排在"+day+" "+wall.ToString("HH:mm",CultureInfo.InvariantCulture)+"。",
                                "一起看过手记里的一项安排。"){ Cue="手记里接下来的一项安排", AgendaRow=AgendaChat.ModelRow(item) });
                            if (occasions.Count == 6) break;
                        }
                    }
                } catch (Exception ex) { if (!Unreadable(ex)) throw; }
            }
            if (pet.AllowsOccasion("weather")) {
                try {
                    var file = new FileInfo(Path.Combine(pet.DataDirectory,"weather.json"));
                    if (file.Exists && file.Length <= 65536) {
                        var saved = new JavaScriptSerializer().Deserialize<WeatherReading>(File.ReadAllText(file.FullName,Encoding.UTF8));
                        var weather = FromWeather(saved,pet.DataDirectory,now);
                        if (weather != null) occasions.Add(weather);
                    }
                } catch (Exception ex) { if (!Unreadable(ex)) throw; }
            }
            if (pet.AllowsOccasion("time")) {
                var time = FromClock(now);
                if (time != null) occasions.Add(time);
            }
            return occasions;
        }

        private static bool Unreadable(Exception ex)
        { return ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is InvalidDataException ||
            ex is InvalidOperationException || ex is FormatException || ex is OverflowException || ex is InvalidCastException; }

        private static DesktopOccasion FromWeather(WeatherReading reading, string directory, DateTime now)
        {
            if (reading == null || !reading.Valid) return null;
            var place = reading.Place;
            if (place.Source != "manual" &&
                ((place.Source != "windows" && place.Source != "ip") || new DevicePermissions(directory).Get(DeviceFeature.Location) != true)) return null;
            var seen = reading.Observation.BeijingObservationTime();
            DateTimeOffset stored = DateTimeOffset.Parse(reading.SavedUtc,CultureInfo.InvariantCulture);
            var wall = BeijingTime.FromUtc(now);
            var city = ShortLabel(place.name,12);
            var current = reading.Observation.current;
            double temp = current.temperature_2m.Value;
            string conditions = WeatherWindow.Describe(current.weather_code.Value);
            if (!seen.HasValue || city == null || seen.Value > wall || wall-seen.Value>TimeSpan.FromHours(2) ||
                stored.UtcDateTime>now || now-stored.UtcDateTime>TimeSpan.FromHours(2) ||
                Double.IsNaN(temp) || temp < -95 || temp > 65 || conditions.Contains("代码")) return null;
            string observed = seen.Value.ToString(seen.Value.Date == wall.Date ? "HH:mm" : "M月d日 HH:mm",CultureInfo.InvariantCulture);
            string fact = city+" "+observed+" 的天气记录是"+conditions+"，"+
                temp.ToString("0.#",CultureInfo.InvariantCulture)+"℃。";
            string category = conditions.Contains("雷") ? "雷雨" : conditions.Contains("雪") ? "雪" :
                conditions.Contains("雨") ? "雨" : conditions.Contains("雾") ? "雾" : conditions.Contains("晴") ? "晴" : "阴或多云";
            return new DesktopOccasion("weather",seen.Value.ToString("yyyyMMdd",CultureInfo.InvariantCulture)+"|"+city,fact,"聊到过一条天气观测。") {
                Cue="天气页有一条观测，天气大类是"+category
            };
        }

        private static DesktopOccasion FromClock(DateTime now)
        {
            var wall = BeijingTime.FromUtc(now);
            string fact, cue;
            if (wall.Day == 1 && wall.Hour >= 8 && wall.Hour < 20) { fact = "北京的日历翻到"+wall.Month+"月了。"; cue="月初，日历翻页"; }
            else if (wall.DayOfWeek == DayOfWeek.Friday && wall.Hour >= 16 && wall.Hour < 19) { fact = "看了眼日期，今天是星期五。"; cue="周五"; }
            else if (wall.DayOfWeek == DayOfWeek.Saturday && wall.Hour >= 9 && wall.Hour < 12) { fact = "手记的日期栏换成星期六了。"; cue="周六"; }
            else if (wall.Hour == 12 && wall.Minute < 45) { fact = wall.Minute == 0 ? "北京时间正好十二点。" : "北京时间过十二点了。"; cue="午间"; }
            else return null;
            return new DesktopOccasion("time",wall.ToString("yyyyMMdd",CultureInfo.InvariantCulture),fact,"一起留意过手记上的日子。"){ Cue=cue };
        }
    }

    public sealed partial class CompanionService
    {
        internal bool CurrentOccasion(DesktopOccasion previous, DateTime now)
        {
            if (previous == null) return true;
            if (previous.Kind == "profile" && (previous.AccountRevision != Zhihu.Revision || previous.Binding != Zhihu.ReadingScope))
                return false;
            var current = previous.Kind == "profile" ? Zhihu.RecentProfileOccasions(now) : DesktopOccasion.FromDesk(this,now);
            return current.Any(o => o.Key == previous.Key && o.Fact == previous.Fact &&
                (previous.AgendaRow == null || o.AgendaRow != null && previous.AgendaRow.Count == o.AgendaRow.Count &&
                    previous.AgendaRow.All(p => o.AgendaRow.ContainsKey(p.Key) && o.AgendaRow[p.Key] == p.Value)) &&
                (previous.Access == null || o.Access != null && previous.Access.Sources.SequenceEqual(o.Access.Sources) && o.Access.WebOwner == previous.Access.WebOwner));
        }
    }
}
