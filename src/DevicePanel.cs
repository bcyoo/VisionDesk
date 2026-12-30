using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using VisionDesk.Rpc;

namespace VisionDesk;

internal sealed partial class Workspace
{
    public ICommand Devices => ActionCommand(() => new DevicePanel(session.Client, selected < 4 ? selected : 0, () => { Invalidate(); }).ShowDialog());
}
internal sealed class DevicePanel : Window
{
    private readonly DispatcherTimer pulse = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly TextBlock line = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 16, 4, 8) };
    private readonly Canvas pad = new() { Background = Brushes.AliceBlue, Width = 220, Height = 174 };
    private readonly Equipment?[] devices = new Equipment[4];
    private readonly ComboBox selection = new() { ItemsSource = new[] { "CAM 01", "CAM 02", "CAM 03", "CAM 04" } };
    private readonly TextBox label = new() { MaxLength = 60, Margin = new Thickness(0, 8, 0, 8) };
    private readonly Dictionary<int, Device> known = new();
    private readonly SemaphoreSlim gate = new(1);
    private int revision;
    private bool patrol, closing;
    private int pos, ticks;
    private Point cursor;
    private readonly Action refresh;
    private readonly Archive.ArchiveClient api;
    private readonly Button near = new() { Content = "초점 −" }, far = new() { Content = "초점 +" };
    private Equipment? Current => selection.SelectedIndex >= 0 ? devices[selection.SelectedIndex] : null;
    public DevicePanel(Archive.ArchiveClient api, int id, Action changed)
    {
        this.api = api; refresh = changed; Title = "가상 ONVIF 장비 · 로컬 시험"; Width = 460; Height = 660;
        Owner = Application.Current.MainWindow; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new StackPanel { Margin = new Thickness(20) };
        Content = new ScrollViewer { Content = root, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(selection); root.Children.Add(label);
        var buttons = new WrapPanel(); root.Children.Add(buttons);
        void Add(string title, Func<Task> action, Button? button = null)
        {
            var b = button ?? new Button { Content = title }; b.Margin = new Thickness(3); b.Padding = new Thickness(9, 5, 9, 5);
            b.Click += async (_, _) => await Run(action); buttons.Children.Add(b);
        }
        Add("등록 / 수정", () => Save(false)); Add("삭제", () => Save(true));
        Add("", () => Current!.ChangeFocus(-1), near); Add("", () => Current!.ChangeFocus(1), far);
        foreach (int n in new[] { 0, 1 })
        {
            Add($"위치 {n + 1} 저장", () => Current!.Preset(n, true)); Add($"이동 {n + 1}", () => Current!.Preset(n, false));
        }
        Add("순찰", () => { patrol = true; ticks = pos = 0; return Task.CompletedTask; });
        Add("정지", () => Halt(Current));
        root.Children.Add(new TextBlock { Text = "끌어서 이동  ·  휠로 줌", Margin = new Thickness(4, 12, 4, 10) });
        pad.Children.Add(new TextBlock { Text = "＋", FontSize = 32, Margin = new Thickness(93, 64, 0, 0) });
        root.Children.Add(pad); root.Children.Add(line);
        selection.SelectionChanged += async (_, e) =>
        {
            if (e.RemovedItems.Count > 0) await Halt(devices[Array.IndexOf((string[])selection.ItemsSource, (string)e.RemovedItems[0]!)]);
            ResetLabel();
        };
        Loaded += async (_, _) => await Run(async () =>
        {
            var all = await Equipment.Discover(api, CancellationToken.None);
            if (all.Length != 4) throw new InvalidOperationException("장비 수");
            await Task.WhenAll(all.Select(d => d.Inspect()));
            Array.Copy(all, devices, 4);
            var s = await api.CatalogAsync(new Period { UntilMs = 1 }, deadline: DateTime.UtcNow.AddSeconds(2));
            foreach (var device in s.Devices) known[device.Camera] = device;
            selection.SelectedIndex = id; ResetLabel(); if (IsVisible) pulse.Start();
        }, true);
        pad.MouseLeftButtonDown += (_, e) => { patrol = false; cursor = e.GetPosition(pad); pad.CaptureMouse(); };
        pad.MouseMove += (_, e) => cursor = e.GetPosition(pad);
        pad.MouseLeftButtonUp += (_, _) => pad.ReleaseMouseCapture();
        pad.LostMouseCapture += async (_, _) => await Halt(Current);
        pad.MouseWheel += async (_, e) => { e.Handled = true; await Run(async () => { if (Current is { } d) { await d.Move(0, 0, e.Delta / 240d); await d.Stop(); } }); };
        pulse.Tick += async (_, _) =>
        {
            if (gate.CurrentCount == 0 || Current is not { } d) return;
            if (pad.IsMouseCaptured) await Run(() => d.Move((cursor.X - 110) / 110, (87 - cursor.Y) / 87));
            else if (patrol && ticks++ % 15 == 0) await Run(() => d.Preset(pos++ % 2, false));
        };
        Deactivated += async (_, _) => await Halt(Current);
        Closing += async (_, e) =>
        {
            if (closing) return;
            e.Cancel = true; pulse.Stop(); IsEnabled = false;
            await Halt(Current);
            await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
            if (!closing) { closing = true; Close(); }
        };
    }
    private void ResetLabel()
    {
        int i = selection.SelectedIndex;
        label.Text = known.TryGetValue(i, out var d) ? d.Label : $"Camera {i + 1}";
        near.IsEnabled = far.IsEnabled = Current?.Focus == true;
        Report();
    }
    private async Task Save(bool remove)
    {
        int id = selection.SelectedIndex;
        if (Current == null) return;
        var row = new Device { Camera = id, Endpoint = Current.Stream, Label = label.Text.Trim(), Remove = remove, Roi = known.GetValueOrDefault(id)?.Roi ?? "" };
        await api.ConfigureAsync(row, deadline: DateTime.UtcNow.AddSeconds(2));
        if (remove) known.Remove(id); else known[id] = row;
    }
    private void Report()
    {
        if (Current is { } d) line.Text = $"{d.Stream}   /   {(known.ContainsKey(selection.SelectedIndex) ? "등록" : "미등록")}\n회전 {d.Angle:0.0}°   상하 {d.Tilt:0.0}°   ×{d.Zoom:0.0}   초점 {d.Focal:0.0}";
        refresh();
    }
    private async Task Halt(Equipment? d)
    {
        ++revision; patrol = false;
        if (d != null) await Run(d.Stop, true);
    }
    private async Task Run(Func<Task> op, bool force = false)
    {
        int stamp = revision;
        await gate.WaitAsync();
        try { if (force || stamp == revision && Current != null) { await op(); Report(); } }
        catch (Exception ex) { patrol = false; line.Text = ex.Message; }
        finally { gate.Release(); }
    }
}
