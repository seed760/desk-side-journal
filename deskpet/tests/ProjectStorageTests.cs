using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ZhihuPet
{
    internal static class ProjectStorageTests
    {
        private static void Check(bool pass, string message)
        {
            if (!pass) throw new Exception(message);
        }

        private static void Write(string directory, string name, string content)
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, name), content);
        }

        private static void CheckPaths(string root)
        {
            string project = Path.Combine(root, "工程");
            string data = Path.Combine(project, "data");
            Write(Path.Combine(project, "deskpet"), "app.manifest", "test project");
            foreach (string subtree in new[] { @"deskpet\dist\v0.3.1", @"deskpet\dist", @"releases\v0.3.1" })
                Check(ProjectStorage.DataPath(Path.Combine(project, subtree)) == data, "Project layout " + subtree);
            foreach (string standalone in new[] { Path.Combine(project, "portable", "tools"),
                Path.Combine(project, "releases", "preview"), Path.Combine(root, "elsewhere", "releases", "v0.3.1") })
                Check(ProjectStorage.DataPath(standalone) == Path.Combine(standalone, "data"), "Portable layout " + standalone);
        }

        private static void CleanRelease(string root)
        {
            string project = Path.Combine(root, "project");
            string release = Path.Combine(project, @"releases\v0.44.0");
            string local = Path.Combine(release, "data");
            Write(Path.Combine(project, "deskpet"), "app.manifest", "developer build");
            Write(Path.Combine(project, "data"), "companion.json", "development journal");
            Write(Path.Combine(root, "ZhihuDeskPet-Recovery"), "companion.json", "legacy journal");
            Write(Path.Combine(root, "ZhihuDeskPet"), "agenda.json", "legacy tasks");
            string other = Path.Combine(root,"other copy");
            Write(release, "portable.ini", "[storage]\r\nmode=portable");
            Write(other, "portable.ini", "[storage]\r\nmode=portable");

            Check(ProjectStorage.Prepare(release,root)==local && !Directory.EnumerateFileSystemEntries(local).Any(),
                "Release under project/release uses its own empty data, even with legacy saves on the PC");
            var fresh = new CompanionService("release persona",local);
            Check(fresh.NeedsFirstMeeting && fresh.ActivePersona.Prompt=="release persona" && fresh.History.Count==0 && !fresh.ActiveProfile.HasKey,
                "Portable release opens first meeting with its bundled character, empty history and an unset key");
            fresh.CompleteFirstMeeting();
            Check(!new CompanionService("release persona", ProjectStorage.Prepare(release,root)).NeedsFirstMeeting &&
                File.ReadAllText(Path.Combine(project,"data","companion.json"))=="development journal",
                "Restart keeps the release's own first meeting and preserves the developer save");
            string instance=ProjectStorage.MainInstanceSuffix(release);
            Check(instance.Length>0 && ProjectStorage.MainInstanceSuffix(release+Path.DirectorySeparatorChar)==instance &&
                ProjectStorage.MainInstanceSuffix(other)!=instance && ProjectStorage.MainInstanceSuffix(project)=="",
                "A release recalls only the instance using the same portable folder");
        }

        private static void Upgrade(string root)
        {
            string oldParent = Path.Combine(root, "simulated-AppData");
            string primary = Path.Combine(oldParent, "ZhihuDeskPet");
            string recovery = Path.Combine(oldParent, "ZhihuDeskPet-Recovery");
            string portable = Path.Combine(root, "portable");
            new CompanionService("原目录初始人设", primary);
            var recovered = new CompanionService("恢复目录中的当前人设", recovery);
            var zhihu = recovered.Profiles.Single(p => p.Id == "zhihu");
            recovered.SaveProfile(zhihu.Id, zhihu.Name, zhihu.BaseUrl, zhihu.Model, "fixture-key", true);
            string chat = Path.Combine(recovery, "companion.json");
            var state = CompanionService.ReadState(chat);
            // Recreate v0.3.0 on disk, including the absence of the new defaults flag.
            state.Apis.RemoveAll(p => p.Id != zhihu.Id);
            state.Character(state.PersonaId).Turns.Add(new ChatEntry { Role = "user", Content = "明天复习哪章？" });
            state.Character(state.PersonaId).Turns.Add(new ChatEntry { Role = "assistant", Content = "第三章。" });
            var oldFormat = new { state.Version, state.ApiId, state.PersonaId, state.ConversationRevision, state.Apis, state.Characters };
            File.WriteAllText(chat, new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(oldFormat), Encoding.UTF8);
            byte[] before = File.ReadAllBytes(chat);
            foreach (string name in new[] { "agenda.json", "desktop.json", "focus.xml", "weather.json", "zhihu-knowledge.json" })
                Write(primary, name, "primary:" + name);
            Write(recovery, "zhihu-knowledge.json", "most recent knowledge");
            Write(primary, "unrelated.tmp", "never import");
            string[] results = new string[2];
            Parallel.For(0, 2, i => results[i] = ProjectStorage.Prepare(portable, oldParent));
            string target = results[0];
            Check(target == Path.Combine(portable, "data") && results[1] == target, "Concurrent startup picks the same directory");
            var upgraded = new CompanionService("新版提示词", target);
            Check(upgraded.ChatDataDirectory == target && upgraded.DataDirectory == target &&
                upgraded.Profiles.Any(p => p.Id == zhihu.Id && p.HasKey) && !upgraded.ActiveProfile.HasKey &&
                upgraded.ActiveProfile.BaseUrl == "https://api.deepseek.com" &&
                upgraded.ActivePersona.Prompt == "恢复目录中的当前人设" && upgraded.History.Last().Content == "第三章。",
                "Existing profiles, keys, persona and history open from portable data");
            Check(File.ReadAllBytes(chat).SequenceEqual(before), "Legacy bytes preserved");
            foreach (string name in new[] { "agenda.json", "desktop.json", "focus.xml", "weather.json" })
                Check(File.ReadAllText(Path.Combine(target, name)) == "primary:" + name, name);
            Check(File.ReadAllText(Path.Combine(target, "zhihu-knowledge.json")) == "most recent knowledge" &&
                !File.Exists(Path.Combine(target, "unrelated.tmp")), "Only selected app data and the current cache imported");
            upgraded.SavePersona(null, "本地新角色", "只写在新目录");
            File.Delete(Path.Combine(target, "weather.json"));
            using (File.Open(chat, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                string again = ProjectStorage.Prepare(portable, oldParent);
                var restarted = new CompanionService("新版提示词", again);
                Check(restarted.Personas.Any(p => p.Name == "本地新角色") && !File.Exists(Path.Combine(target, "weather.json")),
                    "Completed import never reads or resurrects data from the old location");
            }
            Check(File.ReadAllBytes(chat).SequenceEqual(before), "New saves leave old chat untouched");
        }

        private static void IndependentBranch(string executable)
        {
            string primary = ProjectStorage.DataPath(executable);
            var original = new CompanionService("测试人设", primary);
            original.SendAsync("记住：周一一起看雪", System.Threading.CancellationToken.None).GetAwaiter().GetResult();
            string source = Path.Combine(primary, "companion.json");
            byte[] snapshot = File.ReadAllBytes(source);
            string data = Path.Combine(primary, "branches", "压缩实验");
            Directory.CreateDirectory(data);
            File.Copy(source, Path.Combine(data, "companion.json"));
            var launch = SaveBranch.FromArguments(new[] { "--branch", "压缩实验" }, executable);
            var second = SaveBranch.FromArguments(new[] { "--branch", "压缩实验" }, executable);
            Check(launch.DirectoryPath == data && launch.InstanceSuffix.Length > 0 &&
                launch.InstanceSuffix == second.InstanceSuffix && SaveBranch.FromArguments(new[] { "--chat" }, executable) == null,
                "Reopening a branch identifies its own existing copy. Normal chat uses the main instance.");
            var fork = new CompanionService("测试人设", launch.DirectoryPath);
            Check(fork.History.Count == original.History.Count && fork.History.Count > 0, "The copied conversation is readable.");
            fork.ClearHistory();
            Check(fork.History.Count == 0 && original.History.Count > 0 && File.ReadAllBytes(source).SequenceEqual(snapshot),
                "Changes in the branch do not alter the original chat file, including its remembered information.");
            try { SaveBranch.FromArguments(new[] { "--branch", "尚不存在" }, executable); throw new Exception("Missing branch accepted"); }
            catch (IOException) { }
            string branchChat = Path.Combine(data, "companion.json");
            var id = System.Security.Principal.WindowsIdentity.GetCurrent().User;
            var denyRead = new System.Security.AccessControl.FileSystemAccessRule(id,
                System.Security.AccessControl.FileSystemRights.ReadData, System.Security.AccessControl.AccessControlType.Deny);
            var permissions = File.GetAccessControl(branchChat);
            permissions.AddAccessRule(denyRead);
            File.SetAccessControl(branchChat, permissions);
            try {
                try { SaveBranch.FromArguments(new[] { "--branch", "压缩实验" }, executable); throw new Exception("Inaccessible journal accepted"); }
                catch (UnauthorizedAccessException ex) {
                    Check(ex.Message.Contains("权限") && ex.Message.Contains(data),
                        "Tell an unreadable existing branch apart from a missing one and identify the folder to repair.");
                }
            } finally {
                permissions.RemoveAccessRuleSpecific(denyRead);
                File.SetAccessControl(branchChat, permissions);
            }
            Check(SaveBranch.FromArguments(new[] { "--branch", "压缩实验" }, executable).DirectoryPath == data,
                "After restoring file permissions the same shortcut can open the existing snapshot.");
            foreach (var args in new[] { new[] { "--branch" }, new[] { "--branch", ".." }, new[] { "--branch", @"..\原档" } }) {
                try { SaveBranch.FromArguments(args, executable); throw new Exception("Invalid branch opened or fell back to the main save"); }
                catch (ArgumentException) { }
            }
        }

        private static void Retry(string root)
        {
            string oldParent = Path.Combine(root, "old");
            string oldPath = Path.Combine(oldParent, "ZhihuDeskPet");
            string recovery = Path.Combine(oldParent, "ZhihuDeskPet-Recovery");
            string portable = Path.Combine(root, "portable");
            string target = ProjectStorage.DataPath(portable);
            new CompanionService("有效旧人设", oldPath);
            Write(recovery, "companion.json", "{damaged");
            try { ProjectStorage.Prepare(portable, oldParent); throw new Exception("Invalid authoritative recovery must stop startup"); }
            catch (InvalidDataException ex) { Check(ex.Message.Contains(recovery), "Recovery failure identifies its source"); }
            Check(!File.Exists(Path.Combine(target, "companion.json")), "Failed validation never installs a broken copy or default");
            File.Delete(Path.Combine(recovery, "companion.json"));
            Write(oldPath, "agenda.json", "original agenda");
            Write(oldPath, "desktop.json", "later file");
            using (File.Open(Path.Combine(oldPath, "desktop.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                try { ProjectStorage.Prepare(portable, oldParent); throw new Exception("Unreadable old data must stop startup"); }
                catch (InvalidDataException ex) { Check(ex.Message.Contains(target), "Unreadable source reports project target"); }
            }
            Check(File.Exists(Path.Combine(target, "companion.json")) && !File.Exists(Path.Combine(target, "desktop.json")),
                "Partial migration leaves complete files only");
            Write(target, "agenda.json", "existing project data");
            string result = ProjectStorage.Prepare(portable, oldParent);
            Check(File.ReadAllText(Path.Combine(result, "desktop.json")) == "later file" &&
                File.ReadAllText(Path.Combine(result, "agenda.json")) == "existing project data" &&
                Directory.GetFiles(result, "*.tmp").Length == 0, "Retry fills missing files without overwriting project data");
        }

        private static void SkipUnreadable(string root)
        {
            string primary = Path.Combine(root, "ZhihuDeskPet"), recovery = Path.Combine(root, "ZhihuDeskPet-Recovery");
            string portable = Path.Combine(root, "portable"), data = ProjectStorage.DataPath(portable);
            new CompanionService("旧原目录人设，已过期", primary);
            Write(recovery, "companion.json", "damaged user file");
            Write(primary, "agenda.json", "locked agenda");
            Write(primary, "desktop.json", "settings that can be imported");
            string agenda = Path.Combine(primary, "agenda.json"), chat = Path.Combine(recovery, "companion.json");
            int prompts = 0;
            Func<string, string[], bool> choose = (target, skipped) => {
                Check(target == data && skipped.Length == 2 && skipped.Contains(agenda) && skipped.Contains(chat),
                    "Prompt names every failed source and the correct project directory");
                Check(!File.Exists(Path.Combine(data, "companion.json")) &&
                    File.ReadAllText(Path.Combine(data, "desktop.json")) == "settings that can be imported",
                    "Other data imported before choice; stale primary chat never imported");
                return ++prompts == 2; // cancel the first startup, accept the second
            };
            using (File.Open(agenda, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Check(ProjectStorage.Prepare(portable, root, choose) == null, "Cancel leaves startup pending");
                Check(ProjectStorage.Prepare(portable, root, choose) == data, "Explicit consent allows continuation");
            }
            var service = new CompanionService("新版初始人设", data);
            Check(service.ActivePersona.Prompt == "新版初始人设" && !File.Exists(Path.Combine(data, "agenda.json")),
                "New chat starts independently on explicit acceptance");
            Check(File.ReadAllText(chat) == "damaged user file" && File.ReadAllText(agenda) == "locked agenda",
                "All original old files survive both decisions");
            Check(ProjectStorage.Prepare(portable, root, choose) == data && prompts == 2 &&
                !File.Exists(Path.Combine(data, "agenda.json")), "Confirmed skip remembered once");

            string deniedTarget = Path.Combine(root, "bad-target");
            Write(deniedTarget, "data", "target cannot be created here");
            try { ProjectStorage.Prepare(deniedTarget, root, choose); throw new Exception("Broken data destination must fail"); }
            catch (IOException ex) { Check(ex.Message.Contains(deniedTarget) && prompts == 2, "Target failure never offers skip"); }
        }

        public static void Main()
        {
            string root = Path.Combine(Path.GetTempPath(), "ZhihuPet-storage-" + Guid.NewGuid().ToString("N"));
            try
            {
                CheckPaths(root);
                CleanRelease(Path.Combine(root,"clean release"));
                IndependentBranch(Path.Combine(root,"分支测试程序"));
                Upgrade(Path.Combine(root, "upgrade"));
                Retry(Path.Combine(root, "retry"));
                SkipUnreadable(Path.Combine(root, "skip"));
                Console.WriteLine("ProjectStorage tests passed: project and portable paths, legacy recovery, history and keys, interruption, retry, explicit skip, destination failures and concurrent startup.");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        }
    }
}
