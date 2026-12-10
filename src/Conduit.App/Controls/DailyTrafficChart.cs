using Conduit.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace Conduit.App.Controls;

/// <summary>
/// Traffic per day as stacked bars: download at the baseline, upload on top, a 2 px gap between them and rounded
/// tops. Each day has a hover target the full height of the plot with the exact numbers.
/// </summary>
public sealed partial class DailyTrafficChart : UserControl
{
    private const double AxisWidth = 64, BottomAxis = 22, Gap = 2;
    private readonly Canvas _plot = new();
    private List<(DateOnly Day, long BytesIn, long BytesOut)> _days = [];

    public DailyTrafficChart()
    {
        Content = _plot;
        SizeChanged += (_, _) => Redraw();
        ActualThemeChanged += (_, _) => Redraw();
        AutomationProperties.SetName(this, "Traffic per day");
    }

    public void Update(List<(DateOnly Day, long BytesIn, long BytesOut)> days)
    {
        _days = days;
        Redraw();
    }

    private static Brush Res(string key) => (Brush)Application.Current.Resources[key];

    private void Redraw()
    {
        _plot.Children.Clear();
        double w = ActualWidth, h = ActualHeight;
        if (w < AxisWidth + 40 || h < BottomAxis + 40 || _days.Count == 0) return;

        double max = Format.NiceCeiling(Math.Max(1024, _days.Max(d => (double)d.BytesIn + d.BytesOut)));
        double plotH = h - BottomAxis, plotW = w - AxisWidth;
        double Y(double v) => plotH * (1 - v / max);

        var grid = Res("DividerStrokeColorDefaultBrush");
        var label = Res("TextFillColorSecondaryBrush");
        for (int i = 0; i <= 2; i++)
        {
            double v = max * i / 2, y = Y(v);
            _plot.Children.Add(new Line { X1 = AxisWidth, X2 = w, Y1 = y, Y2 = y, Stroke = grid, StrokeThickness = 1 });
            var t = new TextBlock { Text = Format.Bytes(v), FontSize = 11, Foreground = label, Width = AxisWidth - 8, TextAlignment = TextAlignment.Right };
            Canvas.SetTop(t, Math.Clamp(y - 8, 0, plotH - 14));
            _plot.Children.Add(t);
        }

        double slot = plotW / _days.Count;
        double barW = Math.Clamp(slot * 0.6, 3, 28);
        int labelEvery = Math.Max(1, (int)Math.Ceiling(44 / slot));
        var down = Res("SeriesDownloadBrush");
        var up = Res("SeriesUploadBrush");

        for (int i = 0; i < _days.Count; i++)
        {
            var (day, bytesIn, bytesOut) = _days[i];
            double x = AxisWidth + slot * i + (slot - barW) / 2;
            double hIn = plotH - Y(bytesIn), hOut = plotH - Y(bytesOut);
            bool hasUp = hOut >= 1;

            if (hIn >= 1)
                AddBar(x, plotH - hIn, barW, hIn, down, roundTop: !hasUp);
            if (hasUp)
            {
                double top = plotH - hIn - (hIn >= 1 ? Gap : 0) - hOut;
                AddBar(x, top, barW, hOut, up, roundTop: true);
            }

            if ((_days.Count - 1 - i) % labelEvery == 0)
            {
                var t = new TextBlock
                {
                    Text = day == DateOnly.FromDateTime(DateTime.Today) ? "Today" : day.ToString(_days.Count <= 7 ? "ddd" : "d MMM"),
                    FontSize = 11, Foreground = label, Width = 60, TextAlignment = TextAlignment.Center,
                };
                Canvas.SetLeft(t, x + barW / 2 - 30);
                Canvas.SetTop(t, plotH + 4);
                _plot.Children.Add(t);
            }

            // Hover target: the whole column, larger than the bar itself.
            var hit = new Rectangle { Width = slot, Height = plotH, Fill = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
            ToolTipService.SetToolTip(hit, new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    new TextBlock { Text = day.ToString("dddd d MMMM"), FontSize = 12, Foreground = label },
                    ThroughputChart.LegendRow("SeriesDownloadBrush", "Download", Format.Bytes(bytesIn)),
                    ThroughputChart.LegendRow("SeriesUploadBrush", "Upload", Format.Bytes(bytesOut)),
                },
            });
            Canvas.SetLeft(hit, AxisWidth + slot * i);
            _plot.Children.Add(hit);
        }
    }

    private void AddBar(double x, double y, double width, double height, Brush fill, bool roundTop)
    {
        double r = roundTop ? Math.Min(4, Math.Min(width / 2, height)) : 0;
        var bar = new Border { Width = width, Height = height, Background = fill, CornerRadius = new CornerRadius(r, r, 0, 0) };
        Canvas.SetLeft(bar, x);
        Canvas.SetTop(bar, y);
        _plot.Children.Add(bar);
    }
}
