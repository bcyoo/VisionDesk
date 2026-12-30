using System.IO;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using VisionDesk.Rpc;

namespace VisionDesk;

internal sealed partial class Workspace
{
    internal static readonly string DemoFolder = Path.Combine(AppContext.BaseDirectory, "demo");
    internal static bool HasDemo => File.Exists(Path.Combine(DemoFolder, "events.json"));
    private bool demo;
    private Detection[] review = [];
    public string DemoTitle => demo ? "예제 종료" : "분석 예제";
    public string EventTitle => demo ? "합성 영상 분석" : "움직임 감지";
    public string EventHint => demo ? ReviewLabel(shown) : Markers;
    public string SessionLabel => demo ? "LOCAL  /  1 CH" : $"LOCAL  /  {(live != null ? 4 : Lanes)} CH";
    private string ReviewLabel(int at)
    {
        var e = review.LastOrDefault(e => e.Stamp <= at * 100L);
        return e?.Kind switch
        {
            "parking" => "주정차 검토 · 2초 이상",
            "crossing" => "횡단 검토 · 횡단보도 외부",
            "plate" => "번호판 · " + e.Detail,
            _ => "분석 중"
        };
    }
    private void EndDemo()
    {
        if (!demo) return;
        grid = 2; demo = false; review = []; LoadSample(false);
    }
    public ICommand Traffic => ActionCommand(() =>
    {
        if (demo) { EndDemo(); Jump(0); return; }
        if (!HasDemo) { Status = "분석 예제 데이터가 없습니다. -AI 옵션으로 생성하세요."; return; }
        var cases = JsonSerializer.Deserialize<Detection[]>(File.ReadAllBytes(Path.Combine(DemoFolder, "events.json")), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (cases == null || cases.Length == 0 || cases.Any(x => x == null || x.Camera != 0 || x.Stamp is < 0 or >= 10000))
            throw new InvalidDataException("분석 결과를 확인하세요.");
        LeaveLive(); LoadSample(false); demo = true; grid = 1; selected = 0; review = cases.OrderBy(x => x.Stamp).ToArray();
        Points = review.Select(x => new Pin((int)(x.Stamp / 100), 0)).ToArray();
        Ranges = Ranges[..1];
        Jump(0);
    });
    private static BitmapSource ReadTraffic(int tick)
    {
        using var file = File.OpenRead(Path.Combine(DemoFolder, $"{tick:000}.jpg"));
        var img = BitmapFrame.Create(file, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        img.Freeze();
        return img;
    }
    private async Task ReviewFrame(int pos, long current, CancellationToken ct)
    {
        var img = await Task.Run(() => ReadTraffic(pos), ct);
        if (current != epoch || closed) return;
        loaded = [new Pane(0, $"CAM 01   /   {pos / 10d:0.0} s   /   합성 도로", img, Points.Any(p => p.Frame == pos), true)];
        shown = pos;
        Selection = "CH 01   /   저장된 탐지 결과";
        Status = "합성 영상   /   숫자 인식 · 주정차 및 횡단 검토 후보   /   다음 이벤트로 이동하거나 재생하세요.";
        Arrange(); Refresh();
    }
}
