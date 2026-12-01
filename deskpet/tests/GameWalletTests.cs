using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ZhihuPet;

internal static class GameWalletTests
{
    private static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }

    internal static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "deskpet-wallet-" + Guid.NewGuid().ToString("N"));
        try {
            var pet = new CompanionService("虚构的钱包测试", root);
            var reopened = new CompanionService("虚构的钱包测试", root);
            var who = pet.ActivePersona.Id;
            var score = pet.RelationshipFor(who).Score;
            var empty = pet.CoinPurse;
            Check(empty.Balance == 0 && pet.GiveGameGift(who, DeskGift.Shelf[0], empty.Revision) != null, "Old saves start with an empty purse");
            var chess = pet.StartCoinRound(CoinGame.Chess);
            var runner = pet.StartCoinRound(CoinGame.Runner);
            Check(!pet.FinishRunner(chess, 5) && !pet.FinishRunner(runner, -5), "Reject wrong game and invalid counts");
            var win = new[] {1,1,1,-1,0,0,0,-1,0};
            var line = new[] {0,1,2};
            pet.RecordChessResult(who, win, 2, line, DateTime.UtcNow, chess);
            pet.RecordChessResult(who, win, 2, line, DateTime.UtcNow, chess);
            Check(pet.CoinPurse.Balance == 4, "A win pays once");
            var payments = new[] {pet, reopened}.AsParallel().Select(p => p.FinishRunner(runner, 6)).ToArray();
            Check(payments.Count(ok => ok) == 1 && reopened.CoinPurse.Balance == 10, "One run pays once across concurrent stores");
            var quoted = pet.CoinPurse.Revision;
            var before = pet.AffectFor(who, DateTime.UtcNow);
            var gifts = new[] {pet, reopened}.AsParallel().Select(p => p.GiveGameGift(who, DeskGift.Shelf[0], quoted)).ToArray();
            var after = pet.AffectFor(who, DateTime.UtcNow);
            Check(gifts.Count(message => message == null) == 1 && reopened.CoinPurse.Balance == 7, "One purchase at the same quoted balance");
            Check(after.Joy > before.Joy && after.Boredom < before.Boredom, "The recipient feels the gift");
            Check(pet.RelationshipFor(who).Score == score, "Payouts and presents never create intimacy points");
            pet.SetEmotionalContinuity(who, false);
            Check(pet.GiveGameGift(who, DeskGift.Shelf[1], pet.CoinPurse.Revision) != null && pet.CoinPurse.Balance == 7, "A declined mood effect costs nothing");
            string other = pet.SavePersona(null, "另一份人设", "另一份虚构手记");
            pet.SelectPersona(other);
            Check(pet.GiveGameGift(who, DeskGift.Shelf[2], pet.CoinPurse.Revision) != null, "An old gift button cannot buy for a switched persona");
            Check(pet.GiveGameGift(other, DeskGift.Shelf[2], pet.CoinPurse.Revision) == null && reopened.CoinPurse.Balance == 2, "Personas share coins while keeping separate feelings");
            Check(pet.AffectFor(other, DateTime.UtcNow).Curiosity > before.Curiosity && pet.RelationshipFor(other).Score == score, "A sticker changes the other recipient's curiosity alone");
            Console.WriteLine("Game wallet: finished rounds, concurrency, gift moods, persona isolation and zero intimacy change passed.");
            return 0;
        } catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
