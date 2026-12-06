using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Web.Script.Serialization;

namespace ZhihuPet
{
    internal sealed class ModelUsageRow
    {
        internal DateTime StartedUtc;
        internal string Directory, ActivityId, Activity, Step, Model;
        internal int Sequence, Status;
        internal long? Input, Hit, Miss, Output, Reasoning;
    }

    internal static class ModelUsageLedger
    {
        // A user turn may start an independent feeling request alongside the visible answer.
        // AsyncLocal carries their shared activity across awaits without mixing concurrent turns.
        private sealed class Activity : IDisposable
        {
            internal readonly string Id=Guid.NewGuid().ToString("N");
            internal string Directory, Name;
            internal int Sequence;
            internal Activity Previous;
            public void Dispose() { current.Value=Previous; }
        }
        private static readonly AsyncLocal<Activity> current=new AsyncLocal<Activity>();
        private const string FileName="model-usage.sqlite3";

        internal static IDisposable Begin(string directory,string name)
        {
            var activity=new Activity {Directory=directory,Name=name,Previous=current.Value};
            current.Value=activity;
            return activity;
        }
        internal static IDisposable Ensure(string directory,string name)
        { return current.Value==null ? Begin(directory,name) : null; }

        internal static ModelUsageRow Start(string model,string step)
        {
            var activity=current.Value;
            if (activity==null) return null;
            return new ModelUsageRow {Directory=activity.Directory,ActivityId=activity.Id,Activity=activity.Name,Step=step??activity.Name,
                Sequence=Interlocked.Increment(ref activity.Sequence),StartedUtc=DateTime.UtcNow,Model=model};
        }

        private sealed class Envelope { public Usage usage { get; set; } }
        private sealed class Usage
        {
            public long? prompt_tokens { get; set; }
            public long? completion_tokens { get; set; }
            public long? prompt_cache_hit_tokens { get; set; }
            public long? prompt_cache_miss_tokens { get; set; }
            public PromptDetails prompt_tokens_details { get; set; }
            public OutputDetails completion_tokens_details { get; set; }
        }
        private sealed class PromptDetails { public long? cached_tokens { get; set; } }
        private sealed class OutputDetails { public long? reasoning_tokens { get; set; } }
        private static long? Count(long? value) { return value>=0 ? value : null; }

        internal static void Finish(ModelUsageRow row,int status,string response)
        {
            if (row==null) return;
            row.Status=status;
            if (!String.IsNullOrEmpty(response)) {
                try {
                    var envelope=new JavaScriptSerializer {MaxJsonLength=4*1024*1024}.Deserialize<Envelope>(response);
                    var u=envelope==null ? null : envelope.usage;
                    if (u!=null) {
                        row.Input=Count(u.prompt_tokens); row.Output=Count(u.completion_tokens);
                        row.Hit=Count(u.prompt_cache_hit_tokens)??(u.prompt_tokens_details==null ? null : Count(u.prompt_tokens_details.cached_tokens));
                        row.Miss=Count(u.prompt_cache_miss_tokens);
                        row.Reasoning=u.completion_tokens_details==null ? null : Count(u.completion_tokens_details.reasoning_tokens);
                    }
                } catch (ArgumentException) {} catch (InvalidOperationException) {} catch (FormatException) {} catch (OverflowException) {}
            }
            try {
                string directory=row.Directory;
                Directory.CreateDirectory(directory);
                using (var db=new ReadingArchiveDatabase(Path.Combine(directory,FileName))) {
                    db.Execute("CREATE TABLE IF NOT EXISTS requests (started INTEGER NOT NULL, activity_id TEXT NOT NULL, activity TEXT NOT NULL, step TEXT NOT NULL, sequence INTEGER NOT NULL, model TEXT, status INTEGER NOT NULL, input INTEGER, hit INTEGER, miss INTEGER, output INTEGER, reasoning INTEGER, PRIMARY KEY(activity_id,sequence))");
                    db.Execute("CREATE INDEX IF NOT EXISTS request_time ON requests(started)");
                    db.Execute("INSERT INTO requests VALUES(?,?,?,?,?,?,?,?,?,?,?,?)",row.StartedUtc.Ticks,row.ActivityId,row.Activity,row.Step,row.Sequence,
                        row.Model,row.Status,row.Input,row.Hit,row.Miss,row.Output,row.Reasoning);
                }
            } catch (Exception ex) {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is DllNotFoundException || ex is EntryPointNotFoundException)) throw;
                Trace.TraceWarning("模型用量明细未能保存。"+ex.GetType().Name);
            }
        }

        internal static List<ModelUsageRow> Read(string directory,DateTime day,int? hour)
        {
            var rows=new List<ModelUsageRow>();
            var path=Path.Combine(directory,FileName);
            if (!File.Exists(path)) return rows;
            DateTime start=BeijingTime.FromWall(day.Date.AddHours(hour??0)).UtcDateTime;
            DateTime end=hour.HasValue ? start.AddHours(1) : start.AddDays(1);
            using (var db=new ReadingArchiveDatabase(path))
            using (var q=db.Query("SELECT started,activity_id,activity,step,sequence,model,status,input,hit,miss,output,reasoning FROM requests WHERE started>=? AND started<? ORDER BY started DESC,rowid DESC",start.Ticks,end.Ticks)) {
                while (q.Read()) rows.Add(new ModelUsageRow {StartedUtc=new DateTime(q.Number(0),DateTimeKind.Utc),ActivityId=q.Text(1),Activity=q.Text(2),Step=q.Text(3),
                    Sequence=(int)q.Number(4),Model=q.Text(5),Status=(int)q.Number(6),Input=NullableNumber(q,7),Hit=NullableNumber(q,8),
                    Miss=NullableNumber(q,9),Output=NullableNumber(q,10),Reasoning=NullableNumber(q,11)});
            }
            return rows;
        }
        private static long? NullableNumber(ReadingArchiveDatabase.Statement q,int column)
        { return q.Text(column)==null ? (long?)null : q.Number(column); }
    }
}
