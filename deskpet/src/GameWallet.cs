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
        private DeskGift(string name, int price, GiftAffect effect)
        { Name = name; Price = price; Effect = effect; }

        internal static readonly DeskGift[] Shelf = {
            new DeskGift("奶糖", 3, GiftAffect.Cheer),
            new DeskGift("热茶", 4, GiftAffect.Rest),
            new DeskGift("小贴纸", 5, GiftAffect.Novelty)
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

        internal string GiveGameGift(string persona, DeskGift gift, long quotedRevision)
        {
            return Access(s => {
                if (s.PersonaId != persona) return "人设刚切换，请重新选礼物。";
                var wallet = s.Wallet;
                if (wallet == null || wallet.Balance < gift.Price) return "Token 币还不够。";
                if (wallet.Revision != quotedRevision) return "余额有变化，请再选一次。";
                var now = DateTime.UtcNow;
                if (!CharacterAffect.ApplyGift(s.Character(persona), Guid.NewGuid(), gift.Effect, now, now))
                    return "这份心情暂时记不下来，Token 币已留在钱包里。";
                wallet.Balance -= gift.Price;
                wallet.Revision++;
                return null;
            }, true, message => message == null);
        }
    }
}
