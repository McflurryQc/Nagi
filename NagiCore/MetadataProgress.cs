using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.Remoting.Messaging;
using System.Runtime.Remoting.Proxies;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Plugins;

namespace Nagi.Core
{
    internal sealed class MetadataProgress : IDisposable
    {
        private static readonly Guid ExtraMetadataId = Guid.Parse(GameScreenshotSources.ExtraMetadataLoader);
        private readonly CancellationTokenSource stopping = new CancellationTokenSource();
        private readonly List<Action> restoreDialogs = new List<Action>();

        public void Attach(IPlayniteAPI api, Dispatcher dispatcher)
        {
            // Playnite 10 gives each extension its own API instance with a writable Dialogs property.
            var addOns = api.Addons.Plugins.Where(plugin => plugin.Id == ExtraMetadataId || plugin.Id == HltbReader.AddonId).ToArray();
            var sources = addOns.Select(plugin => new KeyValuePair<IPlayniteAPI, Plugin>(plugin.PlayniteApi, plugin)).ToList();

            // HowLongToBeat's shared database code opens progress through the SDK's global API.
            var times = addOns.FirstOrDefault(plugin => plugin.Id == HltbReader.AddonId);
            if (times != null) sources.Add(new KeyValuePair<IPlayniteAPI, Plugin>(API.Instance, times));
            foreach (var group in sources.GroupBy(source => source.Key))
                AttachDialogs(group.Key, dispatcher, group.Select(source => source.Value).Distinct());
        }

        private void AttachDialogs(IPlayniteAPI api, Dispatcher dispatcher, IEnumerable<Plugin> addOns)
        {
            var property = api?.GetType().GetProperty(nameof(IPlayniteAPI.Dialogs));
            if (property?.GetSetMethod() == null || property.PropertyType != typeof(IDialogsFactory)) return;

            var libraryHandlers = addOns.Select(plugin => plugin.GetType().GetMethod(nameof(Plugin.OnLibraryUpdated)))
                .Where(method => method != null).ToArray();
            var original = api.Dialogs;
            if (original == null || libraryHandlers.Length == 0) return;

            var proxy = new Dialogs(original, dispatcher, stopping.Token, libraryHandlers).GetTransparentProxy();
            try
            {
                property.SetValue(api, proxy);
                restoreDialogs.Add(() =>
                {
                    if (ReferenceEquals(api.Dialogs, proxy)) property.SetValue(api, original);
                });
            }
            catch (Exception error) { NagiLog.Error("Metadata: could not attach background progress", error); }
        }

        public void Dispose()
        {
            stopping.Cancel();
            foreach (var restore in restoreDialogs) restore();
            restoreDialogs.Clear();
        }

        internal static GlobalProgressResult Run(Dispatcher dispatcher, CancellationToken stop,
            Func<GlobalProgressActionArgs, Task> work, GlobalProgressOptions options)
        {
            var args = new GlobalProgressActionArgs(new DispatcherSynchronizationContext(dispatcher), dispatcher, stop)
            {
                Text = options.Text,
                IsIndeterminate = options.IsIndeterminate
            };
            var task = Task.Run(async () =>
            {
                try
                {
                    stop.ThrowIfCancellationRequested();
                    await work(args).ConfigureAwait(false);
                    return new GlobalProgressResult(true, stop.IsCancellationRequested, null);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    return new GlobalProgressResult(null, true, null);
                }
                catch (Exception error)
                {
                    NagiLog.Error("Metadata: background operation failed", error);
                    return new GlobalProgressResult(false, false, error);
                }
            });

            // The SDK call is synchronous. Pump the dispatcher without entering a modal window.
            if (dispatcher.CheckAccess() && !task.IsCompleted)
            {
                var frame = new DispatcherFrame();
                task.ContinueWith(_ => frame.Continue = false, CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                Dispatcher.PushFrame(frame);
                if (!task.IsCompleted) return new GlobalProgressResult(null, true, null);
            }

            return task.GetAwaiter().GetResult();
        }

        private sealed class Dialogs : RealProxy
        {
            private readonly IDialogsFactory original;
            private readonly Dispatcher dispatcher;
            private readonly CancellationToken stop;
            private readonly MethodInfo[] libraryHandlers;

            public Dialogs(IDialogsFactory original, Dispatcher dispatcher, CancellationToken stop, MethodInfo[] libraryHandlers)
                : base(typeof(IDialogsFactory))
            {
                this.original = original;
                this.dispatcher = dispatcher;
                this.stop = stop;
                this.libraryHandlers = libraryHandlers;
            }

            public override IMessage Invoke(IMessage message)
            {
                var call = (IMethodCallMessage)message;
                var args = call.Args;
                try
                {
                    object result;
                    if (call.MethodName == nameof(IDialogsFactory.ActivateGlobalProgress) && args.Length == 2
                        && args[1] is GlobalProgressOptions options && FromLibraryUpdate())
                    {
                        var work = args[0] as Func<GlobalProgressActionArgs, Task>;
                        if (work == null && args[0] is Action<GlobalProgressActionArgs> action)
                            work = progress => { action(progress); return Task.CompletedTask; };
                        if (work == null) result = call.MethodBase.Invoke(original, args);
                        else
                        {
                            var progress = Run(dispatcher, stop, work, options);
                            result = progress;
                            if (progress.Result == true && !progress.Canceled)
                                NagiLog.Info("Metadata: finished in the background: " + options.Text);
                        }
                    }
                    else result = call.MethodBase.Invoke(original, args);

                    return new ReturnMessage(result, args, args.Length, call.LogicalCallContext, call);
                }
                catch (TargetInvocationException error) { return new ReturnMessage(error.InnerException ?? error, call); }
                catch (Exception error) { return new ReturnMessage(error, call); }
            }

            private bool FromLibraryUpdate()
            {
                foreach (var frame in new StackTrace().GetFrames() ?? Array.Empty<StackFrame>())
                {
                    var method = frame.GetMethod();
                    if (libraryHandlers.Contains(method)) return true;
                    // Input during the worker can open an unrelated dialog above this stack.
                    if (method?.DeclaringType == typeof(Dispatcher) && method.Name == nameof(Dispatcher.PushFrame)) break;
                }
                return false;
            }
        }
    }
}
