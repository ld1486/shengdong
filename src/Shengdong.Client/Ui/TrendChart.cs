using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Shengdong.Client.Ui;

/// <summary>
/// 学习报告里的成绩趋势折线图。只依赖 WPF 绘图，不需要图表库。
/// </summary>
public sealed class TrendChart : FrameworkElement
{
    private static readonly Brush GridBrush = new SolidColorBrush(Color.FromRgb(232, 231, 225));
    private static readonly Brush LabelBrush = new SolidColorBrush(Color.FromRgb(125, 133, 152));
    private static readonly Brush LineBrush = new SolidColorBrush(Color.FromRgb(64, 88, 232));
    private static readonly Brush FillBrush = new SolidColorBrush(Color.FromArgb(30, 64, 88, 232));
    private static readonly Brush DotBrush = Brushes.White;

    private IReadOnlyList<string> _labels = Array.Empty<string>();
    private IReadOnlyList<double> _values = Array.Empty<double>();

    public TrendChart()
    {
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        MinHeight = 160;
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
        if (_values.Count < 2 || ActualWidth < 140 || ActualHeight < 120)
        {
            return;
        }

        const double left = 42;
        const double right = 16;
        const double top = 14;
        const double bottom = 26;
        var chartWidth = ActualWidth - left - right;
        var chartHeight = ActualHeight - top - bottom;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        for (var i = 0; i <= 4; i++)
        {
            var value = 100 - i * 25;
            var y = top + chartHeight * i / 4;
            drawingContext.DrawLine(new Pen(GridBrush, i == 4 ? 1.2 : 0.8),
                new Point(left, y), new Point(left + chartWidth, y));

            var label = new FormattedText(
                value.ToString(CultureInfo.InvariantCulture),
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"),
                11,
                LabelBrush,
                dpi);
            drawingContext.DrawText(label, new Point(left - label.Width - 8, y - label.Height / 2));
        }

        var step = chartWidth / (_values.Count - 1);
        var points = new Point[_values.Count];
        for (var i = 0; i < _values.Count; i++)
        {
            var value = Math.Clamp(_values[i], 0, 100);
            points[i] = new Point(left + step * i, top + chartHeight * (1 - value / 100));
        }

        var area = new StreamGeometry();
        using (var context = area.Open())
        {
            context.BeginFigure(new Point(points[0].X, top + chartHeight), true, true);
            foreach (var point in points)
            {
                context.LineTo(point, true, false);
            }

            context.LineTo(new Point(points[^1].X, top + chartHeight), true, false);
        }

        area.Freeze();
        drawingContext.DrawGeometry(FillBrush, null, area);

        var line = new StreamGeometry();
        using (var context = line.Open())
        {
            context.BeginFigure(points[0], false, false);
            for (var i = 1; i < points.Length; i++)
            {
                context.LineTo(points[i], true, false);
            }
        }

        line.Freeze();
        drawingContext.DrawGeometry(null, new Pen(LineBrush, 2.4), line);

        for (var i = 0; i < points.Length; i++)
        {
            drawingContext.DrawEllipse(DotBrush, new Pen(LineBrush, 2), points[i], 3.6, 3.6);
        }

        var labelStride = Math.Max(1, (int)Math.Ceiling(_values.Count / 6.0));
        for (var i = 0; i < points.Length; i += labelStride)
        {
            var text = new FormattedText(
                _labels.Count > i ? _labels[i] : "",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"),
                11,
                LabelBrush,
                dpi);
            var x = Math.Clamp(points[i].X - text.Width / 2, 0, ActualWidth - text.Width);
            drawingContext.DrawText(text, new Point(x, top + chartHeight + 7));
        }
    }
}
