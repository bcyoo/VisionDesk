using System.IO;
using System.Windows.Input;
using VisionDesk.Rpc;

namespace VisionDesk;

internal sealed partial class Workspace
{
    internal long Zero { get; private set; }
    internal Recording[] Ranges { get; private set; } = [];
    internal int Lanes => demo ? 1 : movies ? Math.Max(4, Ranges.Select(v => v.Camera + 1).DefaultIfEmpty().Max()) : 4;
    public DateTime? Day { get; set; } = DateTime.UtcNow.Date;
    private bool query;
    private string backend = "";
    public ICommand Search => ActionCommand(() => { EndDemo(); StopMotion(); query = true; Jump(0); });
    private async Task Query(CancellationToken ct)
    {
        if (Day is not DateTime day || day.Year is < 1970 or > 9998) throw new InvalidDataException("UTC 날짜를 선택하세요.");
        long first = new DateTimeOffset(day.Date, TimeSpan.Zero).ToUnixTimeMilliseconds();
        var result = await session.Client.CatalogAsync(new Period { FromMs = first, UntilMs = first + 86400000 }, deadline: DateTime.UtcNow.AddSeconds(5), cancellationToken: ct);
        ct.ThrowIfCancellationRequested();
        backend = result.Storage; query = false; movies = true;
        Zero = first; Count = 864000;
        selected = 0; Ranges = result.Items.Where(x => x.Camera is >= 0 and < 16 && x.EndMs > x.StartMs && Path.GetFileName(x.Filename) == x.Filename).ToArray();
        Points = result.Events.Where(e => e.Kind != "end").OrderBy(e => e.Stamp).ThenBy(e => e.Camera).Select(e => new Pin((int)((e.Stamp - first) / 100), e.Camera)).ToArray();
        frame = Ranges.Length == 0 ? 0 : (int)Math.Clamp((Ranges.Min(x => x.StartMs) - first) / 100, 0, Last);
        Rebase(); Refresh(nameof(Count));
    }
    internal static async Task Register(string path)
    {
        await using var connection = new Session();
        await connection.Connect();
        var batch = Google.Protobuf.JsonParser.Default.Parse<Batch>(await File.ReadAllTextAsync(path));
        await connection.Client.IndexFilesAsync(batch, deadline: DateTime.UtcNow.AddSeconds(8));
        Console.WriteLine($"Indexed {batch.Items.Count} segments");
    }
    private void LoadSample(bool useMovies)
    {
        StopMotion(); query = false; movies = useMovies; selected = Math.Min(selected, 3); Zero = 0; Count = movies ? 120 : 100; backend = "";
        Ranges = Enumerable.Range(0, 4).Select(id => new Recording
        {
            Camera = id,
            Filename = $"{id}.mp4",
            StartMs = movies ? Offsets[id] : 0,
            EndMs = 10000 + (movies ? Offsets[id] : 0)
        }).ToArray();
        Points = []; Refresh(nameof(Count));
    }
    private Task<Pane[]> Files(long pos, CancellationToken ct)
    {
        long now = Zero + pos;
        var rows = Enumerable.Range(0, Lanes).Select(id =>
        {
            var match = Ranges.LastOrDefault(x => x.Camera == id && x.StartMs <= now && now < x.EndMs);
            if (match == null) return Task.FromResult(new Pane(id, $"CAM {id + 1:00}", null, false, false, "녹화 없음"));
            var file = Path.Combine(Clip.Folder, match.Filename);
            bool direct = gpu && motion == null;
            var current = id < loaded.Length ? loaded[id].Raw : null;
            return Task.Run(() => clips[id].Read(id, file, match.StartMs - Zero, pos, ct, direct, current), ct);
        });
        return Task.WhenAll(rows);
    }
}
