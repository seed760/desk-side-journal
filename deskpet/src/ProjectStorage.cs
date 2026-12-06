using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ZhihuPet
{
    internal sealed class SaveBranch
    {
        internal readonly string Name, DirectoryPath, InstanceSuffix;

        private SaveBranch(string name, string path)
        {
            Name = name;
            DirectoryPath = path;
            InstanceSuffix = ".Branch." + ProjectStorage.PathHash(path);
        }

        internal static SaveBranch FromArguments(string[] args, string executableDirectory)
        {
            if (args == null || !Array.Exists(args, arg => String.Equals(arg, "--branch", StringComparison.OrdinalIgnoreCase)))
                return null;
            if (args.Length != 2 || !String.Equals(args[0], "--branch", StringComparison.OrdinalIgnoreCase) ||
                String.IsNullOrEmpty(args[1]) || !Regex.IsMatch(args[1], @"\A[\p{L}\p{N}_-][\p{L}\p{N}_ -]{0,59}\z") ||
                args[1].EndsWith(" ", StringComparison.Ordinal))
                throw new ArgumentException("启动测试分支需要一个分支名称，例如 --branch 压缩与约定测试。");
            string root = Path.Combine(ProjectStorage.DataPath(executableDirectory), "branches");
            string path = Path.GetFullPath(Path.Combine(root, args[1]));
            string journal = Path.Combine(path, "companion.json");
            try {
                if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0 ||
                    (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0 ||
                    (File.GetAttributes(journal) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("测试分支需要独立的存档目录和聊天文件。\n" + path);
                // File.Exists also returns false for denied access. Probe the same file the chat will read.
                using (File.Open(journal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { }
            }
            catch (DirectoryNotFoundException ex) {
                throw new IOException("找不到这份测试手记的目录。请检查快捷方式中的分支名称。\n" + path, ex);
            }
            catch (FileNotFoundException ex) {
                throw new IOException("没有找到测试分支或其中的聊天文件。请检查快捷方式和存档副本。\n" + journal, ex);
            }
            catch (UnauthorizedAccessException ex) {
                throw new UnauthorizedAccessException("当前 Windows 账户没有权限读取测试手记。请在分支目录的属性 → 安全中给此账户添加「修改」权限，并应用到其中的文件。\n" + path, ex);
            }
            return new SaveBranch(args[1], path);
        }
    }

    internal static class ProjectStorage
    {
        private const string PortableMarker = "portable.ini";
        private const string ImportMarker = ".imported-v0.3.0";
        private static readonly string[] PrimaryFiles = { "agenda.json", "desktop.json", "focus.xml", "weather.json" };

        internal static string PrepareDefault(Func<string, string[], bool> confirmSkip = null)
        {
            return Prepare(AppDomain.CurrentDomain.BaseDirectory,
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), confirmSkip);
        }

        internal static string Prepare(string executableDirectory, string legacyParent, Func<string, string[], bool> confirmSkip = null)
        {
            string target = DataPath(executableDirectory);
            string primary = Path.Combine(legacyParent, "ZhihuDeskPet");
            string recovery = Path.Combine(legacyParent, "ZhihuDeskPet-Recovery");
            var unavailable = new List<string>();
            try
            {
                Directory.CreateDirectory(target);
                if (IsPortableRelease(executableDirectory)) return target;
                string marker = Path.Combine(target, ImportMarker);
                if (File.Exists(marker)) return target;

                // Reserve a writable marker before prompting about old files. It is
                // published only after import succeeds or the user accepts the list.
                string pending = marker + "." + Guid.NewGuid().ToString("N") + ".tmp";
                using (File.Open(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                try
                {
                    ImportFile(unavailable, target, "companion.json", recovery, primary);
                    foreach (string name in PrimaryFiles) ImportFile(unavailable, target, name, primary);
                    ImportFile(unavailable, target, "zhihu-knowledge.json", recovery, primary);
                    if (unavailable.Count != 0)
                    {
                        if (confirmSkip == null)
                            throw new InvalidDataException("旧数据未能导入：" + String.Join("、", unavailable) + "\n项目数据目录：" + target);
                        if (!confirmSkip(target, unavailable.ToArray())) return null;
                    }
                    MoveIfMissing(pending, marker);
                }
                finally { DeleteTemporary(pending); }

                return target;
            }
            catch (UnauthorizedAccessException ex) { throw ImportError(target, ex); }
            catch (IOException ex) { throw ImportError(target, ex); }
        }

        private static IOException ImportError(string target, Exception cause)
        {
            return new IOException("桌宠无法准备项目数据目录。请检查这个目录的写入权限和可用空间，然后重新启动。"
                + "\n项目数据目录：" + target + "\n" + cause.Message, cause);
        }

        internal static string DataPath(string executableDirectory)
        {
            var location = new DirectoryInfo(executableDirectory);
            if (IsPortableRelease(location.FullName)) return Path.Combine(location.FullName, "data");
            var output = location;
            Version parsed;
            bool versioned = location.Name.StartsWith("v", StringComparison.OrdinalIgnoreCase) &&
                Version.TryParse(location.Name.Substring(1), out parsed);
            if (versioned && location.Parent != null) output = location.Parent;

            DirectoryInfo candidate = null;
            if (versioned && String.Equals(output.Name, "releases", StringComparison.OrdinalIgnoreCase))
                candidate = output.Parent;
            else if (output.Parent != null && String.Equals(output.Name, "dist", StringComparison.OrdinalIgnoreCase)
                && String.Equals(output.Parent.Name, "deskpet", StringComparison.OrdinalIgnoreCase))
                candidate = output.Parent.Parent;
            if (candidate != null && File.Exists(Path.Combine(candidate.FullName, "deskpet", "app.manifest")))
                return Path.Combine(candidate.FullName, "data");
            return Path.Combine(location.FullName, "data");
        }

        private static bool IsPortableRelease(string executableDirectory)
        {
            return File.Exists(Path.Combine(executableDirectory, PortableMarker));
        }

        internal static string MainInstanceSuffix(string executableDirectory)
        {
            return IsPortableRelease(executableDirectory) ? ".Portable." + PathHash(DataPath(executableDirectory)) : "";
        }

        internal static string PathHash(string path)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant()))).Replace("-", "");
        }

        private static void ImportFile(List<string> unavailable, string target, string name, params string[] sourceDirectories)
        {
            string destination = Path.Combine(target, name);
            if (File.Exists(destination)) return;
            foreach (string directory in sourceDirectories)
            {
                string source = Path.Combine(directory, name);
                FileStream input;
                try { input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read); }
                catch (FileNotFoundException) { continue; }
                catch (DirectoryNotFoundException) { continue; }
                catch (UnauthorizedAccessException) { unavailable.Add(source); return; }
                catch (IOException) { unavailable.Add(source); return; }
                using (input)
                {
                    if (!CopyToProject(input, destination, name == "companion.json")) unavailable.Add(source);
                }
                // A present but unreadable recovery file is authoritative in v0.3.0.
                return;
            }
        }

        private static bool CopyToProject(FileStream input, string destination, bool validateChat)
        {
            string temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    // Separate source read failures (may be skipped explicitly) from
                    // destination write and flush failures (must fail the migration).
                    var buffer = new byte[81920];
                    while (true)
                    {
                        int count;
                        try { count = input.Read(buffer, 0, buffer.Length); }
                        catch (IOException) { return false; }
                        catch (UnauthorizedAccessException) { return false; }
                        if (count == 0) break;
                        output.Write(buffer, 0, count);
                    }
                    output.Flush(true);
                }
                if (validateChat)
                {
                    try { CompanionService.ReadState(temporary); }
                    catch (InvalidDataException) { return false; }
                }
                MoveIfMissing(temporary, destination);
                return true;
            }
            finally { DeleteTemporary(temporary); }
        }

        private static void MoveIfMissing(string source, string destination)
        {
            try { File.Move(source, destination); }
            catch (IOException) { if (!File.Exists(destination)) throw; }
        }

        private static void DeleteTemporary(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
