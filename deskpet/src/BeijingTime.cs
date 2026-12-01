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
                "。这是程序在本轮发问时读到的时钟。涉及现在或今天，以这一行换算；前面聊天里提过的钟点只代表当时。只在用得上时间时提起，不能据钟点推断对方是否该睡觉或正在做什么。";
        }
    }
}
