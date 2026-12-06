using System;
using System.Collections.Generic;
using System.Linq;

namespace ZhihuPet
{
    internal sealed class Achievement
    {
        internal readonly string Id, Name, Condition, Color;
        private Achievement(string id,string name,string condition,string color)
        { Id=id; Name=name; Condition=condition; Color=color; }

        internal static readonly Achievement[] All={
            new Achievement("first_meeting","新的开始","完成和知乎娘的初识。","#247EA5"),
            new Achievement("world","她的世界","点开知乎娘的头像，进入一次记忆星图。","#566DBC"),
            new Achievement("agreement","不能忘却的事","拥有第一颗约定星。","#9164AB"),
            new Achievement("catnip","猫尾？！草","赠送猫尾草时触发一次变猫猫动作。每次送出有 5% 的机会。","#639847"),
            new Achievement("kungfu","功夫大师","同一次看山快打挑战中连赢三局，结算第三局时剩余至少一半血量。","#C36050"),
            new Achievement("run_11126","特殊的数字","在一局看山快跑中跑到 11,126 米。","#258D95"),
            new Achievement("rich","穷怕了","以真实余额持有超过 10,000 枚 Token 币。","#BA8328"),
            new Achievement("cheats","杂鱼","在商店打开无限 Token 币。","#AF6A8A"),
            new Achievement("bond_max","我会永远陪着你","亲密度达到满值。","#BC6284"),
            new Achievement("zero_boredom","无忧无虑","让知乎娘的无聊值降到 0。","#348C8F"),
            new Achievement("joy_max","最开心的一天","让知乎娘的愉快值达到 100。","#CE8034")
        };
        internal static Achievement Find(string id)
        { return Array.Find(All,item=>item.Id==id); }
    }

    internal sealed class AchievementRecord
    {
        public string Id {get;set;}
        public bool Announced {get;set;}
    }

    public sealed partial class CompanionService
    {
        internal event Action AchievementsChanged;

        // Use inside the event's own save transaction so a failed action earns nothing.
        internal static bool AwardAchievement(CompanionState state,string id)
        {
            if (Achievement.Find(id)==null) throw new ArgumentException("未知成就。","id");
            var records=state.Achievements??(state.Achievements=new List<AchievementRecord>());
            if (records.Any(r=>r!=null && r.Id==id)) return false;
            records.Add(new AchievementRecord {Id=id});
            return true;
        }

        internal bool UnlockAchievement(string id)
        { return Access(s=>AwardAchievement(s,id),true,changed=>changed); }

        internal bool IsAchievementUnlocked(string id)
        { return Access(s=>s.Achievements!=null && s.Achievements.Any(r=>r!=null && r.Id==id)); }

        internal HashSet<string> UnlockedAchievements()
        { return Access(s=>new HashSet<string>((s.Achievements??new List<AchievementRecord>()).Where(r=>r!=null).Select(r=>r.Id),StringComparer.Ordinal)); }

        // Claim before showing. Restarts retain pending awards, and concurrent windows cannot
        // both announce an award. Opening the gallery never consumes a notification.
        internal Achievement TakeAchievementNotice()
        {
            return Access(s=>{
                var record=s.Achievements==null ? null : s.Achievements.FirstOrDefault(r=>r!=null && !r.Announced && Achievement.Find(r.Id)!=null);
                if (record==null) return null;
                record.Announced=true;
                return Achievement.Find(record.Id);
            },true,item=>item!=null);
        }
    }
}
