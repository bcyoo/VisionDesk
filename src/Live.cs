using System.Diagnostics;
using System.IO;
using System.Threading.Channels;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VisionDesk;

internal sealed class LiveFeed
{
    private readonly Channel<Pane> latest=Channel.CreateBounded<Pane>(new BoundedChannelOptions(1){
        SingleReader=true,SingleWriter=true,FullMode=BoundedChannelFullMode.DropOldest});
    internal int Received,Attempts;
    public bool Poll(out Pane? value)=>latest.Reader.TryRead(out value);
    internal static string Url(int id)=>$"rtsp://127.0.0.1:18554/cam{id}";
    internal static Process FF(params string[] args)
    {
        var si=new ProcessStartInfo("ffmpeg.exe"){RedirectStandardOutput=true,RedirectStandardInput=true,UseShellExecute=false,CreateNoWindow=true};
        foreach(var a in args)si.ArgumentList.Add(a);
        return Process.Start(si)??throw new IOException("FFmpeg");
    }
    internal static async Task Finish(Process p)
    {
        if(p.HasExited)return;
        try {await p.StandardInput.WriteLineAsync("q");await p.StandardInput.FlushAsync();}
        catch(IOException){}
        try {await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));}
        catch(TimeoutException){if(!p.HasExited)p.Kill(true);await p.WaitForExitAsync();}
    }
    public async Task Run(int id,string address,bool udp,CancellationToken ct)
    {
        string name=$"CAM {id+1:00}  /  LIVE";
        var data=new byte[432*198*4];
        int delay=250;
        while(!ct.IsCancellationRequested)
        {
            try
            {
                Interlocked.Increment(ref Attempts);
                using var p=FF("-loglevel","error","-rtsp_transport",udp?"udp":"tcp","-timeout","3500000","-analyzeduration","300000","-probesize","32768","-i",address,"-an","-vf","scale=432:198","-pix_fmt","bgra","-threads","1","-f","rawvideo","pipe:1");
                try
                {
                    while(!ct.IsCancellationRequested)
                    {
                        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
                        timeout.CancelAfter(TimeSpan.FromSeconds(6));
                        await p.StandardOutput.BaseStream.ReadExactlyAsync(data,timeout.Token);
                        var b=BitmapSource.Create(432,198,96,96,PixelFormats.Bgra32,null,data,1728);
                        b.Freeze();latest.Writer.TryWrite(new Pane(id,name,b,false,false));
                        Interlocked.Increment(ref Received);delay=250;
                    }
                }
                finally {if(!p.HasExited)p.Kill(true);await p.WaitForExitAsync();}
            }
            catch(Exception e) when(e is IOException or OperationCanceledException or System.ComponentModel.Win32Exception)
            {
                if(ct.IsCancellationRequested)break;
                latest.Writer.TryWrite(new Pane(id,name,null,false,false,"연결 재시도 중"));
                await Task.Delay(delay,CancellationToken.None);delay=Math.Min(delay*2,3000);
            }
        }
    }
    public static Process Record(string address,string output)
    {
        Directory.CreateDirectory(output);
        return FF("-loglevel","error","-rtsp_transport","tcp","-timeout","3500000","-i",address,"-an","-c:v","copy","-f","segment","-segment_time","5","-reset_timestamps","1",Path.Combine(output,"segment-%04d.mp4"));
    }
}
internal sealed partial class Workspace
{
    private CancellationTokenSource? live;
    private readonly List<Task> retiring=[];
    private LiveFeed[] feeds=[];
    private Process? writer;
    private string[] addresses=Enumerable.Range(0,4).Select(LiveFeed.Url).ToArray();
    public string LiveName=>live==null?"RTSP":"라이브 종료";
    public string RecName=>writer==null?"녹화":"녹화 종료";
    public ICommand ToggleLive=>ActionCommand(()=>
    {
        if(live!=null){LeaveLive();Jump(frame);return;}
        selected=Math.Min(selected,3);EndDemo();StopMotion();Invalidate();playing=false;
        live=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        var token=live.Token;
        feeds=addresses.Select(_=>new LiveFeed()).ToArray();
        loaded=feeds.Select((_,i)=>new Pane(i,$"CAM {i+1:00}",null,false,false,"연결 중")).ToArray();
        for(int i=0;i<feeds.Length;i++)
        {
            int id=i;
            var feed=feeds[i];string url=addresses[i];
            retiring.Add(Task.Run(()=>feed.Run(id,url,Environment.GetEnvironmentVariable("VISION_RTSP")=="udp",token)));
        }
        Status="라이브   /   RTSP · 최신 프레임 우선";Arrange();
    });
    public ICommand ToggleRecord=>ActionCommand(()=>
    {
        if(writer!=null){StopRecording();return;}
        if(live==null||selected>=addresses.Length){Status="RTSP를 먼저 켜세요.";return;}
        var folder=Path.Combine(Clip.Folder,$"cam{selected+1}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}");
        writer=LiveFeed.Record(addresses[selected],folder);
        Status=$"녹화 중   /   {Path.GetFileName(folder)}";
    });
    private void StopRecording()
    {
        var p=writer;writer=null;if(p==null)return;
        retiring.Add(Task.Run(async()=>{using(p)await LiveFeed.Finish(p);}));
        Status="녹화 종료";
    }
    private void LeaveLive()
    {
        if(live==null)return;
        StopMotion();StopRecording();
        var old=live;live=null;old.Cancel();
        var jobs=retiring.ToArray();
        retiring.Clear();
        retiring.Add(Task.Run(async()=>{try{await Task.WhenAll(jobs);}finally{old.Dispose();}}));
        Refresh();
    }
    private void PollLive()
    {
        if(writer?.HasExited==true){StopRecording();Status="녹화 프로세스 종료 · 연결을 확인하세요.";Refresh();}
        bool changed=false;
        for(int i=0;i<feeds.Length;i++)if(feeds[i].Poll(out var p)&&p!=null){loaded[i]=p;motion?.Feed(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),p);changed=true;}
        if(changed){Arrange();Refresh(nameof(Cameras));}
    }
}
