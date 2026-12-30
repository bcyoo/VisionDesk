using Microsoft.Win32.SafeHandles;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VisionDesk;

internal sealed class Texture : SafeHandleZeroOrMinusOneIsInvalid
{
    private Texture() : base(true) { }
    [DllImport("visionmedia", EntryPoint = "vd_surface")]
    internal static extern Texture Create(int width, int height);
    [DllImport("visionmedia", EntryPoint = "vd_present")]
    internal static extern IntPtr Submit(Texture t, byte[] data, int length, int pitch);
    [DllImport("visionmedia", EntryPoint = "vd_match")]
    internal static extern int Verify(Texture t, byte[] data, int length);
    [DllImport("visionmedia", EntryPoint = "vd_release")]
    private static extern void Release(IntPtr t);
    protected override bool ReleaseHandle() { Release(handle); return true; }
}
internal sealed class Surface : IDisposable
{
    private readonly D3DImage front = new();
    private Texture? texture;
    private byte[] bytes = [];
    private int w, h;
    public D3DImage Show(BitmapSource bitmap, bool verify = false)
    {
        front.VerifyAccess();
        return Upload(bitmap.PixelWidth, bitmap.PixelHeight, bitmap, null, verify);
    }
    public D3DImage Show(Plane plane) => Upload(plane.Width, plane.Height, null, plane.Bytes, false);
    private D3DImage Upload(int width, int height, BitmapSource? bitmap, byte[]? existing, bool verify)
    {
        front.VerifyAccess();
        if (width is < 1 or > 4096 || height is < 1 or > 4096) throw new InvalidDataException();
        if (!front.IsFrontBufferAvailable) throw new IOException("WPF display unavailable");
        if (texture == null || width != w || height != h)
        {
            Dispose();
            w = width; h = height;
            texture = Texture.Create(w, h);
            if (texture.IsInvalid) throw new IOException("D3D11 interop unavailable");
            bytes = [];
        }
        if (bitmap != null)
        {
            if (bytes.Length == 0) bytes = new byte[checked(w * h * 4)];
            BitmapSource input = bitmap.Format == PixelFormats.Bgra32 ? bitmap :
                new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            input.CopyPixels(bytes, w * 4, 0);
        }
        var data = existing ?? bytes;
        front.Lock();
        try
        {
            IntPtr alias = Texture.Submit(texture, data, data.Length, w * 4);
            if (alias == IntPtr.Zero) throw new IOException("D3D11 upload failed");
            front.SetBackBuffer(D3DResourceType.IDirect3DSurface9, alias);
            front.AddDirtyRect(new Int32Rect(0, 0, w, h));
            if (verify && Texture.Verify(texture, data, data.Length) != 1) throw new InvalidDataException("GPU readback");
        }
        finally { front.Unlock(); }
        return front;
    }
    public void Dispose()
    {
        if (texture == null) return;
        try
        {
            front.Lock();
            try { front.SetBackBuffer(D3DResourceType.IDirect3DSurface9, IntPtr.Zero); }
            finally { front.Unlock(); }
        }
        finally { texture.Dispose(); texture = null; bytes = []; }
    }
    public static void CheckAdapter()
    {
        using var s = new Surface();
        try
        {
            foreach (int width in new[] { 83, 81, 81 })
            {
                var pixels = new byte[width * 77 * 4];
                new Random(width).NextBytes(pixels);
                var input = BitmapSource.Create(width, 77, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
                var view = s.Show(input, true);
                Check.That(view.PixelWidth == width && view.PixelHeight == 77, "D3D11 pixel readback " + width);
                if (width == 81) s.Dispose();
            }
        }
        catch (IOException ex) when (Environment.GetEnvironmentVariable("VISION_GPU_CHECK") != "1")
        {
            Console.WriteLine("SKIP D3D11 hardware: " + ex.Message);
        }
    }
}

internal sealed partial class Workspace
{
    private bool gpu;
    private readonly Surface[] surfaces = Enumerable.Range(0, 16).Select(_ => new Surface()).ToArray();
    public string RenderMode => gpu ? "D3D11" : "WPF";
    public ICommand Renderer => ActionCommand(() =>
    {
        if (!gpu && !File.Exists(Path.Combine(AppContext.BaseDirectory, "visionmedia.dll")))
        {
            Status = "Direct3D는 배포본의 enable-media.ps1 또는 소스 빌드의 -Media 옵션이 필요합니다."; return;
        }
        gpu = !gpu;
        if (!gpu) DropSurfaces();
        Invalidate();
        Arrange();
    });
    private void DropSurfaces() { foreach (var s in surfaces) s.Dispose(); }
    private void UseCpu()
    {
        for (int i = 0; i < Cameras.Length; i++)
        {
            var p = Cameras[i];
            if (p.Raw != null || p.Output != null) Cameras[i] = p with { Output = null, Image = p.Image ?? p.Raw?.Freeze() };
        }
    }
    private void Present()
    {
        if (!gpu) { UseCpu(); return; }
        try
        {
            for (int i = 0; i < surfaces.Length; i++)
            {
                if (i >= Cameras.Length) { surfaces[i].Dispose(); continue; }
                var pane = Cameras[i];
                if (pane.Raw != null) Cameras[i] = pane with { Output = surfaces[i].Show(pane.Raw) };
                else if (pane.Image != null) Cameras[i] = pane with { Output = surfaces[i].Show(pane.Image) };
                else surfaces[i].Dispose();
            }
        }
        catch (Exception ex) when (ex is IOException or COMException or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException)
        {
            gpu = false;
            DropSurfaces();
            UseCpu();
            Status = "GPU 표시를 해제했습니다. WPF로 계속 재생합니다. WPF 버튼으로 재시도하세요.";
            Refresh(nameof(RenderMode));
        }
    }
}
