using System.Diagnostics;
using System.IO;
using System.Threading.Channels;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using VisionDesk.Rpc;
using Grpc.Core;

namespace VisionDesk;

// One input slot. The camera and the coordinate system are fixed during a run.
internal sealed class Motion(int id, string polygon)
{
    private readonly Channel<(long Stamp, BitmapSource Image)> queue = Channel.CreateBounded<(long, BitmapSource)>(
        new BoundedChannelOptions(1) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
    public void Feed(long stamp, Pane item)
    {
        if (item.Id == id && item.Image is { } image && image.IsFrozen) queue.Writer.TryWrite((stamp, image));
    }
    public static string Python => Environment.GetEnvironmentVariable("VISION_PYTHON") ??
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../.venv/Scripts/python.exe"));
    public static Process Worker(string roi)
    {
        if (!File.Exists(Python)) throw new IOException("OpenCV 환경이 필요합니다. VISION_PYTHON을 지정하세요.");
        var args = new ProcessStartInfo(Python) { RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true, UseShellExecute = false };
        args.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "analysis/motion.py"));
        args.ArgumentList.Add(roi);
        return Process.Start(args) ?? throw new IOException("OpenCV");
    }
    internal static async Task<long> Sample(Process p, long tick, BitmapSource img, byte[] packet, CancellationToken ct)
    {
        BitmapSource source = img;
        if (img.PixelWidth != 432 || img.PixelHeight != 198)
            source = new TransformedBitmap(img, new ScaleTransform(432d / img.PixelWidth, 198d / img.PixelHeight));
        var gray = new FormatConvertedBitmap(source, PixelFormats.Gray8, null, 0);
        BitConverter.TryWriteBytes(packet.AsSpan(), tick);
        gray.CopyPixels(packet, 432, 8);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        await p.StandardInput.BaseStream.WriteAsync(packet, timeout.Token);
        await p.StandardInput.BaseStream.FlushAsync(timeout.Token);
        return long.Parse(await p.StandardOutput.ReadLineAsync(timeout.Token) ?? throw new EndOfStreamException());
    }
    public async Task Analyze(Archive.ArchiveClient api, CancellationToken ct)
    {
        using var p = Worker(polygon);
        using var interrupt = ct.Register(() => { try { if (!p.HasExited) p.Kill(); } catch (InvalidOperationException) { } });
        var packet = new byte[432 * 198 + 8];
        string key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(polygon)))[..16];
        try
        {
            await foreach (var input in queue.Reader.ReadAllAsync(ct))
            {
                var edge = await Sample(p, input.Stamp, input.Image, packet, ct);
                if (edge == 0) continue;
                var e = new Detection { Camera = id, Stamp = Math.Abs(edge) - 1, Kind = edge > 0 ? "motion" : "end", Uid = $"{key}-{id}-{edge}" };
                await api.PublishAsync(e, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: ct);
            }
        }
        finally { if (!p.HasExited) p.Kill(); await p.WaitForExitAsync(); }
    }

    public static async Task Verify(Archive.ArchiveClient api)
    {
        if (!File.Exists(Python)) { Console.WriteLine("SKIP OpenCV (VISION_PYTHON not set)"); return; }
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var sub = api.Watch(new Period { UntilMs = 10000 }, cancellationToken: cancel.Token);
        await sub.ResponseHeadersAsync;
        using var p = Worker("[[0,0],[431,0],[431,197],[0,197]]");
        var buf = new byte[432 * 198 + 8];
        var frame = new byte[432 * 198];
        try
        {
            for (int i = 0; i < 3; i++)
            {
                Array.Fill(frame, (byte)(i == 1 ? 255 : 0));
                var bmp = BitmapSource.Create(432, 198, 96, 96, PixelFormats.Gray8, null, frame, 432);
                long v = await Sample(p, 100 * i, bmp, buf, cancel.Token);
                Check.That(v == (i == 2 ? 101 : 0), "OpenCV frame " + i);
            }
            var d = new Detection { Uid = Guid.NewGuid().ToString(), Kind = "motion", Stamp = 100 };
            await api.PublishAsync(d, cancellationToken: cancel.Token);
            var duplicate = await api.PublishAsync(d, cancellationToken: cancel.Token);
            Check.That(!duplicate.Ok && await sub.ResponseStream.MoveNext(cancel.Token) && sub.ResponseStream.Current.Uid == d.Uid, "event stream and deduplication");
        }
        finally { p.StandardInput.Close(); if (!p.HasExited) p.Kill(); await p.WaitForExitAsync(); }
    }
}

internal sealed partial class Workspace
{
    private Motion? motion;
    private CancellationTokenSource? analysis;
    private Task processing = Task.CompletedTask;
    private string signal = "";
    public string RoiName => analysis == null ? "ROI" : "분석 종료";
    public ICommand EditRoi => ActionCommand(() =>
    {
        if (analysis != null) { StopMotion(); return; }
        if (demo) { Status = "분석 예제를 종료한 후 영역을 지정하세요."; return; }
        if (!processing.IsCompleted || selected >= loaded.Length) return;
        if (loaded[selected].Image == null && loaded[selected].Raw != null)
        {
            Status = "편집 전에 WPF로 전환하세요."; return;
        }
        if (loaded[selected].Image is not { } img) return;
        if (live == null && !movies && img.PixelWidth != 432) { Status = "가상 카메라를 원점으로 이동하세요."; return; }
        if (!File.Exists(Motion.Python)) { Status = "ROI 분석에는 OpenCV가 필요합니다. VISION_PYTHON을 지정하세요."; return; }
        analysis = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        processing = OpenMotion(selected, img, analysis, live != null, Zero);
    });
    private void StopMotion() { analysis?.Cancel(); motion = null; signal = ""; Refresh(nameof(RoiName)); }
    private async Task OpenMotion(int camera, BitmapSource img, CancellationTokenSource owner, bool isLive, long zero)
    {
        var token = owner.Token;
        try
        {
            var api = session.Client;
            var list = await api.CatalogAsync(new Period { UntilMs = 1 }, deadline: DateTime.UtcNow.AddSeconds(4), cancellationToken: token);
            token.ThrowIfCancellationRequested();
            var device = list.Devices.FirstOrDefault(d => d.Camera == camera) ?? new Device { Camera = camera, Label = $"Camera {camera + 1}", Endpoint = LiveFeed.Url(camera) };
            var win = new RoiWindow(img, device.Roi);
            if (win.ShowDialog() != true) return;
            device.Roi = win.Polygon;
            await api.ConfigureAsync(device, deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: token);
            using var sub = api.Watch(new Period { UntilMs = 253402300799999 }, cancellationToken: token);
            await sub.ResponseHeadersAsync;
            motion = new Motion(camera, device.Roi);
            var worker = motion;
            signal = $"CH {camera + 1:00} 분석 중";
            var consume = Task.Run(() => worker.Analyze(api, token), token);
            async Task Collect()
            {
                await foreach (var ev in sub.ResponseStream.ReadAllAsync(token))
                {
                    if (ev.Camera != camera || token.IsCancellationRequested) continue;
                    signal = $"CH {camera + 1:00}   {TimeSpan.FromMilliseconds(ev.Stamp % 86400000):hh\\:mm\\:ss\\.f}   {(ev.Kind == "end" ? "종료" : "움직임")}";
                    if (!isLive && ev.Kind == "motion" && ev.Stamp >= zero && ev.Stamp < zero + Count * 100L)
                    {
                        var pin = new Pin((int)((ev.Stamp - zero) / 100), camera);
                        Points = Points.Append(pin).Distinct().OrderBy(p => p.Frame).ThenBy(p => p.Camera).ToArray();
                    }
                    Refresh();
                }
            }
            var listen = Collect();
            await Task.WhenAny(listen, consume);
            owner.Cancel();
            try { await Task.WhenAll(listen, consume); } catch when (consume.IsFaulted) { throw consume.Exception!.GetBaseException(); }
        }
        catch (Exception e) { if (!closed && e is not OperationCanceledException && e is not RpcException { StatusCode: StatusCode.Cancelled }) signal = "분석 실패 · " + e.GetBaseException().Message; }
        finally { motion = null; analysis = null; owner.Dispose(); if (!closed) Refresh(); }
    }
}
