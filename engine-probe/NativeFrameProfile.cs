using System.Diagnostics;
using System.Text.Json;

namespace RootEngineProbe;

// The isolated client enables one sampling interval at a time. No player
// names, chat text, native IDs or managed heap contents are recorded.
internal sealed class NativeFrameProfile
{
    public static NativeFrameProfile? Active { get; private set; }
    private readonly Dictionary<string, Samples> sections = new();
    private readonly long started = Stopwatch.GetTimestamp();
    private long lastFrame;

    public static void Start() => Active = new NativeFrameProfile();

    public static void Finish(string output)
    {
        var window = Active ?? throw new InvalidOperationException("Start a frame profile before ending it.");
        Active = null;
        var summary = new
        {
            elapsedSeconds = (Stopwatch.GetTimestamp() - window.started) / (double)Stopwatch.Frequency,
            sections = window.sections.ToDictionary(section => section.Key, section => section.Value.Summary())
        };
        File.WriteAllText(Path.Combine(output, "frame-profile.json"), JsonSerializer.Serialize(summary));
    }

    public void Frame()
    {
        var now = Stopwatch.GetTimestamp();
        if (lastFrame != 0) Record("frame interval", now - lastFrame, 0);
        lastFrame = now;
    }

    public Scope Measure(string section) => new(this, section);

    internal readonly struct Scope : IDisposable
    {
        private readonly NativeFrameProfile owner;
        private readonly string section;
        private readonly long start;
        private readonly long bytes;

        public Scope(NativeFrameProfile owner, string section)
        {
            this.owner = owner;
            this.section = section;
            start = Stopwatch.GetTimestamp();
            bytes = GC.GetAllocatedBytesForCurrentThread();
        }

        public void Dispose() => owner.Record(section, Stopwatch.GetTimestamp() - start,
            GC.GetAllocatedBytesForCurrentThread() - bytes);
    }

    private void Record(string name, long ticks, long bytes)
    {
        if (!sections.TryGetValue(name, out var samples)) sections.Add(name, samples = new());
        samples.Add(ticks, bytes);
    }

    private sealed class Samples
    {
        private readonly long[] elapsed = new long[1024];
        private long bytes;
        private long ticks;
        private int calls;

        public void Add(long duration, long allocated)
        {
            elapsed[calls++ % elapsed.Length] = duration;
            ticks += duration;
            bytes += allocated;
        }

        public object Summary()
        {
            var sorted = elapsed.Take(Math.Min(calls, elapsed.Length)).OrderBy(value => value).ToArray();
            double Percentile(double quantile) => sorted[(int)Math.Ceiling(quantile * sorted.Length) - 1] *
                1000d / Stopwatch.Frequency;
            return new
            {
                calls, totalMs = ticks * 1000d / Stopwatch.Frequency, medianMs = Percentile(.5),
                p95Ms = Percentile(.95), bytes, bytesPerCall = bytes / calls
            };
        }
    }
}
