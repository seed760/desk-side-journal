using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Threading;

namespace ZhihuPet
{
    // UTC session boundaries are shared by all feelings, including delayed chat
    // judgments and all personas. A tiny checkpoint keeps the private transcript
    // out of periodic writes. Only the process owning the desktop singleton writes.
    internal sealed class MoodSession
    {
        public long Start { get; set; }
        public long End { get; set; }
    }

    internal sealed class MoodClock
    {
        public long Since { get; set; }
        public List<MoodSession> Sessions { get; set; }
        private bool running;
        private long NowFloor { get { return Sessions.Count == 0 ? Since : Sessions[Sessions.Count-1].End; } }
        // Even an entirely offline reaction has finished fading in 50 hours.
        private static readonly long History = TimeSpan.FromHours(51).Ticks;

        public MoodClock() { Sessions = new List<MoodSession>(); }

        internal void Resume(DateTime utc, bool afterSleep = false)
        {
            // Some Windows sleep modes broadcast resume without a prior suspend.
            // In that case end the earlier interval at its last confirmed heartbeat.
            if (afterSleep && running && utc.ToUniversalTime().Ticks - NowFloor > TimeSpan.FromMinutes(1).Ticks)
                running = false;
            if (running) return;
            long now = utc.ToUniversalTime().Ticks;
            if (Since == 0) Since = now; // Time already passed on an old version retains its old weight.
            now = Math.Max(now,NowFloor);
            Sessions.RemoveAll(s => s.End < now - History);
            if (Sessions.Count == 0 || Sessions[Sessions.Count-1].End != now)
                Sessions.Add(new MoodSession {Start=now, End=now});
            running = true;
        }

        internal void Checkpoint(DateTime utc, bool stop)
        {
            if (!running) return;
            long now = Math.Max(NowFloor,utc.ToUniversalTime().Ticks);
            var last = Sessions[Sessions.Count-1];
            last.End = now;
            Sessions.RemoveAll(s => s.End < now - History);
            running = !stop;
        }

        internal static TimeSpan Age(StoredPersona owner, DateTime at, DateTime utc)
        {
            long from = at.ToUniversalTime().Ticks, to = utc.ToUniversalTime().Ticks;
            var clock = owner.EmotionalClock;
            // A standalone chat service without a desktop lifecycle counts as running.
            if (clock == null || clock.Since == 0)
                return TimeSpan.FromTicks(to < from ? -1 : Rate(to-from,4,5));
            lock (clock) return clock.Elapsed(from,to);
        }

        private TimeSpan Elapsed(long from,long to)
        {
            to = Math.Max(to,NowFloor);
            if (to < from) return TimeSpan.FromTicks(-1);
            long beforeUpgrade = Math.Max(0,Since-from);
            from = Math.Max(from,Since);
            long online = 0;
            for (int i = Sessions.Count-1; i >= 0; i--) {
                var session = Sessions[i];
                long end = running && i == Sessions.Count-1 ? to : Math.Min(to,session.End);
                if (end <= from) break;
                online += Math.Max(0,end-Math.Max(from,session.Start));
            }
            long offline = to - from - online;
            return TimeSpan.FromTicks(beforeUpgrade + Rate(online,4,5) + Rate(offline,2,25));
        }

        private static long Rate(long ticks,int numerator,int denominator)
        { return ticks / denominator * numerator + ticks % denominator * numerator / denominator; }

        internal static bool Fresh(StoredPersona owner, DateTime at, DateTime now, TimeSpan limit)
        {
            var age = Age(owner,at,now);
            return age >= TimeSpan.Zero && age < limit;
        }

        internal static MoodClock Load(string path)
        {
            string raw;
            try { raw = File.ReadAllText(path,Encoding.UTF8); }
            catch (FileNotFoundException) { return new MoodClock(); }
            catch (DirectoryNotFoundException) { return new MoodClock(); }
            MoodClock clock;
            try { clock = new JavaScriptSerializer().Deserialize<MoodClock>(raw); }
            catch (ArgumentException ex) { throw new InvalidDataException("心情计时记录无法读取。",ex); }
            catch (InvalidOperationException ex) { throw new InvalidDataException("心情计时记录无法读取。",ex); }
            catch (FormatException ex) { throw new InvalidDataException("心情计时记录中的时间无效。",ex); }
            catch (OverflowException ex) { throw new InvalidDataException("心情计时记录中的时间无效。",ex); }
            if (clock == null || clock.Since <= 0 || clock.Since > DateTime.MaxValue.Ticks || clock.Sessions == null)
                throw new InvalidDataException("心情计时记录无法读取。");
            long end = clock.Since;
            foreach (var session in clock.Sessions) {
                if (session == null || session.Start < end || session.End < session.Start || session.End > DateTime.MaxValue.Ticks)
                    throw new InvalidDataException("心情计时记录中的时间无效。");
                end = session.End;
            }
            return clock;
        }
    }

    public sealed partial class CompanionService
    {
        private MoodClock emotionalClock;
        private DispatcherTimer moodCheckpoint;
        private bool canSaveMoodClock;
        private string MoodClockPath { get { return Path.Combine(ChatDataDirectory,"mood-clock.json"); } }

        private MoodClock ReadMoodClock(bool writer)
        {
            try { return MoodClock.Load(MoodClockPath); }
            catch (InvalidDataException ex) {
                Trace.TraceWarning("心情计时记录损坏。{0}",ex.Message);
                if (writer) {
                    canSaveMoodClock = false;
                    try {
                        File.Move(MoodClockPath,MoodClockPath + ".invalid-" + Guid.NewGuid().ToString("N"));
                        canSaveMoodClock = true;
                    }
                    catch (IOException move) { Trace.TraceWarning("无法保留旧计时记录。{0}",move.Message); }
                    catch (UnauthorizedAccessException move) { Trace.TraceWarning("无法保留旧计时记录。{0}",move.Message); }
                }
            }
            catch (IOException ex) { if (writer) canSaveMoodClock = false; Trace.TraceWarning("无法读取心情计时。{0}",ex.Message); }
            catch (UnauthorizedAccessException ex) { if (writer) canSaveMoodClock = false; Trace.TraceWarning("无法读取心情计时。{0}",ex.Message); }
            return new MoodClock();
        }

        internal void StartMoodClock()
        {
            if (moodCheckpoint != null) return;
            canSaveMoodClock = true;
            var clock = ReadMoodClock(true);
            clock.Resume(DateTime.UtcNow);
            emotionalClock = clock;
            SaveMoodClock();
            moodCheckpoint = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            moodCheckpoint.Tick += delegate { TickMoodClock(false); };
            moodCheckpoint.Start();
        }

        internal void MoodPowerChanged(bool suspended)
        {
            if (moodCheckpoint == null) return;
            if (suspended) {
                moodCheckpoint.Stop();
                TickMoodClock(true);
            }
            else {
                lock (emotionalClock) { emotionalClock.Resume(DateTime.UtcNow,true); SaveMoodClock(); }
                moodCheckpoint.Start();
            }
        }

        internal void StopMoodClock()
        {
            if (moodCheckpoint == null) return;
            moodCheckpoint.Stop();
            TickMoodClock(true);
            moodCheckpoint = null;
        }

        private void TickMoodClock(bool stop)
        {
            lock (emotionalClock) {
                emotionalClock.Checkpoint(DateTime.UtcNow,stop);
                SaveMoodClock();
            }
        }

        private void SaveMoodClock()
        {
            if (!canSaveMoodClock) return;
            try { Persist(MoodClockPath,Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(emotionalClock))); }
            catch (IOException ex) { Trace.TraceWarning("心情计时暂未保存，将在下次检查时重试。{0}",ex.Message); }
            catch (UnauthorizedAccessException ex) { Trace.TraceWarning("心情计时暂未保存。{0}",ex.Message); }
        }
    }
}
