using System;
using System.IO;
using System.Threading;

namespace ZhihuPet
{
    internal static class AtomicFile
    {
        // The caller has completely written, flushed and closed a unique file in this directory.
        // Remember which operation we started with: a retry must never replace a newly-created
        // target when the original operation was an exclusive first publish.
        internal static void Publish(string temporary, string destination, Action<string, string> replace)
        {
            bool replacing = File.Exists(destination);
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    if (replacing) replace(temporary, destination);
                    else File.Move(temporary, destination);
                    return;
                }
                catch (IOException ex)
                {
                    int code = ex.HResult & 0xffff;
                    // Sharing / lock violation, or ERROR_UNABLE_TO_REMOVE_REPLACED (1175).
                    // Windows leaves the original names intact for these ReplaceFile failures.
                    if (attempt >= 8 || (code != 32 && code != 33 && code != 1175) ||
                        !File.Exists(temporary) || File.Exists(destination) != replacing) throw;
                    Thread.Sleep(30);
                }
            }
        }
    }
}
