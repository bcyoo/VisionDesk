using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Text.Json;

namespace VisionDesk;

internal sealed class RoiWindow : Window
{
    private readonly Canvas plane = new() { Width = 864, Height = 396, ClipToBounds = true };
    private readonly List<Point> points = [];
    private readonly TextBlock notice = new() { Margin = new Thickness(5, 10, 0, 8) };
    private bool rectangle;
    private int drag = -1;
    private Point anchor;
    internal string Polygon => JsonSerializer.Serialize(points.Select(p => new[] { (int)p.X / 2, (int)p.Y / 2 }));
    public RoiWindow(BitmapSource image, string roi)
    {
        Owner = Application.Current.MainWindow;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Title = "관심 영역 · 선택한 카메라"; SizeToContent = SizeToContent.WidthAndHeight;
        var root = new StackPanel { Margin = new Thickness(16) }; Content = root;
        var tools = new WrapPanel(); root.Children.Add(tools);
        void Button(string title, Action go)
        {
            var b = new Button { Content = title, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(3) };
            b.Click += (_, _) => { go(); Draw(); }; tools.Children.Add(b);
        }
        Button("사각형", () => { rectangle = true; points.Clear(); });
        Button("다각형", () => { rectangle = false; points.Clear(); });
        Button("마지막 꼭짓점 삭제", () => { if (points.Count > 0) points.RemoveAt(points.Count - 1); });
        Button("저장 후 분석", () =>
        {
            double a = 0;
            for (int i = 0; i < points.Count; i++) a += Vector.CrossProduct((Vector)points[i], (Vector)points[(i + 1) % points.Count]);
            if (Math.Abs(a) < 128) { notice.Text = "면적이 너무 작습니다. 다시 지정하세요."; return; }
            DialogResult = true;
        });
        root.Children.Add(notice); root.Children.Add(plane);
        notice.Text = "사각형은 드래그, 다각형은 클릭으로 추가합니다. 꼭짓점을 끌어 조정하세요. (최대 32개)";
        plane.Background = new ImageBrush(image) { Stretch = Stretch.Fill };
        if (roi.Length > 0) try
            {
                var stored = JsonSerializer.Deserialize<int[][]>(roi);
                if (stored is { Length: >= 3 and <= 32 } && stored.All(p => p is [>= 0 and < 432, >= 0 and < 198]))
                    points.AddRange(stored.Select(p => new Point(2 * p[0], 2 * p[1])));
            }
            catch (JsonException) { notice.Text = "기존 영역을 읽지 못했습니다. 새로 지정하세요."; }
        plane.MouseLeftButtonDown += (_, e) =>
        {
            var p = e.GetPosition(plane); anchor = p;
            drag = points.FindIndex(q => (q - p).Length < 12);
            if (drag < 0 && rectangle) { points.Clear(); points.AddRange([p, p, p, p]); drag = 2; }
            else if (drag < 0 && !rectangle && points.Count < 32) { drag = points.Count; points.Add(p); }
            else if (drag >= 0 && rectangle && points.Count == 4) anchor = points[(drag + 2) % 4];
            if (drag >= 0) plane.CaptureMouse();
            Draw();
        };
        plane.MouseMove += (_, e) =>
        {
            if (drag < 0 || !plane.IsMouseCaptured) return;
            var p = e.GetPosition(plane);
            p = new Point(Math.Clamp(p.X, 0, 863), Math.Clamp(p.Y, 0, 395));
            if (rectangle && points.Count == 4)
            {
                points[0] = anchor; points[1] = new Point(p.X, anchor.Y); points[2] = p; points[3] = new Point(anchor.X, p.Y);
            }
            else points[drag] = p;
            Draw();
        };
        plane.LostMouseCapture += (_, _) => drag = -1;
        plane.MouseLeftButtonUp += (_, _) => plane.ReleaseMouseCapture();
        Draw();
    }
    private void Draw()
    {
        plane.Children.Clear();
        var shape = new System.Windows.Shapes.Polygon { Stroke = Brushes.Gold, StrokeThickness = 2, Fill = new SolidColorBrush(Color.FromArgb(44, 240, 170, 20)), Points = new PointCollection(points) };
        plane.Children.Add(shape);
        foreach (var p in points)
        {
            var handle = new Ellipse { Width = 10, Height = 10, Fill = Brushes.White };
            Canvas.SetLeft(handle, p.X - 5); Canvas.SetTop(handle, p.Y - 5); plane.Children.Add(handle);
        }
    }
}
