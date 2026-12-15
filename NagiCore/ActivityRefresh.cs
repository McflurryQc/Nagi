using System;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed class ActivityRefresh : IDisposable
    {
        private readonly Dispatcher dispatcher;
        private readonly Action<ActivityHistory> publish;
        private Func<ActivityHistory> pending;
        private int revision;
        private bool reading;
        private bool disposed;

        public ActivityRefresh(Dispatcher dispatcher, Action<ActivityHistory> publish)
        {
            this.dispatcher = dispatcher;
            this.publish = publish;
        }

        public void Request(Func<ActivityHistory> read)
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
                var result = task.Status == TaskStatus.RanToCompletion ? task.Result : ActivityHistory.Unavailable(ActivityHistoryState.Unreadable);
                if (task.IsFaulted) NagiLog.Error("Activity: history read failed", task.Exception);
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
