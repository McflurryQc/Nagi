using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Nagi.Core
{
    public sealed class StreamDevices : IDisposable
    {
        private readonly StreamDeviceStore store;
        private readonly DispatcherTimer timer;
        private readonly Func<int, string, string, CancellationToken, Task<StreamResult>> read;
        private readonly List<StreamDevice> devices;
        private readonly FileSystemWatcher watcher;
        private int configurationChanged = 1;
        private StreamConnection connection;
        private string token;
        private CancellationTokenSource pending;
        private bool stopped;

        public StreamDevices(StreamDeviceStore store, Dispatcher dispatcher,
            Func<int, string, string, CancellationToken, Task<StreamResult>> read = null)
        {
            this.store = store;
            this.read = read ?? VibepolloClient.Read;
            devices = store.ReadDevices().Where(device => !string.IsNullOrWhiteSpace(device?.Id))
                .GroupBy(device => device.Id, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToList();
            var folder = Path.GetDirectoryName(store.ConnectionPath);
            Directory.CreateDirectory(folder);
            watcher = new FileSystemWatcher(folder, Path.GetFileName(store.ConnectionPath));
            watcher.Changed += MarkConfigurationChanged;
            watcher.Created += MarkConfigurationChanged;
            watcher.Deleted += MarkConfigurationChanged;
            watcher.Renamed += MarkConfigurationChanged;
            watcher.Error += (sender, args) => Interlocked.Exchange(ref configurationChanged, 1);
            watcher.EnableRaisingEvents = true;
            timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(3) };
            timer.Tick += async (sender, args) => await Poll();
        }

        public event Action Changed;
        public StreamStatus Status { get; private set; } = StreamStatus.NotConfigured;
        public StreamDevice Active { get; private set; }
        public IReadOnlyList<StreamDevice> Devices => devices;

        public async void Start()
        {
            if (stopped || timer.IsEnabled) return;
            timer.Start();
            await Poll();
        }

        public async Task Poll()
        {
            if (stopped || pending != null) return;

            using (var request = new CancellationTokenSource())
            {
                pending = request;
                try
                {
                    if (Interlocked.Exchange(ref configurationChanged, 0) != 0)
                    {
                        var configured = await Task.Run(store.ReadConnection);
                        if (request.IsCancellationRequested) return;
                        if (connection == null || !configured.Matches(connection))
                        {
                            connection = configured;
                            var key = string.IsNullOrEmpty(configured.ProtectedToken) ? null :
                                await Task.Run(() => Secret.Unprotect(configured.ProtectedToken, SecretPurpose.Vibepollo));
                            if (request.IsCancellationRequested) return;
                            token = key;
                            Publish(string.IsNullOrEmpty(configured.ProtectedToken)
                                ? StreamStatus.NotConfigured : StreamStatus.Checking);
                        }
                    }

                    if (string.IsNullOrEmpty(connection.ProtectedToken)) return;
                    if (!VibepolloClient.ValidToken(token)) { Publish(StreamStatus.TokenRejected); return; }
                    if (connection.Port < 1 || connection.Port > 65535) { Publish(StreamStatus.Unavailable); return; }

                    var result = await read(connection.Port, token, connection.Pin, request.Token);
                    if (request.IsCancellationRequested) return;
                    // A save can finish before Windows delivers its file notification.
                    var latest = await Task.Run(store.ReadConnection);
                    if (request.IsCancellationRequested) return;
                    if (latest.Matches(connection)) Apply(result);
                    else
                    {
                        Interlocked.Exchange(ref configurationChanged, 1);
                        Publish(string.IsNullOrEmpty(latest.ProtectedToken) ? StreamStatus.NotConfigured : StreamStatus.Checking);
                    }
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested) { }
                finally
                {
                    pending = null;
                }
            }
        }

        private void MarkConfigurationChanged(object sender, FileSystemEventArgs args) =>
            Interlocked.Exchange(ref configurationChanged, 1);

        private void Apply(StreamResult result)
        {
            if (result.Status != StreamStatus.Connected)
            {
                Publish(result.Status);
                return;
            }

            var device = devices.FirstOrDefault(entry => string.Equals(entry.Id, result.Id, StringComparison.OrdinalIgnoreCase));
            var renamed = device == null || device.Name != result.Name;
            if (device == null)
            {
                device = new StreamDevice { Id = result.Id };
                devices.Add(device);
            }
            if (renamed)
            {
                device.Name = result.Name;
                Save();
            }
            Publish(result.Status, device, renamed);
        }

        public void SetPreference(Action change)
        {
            change();
            Save();
            Changed?.Invoke();
        }

        public NagiSettings Effective(NagiSettings profile)
        {
            var performance = profile.PerformanceMode || Active?.StreamLook == true;
            var size = Active?.CoverSize ?? profile.CoverSize;
            if (profile.PerformanceMode == performance && profile.CoverSize == size) return profile;
            var effective = profile.Clone();
            effective.PerformanceMode = performance;
            effective.CoverSize = size;
            return effective;
        }

        private void Publish(StreamStatus status, StreamDevice device = null, bool changed = false)
        {
            if (!changed && Status == status && Active == device) return;
            Status = status;
            Active = device;
            Changed?.Invoke();
        }

        private void Save()
        {
            try { store.WriteDevices(devices); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                NagiLog.Error("Streaming: device preferences could not be saved", error);
            }
        }

        public void Dispose()
        {
            if (stopped) return;
            stopped = true;
            watcher.Dispose();
            token = null;
            timer.Stop();
            pending?.Cancel();
        }
    }
}
