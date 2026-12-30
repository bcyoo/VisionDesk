using Grpc.Net.Client;
using VisionDesk.Rpc;
using System.Diagnostics;
using System.IO;

namespace VisionDesk;

internal sealed class Session : IAsyncDisposable
{
    private Process? child;
    private GrpcChannel? channel;
    public Archive.ArchiveClient Client { get; private set; } = null!;

    public async Task Connect()
    {
        var args = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "archive.exe"))
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        args.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "scenes"));
        child = Process.Start(args) ?? throw new IOException("Archive startup");
        var stdout = await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
        if (!ushort.TryParse(stdout, out ushort port) || port == 0) throw new IOException("Archive offline");
        channel = GrpcChannel.ForAddress($"http://127.0.0.1:{port}",
            new GrpcChannelOptions { HttpHandler = new System.Net.Http.SocketsHttpHandler { UseProxy = false } });
        Client = new(channel);
    }

    public async ValueTask DisposeAsync()
    {
        channel?.Dispose();
        if (child is null) return;
        using (child)
        {
            child.StandardInput.Close();
            try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (TimeoutException) { if (!child.HasExited) child.Kill(); }
        }
    }
}
