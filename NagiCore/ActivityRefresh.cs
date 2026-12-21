using System;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed class ActivityRefresh<T> : IDisposable
    {
        private readonly Dispatcher dispatcher;
        private readonly Action<T> publish;
        private readonly T failure;
        private Func<T> pending;
        private int revision;
        private bool reading;
        private bool disposed;

        public ActivityRefresh(Dispatcher dispatcher, Action<T> publish, T failure)
        {
            this.dispatcher = dispatcher;
            this.publish = publish;
            this.failure = failure;
        }

        public void Request(Func<T> read)
        {
            if (disposed) return;
            revision++;
            pending = read;
            Start();
        }

        public void Hide()
        {
            revision++;
            pending = null;
        }

        public void Dispose()
        {
            disposed = true;
            Hide();
        }

        private void Start()
        {
            if (reading || pending == null) return;
            reading = true;
            var startedAt = revision;
            var read = pending;
            pending = null;

            Task.Run(read).ContinueWith(task =>
            {
                var result = task.Status == TaskStatus.RanToCompletion ? task.Result : failure;
                if (task.IsFaulted) NagiLog.Error("Activity: background read failed", task.Exception);
                dispatcher.BeginInvoke(new Action(() =>
                {
                    reading = false;
                    if (startedAt == revision) publish(result);
                    Start();
                }), DispatcherPriority.Background);
            }, TaskScheduler.Default);
        }
    }
}
