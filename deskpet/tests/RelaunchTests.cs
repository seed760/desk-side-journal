using System;
using System.Threading;
using ZhihuPet;

internal static class RelaunchTests
{
    public static void Main()
    {
        string shared = @"Local\ZhihuDeskPet-test-" + Guid.NewGuid().ToString("N");
        string current = shared + ".current";
        using (var old = new EventWaitHandle(false, EventResetMode.AutoReset, shared))
        {
            if (AppEntry.RecallRunningVersion(current, shared) || !old.WaitOne(0))
                throw new Exception("Starting a new version must bring back an older hidden pet before explaining the switch.");
            using (var same = new EventWaitHandle(false, EventResetMode.AutoReset, current))
                if (!AppEntry.RecallRunningVersion(current, shared) || !same.WaitOne(0) || old.WaitOne(0))
                    throw new Exception("A second launch of the same version must recall it only once.");
        }
        Console.WriteLine("Relaunch signals passed for a hidden older version and the current version.");
    }
}
