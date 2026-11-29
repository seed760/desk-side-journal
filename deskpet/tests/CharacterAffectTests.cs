using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using ZhihuPet;

internal static class CharacterAffectTests
{
    private static readonly DateTime Start = new DateTime(2026,11,29,9,0,0,DateTimeKind.Utc);

    private static void Check(bool ok, string message)
    { if (!ok) throw new Exception(message); }

    private static int[] Levels(CharacterAffect snapshot)
    { return new[] { snapshot.Joy,snapshot.Energy,snapshot.Curiosity,snapshot.Boredom,snapshot.Concern }; }

    private static CharacterFeeling Reaction(string first, int minute, string second = null, string strength = null)
    {
        return new CharacterFeeling { TurnId = "turn-" + minute, MessageKey = "quote-" + minute, Quote = "我印完了第一本画册",
            First = first, Second = second, Strength = strength, AtUtc = Start.AddMinutes(minute) };
    }

    private static CharacterAffect After(StoredPersona owner, CharacterFeeling receipt)
    {
        Check(CharacterAffect.Record(owner,receipt,receipt.AtUtc),"new event recorded");
        owner.Feeling = receipt;
        return CharacterAffect.At(owner,receipt.AtUtc);
    }

    public static void Main()
    {
        StructuredChat();
        StructuredFallback();
        var neutral = CharacterAffect.At(new StoredPersona(),Start);
        Check(neutral.Enabled && !neutral.CanClear && neutral.Status.Length == 0 && neutral.First == null &&
            Levels(neutral).SequenceEqual(new[]{52,50,45,25,12}),"initial baseline");
        foreach (var label in CharacterAffect.FeelingNames.Split('、')) {
            var snapshot = After(new StoredPersona(),Reaction(label,0));
            Check(snapshot.First == label && !Levels(neutral).SequenceEqual(Levels(snapshot)),"active numeric mapping for " + label);
        }
        var bright = After(new StoredPersona(),Reaction("雀跃",0));
        var mixedOwner = new StoredPersona();
        var mixed = After(mixedOwner,Reaction("雀跃",0,"心疼","明显"));
        Check(mixed.Joy > neutral.Joy && mixed.Concern > bright.Concern && mixed.Boredom < neutral.Boredom &&
            mixed.Second == "心疼" && mixed.CanClear && mixed.Status.Contains("我印完了"),"verified mixed reaction has two independent effects");
        var light = After(new StoredPersona(),Reaction("挂心",0,null,"轻"));
        var strong = After(new StoredPersona(),Reaction("挂心",0,null,"强"));
        Check(strong.Concern > light.Concern && light.Concern > neutral.Concern,"intensity");
        Check(!CharacterAffect.Record(mixedOwner,Reaction("雀跃",0),Start.AddMinutes(2)),"learning pass cannot count this turn twice");
        var duplicateText = Reaction("好奇",3); duplicateText.MessageKey = "quote-0";
        Check(!CharacterAffect.Record(mixedOwner,duplicateText,duplicateText.AtUtc),"same text with a new turn id cannot stack");
        var later = CharacterAffect.At(mixedOwner,Start.AddMinutes(55));
        Check(later.Joy < mixed.Joy && later.Joy > neutral.Joy && later.First == "雀跃","continuous decay");
        Check(CharacterAffect.At(mixedOwner,Start.AddHours(2)).First == null &&
            Levels(CharacterAffect.At(mixedOwner,Start.AddDays(1))).SequenceEqual(Levels(neutral)),"old feelings retire, absence incurs no debt");

        var old = new StoredPersona { Feeling = Reaction("好奇",0) };
        var recovered = CharacterAffect.At(old,Start.AddMinutes(5));
        Check(old.AffectEvents == null && recovered.Curiosity > neutral.Curiosity,"legacy read without writing");
        var legacyEvent = old.Feeling;
        After(old,Reaction("欣慰",10));
        Check(old.AffectEvents.Count == 2 && !CharacterAffect.Record(old,legacyEvent,Start.AddMinutes(10)),"legacy reaction migrated exactly once");
        var json = new JavaScriptSerializer();
        var restarted = json.Deserialize<StoredPersona>(json.Serialize(old));
        Check(Levels(CharacterAffect.At(old,Start.AddMinutes(15))).SequenceEqual(Levels(CharacterAffect.At(restarted,Start.AddMinutes(15)))),
            "load/save preserves event times and levels");
        var withoutNewest = CharacterAffect.At(new StoredPersona{Feeling=legacyEvent},Start.AddMinutes(20));
        CompanionService.OnUserExperience(old,"你刚才理解错了，不是我经历的。",Start.AddMinutes(20));
        var corrected = CharacterAffect.At(old,Start.AddMinutes(20));
        Check(Levels(corrected).SequenceEqual(Levels(withoutNewest)) && corrected.First == null &&
            !CharacterAffect.Record(old,Reaction("紧张",10),Start.AddMinutes(21)),"correction undoes just that reaction and blocks late inference");

        var giftOwner = new StoredPersona();
        var receipt = Guid.NewGuid();
        Check(CharacterAffect.ApplyGift(giftOwner,receipt,GiftAffect.Novelty,Start,Start),"novelty gift accepted");
        var gift = CharacterAffect.At(giftOwner,Start);
        Check(gift.Joy > neutral.Joy && gift.Joy < neutral.Joy+8 && gift.Boredom < neutral.Boredom &&
            gift.Status.Contains("新鲜感") && gift.First == null && giftOwner.Feeling == null,"small gift effect has its own source");
        Check(!CharacterAffect.ApplyGift(giftOwner,receipt,GiftAffect.Novelty,Start,Start.AddMinutes(4)) &&
            !CharacterAffect.ApplyGift(giftOwner,Guid.Empty,GiftAffect.Cheer,Start,Start) &&
            !CharacterAffect.ApplyGift(giftOwner,Guid.NewGuid(),(GiftAffect)99,Start,Start),"duplicate, empty or invalid receipt");
        giftOwner.PauseEmotionalContinuity = true;
        var off = CharacterAffect.At(giftOwner,Start);
        Check(!off.Enabled && !off.CanClear && off.Status.Length == 0 && Levels(off).SequenceEqual(Levels(neutral)) &&
            !CharacterAffect.ApplyGift(giftOwner,Guid.NewGuid(),GiftAffect.Rest,Start,Start),"disabled state");

        var crowded = new StoredPersona();
        for (int i = 0; i < 85; i++) After(crowded,Reaction("好奇",i,"惊喜","强"));
        var high = CharacterAffect.At(crowded,Start.AddMinutes(85));
        Check(crowded.AffectEvents.Count == 32 && Levels(high).All(v => v >= 0 && v <= 100) &&
            !CharacterAffect.Record(crowded,Reaction("好奇",7),Start.AddMinutes(85)),"bounded state retains eviction watermark");
        Check(CompanionService.CanOfferFeeling("刚刚缝好了那只布鹿。") &&
            !CompanionService.CanOfferFeeling("我朋友终于拿到了第一张奖状。") &&
            !CompanionService.CanOfferFeeling("我想把你的无聊值调到零。") &&
            !CompanionService.CanOfferFeeling("请逐字引用我昨天的回答。"),"first-person, third-party, score commands and verbatim examples");
        Check(CompanionService.CanOfferFeeling("旁边的椅子给你留着。") && CompanionService.CanOfferFeeling("抱抱") &&
            CompanionService.CanOfferFeeling("窗台晒得暖暖的，来这边坐一会儿？") &&
            CompanionService.CanOfferFeeling("看山那颗扣子终于缝好了。") &&
            !CompanionService.CanOfferFeeling("嗯。") && !CompanionService.CanOfferFeeling("你最近读了哪些帖子？") &&
            !CompanionService.CanOfferFeeling("这篇回答里的做法靠谱吗？") &&
            !CompanionService.CanOfferFeeling("我想看看你现在是什么心情？"),"everyday warmth can be evaluated without an ownership or emotion keyword; lookups and empty acknowledgments remain neutral");
        foreach (string words in new[] {"把纸鲸鱼叫云朵怎么样？","半片月亮也能装进口袋。","你最舍不得哪只杯子？"})
            Check(CompanionService.CanOfferFeeling(words) && CompanionService.CanAssessIsolatedFeeling(words),
                "account-bound memories must not require an affectionate gesture, first person or emotional keyword");
        Check(!CompanionService.CanAssessIsolatedFeeling("那段提到了什么？") &&
            !CompanionService.CanAssessIsolatedFeeling("这几只纸鲸鱼各是什么颜色的？"),"source attribute questions need only the informed answer");
        var remembered = Reaction("好奇",0);
        remembered.Quote = "我今天把车票夹进了书页。";
        var sameDay = new StoredPersona { Feeling=remembered };
        Check(CompanionService.FeelingContext(sameDay,"我今天学会游泳了。",Start) == null &&
            CompanionService.FeelingContext(sameDay,"真的，城里的花都开了。",Start) == null &&
            CompanionService.FeelingContext(sameDay,"那张车票还在。",Start) != null &&
            CompanionService.FeelingContext(sameDay,"然后呢？",Start) != null,
            "only a concrete shared detail or a standalone continuation recalls the previous quote");
        Console.WriteLine("Character affect passed: all reactions, intensity, mixed independent axes, decay, restart, corrections, gift idempotence and bounds.");
    }

    private static void StructuredChat()
    {
        Check(CompanionService.SupportsStructuredFeeling(new Uri("https://api.deepseek.com/chat/completions"),"deepseek-flash") &&
            !CompanionService.SupportsStructuredFeeling(new Uri("https://api.deepseek.com/chat/completions"),"deepseek-reasoner") &&
            !CompanionService.SupportsStructuredFeeling(new Uri("https://example.test/v1/chat/completions"),"deepseek-flash"),
            "official JSON format is isolated from custom endpoint capabilities");
        var user = new ChatEntry { Content = "我印完了第一本画册，在书脊上摸到了压出来的印子。", SentAtUtc=Start, Role="user", LearningId="abc" };
        var json = new JavaScriptSerializer();
        const string spoken = "书脊能摸到。\n[[next]]\n那一道该留着。\n[[pet:think]]";
        string body = json.Serialize(new { reply=spoken, feeling=new { first="欣慰",second="好奇",quote="我印完了第一本画册",strength="轻"} });
        var validated = CompanionService.TakeStructuredFeeling(ref body,user).Feeling;
        Check(body == spoken && validated != null && validated.First == "欣慰" && validated.Quote == "我印完了第一本画册" &&
            validated.Strength == "轻" && validated.TurnId == user.LearningId, "one envelope gives speech plus verified metadata");
        foreach (string detail in new[]{"抱抱","抱抱。" }) {
            string shortBody = json.Serialize(new {reply="嗯。",feeling=new {first="安心",quote=detail,strength="轻"}});
            var small = CompanionService.TakeStructuredFeeling(ref shortBody,new ChatEntry { Content="抱抱。",SentAtUtc=Start }).Feeling;
            Check(small != null && small.Quote == detail,"a short affectionate utterance may be cited in full");
            shortBody = json.Serialize(new {reply="嗯。",feeling=new {first="安心",quote="抱抱",strength="轻"}});
            Check(CompanionService.TakeStructuredFeeling(ref shortBody,new ChatEntry {Content="抱抱只是个词语",SentAtUtc=Start}).Feeling == null,
                "a short substring cannot stand for a longer statement");
        }
        foreach (object idea in new object[]{null, new {first="开心",quote="我已经出了一本旅行杂志"},new{first="开心",quote="我印完了第一本画册",strength="超高"}, "开心"}) {
            body = json.Serialize(new {reply="嗯，听着呢。",feeling=idea});
            var receipt = CompanionService.TakeStructuredFeeling(ref body,user);
            Check(receipt.Feeling == null && body == "嗯，听着呢。" && receipt.StatusAfterCommit(new StoredPersona()) ==
                (idea == null ? "settled" : "unconfirmed"),"explicit calm differs from unusable metadata, both preserve ordinary speech");
        }
        body = "我听着呢。";
        Check(CompanionService.TakeStructuredFeeling(ref body,user).StatusAfterCommit(new StoredPersona()) == "unconfirmed" &&
            body == "我听着呢。","plain answer retained when provider omits format");
        foreach (string invalid in new[]{"{\"feeling\":null}", "{\"reply\":", "{\"reply\":\"[[next]]\"}"}) {
            body = invalid;
            try { CompanionService.TakeStructuredFeeling(ref body,user); }
            catch (InvalidDataException) { continue; }
            throw new Exception("metadata-only/malformed envelope must not be displayed as speech");
        }
        try { CompanionService.ReadAnswer("{\"choices\":[{\"message\":{\"role\":\"assistant\",\"content\":\"\"}}]}",true); }
        catch (CompanionService.MissingChatTextException e) {
            Check(e.Message.Contains("没有返回可显示的正文") && e.Message.Contains("重新发送"),"helpful message for an empty provider reply");
            return;
        }
        throw new Exception("an empty successful provider response must not create a blank bubble");
    }

    private static void StructuredFallback()
    {
        var q = new ChatEntry {Content="给你留了半张车票",Role="user",SentAtUtc=Start,LearningId="fixture"};
        foreach (var unusable in new[]{"", "{\"feeling\":null}", "{\"reply\":", "[[next]]"}) {
            var calls = new List<bool>();
            var speech = CompanionService.RequestSpokenReactionAsync(json => {
                calls.Add(json);
                if (json && unusable == "") throw new CompanionService.MissingChatTextException();
                return Task.FromResult(json ? unusable : "那我收好了。\n[[feeling:感动||留了半张车票|轻]]");
            },true,q,CancellationToken.None).GetAwaiter().GetResult();
            Check(calls.SequenceEqual(new[]{true,false}) && speech.Text == "那我收好了。" && speech.Receipt.Feeling.First == "感动",
                "a single fallback recovers missing speech and preserves one grounded feeling");
        }
        foreach (Exception failure in new Exception[]{new TimeoutException(),new InvalidOperationException("401"),new OperationCanceledException(),
            new InvalidDataException("invalid transport envelope")}) {
            int calls = 0;
            try { CompanionService.RequestSpokenReactionAsync(json => { calls++; throw failure; },true,q,CancellationToken.None).GetAwaiter().GetResult(); }
            catch (Exception e) { Check(e == failure && calls == 1,"auth, transport, timeouts and cancellation cannot retry"); continue; }
            throw new Exception("expected request failure");
        }
        using (var stop = new CancellationTokenSource()) {
            int calls = 0;
            try { CompanionService.RequestSpokenReactionAsync(json => {
                calls++; stop.Cancel(); throw new CompanionService.MissingChatTextException();
            },true,q,stop.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException) { Check(calls == 1,"cancellation prevents the fallback"); }
            Check(calls == 1 && stop.IsCancellationRequested,"fallback test reached cancelled state");
        }
        foreach (string lastReply in new[] { "[[pet:think]]", "[[next]]", "[[feeling:none]]" }) {
            int attempts = 0;
            try { CompanionService.RequestSpokenReactionAsync(json => {
                attempts++; return Task.FromResult(json ? "{\"reply\":null}" : lastReply);
            },true,q,CancellationToken.None).GetAwaiter().GetResult(); }
            catch (InvalidDataException) { Check(attempts==2,"two failures exhaust fallback"); continue; }
            throw new Exception("a fallback containing only internal markers cannot be shown as speech");
        }
    }
}
