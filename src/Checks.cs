using VisionDesk.Rpc;
namespace VisionDesk;

internal static class Checks
{
    public static async Task Run()
    {
        await using var server = new Session();
        await server.Connect();
        var api = server.Client;
        var reply = await api.ReadAsync(new Seek { Frame = 30 }, deadline: DateTime.UtcNow.AddSeconds(4));
        Check.That(reply.Views.Count == 4 && reply.Views.Select(v => v.Camera).Distinct().Count() == 4, "one seek, four cameras");
        Check.That(reply.Markers.Select(m => m.Camera).Distinct().Count() == 4, "motion on all routes");
        foreach (var m in reply.Markers)
        {
            var r = await api.ReadAsync(new Seek { Frame = m.Frame }, deadline: DateTime.UtcNow.AddSeconds(3));
            Check.That(r.Frame == m.Frame && r.Views[m.Camera].Motion, "event seek " + m.Camera);
        }
        var pose = await api.SteerAsync(new Move { Camera = 2, Pan = 9, Tilt = -1, Zoom = 1 }, deadline: DateTime.UtcNow.AddSeconds(3));
        Check.That(pose.X == 0.25 && pose.Y == -0.25, "independent axis limits");
        var next = await api.ReadAsync(new Seek { Frame = 30 }, deadline: DateTime.UtcNow.AddSeconds(3));
        Check.That(Workspace.Decode(next.Views[2]).PixelWidth == 288 && Workspace.Decode(next.Views[1]).PixelWidth == 432, "per-camera zoom");
    }
}
