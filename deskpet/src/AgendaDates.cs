using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal static class AgendaDates
    {
        private const string Number = @"[零〇一二两三四五六七八九十\d]{1,3}";
        private const string CalendarDate = @"(?<!\d)(?:(?<y>\d{4})[-/.年])?(?<m>\d{1,2})(?:[-/.月])(?<d>\d{1,2})(?:日|号)?(?!\d)";
        private const string RelativeDay = @"大后天|后天|明天|明早|明晚|明晨|今天|今晚|今早|今日|明日|(?<week>下下|下个|下|这|本)?(?:周|星期|礼拜)(?<w>[一二三四五六日天])";
        private const string TimeOfDay = @"(?<period>凌晨|早上|上午|中午|下午|傍晚|晚上|晚间|今晚|明晚|明早)?\s*(?:(?<h>\d{1,2})[:：](?<min>\d{2})|(?<h>" + Number + @")[点时](?:(?<half>半)|(?<min>" + Number + @")分?)?)";
        private static readonly Regex Calendar = new Regex(CalendarDate);
        private static readonly Regex Relative = new Regex(RelativeDay);
        private static readonly Regex Clock = new Regex(TimeOfDay);
        private static readonly Regex EndOfWork = new Regex(@"下班(?:之)?前|下班时");
        private const string ElapsedPart = @"(?<n>\d{1,4}|[零〇一二两三四五六七八九十]{1,3}|半)\s*(?:个(?<half>半)?)?\s*(?<unit>小时|钟头|分钟|秒钟|星期|周|天|秒)";
        private static readonly Regex Elapsed = new Regex(@"^(?:(?:请|麻烦|帮我|帮忙|你|在|再过|过|从现在起|从现在开始|提醒我|提醒一下我)\s*)*(?<amount>(?:" + ElapsedPart + @"\s*){1,3})(?:以|之)?后\s*[，,、]?\s*(?:提醒(?:我|一下我)?\s*)?");
        private static readonly Regex Part = new Regex(ElapsedPart);
        private const string Prefix = @"^(?:(?:请|麻烦|帮我|在|再过|过|从现在起|从现在开始|分别|提醒一下我|提醒我)\s*)*";
        private const string Join = @"\s*(?:以及|和|与|及|、|，|,)\s*";
        private const string Duration = @"(?:" + ElapsedPart + @"\s*){1,3}";
        private const string Day = @"(?:" + CalendarDate + "|" + RelativeDay + ")";
        // Each captured phrase shares a single following action. Keep independent clauses out of the list.
        private static readonly Regex Durations = new Regex(Prefix + @"(?:(?<slot>" + Duration + @")(?:(?:以|之)?后)?" + Join + @")+(?<slot>" + Duration + @")(?:以|之)?后");
        private static readonly Regex Days = new Regex(Prefix + @"(?<slot>" + Day + @")(?:" + Join + @"(?<slot>" + Day + @"))+\s*(?:的\s*)?(?<shared>" + TimeOfDay + @"|下班前)?");
        private static readonly Regex Clocks = new Regex(Prefix + @"(?:(?<day>" + Day + @")\s*(?:的\s*)?)?(?<slot>" + TimeOfDay + @")(?:" + Join + @"(?<slot>" + TimeOfDay + @"))+");
        private static readonly Regex ReminderWords = new Regex(@"^(?:(?:分别|各自|各|都|再|请)\s*)*(?:(?:提醒|通知|叫)(?:一下我|我)?\s*)?");

        internal static List<KeyValuePair<string, DateTimeOffset>> SharedTimes(string text, DateTimeOffset reference, out string action)
        {
            action = null;
            text = text.Trim().TrimEnd('。', '！', '!', '？', '?').TrimEnd();
            var list = Durations.Match(text);
            bool countdown = list.Success;
            if (!countdown) list = Days.Match(text);
            bool clocks = !list.Success;
            if (clocks) list = Clocks.Match(text);
            if (!list.Success) return null;
            string tail = text.Substring(list.Length).Trim().TrimStart('，', ',').TrimStart();
            if (tail.IndexOfAny(new[] { '。', '；', ';', '，', ',', '！', '？', '\r', '\n' }) >= 0 || MentionsTime(tail)) return null;
            action = ReminderWords.Replace(tail, "", 1).Trim();
            if (action == "一次" || action == "一下" || action.Length == 0) action = "定时提醒";
            var occurrences = new List<KeyValuePair<string, DateTimeOffset>>();
            var seen = new HashSet<DateTimeOffset>();
            string period = "";
            foreach (Capture slot in list.Groups["slot"].Captures)
            {
                string quote = slot.Value.Trim();
                if (clocks)
                {
                    var ownPeriod = Clock.Match(quote).Groups["period"];
                    if (ownPeriod.Success) period = ownPeriod.Value;
                    else quote = period + quote;
                    quote = list.Groups["day"].Value + " " + quote;
                }
                else quote += countdown ? "后" : " " + list.Groups["shared"].Value.Trim();
                var due = Read(quote, reference);
                if (!due.HasValue) return null;
                if (seen.Add(due.Value)) occurrences.Add(new KeyValuePair<string, DateTimeOffset>(quote.Trim(), due.Value));
            }
            return occurrences;
        }

        internal static bool ElapsedReminder(string text, DateTimeOffset reference, out DateTimeOffset due, out string action)
        {
            due = reference; action = null;
            var elapsed = Elapsed.Match(text.Trim());
            if (!elapsed.Success) return false;
            double seconds = 0;
            foreach (Match part in Part.Matches(elapsed.Groups["amount"].Value))
            {
                string number = part.Groups["n"].Value;
                double amount = number == "半" ? .5 : Numeric(number);
                if (amount < 0) return false;
                if (part.Groups["half"].Success) amount += .5;
                string unit = part.Groups["unit"].Value;
                double scale = unit == "分钟" ? 60 : unit == "小时" || unit == "钟头" ? 3600 :
                    unit == "天" ? 86400 : unit == "周" || unit == "星期" ? 604800 : 1;
                seconds += amount * scale;
            }
            if (seconds <= 0 || seconds > (DateTimeOffset.MaxValue - reference).TotalSeconds - 86400) return false;
            due = reference.AddSeconds(seconds);
            if (reference.Offset == TimeZoneInfo.Local.GetUtcOffset(reference)) due = due.ToLocalTime();
            action = text.Trim().Substring(elapsed.Length).Trim(' ', '，', ',', '。', '！', '!');
            return true;
        }

        internal static bool MentionsTime(string text)
        { return Elapsed.IsMatch(text.Trim()) || Calendar.IsMatch(text) || Relative.IsMatch(text) || Clock.IsMatch(text) || text.Contains("下班前"); }

        internal static bool HasSingleCalendarDeadline(string text)
        {
            int dates = Calendar.Matches(text).Count + Relative.Matches(text).Count;
            int clocks = Clock.Matches(text).Count + EndOfWork.Matches(text).Count;
            return dates + clocks > 0 && dates <= 1 && clocks <= 1 && !Part.IsMatch(text);
        }

        private static int Numeric(string s)
        {
            int n;
            if (Int32.TryParse(s, out n)) return n;
            s = s.Replace("两", "二").Replace("〇", "零");
            const string digits = "零一二三四五六七八九";
            int ten = s.IndexOf('十');
            if (ten < 0) return s.Length == 1 ? digits.IndexOf(s[0]) : -1;
            if (ten > 1 || s.Length - ten > 2) return -1;
            return (ten == 0 ? 1 : digits.IndexOf(s[0])) * 10 + (ten + 1 == s.Length ? 0 : digits.IndexOf(s[ten + 1]));
        }

        internal static DateTimeOffset? Read(string text, DateTimeOffset reference)
        {
            DateTimeOffset elapsed; string action;
            if (ElapsedReminder(text, reference, out elapsed, out action)) return elapsed;
            DateTime day = reference.Date;
            var date = Calendar.Match(text);
            var relative = Relative.Match(text);
            if (date.Success)
            {
                int year = date.Groups["y"].Success ? Int32.Parse(date.Groups["y"].Value) : day.Year;
                DateTime parsed;
                if (!DateTime.TryParseExact(year.ToString("0000", CultureInfo.InvariantCulture) + "-" +
                    date.Groups["m"].Value.PadLeft(2, '0') + "-" + date.Groups["d"].Value.PadLeft(2, '0'),
                    "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed)) return null;
                day = parsed;
            }
            else if (relative.Success)
            {
                if (relative.Groups["w"].Success)
                {
                    int weekday = "一二三四五六日".IndexOf(relative.Groups["w"].Value.Replace("天", "日"));
                    int delta = weekday - (((int)day.DayOfWeek + 6) % 7);
                    string week = relative.Groups["week"].Value;
                    if (week == "下下") delta += 14;
                    else if (week.StartsWith("下") || (week.Length == 0 && delta < 0)) delta += 7;
                    day = day.AddDays(delta);
                }
                else if (relative.Value == "大后天") day = day.AddDays(3);
                else if (relative.Value == "后天") day = day.AddDays(2);
                else if (relative.Value.StartsWith("明")) day = day.AddDays(1);
            }
            var clock = Clock.Match(text);
            int hour = 0, minute = 0;
            if (clock.Success)
            {
                hour = Numeric(clock.Groups["h"].Value);
                minute = clock.Groups["half"].Success ? 30 : clock.Groups["min"].Success ? Numeric(clock.Groups["min"].Value) : 0;
                string period = clock.Groups["period"].Value;
                if (hour < 0 || hour > 23 || minute < 0 || minute > 59) return null;
                if (hour < 12 && Regex.IsMatch(period, "下午|傍晚|晚")) hour += 12;
                else if (hour >= 1 && hour <= 6 && period == "中午") hour += 12;
                else if (hour == 12 && period == "凌晨") hour = 0;
            }
            else if (EndOfWork.IsMatch(text)) hour = 18;
            else if (!date.Success && !relative.Success) return null;
            DateTime wall = DateTime.SpecifyKind(day.AddHours(hour).AddMinutes(minute), DateTimeKind.Unspecified);
            // User-entered reference dates are in the desktop's time zone. Fixtures may carry another fixed offset.
            if (reference.Offset != TimeZoneInfo.Local.GetUtcOffset(reference)) return new DateTimeOffset(wall, reference.Offset);
            if (TimeZoneInfo.Local.IsInvalidTime(wall)) return null;
            return new DateTimeOffset(wall, TimeZoneInfo.Local.GetUtcOffset(wall));
        }
    }
}
