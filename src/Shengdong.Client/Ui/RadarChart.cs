using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Shengdong.Client.Ui;

public sealed class RadarChart : FrameworkElement
{
    private static readonly Brush GridBrush = new SolidColorBrush(Color.FromRgb(232, 231, 225));
    private static readonly Brush LabelBrush = new SolidColorBrush(Color.FromRgb(125, 133, 152));
    private static readonly Brush DataBrush = new SolidColorBrush(Color.FromRgb(64, 88, 232));
    private static readonly Brush DataFillBrush = new SolidColorBrush(Color.FromArgb(46, 64, 88, 232));

    private IReadOnlyList<string> _labels = Array.Empty<string>();
    private IReadOnlyList<double> _values = Array.Empty<double>();

    public RadarChart()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        MinWidth = 220;
        MinHeight = 220;
    }

    public void SetData(IReadOnlyList<string> labels, IReadOnlyList<double> values)
    {
        _labels = labels;
        _values = values;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var count = Math.Min(_labels.Count, _values.Count);
        if (count < 3 || ActualWidth < 80 || ActualHeight < 80)
        {
            return;
        }

        var center = new Point(ActualWidth / 2, ActualHeight / 2 + 4);
        var radius = Math.Max(20, Math.Min(ActualWidth, ActualHeight) / 2 - 46);
        var angleStep = Math.PI * 2 / count;

        for (var ring = 1; ring <= 4; ring++)
        {
            var ringRadius = radius * ring / 4;
            var geometry = BuildPolygon(center, ringRadius, count, angleStep);
            drawingContext.DrawGeometry(null, new Pen(GridBrush, ring == 4 ? 1.3 : 0.8), geometry);
        }

        for (var i = 0; i < count; i++)
        {
            var angle = -Math.PI / 2 + i * angleStep;
            var end = PointAt(center, radius, angle);
            drawingContext.DrawLine(new Pen(GridBrush, 0.8), center, end);

            var labelPoint = PointAt(center, radius + 24, angle);
            var text = new FormattedText(
                _labels[i],
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"),
                12,
                LabelBrush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            drawingContext.DrawText(text, new Point(labelPoint.X - text.Width / 2, labelPoint.Y - text.Height / 2));
        }

        var dataGeometry = new StreamGeometry();
        using (var context = dataGeometry.Open())
        {
            for (var i = 0; i < count; i++)
            {
                var value = Math.Clamp(_values[i], 0, 100) / 100;
                var point = PointAt(center, radius * value, -Math.PI / 2 + i * angleStep);
                if (i == 0)
                {
                    context.BeginFigure(point, true, true);
                }
                else
                {
                    context.LineTo(point, true, false);
                }
            }
        }

        dataGeometry.Freeze();
        drawingContext.DrawGeometry(DataFillBrush, new Pen(DataBrush, 2), dataGeometry);

        for (var i = 0; i < count; i++)
        {
            var value = Math.Clamp(_values[i], 0, 100) / 100;
            var point = PointAt(center, radius * value, -Math.PI / 2 + i * angleStep);
            drawingContext.DrawEllipse(Brushes.White, new Pen(DataBrush, 2), point, 3.5, 3.5);
        }
    }

    private static StreamGeometry BuildPolygon(Point center, double radius, int count, double angleStep)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (var i = 0; i < count; i++)
            {
                var point = PointAt(center, radius, -Math.PI / 2 + i * angleStep);
                if (i == 0)
                {
                    context.BeginFigure(point, false, true);
                }
                else
                {
                    context.LineTo(point, true, false);
                }
            }
        }

        geometry.Freeze();
        return geometry;
    }

    private static Point PointAt(Point center, double radius, double angle)
    {
        return new Point(center.X + Math.Cos(angle) * radius, center.Y + Math.Sin(angle) * radius);
    }
}
