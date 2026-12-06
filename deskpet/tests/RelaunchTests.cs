using System;
using System.Threading;
using ZhihuPet;

internal static class RelaunchTests
{
    public static void Main()
    {
        if (!AppEntry.ChatRequested(new[] { "--chat" }) || AppEntry.ChatRequested(new string[0]) ||
            AppEntry.ChatRequested(new[] { "--chat", "请发送这句话" }) || AppEntry.ChatRequested(new[] { "--unknown" }))
            throw new Exception("Only the page-opening argument activates the full chat.");
        string shared = @"Local\ZhihuDeskPet-test-" + Guid.NewGuid().ToString("N");
        string current = shared + ".current";
        using (var old = new EventWaitHandle(false, EventResetMode.AutoReset, shared))
        {
            if (AppEntry.RecallRunningVersion(current, shared) || !old.WaitOne(0))
                throw new Exception("Starting a new version must bring back an older hidden pet before explaining the switch.");
            if (AppEntry.RecallRunningVersion(current, shared, true) || !old.WaitOne(0))
                throw new Exception("A chat launch with an older instance must recall that version and report the mismatch.");
            using (var same = new EventWaitHandle(false, EventResetMode.AutoReset, current))
            using (var chat = new EventWaitHandle(false, EventResetMode.AutoReset, current + ".Chat"))
            {
                if (!AppEntry.RecallRunningVersion(current, shared) || !same.WaitOne(0) || old.WaitOne(0) || chat.WaitOne(0))
                    throw new Exception("A second launch of the same version must recall it only once.");
                if (!AppEntry.RecallRunningVersion(current, shared, true) || !chat.WaitOne(0) || same.WaitOne(0) || old.WaitOne(0))
                    throw new Exception("A chat launch must target only the current version's chat listener.");
                string branchShared = shared + ".Branch.sample";
                string branchVersion = branchShared + ".current";
                using (var branchWake = new EventWaitHandle(false, EventResetMode.AutoReset, branchShared))
                using (var branchChat = new EventWaitHandle(false, EventResetMode.AutoReset, branchVersion + ".Chat")) {
                    if (!AppEntry.RecallRunningVersion(branchVersion, branchShared, true) ||
                        !branchChat.WaitOne(0) || branchWake.WaitOne(0) || chat.WaitOne(0) || old.WaitOne(0))
                        throw new Exception("A repeated branch launch must never wake the main chat or another branch.");
                }
            }
        }
        Console.WriteLine("Relaunch signals passed for normal launches, full chat and version switches.");
    }
}
