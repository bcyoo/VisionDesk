using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;
using VisionDesk.Rpc;
namespace VisionDesk;

internal sealed class Equipment
{
    private static readonly HttpClient Client = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(2) };
    private const string Headers = "xmlns:s='http://www.w3.org/2003/05/soap-envelope' xmlns:tt='http://www.onvif.org/ver10/schema' xmlns:ptz='http://www.onvif.org/ver20/ptz/wsdl' xmlns:tds='http://www.onvif.org/ver10/device/wsdl' xmlns:media='http://www.onvif.org/ver10/media/wsdl' xmlns:img='http://www.onvif.org/ver20/imaging/wsdl'";
    public static (double X, double Y) Vector(double x, double y)
    {
        double magnitude = Math.Sqrt(x * x + y * y);
        if (!double.IsFinite(magnitude) || magnitude < 0.12) return (0, 0);
        return (x / Math.Max(1, magnitude), y / Math.Max(1, magnitude));
    }
    public static async Task<Equipment[]> Discover(Archive.ArchiveClient api, CancellationToken ct)
    {
        int port = (await api.ProbePortAsync(new Ack(), deadline: DateTime.UtcNow.AddSeconds(2), cancellationToken: ct)).Port;
        string id = "urn:uuid:" + Guid.NewGuid();
        string xml = $"<s:Envelope {Headers} xmlns:a='http://schemas.xmlsoap.org/ws/2004/08/addressing' xmlns:d='http://schemas.xmlsoap.org/ws/2005/04/discovery'><s:Header><a:MessageID>{id}</a:MessageID><a:Action>http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe</a:Action></s:Header><s:Body><d:Probe/></s:Body></s:Envelope>";
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        udp.Connect(IPAddress.Loopback, port);
        await udp.SendAsync(Encoding.UTF8.GetBytes(xml), ct);
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(2000);
        var reply = XDocument.Parse(Encoding.UTF8.GetString((await udp.ReceiveAsync(timer.Token)).Buffer));
        if (reply.Descendants().Single(e => e.Name.LocalName == "RelatesTo").Value != id) throw new InvalidOperationException("Probe");
        return reply.Descendants().Where(e => e.Name.LocalName == "XAddrs").Select(e => new Equipment(new Uri(e.Value))).ToArray();
    }
    private readonly Uri address;
    private Equipment(Uri target)
    {
        if (target.Scheme != "http" || target.Host != "127.0.0.1") throw new ArgumentException();
        address = target;
    }
    public bool Focus { get; private set; }
    public string Stream { get; private set; } = "";
    public double Angle, Tilt, Zoom, Focal;
    public bool Moving;
    private async Task<XDocument> Call(string action, string inner = "", string ns = "ptz")
    {
        string text = $"<s:Envelope {Headers}><s:Body><{ns}:{action}>{inner}</{ns}:{action}></s:Body></s:Envelope>";
        using var data = new StringContent(text, Encoding.UTF8, "application/soap+xml");
        using var res = await Client.PostAsync(address, data);
        res.EnsureSuccessStatusCode();
        var doc = XDocument.Parse(await res.Content.ReadAsStringAsync());
        var x = doc.Descendants().Single(n => n.Name.LocalName == "State");
        Angle = (double)x.Attribute("angle")!; Tilt = (double)x.Attribute("tilt")!; Zoom = (double)x.Attribute("zoom")!;
        Focal = (double)x.Attribute("focus")!; Moving = (bool)x.Attribute("moving")!;
        return doc;
    }
    public async Task Inspect()
    {
        Focus = (bool)(await Call("GetCapabilities", "<tds:Category>All</tds:Category>", "tds")).Descendants().Single(e => e.Name.LocalName == "Focus");
        var profile = (await Call("GetProfiles", "", "media")).Descendants().Single(e => e.Name.LocalName == "Profiles");
        if ((string?)profile.Attribute("token") != "primary") throw new InvalidOperationException("profile");
        Stream = (await Call("GetStreamUri", "<media:ProfileToken>primary</media:ProfileToken>", "media")).Descendants().Single(e => e.Name.LocalName == "Uri").Value;
    }
    private const string Token = "<ptz:ProfileToken>primary</ptz:ProfileToken>";
    public Task Move(double x, double y, double z = 0)
    {
        var v = Vector(x, y);
        return Call("ContinuousMove", Token + FormattableString.Invariant($"<ptz:Velocity><tt:PanTilt x='{v.X}' y='{v.Y}'/><tt:Zoom x='{Math.Clamp(z, -1, 1)}'/></ptz:Velocity>"));
    }
    public Task Stop() => Call("Stop", Token + "<ptz:PanTilt>true</ptz:PanTilt><ptz:Zoom>true</ptz:Zoom>");
    public Task Preset(int n, bool save) => Call(save ? "SetPreset" : "GotoPreset", Token + $"<ptz:PresetToken>{n}</ptz:PresetToken>");
    public Task ChangeFocus(int direction) => Focus ? Call("Move", $"<img:Focus><tt:Continuous><tt:Speed>{Math.Sign(direction)}</tt:Speed></tt:Continuous></img:Focus>", "img") : Task.CompletedTask;

    internal static async Task Verify(Archive.ArchiveClient api)
    {
        var cameras = await Discover(api, CancellationToken.None);
        await Task.WhenAll(cameras.Select(c => c.Inspect()));
        Check.That(cameras.Length == 4 && cameras[0].Stream == LiveFeed.Url(0) && !cameras[3].Focus, "UDP Probe, SOAP profiles");
        var d = cameras[0]; var v = Vector(1, 1);
        Check.That(Vector(.02, .04) == (0, 0) && Math.Abs(v.X * v.X + v.Y * v.Y - 1) < 0.0001, "PTZ vector");
        await d.Preset(0, true);
        await d.Move(-1, 0); Check.That(d.Angle == 348, "pan wrap");
        await d.Move(1, 0, 1);
        for (int i = 0; i < 9; i++) await d.Move(0, 1);
        await d.ChangeFocus(1); await d.Stop();
        Check.That(d.Angle == 0 && d.Tilt == 90 && d.Zoom == 1.5 && !d.Moving && d.Focal > 0, "zoom focus and stop");
        await d.Preset(0, false); Check.That(d.Zoom == 1 && d.Tilt == 0, "preset restore");
    }
}
