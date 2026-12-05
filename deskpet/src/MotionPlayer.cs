using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace ZhihuPet
{
    // One decoder per active action. While the queue is full the worker sleeps; cancellation
    // wakes it, closes the archive and discards buffered frames without waiting on the UI.
    internal sealed class MotionPlayer : IDisposable
    {
        internal const int QueueCapacity = 3;
        internal sealed class Sample
        {
            internal BitmapSource Bitmap;
            internal int Index;
            internal TimeSpan Interval;
        }

        readonly BlockingCollection<Sample> queue = new BlockingCollection<Sample>(QueueCapacity);
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly object lifetime = new object();
        internal Exception Error { get; private set; }
        internal bool Finished { get { return queue.IsCompleted; } }

        internal MotionPlayer(PetAction action, int start, int end, bool rewind, double speed, int repeatFrom = -1)
        {
            Task.Run(delegate
            {
                try
                {
                    using (var motion = IdleMotion.Open(action))
                    {
                        if (end < 0) end = motion.Count - 1;
                        if (start < 0 || end < start || end >= motion.Count ||
                            repeatFrom != -1 && (rewind || repeatFrom < start || repeatFrom >= end))
                            throw new System.IO.InvalidDataException("动作区间有误。");
                        var interval = TimeSpan.FromTicks((long)(motion.Interval.Ticks / speed));
                        int index = rewind ? end : start;
                        while (true)
                        {
                            stop.Token.ThrowIfCancellationRequested();
                            var sample = new Sample { Bitmap = motion.Frame(index), Index = index, Interval = interval };
                            queue.Add(sample, stop.Token);
                            if (index == (rewind ? start : end)) {
                                if (repeatFrom == -1) break;
                                index = repeatFrom;
                            } else index += rewind ? -1 : 1;
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception exc)
                {
                    if (!IdleMotion.IsMediaError(exc)) throw;
                    Error = exc;
                }
                finally
                {
                    queue.CompleteAdding();
                    lock (lifetime)
                    {
                        workerFinished = true;
                        if (disposed) Release();
                    }
                }
            });
        }

        internal bool TryTake(out Sample sample) { return queue.TryTake(out sample); }

        private void Release()
        {
            stop.Dispose();
            queue.Dispose();
        }

        bool disposed, workerFinished;
        public void Dispose()
        {
            lock (lifetime)
            {
                if (disposed) return;
                disposed = true;
                stop.Cancel();
                Sample unused;
                while (queue.TryTake(out unused)) { }
                if (workerFinished) Release();
            }
        }
    }
}
