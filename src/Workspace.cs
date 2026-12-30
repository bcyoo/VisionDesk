using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VisionDesk.Rpc;

namespace VisionDesk;

internal sealed record Pane(string Name, BitmapSource Image, bool Moving, bool Selected)
{
    public string Flag => Moving ? "●  MOTION" : "○  CLEAR";
    public Brush Light => Moving ? Brushes.Orange : Brushes.LightSlateGray;
    public Brush Outline => Selected ? Brushes.DeepSkyBlue : Brushes.DarkSlateGray;
}

internal sealed record Pin(int Frame, int Camera)
{
    public int Position => Frame * 1053 / 99;
    public string Label => $"CH {Camera + 1:00} · {Frame / 10.0:0.0} s";
}

internal sealed class Workspace : Observable, IAsyncDisposable
{
    private readonly Session session = new();
    private readonly Queue<Move> moves = new();
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private Task active = Task.CompletedTask;
    private bool playing = true;
    private int frame = 30, selected, version;
    private int shown = -1;
    public int Frame
    {
        get => frame;
        set
        {
            if (frame == value) return;
            frame = Math.Clamp(value, 0, 99);
            ++version;
            Refresh(nameof(Frame));
        }
    }
    public string Clock => $"00:{Math.Max(shown, 0) / 10d:00.0}";
    public string State => playing ? "일시 정지" : "재생";
    public string Selection { get; private set; } = "";
    public string Markers { get; private set; } = "";
    public Pane[] Cameras { get; private set; } = [];
    public Pin[] Points { get; private set; } = [];
    public ICommand Play { get; }
    public ICommand Start { get; }
    public ICommand NextEvent { get; }
    public ICommand Select0 => Select(0);
    public ICommand Select1 => Select(1);
    public ICommand Select2 => Select(2);
    public ICommand Select3 => Select(3);
    private ICommand Select(int index) => ActionCommand(() => { selected = index; ++version; });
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
        if (moves.Count >= 16) return;
        moves.Enqueue(new Move { Camera = selected, Pan = x, Tilt = y, Zoom = z, Reset = reset });
        ++version;
    });

    public Workspace()
    {
        Play = ActionCommand(() => playing = !playing);
        Start = ActionCommand(() => Frame = 0);
        NextEvent = ActionCommand(() =>
        {
            if (Points.Length == 0) return;
            var point = Points.FirstOrDefault(p => p.Frame > Frame) ?? Points[0];
            Frame = point.Frame;
            selected = point.Camera;
            playing = false;
            ++version;
        });
        clock.Tick += (_, _) =>
        {
            if (!active.IsCompleted) return;
            if (version == 0 && playing) Frame = (Frame + 1) % 100;
            if (version != 0) active = UpdateSafe();
        };
    }

    private async Task UpdateSafe()
    {
        try { await Update(); }
        catch (Exception ex) { playing = false; version = 0; Status = ex.Message; Refresh(); }
    }

    private async Task Update()
    {
        while (moves.TryDequeue(out var move))
            await session.Client.SteerAsync(move, deadline: DateTime.UtcNow.AddSeconds(2));
        int requested = version;
        var reply = await session.Client.ReadAsync(new Seek { Frame = frame }, deadline: DateTime.UtcNow.AddSeconds(3));
        if (requested != version) return; // A later seek superseded the in-flight request.
        if (reply.Views.Count != 4 || reply.Frame != frame) throw new InvalidDataException("Incomplete set");
        var panes = reply.Views.Select(v => new Pane($"CAM 0{v.Camera + 1}    /    {reply.Frame / 10d:00.0} s",
            Decode(v), v.Motion, v.Camera == selected)).ToArray();
        var pose = reply.Views[selected].Pose;
        Cameras = panes;
        shown = reply.Frame;
        if (Points.Length == 0) Points = reply.Markers.OrderBy(m => m.Frame).Select(m => new Pin(m.Frame, m.Camera)).ToArray();
        Selection = $"CH 0{selected + 1}   ×{pose.Scale:0.0}    X{pose.X,5:0.00} Y{pose.Y,5:0.00}";
        Markers = $"감지 시작 {Points.Length}건   ·   현재 {panes.Count(c => c.Moving)}개 채널";
        Status = "네 채널이 같은 시각을 조회합니다.   확대 후 방향키 버튼으로 화면을 이동하세요.   /   로컬 Go 서버 · gRPC";
        version = 0;
        Refresh();
    }

    internal static BitmapSource Decode(Rpc.View view)
    {
        using var stream = new MemoryStream(view.Jpeg.ToByteArray());
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var p = view.Pose;
        int w = (int)(image.PixelWidth / p.Scale), h = (int)(image.PixelHeight / p.Scale);
        return new CroppedBitmap(image, new Int32Rect((int)((image.PixelWidth - w) * (p.X + 1) / 2),
            (int)((image.PixelHeight - h) * (p.Y + 1) / 2), w, h));
    }

    public async Task OpenAsync(bool preview)
    {
        await session.Connect();
        await Update();
        if (!preview) clock.Start();
    }
    public async ValueTask DisposeAsync()
    {
        clock.Stop();
        await active;
        await session.DisposeAsync();
    }
}
