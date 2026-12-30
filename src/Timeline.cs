using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace VisionDesk;

public sealed class Timeline : FrameworkElement
{
    private int span, first;
    private Workspace? source;
    public Timeline()
    {
        ClipToBounds = true;
        DataContextChanged += (_, e) =>
        {
            if (source != null) PropertyChangedEventManager.RemoveHandler(source, OnChange, "");
            source = e.NewValue as Workspace;
            if (source != null) PropertyChangedEventManager.AddHandler(source, OnChange, "");
            first = span = 0; InvalidateVisual();
        };
    }
    private void OnChange(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Workspace.Count)) first = span = 0;
        InvalidateVisual();
    }
    internal static int Map(double x, double width, int start, int length) =>
        start + (int)Math.Round(Math.Clamp(x / Math.Max(1, width), 0, 1) * Math.Max(0, length - 1));
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (source == null) return;
        double x = e.GetPosition(this).X;
        var p = Map(x, ActualWidth, first, span);
        span = Math.Clamp(e.Delta > 0 ? span / 2 : span * 2, 10, source.Count);
        first = Math.Clamp(p - Map(x, ActualWidth, 0, span), 0, source.Count - span);
        InvalidateVisual(); e.Handled = true;
    }
    private void Seek(MouseEventArgs e)
    {
        if (source == null || span < 1) return;
        source.Jump(Map(e.GetPosition(this).X, ActualWidth, first, span));
        InvalidateVisual();
    }
    protected override void OnMouseDown(MouseButtonEventArgs e) { if (e.ChangedButton == MouseButton.Left) { CaptureMouse(); Seek(e); } }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Seek(e); }
    protected override void OnMouseUp(MouseButtonEventArgs e) { if (IsMouseCaptured) { Seek(e); ReleaseMouseCapture(); } }
    protected override void OnRender(DrawingContext dc)
    {
        var vm = source;
        if (vm == null || ActualWidth < 2 || ActualHeight < 20) return;
        if (span == 0 || span > vm.Count) span = vm.Count;
        if (vm.Frame < first || vm.Frame >= first + span)
            first = Math.Clamp(vm.Frame - span / 2, 0, vm.Count - span);
        double X(double t) => (t - first) * (ActualWidth - 1) / (span - 1);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var track = Brushes.DarkSlateGray;
        var lane = (ActualHeight - 21) / vm.Lanes;
        for (int i = 0; i < vm.Lanes; i++)
        {
            double y = i * lane;
            dc.DrawRectangle(track, null, new Rect(0, y, ActualWidth, Math.Max(1, lane - 1)));
            foreach (var r in vm.Ranges.Where(p => p.Camera == i))
            {
                double a = X((r.StartMs - vm.Zero) / 100d), b = X((r.EndMs - vm.Zero) / 100d);
                dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(a, y, Math.Max(1, b - a), Math.Max(1, lane - 1)));
            }
        }
        foreach (var p in vm.Points) dc.DrawRectangle(Brushes.Orange, null, new Rect(X(p.Frame), 0, 4, ActualHeight - 20));
        dc.DrawLine(new Pen(Brushes.White, 2), new Point(X(vm.Frame), 0), new Point(X(vm.Frame), ActualHeight - 18));
        foreach (double edge in new[] { 0d, 0.5, 1d })
        {
            int f = Map(ActualWidth * edge, ActualWidth, first, span);
            var label = new FormattedText(TimeSpan.FromMilliseconds(f * 100L).ToString(@"hh\:mm\:ss\.f"),
                CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Consolas"), 12, Brushes.LightSteelBlue, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(label, new Point((ActualWidth - label.Width) * edge, ActualHeight - 17));
        }
    }
}
