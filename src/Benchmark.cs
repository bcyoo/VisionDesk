using System.Diagnostics;
using System.Text.Json;
using System.Windows.Threading;

namespace VisionDesk;

internal static class Benchmark
{
    public static async Task Play()
    {
        await using var vm = new Workspace();
        await vm.OpenAsync(false);
        vm.ChangeSource.Execute(null);
        if (vm.SourceName != "MP4") throw new InvalidOperationException("MP4 sample required");
        var view = new Dashboard { DataContext = vm };
        var area = new System.Windows.Size(1180, 744);
        view.Measure(area); view.Arrange(new System.Windows.Rect(area));
        foreach (bool gpu in new[] { false, true })
        {
            if (gpu) vm.Renderer.Execute(null);
            vm.Jump(25); await vm.FlushAsync();
            vm.Speed = 1;
            int initial = vm.DisplayCount;
            var sw = Stopwatch.StartNew();
            vm.Play.Execute(null);
            while (sw.Elapsed.TotalSeconds < 5) { await Task.Delay(20); view.UpdateLayout(); }
            vm.Play.Execute(null);
            await vm.FlushAsync();
            var hz = (vm.DisplayCount - initial) / sw.Elapsed.TotalSeconds;
            Console.WriteLine(FormattableString.Invariant($"MP4 WPF binding {vm.RenderMode} {hz:F2} Hz {vm.Clock}"));
            Check.That(vm.Cameras.All(c => c.Display != null) && vm.Frame is >= 71 and <= 81 && hz > 10 &&
                (!gpu || vm.RenderMode == "D3D11"), "play clock and display");
        }
    }
    // Throughput to a frozen WPF bitmap or D3DImage submission. No desktop scanout is timed.
    public static async Task Test(string file, string mode, int n, int h, int fps, int seconds)
    {
        if (mode is not ("wpf" or "copy" or "direct") || n is < 1 or > 16 || h is not (720 or 1080)
            || fps is < 1 or > 30 || seconds is < 1 or > 86400) throw new ArgumentException("bench arguments");
        int w = h * 16 / 9;
        var clips = new List<Decoder>();
        var displays = Enumerable.Range(0, n).Select(_ => new Surface()).ToArray();
        var pixels = Enumerable.Range(0, n).Select(_ => new Plane(w, h)).ToArray();
        using var process = Process.GetCurrentProcess();
        long error = 0;
        async Task Batch(int i)
        {
            long t = i * 1000L / fps % 5000;
            var frames = await Task.WhenAll(clips.Select((decoder, k) => Task.Run(() =>
            {
                if (mode == "direct") return (Image: (System.Windows.Media.Imaging.BitmapSource?)null, Pts: decoder.Fill(t, pixels[k]));
                return decoder.Read(t, w, h);
            })));
            for (int j = 0; j < n; j++)
            {
                var v = frames[j];
                if (v.Pts < 0 || Math.Abs(t - v.Pts) > 100) throw new InvalidOperationException("PTS");
                error = Math.Max(error, Math.Abs(t - v.Pts));
                if (mode == "direct") displays[j].Show(pixels[j]);
                else if (mode == "copy") displays[j].Show(v.Image!);
                else if (v.Image == null || !v.Image.IsFrozen) throw new InvalidOperationException("bitmap");
            }
            await Dispatcher.Yield(DispatcherPriority.Background);
        }
        try
        {
            for (int i = 0; i < n; i++) clips.Add(Decoder.Open(file));
            for (int j = 0; j < 4; j++) await Batch(j);
            double[] costs = new double[8192];
            int rounds = 0;
            var cpu = process.TotalProcessorTime;
            var memory = GC.GetTotalAllocatedBytes(true);
            var timer = Stopwatch.StartNew();
            do
            {
                var before = Stopwatch.GetTimestamp();
                await Batch(rounds + 4);
                costs[rounds % costs.Length] = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
                ++rounds;
            } while (timer.Elapsed.TotalSeconds < seconds);
            timer.Stop();
            process.Refresh();
            double sec = timer.Elapsed.TotalSeconds;
            var last = costs.Take(Math.Min(rounds, costs.Length)).Order().ToArray();
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                mode,
                n,
                h,
                fps,
                seconds = Math.Round(sec, 2),
                rounds,
                channelFps = Math.Round(rounds / sec, 2),
                p95 = Math.Round(last[(int)Math.Ceiling(last.Length * .95) - 1], 2),
                cpu = Math.Round((process.TotalProcessorTime - cpu).TotalSeconds / sec / Environment.ProcessorCount * 100, 1),
                peakMiB = process.PeakWorkingSet64 >> 20,
                allocatedKiB = Math.Round((GC.GetTotalAllocatedBytes(true) - memory) / 1024d / rounds, 1),
                maxPtsError = error
            }));
        }
        finally { foreach (var item in clips) item.Dispose(); foreach (var d in displays) d.Dispose(); }
    }
}
