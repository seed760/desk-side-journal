using System;
using System.IO;
using System.Linq;
using ZhihuPet;

internal static class GameWalletTests
{
    private static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }

    private static void CheckUnlocks(string root)
    {
        var pet = new CompanionService("独立成就测试", root);
        var who = pet.ActivePersona.Id;
        var grass = DeskGift.Shelf.First(gift => gift.Effect == GiftAffect.Foxtail);
        pet.FinishArcadeRound(CoinGame.Runner, pet.StartCoinRound(CoinGame.Runner), 10000);
        Check(!pet.IsAchievementUnlocked("rich"), "Exactly 10,000 coins do not qualify.");
        pet.SetUnlimitedCoins(true);
        Check(pet.IsAchievementUnlocked("cheats") && pet.CoinPurse.Balance == 10000, "Unlimited mode leaves the actual purse intact.");
        PetAction reaction;
        Check(pet.SendOwnedGameGift(who, grass, pet.CoinPurse.Revision, out reaction,
            max => { throw new Exception("Roll before owning a gift"); }) != null, "Only a successfully sent foxtail can roll.");
        for (int outcome = 0; outcome < 20; outcome++) {
            Check(pet.BuyGameGift(who, grass, pet.CoinPurse.Revision) == null, "Buy a free gift in unlimited mode.");
            int rolls = 0;
            var error = pet.SendOwnedGameGift(who, grass, pet.CoinPurse.Revision, out reaction,
                max => { Check(max == 20, "The draw has twenty equally likely outcomes."); rolls++; return outcome; });
            Check(error == null && rolls == 1 && reaction == (outcome == 0 ? PetAction.Cat : PetAction.Foxtail),
                "Only one of twenty successful foxtail rolls schedules a cat.");
        }
        var reopened = new CompanionService("独立成就测试", root);
        Check(reopened.CoinPurse.UnlimitedCoins && reopened.CoinPurse.Balance == 10000 && reopened.CoinPurse.PendingCatReactions == 1 &&
            !reopened.IsAchievementUnlocked("catnip"), "The actual purse and unplayed cat both survive a restart.");
        Check(reopened.ConsumeGiftCat() == 0 && reopened.IsAchievementUnlocked("catnip") && pet.ConsumeGiftCat() == -1,
            "One displayed cat consumes one pending action and unlocks the award once.");
        pet.FinishArcadeRound(CoinGame.Runner, pet.StartCoinRound(CoinGame.Runner), 1);
        Check(pet.CoinPurse.Balance == 10001 && !pet.IsAchievementUnlocked("rich"), "Payouts during unlimited mode never unlock the balance award.");
        pet.SetUnlimitedCoins(false);
        Check(!pet.IsAchievementUnlocked("rich"), "Turning unlimited mode off alone never grants the award.");
        pet.FinishArcadeRound(CoinGame.Runner, pet.StartCoinRound(CoinGame.Runner), 1);
        Check(reopened.IsAchievementUnlocked("rich") && reopened.CoinPurse.Balance == 10002, "A real payout above the threshold qualifies.");
    }

    internal static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "deskpet-wallet-" + Guid.NewGuid().ToString("N"));
        try {
            var pet = new CompanionService("虚构的钱包测试", root);
            var reopened = new CompanionService("虚构的钱包测试", root);
            var who = pet.ActivePersona.Id;
            var score = pet.RelationshipFor(who).Score;
            var empty = pet.CoinPurse;
            var grass = DeskGift.Shelf.Single(gift => gift.Name == "猫尾草");
            var flowers = DeskGift.Shelf.Single(gift => gift.Name == "花花");
            var coffee = DeskGift.Shelf.Single(gift => gift.Name == "咖啡");
            Check(DeskGift.Shelf.Length == 3 && grass.Price == 60 && flowers.Price == 90 && coffee.Price == 75,
                "The shop shows the three agreed prices");
            Check(grass.Action == PetAction.Foxtail && flowers.Action == PetAction.Flowers && coffee.Action == PetAction.Thanks,
                "Each gift has the matching finished animation");
            Check(empty.Balance == 0 && empty.CountOf(grass) == 0 && pet.BuyGameGift(who, grass, empty.Revision) != null &&
                pet.SendOwnedGameGift(who, grass, empty.Revision) != null, "An empty purse has neither coins nor owned gifts");
            var chess = pet.StartCoinRound(CoinGame.Chess);
            var runner = pet.StartCoinRound(CoinGame.Runner);
            var fight = pet.StartCoinRound(CoinGame.Fight);
            Check(!pet.FinishArcadeRound(CoinGame.Runner, chess, 5) && !pet.FinishArcadeRound(CoinGame.Runner, runner, -5) &&
                !pet.FinishArcadeRound(CoinGame.Runner, fight, 50) && !pet.FinishArcadeRound(CoinGame.Fight, runner, 50) &&
                !pet.FinishArcadeRound(CoinGame.Fight, fight, 49), "Reject wrong game and invalid counts");
            var win = new[] {1,1,1,-1,0,0,0,-1,0};
            var line = new[] {0,1,2};
            pet.RecordChessResult(who, win, 2, line, DateTime.UtcNow, chess);
            pet.RecordChessResult(who, win, 2, line, DateTime.UtcNow, chess);
            Check(pet.CoinPurse.Balance == 30, "A chess win pays 30 once");
            var loss = new[] {1,1,0,-1,-1,-1,0,0,1};
            pet.RecordChessResult(who, loss, 5, new[] {3,4,5}, DateTime.UtcNow, pet.StartCoinRound(CoinGame.Chess));
            Check(pet.CoinPurse.Balance == 50, "A chess loss pays 20");
            var draw = new[] {1,-1,1,1,-1,-1,-1,1,1};
            pet.RecordChessResult(who, draw, 8, null, DateTime.UtcNow, pet.StartCoinRound(CoinGame.Chess));
            Check(pet.CoinPurse.Balance == 70, "A chess draw pays 20");
            Check(pet.FinishArcadeRound(CoinGame.Fight, fight, 50) && !reopened.FinishArcadeRound(CoinGame.Fight, fight, 50) &&
                reopened.CoinPurse.Balance == 120, "A fight win credits the shared purse exactly once");
            var payments = new[] {pet, reopened}.AsParallel().Select(p => p.FinishArcadeRound(CoinGame.Runner, runner, 125)).ToArray();
            Check(payments.Count(ok => ok) == 1 && reopened.CoinPurse.Balance == 245, "One run pays once across concurrent stores");
            Check(pet.CoinPurse.Gifts == null && pet.CoinPurse.CountOf(grass) == 0, "A funded wallet without an inventory is supported");
            var quoted = pet.CoinPurse.Revision;
            var before = pet.AffectFor(who, DateTime.UtcNow);
            var buys = new[] {pet, reopened}.AsParallel().Select(p => p.BuyGameGift(who, grass, quoted)).ToArray();
            Check(buys.Count(message => message == null) == 1 && reopened.CoinPurse.Balance == 185 &&
                reopened.CoinPurse.CountOf(grass) == 1, "Concurrent purchase debits and stocks exactly once");
            Check(pet.AffectFor(who, DateTime.UtcNow).Boredom == before.Boredom, "Buying stores a gift without applying it");
            quoted = reopened.CoinPurse.Revision;
            var sends = new[] {pet, reopened}.AsParallel().Select(p => p.SendOwnedGameGift(who, grass, quoted)).ToArray();
            var after = pet.AffectFor(who, DateTime.UtcNow);
            Check(sends.Count(message => message == null) == 1 && reopened.CoinPurse.CountOf(grass) == 0 &&
                reopened.CoinPurse.Balance == 185, "The same owned item cannot be sent twice or charged again");
            Check(after.Boredom == before.Boredom - 5 && after.Joy == before.Joy && after.Energy == before.Energy &&
                after.Concern == before.Concern && after.Curiosity == before.Curiosity, "Grass changes only boredom");
            Check(pet.RelationshipFor(who).Score == score, "Payouts and presents never create intimacy points");
            Check(pet.BuyGameGift(who, flowers, pet.CoinPurse.Revision) == null &&
                pet.BuyGameGift(who, coffee, pet.CoinPurse.Revision) == null, "Gifts can be stocked for later");
            var restored = new CompanionService("虚构的钱包测试", root);
            Check(restored.CoinPurse.Balance == 20 && restored.CoinPurse.CountOf(flowers) == 1 && restored.CoinPurse.CountOf(coffee) == 1,
                "Wallet and inventory survive reopening");
            pet.SetEmotionalContinuity(who, false);
            Check(pet.SendOwnedGameGift(who, flowers, pet.CoinPurse.Revision) != null &&
                pet.CoinPurse.CountOf(flowers) == 1 && pet.CoinPurse.Balance == 20, "A declined mood effect preserves the gift");
            string other = pet.SavePersona(null, "另一份人设", "另一份虚构手记");
            pet.SelectPersona(other);
            quoted = pet.CoinPurse.Revision;
            Check(pet.BuyGameGift(who, grass, quoted) != null && pet.SendOwnedGameGift(who, flowers, quoted) != null &&
                restored.CoinPurse.Revision == quoted, "Stale controls cannot spend for a switched persona");
            Check(pet.SendOwnedGameGift(other, flowers, quoted) == null &&
                pet.SendOwnedGameGift(other, coffee, pet.CoinPurse.Revision) == null, "The shared inventory can be used for the active persona");
            var otherMood = pet.AffectFor(other, DateTime.UtcNow);
            Check(otherMood.Joy == before.Joy + 5 && otherMood.Energy == before.Energy + 5 &&
                otherMood.Boredom == before.Boredom && otherMood.Concern == before.Concern && otherMood.Curiosity == before.Curiosity &&
                pet.RelationshipFor(other).Score == score, "Flowers and coffee target joy and energy, isolated from the first pet's mood");
            Check(restored.CoinPurse.CountOf(flowers) == 0 && restored.CoinPurse.CountOf(coffee) == 0 && restored.CoinPurse.Balance == 20,
                "Sending consumes only the selected item and persists across instances");
            CheckUnlocks(Path.Combine(root, "milestones"));
            Console.WriteLine("Game wallet: atomic rewards, purchases, unlimited coins, cat reaction odds, persona checks and mood changes passed.");
            return 0;
        } catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
