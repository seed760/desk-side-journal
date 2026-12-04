using System;
using System.Collections.Generic;
using System.Linq;

namespace ZhihuPet
{
    // A derived star or letter follows the same permissions as the page that supplied it.
    internal sealed class ReadingAccess
    {
        public string[] Sources { get; set; }
        public string WebOwner { get; set; }
        public bool PublicReading { get; set; }

        internal static ReadingAccess From(ReadingEntry entry)
        {
            if (entry == null) return null;
            if (entry.ProfileSource == null && entry.ActivitySource == null)
                return new ReadingAccess { Sources = new string[0], PublicReading = true };
            return new ReadingAccess { Sources = new[] { entry.ProfileSource, entry.ActivitySource }.Where(s => s != null).Distinct().ToArray(),
                WebOwner = entry.ProfileWebOwner };
        }
        internal static bool Allowed(ReadingAccess access, ZhihuAccountService account, bool legacyReading = false)
        {
            if (access == null) return !legacyReading || account == null || !account.UnresolvedReadingOrigins;
            if (access.PublicReading && access.Sources != null && access.Sources.Length == 0) return true;
            return account != null && access.Sources != null && access.Sources.Length != 0 &&
                access.Sources.All(account.ProfileAccess) && (!ZhihuAccountService.UsesWebProfile(access.Sources) ||
                    access.WebOwner != null && access.WebOwner == account.ProfileWebOwner);
        }

        // A future public reflection may be kept after a private source is revoked. Only feed it
        // notes whose source requirements are already carried by that particular reading.
        internal static bool CanCarry(ReadingEntry target, ReadingAccess origin)
        {
            if (origin == null || origin.PublicReading) return true;
            return origin.Sources != null && origin.Sources.Length != 0 &&
                origin.Sources.All(s => s == target.ProfileSource || s == target.ActivitySource) &&
                (origin.WebOwner == null || origin.WebOwner == target.ProfileWebOwner);
        }
    }

    internal sealed partial class ZhihuAccountService
    {
        internal volatile bool UnresolvedReadingOrigins;
    }

    public sealed partial class CompanionService
    {
        private bool HiddenReadingEvidence(StoredPersona owner, ChatEntry entry)
        {
            return entry.MemoryIds != null && NotebookNotes(owner).Any(n => n.Binding != null && IsPostMemory(n.Kind) &&
                entry.MemoryIds.Contains(n.Id) && !ReadingAccess.Allowed(n.ReadAccess,Zhihu,n.LearningKind != "discussion"));
        }

        internal void RecoverReadingAccess(IEnumerable<ReadingEntry> entries)
        {
            var scoped = entries.ToLookup(e => e.Scope + "|" + ZhihuOfficialClient.PostKey(e.Url));
            if (scoped.Count == 0) return;
            Access(s => {
                bool changed = false;
                foreach (var owner in s.Characters)
                {
                    foreach (var node in NotebookNotes(owner).Where(n => n.ReadAccess == null && n.Binding != null &&
                        IsPostMemory(n.Kind) && n.LearningKind != "discussion"))
                    {
                        var entry = scoped[node.Binding + "." + owner.Id + "|" + ZhihuOfficialClient.PostKey(node.Url)].FirstOrDefault();
                        if (entry != null) { node.ReadAccess = ReadingAccess.From(entry); changed = true; }
                    }
                    if (owner.Letters == null) continue;
                    foreach (var letter in owner.Letters.Where(l => l.ReadAccess == null && l.Binding != null))
                    {
                        var entry = scoped[letter.Binding + "." + owner.Id + "|" + letter.Receipt].FirstOrDefault();
                        if (entry != null) { letter.ReadAccess = ReadingAccess.From(entry); changed = true; }
                    }
                }
                return changed;
            }, true, changed => changed);
        }
    }
}
