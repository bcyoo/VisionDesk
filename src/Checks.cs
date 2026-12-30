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
        Check.That(Workspace.At(98, 120, 2, 100)==0 && Workspace.At(1,400,0.25,100)==2,"elapsed time and wrap");
        await using var vm=new Workspace();
        await vm.OpenAsync(true);
        vm.Jump(3);
        var first=vm.FlushAsync();
        for(int i=0;i<1000;i++)vm.Jump(i%100);
        await first;
        await vm.FlushAsync();
        Check.That(vm.Frame==99 && vm.Clock=="00:00:09.9" && vm.Cameras.All(c=>c.Image?.IsFrozen==true),"1000 rapid seeks, last wins");
        foreach(var (cmd,n) in new[]{(vm.Grid16,16),(vm.Grid1,1),(vm.Grid9,9),(vm.Grid4,4)})
        {
            cmd.Execute(null);
            Check.That(vm.Cameras.Length==n,"layout "+n);
        }
        Check.That(vm.Points.Length==5,"five synthetic markers");
        vm.NextEvent.Execute(null);await vm.FlushAsync();
        Check.That(vm.Frame==1&&vm.Cameras[2].Selected,"first marker after wrap");
        vm.Speed=4;vm.Back.Execute(null);await vm.FlushAsync();
        Check.That(vm.Frame==0,"previous frame");
        vm.Forward.Execute(null);await vm.FlushAsync();
        Check.That(vm.Frame==1,"next frame");
    }
}
