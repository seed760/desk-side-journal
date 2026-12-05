using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed partial class ReadingEntry
    {
        public string ParentQuestion { get; set; }
        public string[] ArchivePermissions { get; set; }
        public DateTime? SharedUtc { get; set; }
        [ScriptIgnore] public bool OnlyTitle { get { return String.IsNullOrWhiteSpace(Summary) || Summary.Trim()==(Title??"").Trim(); } }
        [ScriptIgnore] public string QuestionKey { get {
            if (!ZhihuOfficialClient.IsPostUrl(Url)) return null;
            var pieces=new Uri(Url).AbsolutePath.Trim('/').Split('/');
            return pieces.Length>=2 && pieces[0].Equals("question",StringComparison.OrdinalIgnoreCase) ? "question/"+pieces[1] : ParentQuestion;
        } }
        [ScriptIgnore] public string ArchiveSource { get {
            if(ProfileSource!=null) return ProfileSource;
            var reason=Reason??"";
            int separator=reason.IndexOf(" · ",StringComparison.Ordinal);
            return separator<0 ? reason : reason.Substring(0,separator);
        } }
    }

    internal sealed class ReadingArchivePage
    {
        internal int Total,Page=1;
        internal List<ReadingEntry> Entries=new List<ReadingEntry>();
        internal HashSet<string> Permissions=new HashSet<string>(StringComparer.Ordinal);
        internal string WebOwner;
    }

    internal sealed partial class ZhihuReadingService
    {
        private readonly Dictionary<string,string> indexedHot=new Dictionary<string,string>(StringComparer.Ordinal);
        private bool archiveReady,shareReceiptsChecked,checkQueuedDeliveries=true;
        private string ArchivePath { get { return Path.Combine(companion.DataDirectory,"reading-archive.sqlite3"); } }
        private ReadingArchiveDatabase Database()
        {
            var db=new ReadingArchiveDatabase(ArchivePath);
            if (archiveReady) return db;
            try {
                db.Execute("CREATE TABLE IF NOT EXISTS posts (scope TEXT NOT NULL,id TEXT NOT NULL,read_at INTEGER NOT NULL,"+
                    "question TEXT,origin TEXT,profile TEXT,activity TEXT,required TEXT NOT NULL,web INTEGER,owner TEXT,terms TEXT,body TEXT NOT NULL,PRIMARY KEY(scope,id))");
                db.Execute("CREATE INDEX IF NOT EXISTS read_order ON posts(scope,read_at DESC,id)");
                db.Execute("CREATE INDEX IF NOT EXISTS question_posts ON posts(scope,question)");
                db.Execute("CREATE TABLE IF NOT EXISTS shared (scope TEXT NOT NULL,id TEXT NOT NULL,at INTEGER NOT NULL,PRIMARY KEY(scope,id))");
                archiveReady=true; return db;
            } catch { db.Dispose(); throw; }
        }
        private static string EntryId(ReadingEntry entry) { return ZhihuOfficialClient.PostKey(entry.Url); }
        private static long UtcTicks(DateTime stamp)
        { return stamp.Kind==DateTimeKind.Local ? stamp.ToUniversalTime().Ticks : stamp.Ticks; }

        // The small operational ledger still owns retries, quotas and pending deliveries. Upsert its
        // changes before another reading can evict a hot row. A restart can safely replay the same rows.
        private void IndexHot(List<ReadingEntry> entries)
        {
            var json=new JavaScriptSerializer();
            var next=new Dictionary<string,string>(StringComparer.Ordinal);
            var changed=new List<ReadingEntry>();
            foreach(var entry in entries) {
                string key=entry.Scope+"|"+EntryId(entry),body=json.Serialize(entry),previous;
                next[key]=body;
                if (!indexedHot.TryGetValue(key,out previous) || previous!=body) changed.Add(entry);
            }
            if(changed.Count>0) using(var db=Database()) {
                db.Execute("BEGIN IMMEDIATE");
                foreach(var entry in changed) {
                    string id=EntryId(entry);
                    string terms=String.Join(" ",new[]{entry.Title,entry.Author,entry.Topic,entry.Reason,entry.Summary,entry.Reflection}).ToLowerInvariant();
                    var access=ReadingAccess.From(entry);
                    string grants=String.Concat(access.Sources.Select(s=>"|"+s+"|"));
                    db.Execute("INSERT OR REPLACE INTO posts(scope,id,read_at,question,origin,profile,activity,required,web,owner,terms,body) VALUES(?,?,?,?,?,?,?,?,?,?,?,?)",
                        entry.Scope,id,UtcTicks(entry.ReadUtc),entry.QuestionKey,entry.ArchiveSource,entry.ProfileSource,entry.ActivitySource,
                        grants,ZhihuAccountService.UsesWebProfile(access.Sources) ? 1 : 0,
                        entry.ProfileWebOwner,terms,next[entry.Scope+"|"+id]);
                    if(entry.SharedUtc.HasValue) SaveShare(db,entry.Scope,id,entry.SharedUtc.Value);
                }
                db.Execute("COMMIT");
            }
            indexedHot.Clear();
            foreach(var row in next) indexedHot.Add(row.Key,row.Value);
            // Delivery commits to the chat before its archive stamp. Recover that window on
            // restart, also for an old post which has long since left the working ledger.
            if(!shareReceiptsChecked && File.Exists(ArchivePath)) {
                var letters=companion.ArchivedLetterTimes();
                if(letters.Count>0) using(var db=Database()) {
                    db.Execute("BEGIN IMMEDIATE");
                    foreach(var row in letters) {
                        int split=row.Key.LastIndexOf('|');
                        string scope=row.Key.Substring(0,split),id=row.Key.Substring(split+1);
                        using(var exists=db.Query("SELECT 1 FROM posts WHERE scope=? AND id=?",scope,id))
                            if(exists.Read()) SaveShare(db,scope,id,row.Value);
                    }
                    db.Execute("COMMIT");
                }
                shareReceiptsChecked=true;
            }
        }
        private sealed class ArchiveVisibility
        {
            public string Scope { get; set; }
            public string[] Allowed { get; set; }
            public string WebOwner { get; set; }

            internal string Where(List<object> args)
            {
                args.Add(Scope);
                var allowed=Allowed??new string[0];
                string remaining="required";
                foreach(string source in allowed) { remaining="replace("+remaining+",?,'')"; args.Add("|"+source+"|"); }
                args.Add(WebOwner);
                return "posts.scope=? AND "+remaining+"='' AND (profile IS NULL OR profile<>'activities' OR activity IS NOT NULL) AND (web=0 OR owner=?)";
            }
        }
        private ArchiveVisibility CurrentArchive()
        {
            string scope=companion.Zhihu.ReadingScope;
            if(disposed || scope==null) return null;
            return new ArchiveVisibility {Scope=scope+"."+companion.ActivePersona.Id,WebOwner=companion.Zhihu.ProfileWebOwner,
                Allowed=ZhihuAccountService.ProfileSources.Select(s=>s.Key).Concat(new[]{companion.Zhihu.WebsitePermission})
                    .Where(key=>key!=null && companion.Zhihu.ProfileAccess(key)).ToArray()};
        }
        internal async Task<bool> VerifyArchiveWebsiteAsync(string personaId,int revision,CancellationToken token)
        {
            var zhihu=companion.Zhihu;
            string grant=zhihu.WebsitePermission;
            if (!zhihu.WebsiteBrowsingEnabled || grant==null || zhihu.ProfileAccess(grant)) return true;
            lock (gate) {
                token.ThrowIfCancellationRequested();
                if (disposed || zhihu.Revision!=revision || companion.ActivePersona.Id!=personaId) throw new OperationCanceledException();
                if (zhihu.ReadingScope==null || !File.Exists(ArchivePath)) return true;
                using (var db=Database())
                using (var row=db.Query("SELECT 1 FROM posts WHERE scope=? AND instr(required,?)>0 LIMIT 1",zhihu.ReadingScope+"."+personaId,"|"+grant+"|"))
                    if (!row.Read()) return true;
            }
            try { await zhihu.VerifyWebsiteOwnerAsync(revision,token).ConfigureAwait(false); }
            catch (Exception ex) {
                token.ThrowIfCancellationRequested();
                if (ex is OperationCanceledException || !(ex is InvalidOperationException || ex is IOException || ex is TimeoutException)) throw;
                return false;
            }
            return zhihu.ProfileAccess(grant);
        }
        internal ReadingArchivePage ArchivePage(string query=null,DateTime? from=null,DateTime? through=null,int page=1,int size=6,
            string question=null,string source=null,ReadingEntry carryInto=null)
        {
            lock(gate) {
                var result=new ReadingArchivePage();
                int revision=companion.Zhihu.Revision;
                var visible=CurrentArchive(); if(visible==null) return result;
                if(carryInto!=null) {
                    visible.Allowed=visible.Allowed.Intersect(ReadingAccess.From(carryInto).Sources).ToArray();
                    if(visible.WebOwner!=carryInto.ProfileWebOwner) visible.WebOwner=null;
                }
                Load();
                var args=new List<object>(); string where=visible.Where(args);
                if(!String.IsNullOrWhiteSpace(query)) {
                    foreach(var word in query.Trim().ToLowerInvariant().Split((char[])null,StringSplitOptions.RemoveEmptyEntries).Distinct().Take(16)) {
                        where+=" AND instr(terms,?)>0"; args.Add(word);
                    }
                }
                if(from.HasValue) { where+=" AND read_at>=?"; args.Add(BeijingTime.FromWall(from.Value.Date).UtcTicks); }
                if(through.HasValue && through.Value.Date<DateTime.MaxValue.Date) {
                    where+=" AND read_at<?"; args.Add(BeijingTime.FromWall(through.Value.Date.AddDays(1)).UtcTicks);
                }
                if(!String.IsNullOrEmpty(question)) { where+=" AND question=?"; args.Add(question); }
                if(!String.IsNullOrEmpty(source)) { where+=" AND (origin=? OR activity=?)"; args.Add(source); args.Add(source); }
                size=Math.Max(1,Math.Min(50,size));
                using(var db=Database()) {
                    db.Execute("BEGIN");
                    using(var counts=db.Query("SELECT count(*),required,web,owner FROM posts WHERE "+where+
                        " GROUP BY required,web,owner",args.ToArray()))
                        while(counts.Read()) {
                            result.Total=checked(result.Total+(int)counts.Number(0));
                            result.Permissions.UnionWith(counts.Text(1).Split(new[]{'|'},StringSplitOptions.RemoveEmptyEntries));
                            if(counts.Number(2)==1) result.WebOwner=counts.Text(3);
                        }
                    result.Page=Math.Max(1,Math.Min(page,Math.Max(1,(int)Math.Ceiling((double)result.Total/size))));
                    args.Add(size); args.Add((result.Page-1)*(long)size);
                    using(var rows=db.Query(SelectPosts+where+" ORDER BY read_at DESC,posts.id LIMIT ? OFFSET ?",args.ToArray()))
                        while(rows.Read()) result.Entries.Add(ReadArchived(rows));
                }
                if (revision!=companion.Zhihu.Revision || visible.Scope!=companion.Zhihu.ReadingScope+"."+companion.ActivePersona.Id)
                    throw new OperationCanceledException("阅读资料已经切换。");
                return result;
            }
        }
        private const string SelectPosts="SELECT body,at FROM posts LEFT JOIN shared USING(scope,id) WHERE ";
        private static ReadingEntry ReadArchived(ReadingArchiveDatabase.Statement row)
        {
            var e=new JavaScriptSerializer().Deserialize<ReadingEntry>(row.Text(0));
            if(row.Number(1)>0) { e.SharedUtc=new DateTime(row.Number(1),DateTimeKind.Utc); e.LetterShown=true; }
            return e;
        }
        internal ReadingEntry ArchiveEntry(string id)
        {
            lock(gate) {
                int revision=companion.Zhihu.Revision;
                var visible=CurrentArchive(); if(visible==null || String.IsNullOrEmpty(id)) return null;
                Load(); var args=new List<object>(); string where=visible.Where(args); args.Add(id);
                using(var db=Database())
                using(var row=db.Query(SelectPosts+where+" AND posts.id=?",args.ToArray())) {
                    var entry=row.Read() ? ReadArchived(row) : null;
                    if(revision!=companion.Zhihu.Revision || visible.Scope!=companion.Zhihu.ReadingScope+"."+companion.ActivePersona.Id) return null;
                    return entry;
                }
            }
        }
        private static void SaveShare(ReadingArchiveDatabase db,string scope,string id,DateTime utc)
        {
            db.Execute("INSERT OR REPLACE INTO shared(scope,id,at) VALUES(?,?,max(?,coalesce((SELECT at FROM shared WHERE scope=? AND id=?),0)))",
                scope,id,UtcTicks(utc),scope,id);
        }
        private void RestoreQueuedDeliveries(Ledger ledger)
        {
            if(!checkQueuedDeliveries || !File.Exists(ArchivePath)) return;
            bool changed=false;
            using(var db=Database())
            foreach(var group in ledger.Entries.Where(e=>!e.LetterShown || !e.SharedUtc.HasValue).GroupBy(e=>e.Scope)) {
                var entries=group.ToLookup(EntryId,StringComparer.Ordinal);
                var ids=entries.Select(g=>g.Key).ToArray();
                using(var dates=db.Query("SELECT id,at FROM shared WHERE scope=? AND id IN ("+
                    String.Join(",",ids.Select(id=>"?"))+")",new[]{group.Key}.Concat(ids).ToArray())) {
                    while(dates.Read()) foreach(var entry in entries[dates.Text(0)]) {
                        entry.LetterShown=true;
                        entry.SharedUtc=new DateTime(dates.Number(1),DateTimeKind.Utc);
                        changed=true;
                    }
                }
            }
            if(changed) Save(ledger);
            checkQueuedDeliveries=false;
        }
        internal void MarkArchiveLetter(string personaId,string binding,string id,DateTime sentUtc)
        {
            lock(gate) {
                try {
                    if(binding!=companion.Zhihu.ReadingScope || personaId!=companion.ActivePersona.Id || ArchiveEntry(id)==null) return;
                    using(var db=Database()) SaveShare(db,binding+"."+personaId,id,sentUtc);
                    // A previously queued short draft and an archive letter are the same delivery.
                    // Reconcile only still-present rows: clearing a notebook must never recreate a post.
                    checkQueuedDeliveries=true;
                    Load();
                } catch(Exception ex) {
                    if(!(ex is IOException || ex is UnauthorizedAccessException)) throw;
                    // The chat receipt already exists. The UI can show that committed letter now.
                    // Reconcile its date and the short-draft queue on the next successful ledger read.
                    shareReceiptsChecked=false; checkQueuedDeliveries=true;
                }
            }
        }
        private HashSet<string> AlreadyArchived(string scope,IEnumerable<ZhihuPost> posts)
        {
            var keys=posts.Where(p=>p!=null).Select(p=>ZhihuOfficialClient.PostKey(p.Url)).Where(k=>k!=null).Distinct().ToArray();
            var found=new HashSet<string>(StringComparer.Ordinal);
            if(keys.Length==0 || !File.Exists(ArchivePath)) return found;
            using(var db=Database()) for(int offset=0;offset<keys.Length;offset+=200) {
                var batch=keys.Skip(offset).Take(200).ToArray();
                using(var rows=db.Query("SELECT id FROM posts WHERE scope=? AND id IN ("+String.Join(",",batch.Select(k=>"?"))+")",
                    new[]{scope}.Concat(batch).ToArray()))
                    while(rows.Read()) found.Add(rows.Text(0));
            }
            return found;
        }
        internal void ClearArchive(string expectedPersona,string expectedBinding)
        {
            lock(gate) {
                var visibility=CurrentArchive();
                if(visibility==null || expectedBinding!=companion.Zhihu.ReadingScope || expectedPersona!=companion.ActivePersona.Id)
                    throw new InvalidOperationException("账号或人设已经切换，请重新打开阅读手帐。");
                var ledger=Load();
                var args=new List<object>(); string where=visibility.Where(args);
                var keep=new HashSet<string>(ledger.Seen,StringComparer.Ordinal);
                using(var db=Database())
                using(var rows=db.Query("SELECT id FROM posts WHERE "+where,args.ToArray()))
                    while(rows.Read()) keep.Remove(visibility.Scope+"|"+rows.Text(0));
                ledger.Seen.RemoveAll(key=>!keep.Contains(key));
                ledger.Entries.RemoveAll(e=>e.Scope==visibility.Scope && Permitted(e));
                ledger.PendingArchiveClear=visibility;
                Save(ledger);
                CompleteArchiveClear(ledger);
                CancelVisit();
            }
        }
        private void CompleteArchiveClear(Ledger ledger)
        {
            var pending=ledger.PendingArchiveClear;
            if(pending==null) return;
            var args=new List<object>(); string where=pending.Where(args);
            using(var db=Database()) {
                db.Execute("BEGIN IMMEDIATE");
                db.Execute("DELETE FROM shared WHERE scope=? AND id IN (SELECT id FROM posts WHERE "+where+")",
                    new object[]{pending.Scope}.Concat(args).ToArray());
                db.Execute("DELETE FROM posts WHERE "+where,args.ToArray());
                db.Execute("COMMIT");
            }
            ledger.PendingArchiveClear=null;
            Save(ledger);
        }
    }
}
