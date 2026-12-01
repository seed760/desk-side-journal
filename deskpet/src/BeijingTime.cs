using System;
using System.Globalization;

namespace ZhihuPet
{
    internal static class BeijingTime
    {
        private static readonly TimeSpan Offset = TimeSpan.FromHours(8);

        internal static DateTimeOffset Now { get { return At(DateTimeOffset.UtcNow); } }
        internal static DateTime Today { get { return Now.Date; } }
        internal static DateTimeOffset At(DateTimeOffset moment) { return moment.ToOffset(Offset); }

        // Stored *Utc fields without a Kind are also UTC. Local values already identify an instant.
        internal static DateTime FromUtc(DateTime stamp)
        {
            DateTime utc = stamp.Kind == DateTimeKind.Local ? stamp.ToUniversalTime() : DateTime.SpecifyKind(stamp, DateTimeKind.Utc);
            return At(new DateTimeOffset(utc)).DateTime;
        }

        // Pickers and typed deadlines are wall times in Beijing, whatever Kind WPF supplies.
        internal static DateTimeOffset FromWall(DateTime wall)
        { return new DateTimeOffset(DateTime.SpecifyKind(wall, DateTimeKind.Unspecified), Offset); }

        internal static string ForConversation(DateTime utc)
        {
            return "\n当前北京时间（UTC+8）" + FromUtc(utc).ToString("yyyy年M月d日 dddd HH:mm", CultureInfo.GetCultureInfo("zh-CN")) +
                "。涉及现在或今天，直接采用程序本轮取得的北京时间，保留分钟。聊天里从前的钟点只用于当时的事，不能用来推算现在，也不能据此说本轮时钟不准。只在用得上时间时提起，不能据钟点猜对方在熬夜、睡觉或做什么。";
        }
    }
}
