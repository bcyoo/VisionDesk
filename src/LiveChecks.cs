using System.Diagnostics;
using System.IO;

namespace VisionDesk;

internal static class LiveChecks
{
    private static string Movie(int i) => Path.Combine(Clip.Folder, $"{i}.mp4");
    private static Process Send(int i) => LiveFeed.FF("-loglevel", "error", "-re", "-stream_loop", "-1", "-i", Movie(i), "-c:v", "copy", "-an", "-f", "rtsp", "-rtsp_transport", "tcp", LiveFeed.Url(i));
    private static async Task Until(Func<bool> ready, string name)
    {
        for (int n = 0; n < 160 && !ready(); n++) await Task.Delay(100);
        Check.That(ready(), name);
    }
    internal static async Task Run()
    {
        var feeds = Enumerable.Range(0, 4).Select(_ => new LiveFeed()).ToArray();
        var processes = new List<Process>();
        var tasks = new List<Task>();
        using var done = new CancellationTokenSource();
        try
        {
            for (int i = 0; i < 4; i++) processes.Add(Send(i));
            await Task.Delay(1200);
            for (int i = 0; i < 4; i++) tasks.Add(feeds[i].Run(i, LiveFeed.Url(i), i % 2 != 0, done.Token));
            await Until(() => feeds.All(f => Volatile.Read(ref f.Received) > 3), "TCP and UDP RTSP");
            var folder = Path.Combine(Path.GetTempPath(), "vision-" + Guid.NewGuid().ToString("N"));
            using var recorder = LiveFeed.Record(LiveFeed.Url(1), folder);
            try
            {
                int other = feeds[1].Received;
                await LiveFeed.Finish(processes[0]);
                int attempt = feeds[0].Attempts;
                await Until(() => feeds[0].Attempts > attempt, "lost publisher");
                int prior = feeds[0].Received;
                processes.Add(Send(0));
                await Until(() => feeds[0].Received > prior + 2 && feeds[1].Received > other, "recovery with healthy peer");
                await Until(() => Directory.GetFiles(folder, "*.mp4").Length >= 2, "recording split");
            }
            finally { await LiveFeed.Finish(recorder); }
            var batch = await Workspace.FinishIndex(folder, "segment", 0, 1);
            Check.That(batch.Items.Count >= 2 && batch.Items[0].EndMs == batch.Items[1].StartMs, "split recording boundaries");
            File.Delete(Path.Combine(folder, "segment.csv"));
            foreach (string file in Directory.GetFiles(folder, "*.mp4"))
            {
                using (var d = Decoder.Open(file)) Check.That(d.Read(0).Image != null, "recorded MP4");
                File.Delete(file);
            }
            Directory.Delete(folder);
        }
        finally
        {
            done.Cancel(); await Task.WhenAll(tasks);
            await Task.WhenAll(processes.Select(LiveFeed.Finish));
            foreach (var p in processes) p.Dispose();
        }
    }
}
