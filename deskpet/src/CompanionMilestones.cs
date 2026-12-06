using System;
using System.Linq;

namespace ZhihuPet
{
    public sealed partial class CompanionService
    {
        private static void AwardFeelingMilestones(CompanionState state,StoredPersona owner,DateTime now)
        {
            if (DialogueBond.Score(owner)==1000) AwardAchievement(state,"bond_max");
            if (owner.PauseEmotionalContinuity) return;
            var mood=CharacterAffect.At(owner,now);
            if (mood.Boredom==0) AwardAchievement(state,"zero_boredom");
            if (mood.Joy==100) AwardAchievement(state,"joy_max");
        }

        internal void ImportExistingMilestones()
        {
            Access(s=>{
                if (s.MilestonesChecked) return false;
                var now=DateTime.UtcNow;
                if (s.Wallet!=null && !s.Wallet.UnlimitedCoins && s.Wallet.Balance>10000) AwardAchievement(s,"rich");
                foreach (var p in s.Characters) {
                    AwardFeelingMilestones(s,p,now);
                    if (p.Diary!=null && p.Diary.Pages.Any(page=>page.Agreement!=null && page.Agreement.InForce(now)) &&
                        BuildDiaryWorld(p).Pages.Any(page=>page.Agreement!=null && page.Agreement.InForce(now)))
                        AwardAchievement(s,"agreement");
                }
                s.MilestonesChecked=true;
                return true;
            },true,changed=>changed);
        }
    }
}
