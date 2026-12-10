using Conduit.App.Services;
using Conduit.Core.OpenVpn;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;

namespace Conduit.App.Controls;

/// <summary>
/// Live download and upload rate over the last two minutes: download as a filled area, upload as a line, one
/// shared axis. Hovering shows a crosshair with both values at that moment.
/// </summary>
public sealed partial class ThroughputChart : UserControl
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(2);
    private const double AxisWidth = 64, BottomAxis = 20;

    private readonly Canvas _plot = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private List<RateSample> _samples = [];
    private DateTimeOffset _now;
    private double _max = 1;
    private Point? _hover;

    public ThroughputChart()
    {
        var root = new Grid();
        root.Children.Add(_plot);
        root.Children.Add(_overlay);
        Content = root;
        SizeChanged += (_, _) => Redraw();
        ActualThemeChanged += (_, _) => Redraw();
        _plot.PointerMoved += (_, e) => { _hover = e.GetCurrentPoint(_plot).Position; DrawHover(); };
        _plot.PointerExited += (_, _) => { _hover = null; DrawHover(); };
        AutomationProperties.SetName(this, "Throughput over the last two minutes");
    }

    public void Update(IReadOnlyCollection<RateSample> samples)
    {
        _samples = [.. samples];
        _now = DateTimeOffset.Now;
        Redraw();
    }

    private Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private double X(DateTimeOffset t, double w) => AxisWidth + (w - AxisWidth) * (1 - (_now - t).TotalSeconds / Window.TotalSeconds);
    private double Y(double v, double h) => (h - BottomAxis) * (1 - v / _max);

    private void Redraw()
    {
        _plot.Children.Clear();
        double w = ActualWidth, h = ActualHeight;
        if (w < AxisWidth + 20 || h < BottomAxis + 20) return;

        var visible = _samples.Where(s => _now - s.Time <= Window).ToList();
        _max = Format.NiceCeiling(visible.Count == 0 ? 1024 : Math.Max(1024, visible.Max(s => Math.Max(s.InPerSecond, s.OutPerSecond))));

        // Recessive grid: three lines with their values, and the time range underneath.
        var grid = Res("DividerStrokeColorDefaultBrush");
        var label = Res("TextFillColorSecondaryBrush");
        for (int i = 0; i <= 2; i++)
        {
            double v = _max * i / 2, y = Y(v, h);
            _plot.Children.Add(new Line { X1 = AxisWidth, X2 = w, Y1 = y, Y2 = y, Stroke = grid, StrokeThickness = 1 });
            var t = new TextBlock { Text = Format.Rate(v), FontSize = 11, Foreground = label, Width = AxisWidth - 8, TextAlignment = TextAlignment.Right };
            Canvas.SetLeft(t, 0);
            Canvas.SetTop(t, Math.Clamp(y - 8, 0, h - BottomAxis - 14));
            _plot.Children.Add(t);
        }
        AddText("2 min ago", AxisWidth, h - 16, label, TextAlignment.Left);
        AddText("now", w - 40, h - 16, label, TextAlignment.Right, 40);

        if (visible.Count >= 2)
        {
            var down = Res("SeriesDownloadBrush");
            var up = Res("SeriesUploadBrush");
            var area = new PointCollection { new(X(visible[0].Time, w), Y(0, h)) };
            var downLine = new PointCollection();
            var upLine = new PointCollection();
            foreach (var s in visible)
            {
                double x = X(s.Time, w);
                area.Add(new Point(x, Y(s.InPerSecond, h)));
                downLine.Add(new Point(x, Y(s.InPerSecond, h)));
                upLine.Add(new Point(x, Y(s.OutPerSecond, h)));
            }
            area.Add(new Point(X(visible[^1].Time, w), Y(0, h)));
            _plot.Children.Add(new Polygon { Points = area, Fill = down, Opacity = 0.18 });
            _plot.Children.Add(new Polyline { Points = downLine, Stroke = down, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round });
            _plot.Children.Add(new Polyline { Points = upLine, Stroke = up, StrokeThickness = 2, StrokeLineJoin = PenLineJoin.Round });
        }
        DrawHover();
    }

    private void AddText(string text, double x, double y, Brush brush, TextAlignment align, double width = 80)
    {
        var t = new TextBlock { Text = text, FontSize = 11, Foreground = brush, Width = width, TextAlignment = align };
        Canvas.SetLeft(t, x);
        Canvas.SetTop(t, y);
        _plot.Children.Add(t);
    }

    private void DrawHover()
    {
        _overlay.Children.Clear();
        double w = ActualWidth, h = ActualHeight;
        if (_hover is not { } p || p.X < AxisWidth || _samples.Count == 0) return;

        // The sample nearest to the pointer.
        var at = _now - TimeSpan.FromSeconds((1 - (p.X - AxisWidth) / (w - AxisWidth)) * Window.TotalSeconds);
        var s = _samples.MinBy(s => Math.Abs((s.Time - at).TotalSeconds));
        if (Math.Abs((s.Time - at).TotalSeconds) > 3) return;
        double x = X(s.Time, w);

        _overlay.Children.Add(new Line { X1 = x, X2 = x, Y1 = 0, Y2 = h - BottomAxis, Stroke = Res("TextFillColorTertiaryBrush"), StrokeThickness = 1 });
        foreach (var (v, brushKey) in new[] { (s.InPerSecond, "SeriesDownloadBrush"), (s.OutPerSecond, "SeriesUploadBrush") })
        {
            // 8 px markers with a ring in the surface colour, so overlapping points stay apart.
            var dot = new Ellipse { Width = 10, Height = 10, Fill = Res(brushKey), Stroke = Res("CardBackgroundFillColorDefaultBrush"), StrokeThickness = 2 };
            Canvas.SetLeft(dot, x - 5);
            Canvas.SetTop(dot, Y(v, h) - 5);
            _overlay.Children.Add(dot);
        }

        var tip = new Border
        {
            Background = Res("AcrylicInAppFillColorDefaultBrush"),
            BorderBrush = Res("SurfaceStrokeColorFlyoutBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 6, 10, 6),
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = s.Time.LocalDateTime.ToString("T"), FontSize = 11, Foreground = Res("TextFillColorSecondaryBrush") },
                    LegendRow("SeriesDownloadBrush", "Download", Format.Rate(s.InPerSecond)),
                    LegendRow("SeriesUploadBrush", "Upload", Format.Rate(s.OutPerSecond)),
                },
            },
        };
        tip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double left = x + 12 + tip.DesiredSize.Width > w ? x - 12 - tip.DesiredSize.Width : x + 12;
        Canvas.SetLeft(tip, left);
        Canvas.SetTop(tip, 4);
        _overlay.Children.Add(tip);
    }

    /// <summary>A coloured key, the series name and its value in text colours (never the series colour).</summary>
    public static StackPanel LegendRow(string brushKey, string name, string value) => new()
    {
        Orientation = Orientation.Horizontal,
        Spacing = 6,
        Children =
        {
            new Rectangle { Width = 10, Height = 10, RadiusX = 2, RadiusY = 2, Fill = (Brush)Application.Current.Resources[brushKey], VerticalAlignment = VerticalAlignment.Center },
            new TextBlock { Text = name, FontSize = 12 },
            new TextBlock { Text = value, FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold },
        },
    };
}
