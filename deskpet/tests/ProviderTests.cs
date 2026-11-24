using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;
using ZhihuPet;

internal static class ProviderTests
{
    private const string Zhihu = "https://developer.zhihu.com/v1";
    private const string DeepSeek = "https://api.deepseek.com";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static StoredApi Profile(string id, string name, string address, string model, string key)
    {
        return new StoredApi { Id = id, Name = name, BaseUrl = address, Model = model, ProtectedKey = key };
    }

    private static string Legacy(string path, string active, params StoredApi[] apis)
    {
        // Exact v0.3.0 shape: no provider migration marker. Opaque key strings prove that
        // upgrades and mismatch checks never need to decrypt or transfer an old credential.
        Directory.CreateDirectory(path);
        var file = Path.Combine(path, "companion.json");
        File.WriteAllText(file, Json.Serialize(new {
            Version = 1, ApiId = active, PersonaId = "mine", ConversationRevision = 7, Apis = apis,
            Characters = new[] { new { Id = "mine", Name = "我的人设", Prompt = "原来的提示词",
                Turns = new[] { new { Role = "user", Content = "我的练习" }, new { Role = "assistant", Content = "我们继续。" } } } }
        }));
        return file;
    }

    private static void Mismatch(Action action)
    {
        try { action(); }
        catch (ArgumentException ex)
        {
            Check(ex.Message.Contains("接口配置") && ex.Message.Contains("DeepSeek") && ex.Message.Contains("知乎"), "actionable mismatch");
            return;
        }
        throw new Exception("Expected local provider mismatch");
    }

    private static void Run(string root)
    {
        var fresh = new CompanionService("全新", Path.Combine(root, "fresh"));
        Check(fresh.ActiveProfile.BaseUrl == DeepSeek && fresh.ActiveProfile.Model == "deepseek-flash"
            && !fresh.ActiveProfile.HasKey && fresh.Profiles.Any(p => p.BaseUrl == Zhihu), "fresh default");
        try
        {
            fresh.TestConnectionAsync(null, DeepSeek, "deepseek-flash", null, CancellationToken.None).GetAwaiter().GetResult();
            throw new Exception("Missing DeepSeek key should block the probe");
        }
        catch (InvalidOperationException ex)
        {
            Check(ex.Message.Contains("api.deepseek.com") && !ex.Message.Contains("知乎"), "missing credential identifies its real service");
        }
        var old = Profile("zhihu", "知乎直答", Zhihu, "zhida-fast-1p5", "opaque-existing-key");
        var main = Path.Combine(root, "legacy");
        var file = Legacy(main, "zhihu", old);
        var migrated = new CompanionService("新默认人设", main);
        Check(migrated.ActiveProfile.BaseUrl == DeepSeek && !migrated.ActiveProfile.HasKey && migrated.Profiles.Count == 2,
            "default chosen independently of the obsolete default's key");
        var stored = Json.Deserialize<CompanionState>(File.ReadAllText(file));
        Check(stored.DeepSeekDefaultsApplied && stored.Api("zhihu").ProtectedKey == old.ProtectedKey &&
            migrated.History.First().Content == "我的练习" && migrated.ActivePersona.Prompt == "原来的提示词", "old profile, key and history intact");
        migrated.SelectProfile("zhihu");
        Check(new CompanionService("忽略", main).ActiveProfile.Id == "zhihu", "explicit choice survives re-opening");
        migrated.DeleteProfile("deepseek");
        Check(new CompanionService("忽略", main).Profiles.Count == 1, "deleted preset not recreated");

        var existing = Profile("my-deep", "演示账号", DeepSeek + "/v1", "deepseek-v4-pro", "opaque-deep-key");
        string reuse = Path.Combine(root, "reuse");
        Legacy(reuse, "zhihu", old, existing);
        var reused = new CompanionService("忽略", reuse);
        Check(reused.ActiveProfile.Id == existing.Id && reused.ActiveProfile.Name == "演示账号" && reused.ActiveProfile.HasKey &&
            reused.ActiveProfile.Model == existing.Model && reused.Profiles.Count == 2, "existing official account reused as configured");

        string edited = Path.Combine(root, "edited");
        var editedDefault = Profile("zhihu", "知乎直答", DeepSeek + "/chat/completions", "deepseek-flash", "opaque-key");
        Legacy(edited, editedDefault.Id, editedDefault);
        var relabeled = new CompanionService("忽略", edited);
        Check(relabeled.ActiveProfile.Id == editedDefault.Id && relabeled.ActiveProfile.Name == CompanionService.DeepSeekName &&
            relabeled.ActiveProfile.HasKey && relabeled.Profiles.Count == 1, "correct in-place manual edits retain their own credential");

        string custom = Path.Combine(root, "custom");
        var proxy = Profile("my-proxy", "自己的服务", "https://example.com/v1", "deepseek-flash", null);
        Legacy(custom, proxy.Id, old, proxy);
        var kept = new CompanionService("忽略", custom);
        Check(kept.ActiveProfile.Id == proxy.Id, "custom service remains active");
        kept.SaveProfile(proxy.Id, proxy.Name, proxy.BaseUrl, proxy.Model, null);

        string wrong = Path.Combine(root, "mismatch");
        old.Model = "deepseek-flash";
        Legacy(wrong, old.Id, old);
        var fixedUp = new CompanionService("忽略", wrong);
        Check(!fixedUp.ActiveProfile.HasKey && fixedUp.ActiveProfile.BaseUrl == DeepSeek, "screenshot case gets correct address without copied key");
        fixedUp.SelectProfile("zhihu");
        Mismatch(() => fixedUp.SendAsync("练习", CancellationToken.None).GetAwaiter().GetResult());
        Mismatch(() => fixedUp.TestConnectionAsync("zhihu", Zhihu, old.Model, null, CancellationToken.None).GetAwaiter().GetResult());
        Mismatch(() => fixedUp.TestConnectionAsync("zhihu", Zhihu, old.Model, "测试非法字符", CancellationToken.None).GetAwaiter().GetResult());
        Mismatch(() => fixedUp.SaveProfile("zhihu", old.Name, old.BaseUrl, old.Model, "测试非法字符", true));
        Mismatch(() => fixedUp.SaveProfile(null, "无效配置", DeepSeek, "zhida-fast-1p5", null, true));
        Check(fixedUp.History.Count == 2 && fixedUp.ActiveProfile.Id == "zhihu" && fixedUp.Profiles.Count == 2,
            "rejected mixed setup leaves state intact");
    }

    public static void Main()
    {
        var root = Path.Combine(Path.GetTempPath(), "ZhihuPet-provider-tests-" + Guid.NewGuid().ToString("N"));
        try { Run(root); Console.WriteLine("Provider tests passed: DeepSeek defaults, one-time upgrade, key isolation, preserved choices and local mismatch diagnostics."); }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
