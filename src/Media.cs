using Microsoft.Win32.SafeHandles;
using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VisionDesk;

internal sealed class Decoder : SafeHandleZeroOrMinusOneIsInvalid
{
    private Decoder():base(true){}
    [DllImport("visionmedia",EntryPoint="vd_open")]
    private static extern Decoder OpenNative([MarshalAs(UnmanagedType.LPUTF8Str)] string path);
    [DllImport("visionmedia",EntryPoint="vd_frame")]
    private static extern int ReadNative(Decoder d,long time,[Out] byte[] output,int capacity,int width,int height,out long pts);
    [DllImport("visionmedia",EntryPoint="vd_close")]
    private static extern void CloseNative(IntPtr handle);
    protected override bool ReleaseHandle(){CloseNative(handle);return true;}
    public static Decoder Open(string path)
    {
        var d=OpenNative(path);
        if(!d.IsInvalid)return d;
        d.Dispose();
        throw new IOException("영상 열기 실패");
    }
    public (BitmapSource? Image,long Pts) Read(long target,int width=432,int height=198)
    {
        if(target<0)return (null,-1);
        int size=checked(width*height*4);
        var bytes=ArrayPool<byte>.Shared.Rent(size);
        try
        {
            var result=ReadNative(this,target,bytes,size,width,height,out long pts);
            if(result==0)return (null,-1);
            if(result<0)throw new InvalidDataException("디코딩 실패");
            var bmp=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,bytes,width*4);
            bmp.Freeze();
            return (bmp,pts);
        }
        finally{ArrayPool<byte>.Shared.Return(bytes);}
    }
}
internal sealed class Clip : IDisposable
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory,"media");
    public static bool Available => File.Exists(Path.Combine(Folder,"0.mp4")) && File.Exists(Path.Combine(AppContext.BaseDirectory,"visionmedia.dll"));
    private Decoder? decoder;
    private string? source;
    public Pane Read(int id,string file,long start,long instant,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string name=$"CAM {id+1:00}";
        if(instant<start||!File.Exists(file))return new(id,name,null,false,false,"녹화 없음");
        try
        {
            if(file!=source){Dispose();source=file;}
            decoder??=Decoder.Open(file);
            var (image,pts)=decoder.Read(instant-start);
            token.ThrowIfCancellationRequested();
            if(image==null)return new(id,name,null,false,false,"녹화 없음");
            return new(id,$"{name}   /   {(pts+start)/1000d:0.000} s",image,false,false);
        }
        catch(IOException){Dispose();return new(id,name,null,false,false,"파일 오류");}
    }
    public void Dispose(){decoder?.Dispose();decoder=null;}
}
internal sealed partial class Workspace
{
    private readonly Clip[] clips=Enumerable.Range(0,4).Select(_=>new Clip()).ToArray();
    internal static readonly int[] Offsets=[0,500,1000,2000];
    private bool movies;
    public string SourceName => movies?"MP4":"JPEG";
    public System.Windows.Input.ICommand ChangeSource => ActionCommand(()=>
    {
        if(!Clip.Available){ Status="MP4 시험 영상이 없습니다. -Media 옵션으로 빌드하세요.";return;}
        movies=!movies;Points=[];Jump(frame);
    });
    private Task<Pane[]> Files(int pos,CancellationToken ct)=>Task.WhenAll(Enumerable.Range(0,4).Select(id=>
        Task.Run(()=>clips[id].Read(id,Path.Combine(Clip.Folder,$"{id}.mp4"),Offsets[id],pos*100L,ct),ct)));
}
