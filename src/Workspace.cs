using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VisionDesk.Rpc;

namespace VisionDesk;

internal sealed record Pane(int Id, string Name, BitmapSource? Image, bool Moving, bool Selected, string Fault = "")
{
    public Plane? Raw { get; init; }
    public ImageSource? Output { get; init; }
    public ImageSource? Display => Output ?? Image;
    public string Flag => Fault != "" ? "—" : Moving ? "● MOTION" : "○ CLEAR";
    public Brush Light => Moving ? Brushes.Orange : Brushes.LightSlateGray;
    public Brush Outline => Selected ? Brushes.DeepSkyBlue : Brushes.DarkSlateGray;
}
internal sealed record Pin(int Frame, int Camera)
{
    public string Label => $"CH {Camera + 1:00} · {Frame / 10.0:0.0} s";
}

internal sealed partial class Workspace : Observable, IAsyncDisposable
{
    private readonly Session session = new();
    private readonly Queue<Move> moves = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(8) };
    private readonly CancellationTokenSource stop = new();
    private CancellationTokenSource? seek;
    private Task active = Task.CompletedTask;
    private long fineMs;
    private long epoch, anchor = Stopwatch.GetTimestamp();
    private int origin = 30, frame = 30, selected, shown = -1, grid = 2;
    private bool dirty = true, playing = true, closed;
    private double speed = 1;
    private Pane[] loaded = [];
    private Pin? lastPin;
    public int Count { get; private set; } = 100;
    public int Last => Count - 1;
    public int GridSize => grid;
    public int Frame { get => frame; set => Jump(value); }
    public double[] Rates { get; } = [0.25, 0.5, 1, 2, 4];
    public ICommand NextSpeed => ActionCommand(() => Speed = Rates[(Array.IndexOf(Rates, speed) + 1) % Rates.Length]);
    public string RateLabel => $"× {Speed:0.##}";
    public double Speed
    {
        get => speed;
        set { if (Rates.Contains(value)) { speed = value; Rebase(); Refresh(nameof(Speed)); } }
    }
    public string Clock => TimeSpan.FromMilliseconds(Math.Max(shown, 0) * 100L).ToString(@"hh\:mm\:ss\.f");
    public string State => playing ? "일시 정지" : "재생";
    public string Selection { get; private set; } = "";
    public string Markers => signal.Length > 0 ? signal : $"감지 시작 {Points.Length}건   ·   현재 {loaded.Count(x => x.Moving)}개 채널";
    public Pane[] Cameras { get; private set; } = [];
    public Pin[] Points { get; private set; } = [];
    public ICommand Play { get; }
    public ICommand Start { get; }
    public ICommand NextEvent { get; }
    public ICommand Back { get; }
    public ICommand Forward { get; }
    public ICommand Grid1 => Layout(1);
    public ICommand Grid4 => Layout(2);
    public ICommand Grid9 => Layout(3);
    public ICommand Grid16 => Layout(4);
    private ICommand Layout(int n) => ActionCommand(() => { grid = n; Arrange(); });
    public ICommand Select0 => Select(0);
    public ICommand Select1 => Select(1);
    public ICommand Select2 => Select(2);
    public ICommand Select3 => Select(3);
    private ICommand Select(int index) => ActionCommand(() => Choose(index));
    internal void Choose(int index)
    {
        if ((uint)index >= (movies && live == null ? Lanes : 4) || demo && index != 0) return;
        if (selected != index) StopMotion(); selected = index;
        Arrange();
        Invalidate();
    }
    public ICommand NW => Pan(-1, -1);
    public ICommand NE => Pan(1, -1);
    public ICommand SW => Pan(-1, 1);
    public ICommand SE => Pan(1, 1);
    public ICommand Up => Pan(0, -1);
    public ICommand Down => Pan(0, 1);
    public ICommand Left => Pan(-1, 0);
    public ICommand Right => Pan(1, 0);
    public ICommand Home => Pan(0, 0, 0, true);
    public ICommand ZoomIn => Pan(0, 0, 1);
    public ICommand ZoomOut => Pan(0, 0, -1);
    private ICommand Pan(double x, double y, double z = 0, bool reset = false) => ActionCommand(() =>
    {
        if (analysis != null) StopMotion();
        if (live != null || movies || demo) { Status = "JPEG 가상 카메라용 이동입니다."; return; }
        if (reset) moves.Clear();
        if (moves.Count >= 16) { Status = "이동 명령 처리 중"; return; }
        moves.Enqueue(new Move { Camera = selected, Pan = x, Tilt = y, Zoom = z, Reset = reset });
        Invalidate();
    });

    public Workspace()
    {
        LoadSample(false);
        Play = ActionCommand(() => { LeaveLive(); playing = !playing; Rebase(); });
        Start = ActionCommand(() => Jump(0));
        Back = ActionCommand(() => Jump(frame - 1));
        Forward = ActionCommand(() => Jump(frame + 1));
        NextEvent = ActionCommand(() =>
        {
            if (Points.Length == 0) return;
            var p = Points.FirstOrDefault(v => v.Frame > frame || v.Frame == frame && lastPin != null && v.Camera > lastPin.Camera) ?? Points[0];
            Choose(p.Camera);
            Jump(p.Frame);
            lastPin = p;
        });
        timer.Tick += Tick;
    }
    internal static int At(int start, double elapsedMs, double rate, int count) =>
        (int)((start + (long)(elapsedMs * rate / 100)) % count);
    private void Rebase() { fineMs = frame * 100L; origin = frame; anchor = Stopwatch.GetTimestamp(); }
    private void Invalidate()
    {
        ++epoch; dirty = true; seek?.Cancel();
    }
    internal void Jump(int index)
    {
        LeaveLive(); playing = false; lastPin = null;
        frame = Math.Clamp(index, 0, Last);
        Rebase(); Invalidate();
        Refresh(nameof(Frame)); Refresh(nameof(State));
    }
    private void Tick(object? sender, EventArgs args)
    {
        if (closed) return;
        if (live != null) { PollLive(); return; }
        if (!active.IsCompleted) return;
        if (playing && !dirty)
        {
            var elapsed = Stopwatch.GetElapsedTime(anchor).TotalMilliseconds;
            var n = At(origin, elapsed, speed, Count);
            if (movies)
            {
                int hz = grid switch { 4 => 10, 3 => 15, _ => 30 };
                long now = (origin * 100L + (long)(elapsed * speed)) % (Count * 100L);
                long bin = now * hz / 1000;
                if (bin == fineMs * hz / 1000) return;
                fineMs = (bin * 1000 + hz - 1) / hz;
                n = (int)(fineMs / 100);
            }
            else if (n == frame) return;
            frame = n; lastPin = null; dirty = true; Refresh(nameof(Frame));
        }
        if (dirty) active = UpdateSafe();
    }
    private async Task UpdateSafe()
    {
        try { await Update(); }
        catch (OperationCanceledException) when (closed || dirty) { }
        catch (Exception ex)
        {
            if (!closed && !dirty) { playing = false; Status = ex.GetBaseException().Message; Refresh(); }
        }
    }
    internal int DisplayCount { get; private set; }
    private void Arrange()
    {
        Cameras = Enumerable.Range(0, grid * grid).Select(i =>
        {
            int id = grid == 1 ? selected : i;
            return id < loaded.Length ? loaded[id] with { Selected = id == selected } :
                new Pane(id, $"CAM {id + 1:00}", null, false, false, "미등록");
        }).ToArray();
        Present();
    }
    private async Task Update()
    {
        long current = epoch;
        dirty = false;
        // A seek can supersede a read. Never replay a relative movement after a timeout.
        while (moves.TryDequeue(out var move))
            await session.Client.SteerAsync(move, deadline: DateTime.UtcNow.AddSeconds(2), cancellationToken: stop.Token);
        if (current != epoch) return;
        using var request = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        seek = request;
        try
        {
            int position = frame;
            if (demo) { await ReviewFrame(position, current, request.Token); return; }
            if (query) { await Query(request.Token); position = frame; }
            if (movies)
            {
                long target = fineMs;
                var rows = await Files(target, request.Token);
                if (current != epoch || closed) return;
                loaded = rows; shown = position; DisplayCount++;
                if (selected < rows.Length) motion?.Feed(Zero + target, rows[selected]);
                Selection = $"CH {selected + 1:00}   /   MP4";
                Status = $"녹화 영상   /   {backend}  {Ranges.Length}개 구간   ·   파일 시작 시각 + PTS   ·   휠로 확대/축소";
                Arrange(); Refresh(); return;
            }
            var reply = await session.Client.ReadAsync(new Seek { Frame = position },
                deadline: DateTime.UtcNow.AddSeconds(3), cancellationToken: request.Token);
            if (reply.Frame != position) throw new InvalidDataException("Unexpected position");
            var panes = await ReadPanes(reply, position, request.Token);
            if (current != epoch || closed) return;
            loaded = panes; shown = position;
            motion?.Feed(position * 100L, panes[selected]);
            var p = reply.Views.FirstOrDefault(v => v.Camera == selected)?.Pose;
            Selection = $"CH {selected + 1:00}   ×{p?.Scale:0.0}   X{p?.X:0.00}  Y{p?.Y:0.00}";
            if (Points.Length == 0) Points = reply.Markers.OrderBy(m => m.Frame).ThenBy(m => m.Camera).Select(m => new Pin(m.Frame, m.Camera)).ToArray();
            Arrange();
            Status = $"녹화 조회   /   {panes.Count(v => v.Image != null)}개 채널 수신     ·     기준 시각 {Clock}     ·     로컬 Go 서버";
            Refresh();
        }
        finally { seek = null; }
    }
    private static Task<Pane[]> ReadPanes(Mosaic reply, int position, CancellationToken ct) =>
        Task.WhenAll(Enumerable.Range(0, 4).Select(id => Task.Run(() =>
        {
            var v = reply.Views.Where(v => v.Camera == id).ToArray();
            var title = $"CAM {id + 1:00}   /   {position / 10d:00.0} s";
            if (v.Length != 1 || v[0].Unavailable.Length > 0) return new Pane(id, title, null, false, false, "녹화 없음");
            try
            {
                var image = Decode(v[0]);
                return new Pane(id, title, image, v[0].Motion, false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not OperationCanceledException)
            { return new Pane(id, title, null, false, false, "영상 오류"); }
        }, ct)));

    internal static BitmapSource Decode(Rpc.View view)
    {
        var p = view.Pose;
        if (p == null || !(p.Scale >= 1 && p.Scale <= 4 && Math.Abs(p.X) <= 1 && Math.Abs(p.Y) <= 1) ||
           view.Jpeg.Length is 0 or > 2000000) throw new InvalidDataException("Invalid frame");
        using var stream = new MemoryStream(view.Jpeg.ToByteArray(), false);
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        if (image.PixelWidth < 4 || image.PixelHeight < 4 || image.PixelWidth > 4096 || image.PixelHeight > 4096)
            throw new InvalidDataException("Frame size");
        int w = (int)(image.PixelWidth / p.Scale), h = (int)(image.PixelHeight / p.Scale);
        var result = new CroppedBitmap(image, new Int32Rect((int)((image.PixelWidth - w) * (p.X + 1) / 2),
            (int)((image.PixelHeight - h) * (p.Y + 1) / 2), w, h));
        result.Freeze();
        return result;
    }
    public async Task OpenAsync(bool preview)
    {
        if (preview) Day = new DateTime(2026, 1, 1);
        await session.Connect();
        await Update();
        Rebase();
        if (!preview) timer.Start();
    }
    internal async Task FlushAsync()
    {
        await active;
        if (dirty) await (active = UpdateSafe());
    }
    public async ValueTask DisposeAsync()
    {
        if (closed) return;
        closed = true;
        timer.Stop(); timer.Tick -= Tick;
        LeaveLive(); stop.Cancel();
        try { await active; await processing; await Task.WhenAll(retiring); }
        finally { DropSurfaces(); foreach (var clip in clips) clip.Dispose(); await session.DisposeAsync(); stop.Dispose(); }
    }
}
