using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;

namespace Nagi.Core
{
    public sealed class FrameStats
    {
        // A frame counts as late when it took longer than one and a half paced frames: the eye sees that as a hitch.
        public const double LateFactor = 1.5;

        private FrameStats(int frames, double seconds, double longestMs, int late)
        {
            Frames = frames;
            Seconds = seconds;
            LongestMs = longestMs;
            Late = late;
        }

        public int Frames { get; }

        public double Seconds { get; }

        public double LongestMs { get; }

        public int Late { get; }

        public double Fps => Seconds > 0 ? Frames / Seconds : 0;

        public static FrameStats From(IList<double> intervalsMs, int pacedFps)
        {
            var lateAfter = LateFactor * 1000.0 / pacedFps;
            return new FrameStats(intervalsMs.Count, intervalsMs.Sum() / 1000, intervalsMs.DefaultIfEmpty(0).Max(),
                intervalsMs.Count(ms => ms > lateAfter));
        }

        public override string ToString() => $"{Fps:0} fps, longest frame {LongestMs:0.0} ms, {Late} late";
    }

    // Times the frames WPF renders while something moves, so a stutter shows up in the log as numbers.
    public sealed class FrameMeter
    {
        private readonly List<double> intervals = new List<double>();
        private TimeSpan last;
        private bool running;

        public void Start()
        {
            if (running) return;
            intervals.Clear();
            last = TimeSpan.Zero;
            running = true;
            CompositionTarget.Rendering += OnRendering;
        }

        public FrameStats Stop(int pacedFps)
        {
            if (running) CompositionTarget.Rendering -= OnRendering;
            running = false;
            return FrameStats.From(intervals, pacedFps);
        }

        // Rendering can fire more than once for one frame; RenderingTime only changes when a new frame is drawn.
        private void OnRendering(object sender, EventArgs e)
        {
            if (!(e is RenderingEventArgs args) || args.RenderingTime == last) return;
            if (last != TimeSpan.Zero) intervals.Add((args.RenderingTime - last).TotalMilliseconds);
            last = args.RenderingTime;
        }
    }
}
