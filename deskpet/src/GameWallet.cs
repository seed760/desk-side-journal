using System;
using System.Collections.Generic;

namespace ZhihuPet
{
    internal enum CoinGame { Chess, Runner }

    internal sealed class GameWallet
    {
        public long Balance { get; set; }
        public long Revision { get; set; }
        public List<string> ChessRounds { get; set; }
        public List<string> RunnerRounds { get; set; }
        public Dictionary<string, int> Gifts { get; set; }

        internal int CountOf(DeskGift gift)
        {
            int count;
            return Gifts != null && Gifts.TryGetValue(gift.Id, out count) ? count : 0;
        }

        internal List<string> Rounds(CoinGame game)
        {
            if (game == CoinGame.Chess) return ChessRounds ?? (ChessRounds = new List<string>());
            return RunnerRounds ?? (RunnerRounds = new List<string>());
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
            new DeskGift("猫尾草", 20, GiftAffect.Foxtail, PetAction.Foxtail),
            new DeskGift("花花", 30, GiftAffect.Flowers, PetAction.Flowers),
            new DeskGift("咖啡", 25, GiftAffect.Coffee, PetAction.Thanks)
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
            return true;
        }

        internal bool FinishRunner(Guid id, int coins)
        {
            if (id == Guid.Empty || coins < 0) return false;
            return Access(s => FinishCoinRound(s, CoinGame.Runner, id, coins), true, paid => paid);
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
                if (wallet == null || wallet.Balance < gift.Price) return "Token 币还不够。";
                if (wallet.Gifts == null) wallet.Gifts = new Dictionary<string, int>();
                wallet.Gifts[gift.Id] = checked(wallet.CountOf(gift) + 1);
                wallet.Balance -= gift.Price;
                wallet.Revision++;
                return null;
            }, true, message => message == null);
        }

        internal string SendOwnedGameGift(string persona, DeskGift gift, long quotedRevision)
        {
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
                wallet.Revision++;
                return null;
            }, true, message => message == null);
            if (result == null) NotifyRelationship(persona);
            return result;
        }
    }
}
