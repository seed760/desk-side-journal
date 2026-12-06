using System;
using System.Collections.Generic;

namespace ZhihuPet
{
    internal enum CoinGame { Chess, Runner, Fight }

    internal sealed class GameWallet
    {
        public long Balance { get; set; }
        public bool UnlimitedCoins { get; set; }
        public int PendingCatReactions { get; set; }
        public long Revision { get; set; }
        public List<string> ChessRounds { get; set; }
        public List<string> RunnerRounds { get; set; }
        public List<string> FightRounds { get; set; }
        public Dictionary<string, int> Gifts { get; set; }

        internal static int ChessReward(bool userWon) { return userWon ? 30 : 20; }

        internal int CountOf(DeskGift gift)
        {
            int count;
            return Gifts != null && Gifts.TryGetValue(gift.Id, out count) ? count : 0;
        }

        internal List<string> Rounds(CoinGame game)
        {
            switch (game) {
                case CoinGame.Chess: return ChessRounds ?? (ChessRounds = new List<string>());
                case CoinGame.Runner: return RunnerRounds ?? (RunnerRounds = new List<string>());
                case CoinGame.Fight: return FightRounds ?? (FightRounds = new List<string>());
                default: throw new ArgumentOutOfRangeException("game");
            }
        }
    }

    internal sealed class DeskGift
    {
        internal readonly string Name;
        internal readonly int Price;
        internal readonly GiftAffect Effect;
        internal readonly PetAction Action;
        internal string Id { get { return Effect.ToString().ToLowerInvariant(); } }

        private DeskGift(string name, int price, GiftAffect effect, PetAction action)
        { Name = name; Price = price; Effect = effect; Action = action; }

        internal static readonly DeskGift[] Shelf = {
            new DeskGift("猫尾草", 60, GiftAffect.Foxtail, PetAction.Foxtail),
            new DeskGift("花花", 90, GiftAffect.Flowers, PetAction.Flowers),
            new DeskGift("咖啡", 75, GiftAffect.Coffee, PetAction.Thanks)
        };
    }

    public sealed partial class CompanionService
    {
        internal GameWallet CoinPurse { get { return Access(s => s.Wallet ?? new GameWallet()); } }

        internal Guid StartCoinRound(CoinGame game)
        {
            return Access(s => {
                var wallet = s.Wallet ?? (s.Wallet = new GameWallet());
                var pending = wallet.Rounds(game);
                var id = Guid.NewGuid();
                pending.Add(id.ToString("N"));
                // Closing/restarting an unfinished game can leave an unclaimed round.
                if (pending.Count > 32) pending.RemoveAt(0);
                return id;
            }, true);
        }

        private static bool FinishCoinRound(CompanionState state, CoinGame game, Guid id, int coins)
        {
            var wallet = state.Wallet;
            if (wallet == null || !wallet.Rounds(game).Remove(id.ToString("N"))) return false;
            wallet.Balance = checked(wallet.Balance + coins);
            if (coins > 0) wallet.Revision++;
            if (coins > 0 && !wallet.UnlimitedCoins && wallet.Balance > 10000) AwardAchievement(state, "rich");
            return true;
        }

        internal bool FinishArcadeRound(CoinGame game, Guid id, int coins, bool reachedMilestone = false)
        {
            if (id == Guid.Empty || coins < 0 || (game != CoinGame.Runner && game != CoinGame.Fight)) return false;
            if (game == CoinGame.Fight && coins != 0 && coins != 50) return false;
            return Access(s => {
                if (!FinishCoinRound(s, game, id, coins)) return false;
                if (reachedMilestone && game == CoinGame.Fight && coins == 50) AwardAchievement(s, "kungfu");
                if (reachedMilestone && game == CoinGame.Runner) AwardAchievement(s, "run_11126");
                return true;
            }, true, paid => paid);
        }

        internal void SetUnlimitedCoins(bool enabled)
        {
            Access(s => {
                var wallet = s.Wallet ?? (s.Wallet = new GameWallet());
                if (wallet.UnlimitedCoins == enabled) return false;
                wallet.UnlimitedCoins = enabled;
                wallet.Revision++;
                if (enabled) AwardAchievement(s, "cheats");
                return true;
            }, true, changed => changed);
        }

        internal int ConsumeGiftCat()
        {
            return Access(s => {
                if (s.Wallet == null || s.Wallet.PendingCatReactions <= 0) return -1;
                AwardAchievement(s, "catnip");
                return --s.Wallet.PendingCatReactions;
            }, true, remaining => remaining >= 0);
        }

        private static string CheckGiftWallet(CompanionState state, string persona, long quotedRevision)
        {
            if (state.PersonaId != persona) return "人设刚切换，请重新选礼物。";
            if ((state.Wallet == null ? 0 : state.Wallet.Revision) != quotedRevision)
                return "钱包或礼物数量有变化，请再选一次。";
            return null;
        }

        internal string BuyGameGift(string persona, DeskGift gift, long quotedRevision)
        {
            return Access(s => {
                var error = CheckGiftWallet(s, persona, quotedRevision);
                if (error != null) return error;
                var wallet = s.Wallet;
                if (wallet == null || !wallet.UnlimitedCoins && wallet.Balance < gift.Price) return "Token 币还不够。";
                if (wallet.Gifts == null) wallet.Gifts = new Dictionary<string, int>();
                wallet.Gifts[gift.Id] = checked(wallet.CountOf(gift) + 1);
                if (!wallet.UnlimitedCoins) wallet.Balance -= gift.Price;
                wallet.Revision++;
                return null;
            }, true, message => message == null);
        }

        internal string SendOwnedGameGift(string persona, DeskGift gift, long quotedRevision)
        {
            PetAction reaction;
            return SendOwnedGameGift(persona, gift, quotedRevision, out reaction);
        }

        private readonly Random giftRandom = new Random();
        internal string SendOwnedGameGift(string persona, DeskGift gift, long quotedRevision, out PetAction reaction, Func<int,int> roll = null)
        {
            PetAction selected = gift.Action;
            string result = Access(s => {
                var error = CheckGiftWallet(s, persona, quotedRevision);
                if (error != null) return error;
                var wallet = s.Wallet;
                int owned = wallet == null ? 0 : wallet.CountOf(gift);
                if (owned < 1) return "还没有这份礼物。";
                var now = DateTime.UtcNow;
                if (!CharacterAffect.ApplyGift(s.Character(persona), Guid.NewGuid(), gift.Effect, now, now))
                    return "这会儿没能记下礼物带来的心情，礼物还在。";
                wallet.Gifts[gift.Id] = owned - 1;
                if (gift.Effect == GiftAffect.Foxtail && (roll == null ? giftRandom.Next(20) : roll(20)) == 0) {
                    wallet.PendingCatReactions = checked(wallet.PendingCatReactions + 1);
                    selected = PetAction.Cat;
                }
                wallet.Revision++;
                AwardFeelingMilestones(s, s.Character(persona), now);
                return null;
            }, true, message => message == null);
            reaction = selected;
            if (result == null) NotifyRelationship(persona);
            return result;
        }
    }
}
