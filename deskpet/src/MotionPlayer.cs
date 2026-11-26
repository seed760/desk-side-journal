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
            internal int Index, Count;
            internal TimeSpan Interval;
        }

        readonly BlockingCollection<Sample> queue = new BlockingCollection<Sample>(QueueCapacity);
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly object lifetime = new object();
        internal Exception Error { get; private set; }
        internal bool Finished { get { return queue.IsCompleted; } }

        internal MotionPlayer(PetAction action, bool lastOnly, Func<PetAction, IdleMotion> open)
        {
            Task.Run(delegate
            {
                try
                {
                    using (var motion = open(action))
                    {
                        for (int i = lastOnly ? motion.Count - 1 : 0; i < motion.Count; i++)
                        {
                            stop.Token.ThrowIfCancellationRequested();
                            var sample = new Sample { Bitmap = motion.Frame(i), Index = i, Count = motion.Count, Interval = motion.Interval };
                            queue.Add(sample, stop.Token);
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
                        if (disposed) stop.Dispose();
                    }
                }
            });
        }

        internal bool TryTake(out Sample sample) { return queue.TryTake(out sample); }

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
                if (workerFinished) stop.Dispose();
            }
        }
    }
}
