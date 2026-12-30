using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VisionDesk;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (_, e) =>
        {
            Console.Error.WriteLine(e.Exception);
            e.Handled = true;
            app.Shutdown(1);
        };
        app.Startup += async (_, _) =>
        {
            bool batch = args.Length > 0;
            try
            {
                if (args is ["--play-check"])
                {
                    await Benchmark.Play(); app.Shutdown(0); return;
                }
                if (args is ["--bench", var movie, var mode, var count, var lines, var rate, var seconds])
                {
                    await Benchmark.Test(movie, mode, int.Parse(count), int.Parse(lines), int.Parse(rate), int.Parse(seconds));
                    app.Shutdown(0); return;
                }
                if (args is ["--index", var path])
                {
                    await Workspace.Register(path); app.Shutdown(0); return;
                }
                if (args is ["--live-check"]) { await LiveChecks.Run(); app.Shutdown(0); return; }
                if (args is ["--check"])
                {
                    var isolated = Path.Combine(Path.GetTempPath(), "VisionDesk-" + Guid.NewGuid().ToString("N"));
                    Environment.SetEnvironmentVariable("VISION_DATA", isolated);
                    try { await Checks.Run(); }
                    finally
                    {
                        if (Directory.Exists(isolated))
                        {
                            File.Delete(Path.Combine(isolated, "catalog.json"));
                            if (!Directory.EnumerateFileSystemEntries(isolated).Any()) Directory.Delete(isolated);
                        }
                    }
                    app.Shutdown(0);
                    return;
                }
                if (batch && args is not ["--snapshot" or "--traffic", _])
                    throw new ArgumentException("Expected --check or --snapshot <image.png>");
                await using var model = new Workspace();
                await model.OpenAsync(batch);
                if (args is ["--traffic", _]) { model.Traffic.Execute(null); model.Jump(65); await model.FlushAsync(); }
                var view = new Dashboard { DataContext = model };
                if (batch)
                {
                    // Only synthetic inputs are available when rendering a preview.
                    view.Measure(new Size(1180, 744));
                    view.Arrange(new Rect(0, 0, 1180, 744));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                    view.UpdateLayout();
                    var image = new RenderTargetBitmap(1180, 744, 96, 96, PixelFormats.Pbgra32);
                    image.Render(view);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using var file = File.Create(args[1]);
                    png.Save(file);
                }
                else
                {
                    var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var window = new Window
                    {
                        Title = "VisionDesk   /   이벤트 기반 다중 영상 관제",
                        Width = 1210,
                        Height = 810,
                        MinWidth = 930,
                        MinHeight = 635,
                        Background = new SolidColorBrush(Color.FromRgb(12, 19, 28)),
                        WindowStartupLocation = WindowStartupLocation.CenterScreen,
                        Content = new System.Windows.Controls.Viewbox { Child = view }
                    };
                    window.Closed += (_, _) => closed.TrySetResult();
                    window.Show();
                    await closed.Task;
                }
            }
            catch (Exception ex)
            {
                if (!batch) MessageBox.Show(ex.Message, "VisionDesk", MessageBoxButton.OK, MessageBoxImage.Error);
                Console.Error.WriteLine(ex);
                app.Shutdown(1);
                return;
            }
            app.Shutdown(0);
        };
        return app.Run();
    }
}

internal abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Refresh(string? name = null) => PropertyChanged?.Invoke(this, new(name));
    public string Status { get; protected set; } = "준비 중";
    protected ICommand ActionCommand(Action action) => new UiAction(() =>
    {
        try { action(); }
        catch (Exception ex) { Status = ex.Message; }
        Refresh();
    });
    private sealed class UiAction(Action execute) : ICommand
    {
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => execute();
        public event EventHandler? CanExecuteChanged { add { } remove { } }
    }
}

internal static class Check
{
    public static void That(bool passed, string description)
    {
        if (!passed) throw new InvalidOperationException(description);
        Console.WriteLine("PASS  " + description);
    }
}
