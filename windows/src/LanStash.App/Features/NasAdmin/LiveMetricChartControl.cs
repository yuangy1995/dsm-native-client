using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using LanStash.Domain.Common;

namespace LanStash.App.Features.NasAdmin;

/// <summary>实时监控折线图的纵轴数值格式模式。</summary>
public enum LiveMetricAxisMode
{
    Percentage,
    SpeedBytesPerSec,
}

/// <summary>
/// 纯原生 Avalonia 实时双曲线面积图控件（零第三方图表库依赖）：
/// - 基于 Canvas + Polyline + Polygon + Line 绘制平滑折线与半透明渐变感填充区域；
/// - 保留最近 30 个采样点滚动窗口；
/// - 动态响应浅色/深色/高对比度主题切换，绝不冻结主题画刷。
/// </summary>
public sealed class LiveMetricChartControl : UserControl
{
    private const int MaxSamples = 30;
    private const double PlotLeftPadding = 62;
    private const double PlotRightPadding = 10;
    private const double PlotTopPadding = 10;
    private const double PlotBottomPadding = 14;

    private readonly List<double> _seriesA = [];
    private readonly List<double> _seriesB = [];

    private readonly TextBlock _titleText;
    private readonly ContentControl _headerAccessoryHost;
    private readonly Ellipse _legendDotA;
    private readonly TextBlock _legendLabelA;
    private readonly TextBlock _legendValueA;
    private readonly Ellipse _legendDotB;
    private readonly TextBlock _legendLabelB;
    private readonly TextBlock _legendValueB;
    private readonly Canvas _plotCanvas;

    private string _brushKeyA = "LanStashAccentBrush";
    private string _brushKeyB = "LanStashSuccessBrush";

    public LiveMetricAxisMode AxisMode { get; set; } = LiveMetricAxisMode.Percentage;

    public string ChartTitle
    {
        get => _titleText.Text ?? string.Empty;
        set => _titleText.Text = value;
    }

    /// <summary>标题栏右侧可选附加控件（例如网络图表的网卡下拉选择器），避免在卡片外重复堆叠标题行。</summary>
    public Control? HeaderAccessory
    {
        get => _headerAccessoryHost.Content as Control;
        set => _headerAccessoryHost.Content = value;
    }

    public string SeriesALabel
    {
        get => _legendLabelA.Text ?? string.Empty;
        set => _legendLabelA.Text = value;
    }

    public string SeriesBLabel
    {
        get => _legendLabelB.Text ?? string.Empty;
        set => _legendLabelB.Text = value;
    }

    public string SeriesABrushKey
    {
        get => _brushKeyA;
        set
        {
            _brushKeyA = value;
            Redraw();
        }
    }

    public string SeriesBBrushKey
    {
        get => _brushKeyB;
        set
        {
            _brushKeyB = value;
            Redraw();
        }
    }

    /// <summary>供 Avalonia XAML 加载器使用的无参构造函数（消除 AVLN3001）。</summary>
    public LiveMetricChartControl()
    {
        _titleText = new TextBlock
        {
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };

        _legendDotA = new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
        _legendLabelA = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        _legendLabelA.Classes.Add("mac-muted");
        _legendValueA = new TextBlock { FontSize = 11.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };

        _legendDotB = new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center };
        _legendLabelB = new TextBlock { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
        _legendLabelB.Classes.Add("mac-muted");
        _legendValueB = new TextBlock { FontSize = 11.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };

        var legendPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var legendItemA = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        legendItemA.Children.Add(_legendDotA);
        legendItemA.Children.Add(_legendLabelA);
        legendItemA.Children.Add(_legendValueA);

        var legendItemB = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        legendItemB.Children.Add(_legendDotB);
        legendItemB.Children.Add(_legendLabelB);
        legendItemB.Children.Add(_legendValueB);

        legendPanel.Children.Add(legendItemA);
        legendPanel.Children.Add(legendItemB);

        _headerAccessoryHost = new ContentControl
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        var header = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
            MinHeight = 28,
        };
        Grid.SetColumn(_titleText, 0);
        Grid.SetColumn(_headerAccessoryHost, 1);
        header.Children.Add(_titleText);
        header.Children.Add(_headerAccessoryHost);

        _plotCanvas = new Canvas
        {
            Height = 132,
            ClipToBounds = true,
            Background = Brushes.Transparent,
        };
        _plotCanvas.SizeChanged += (_, _) => Redraw();

        var layout = new StackPanel { Spacing = 6 };
        layout.Children.Add(header);
        layout.Children.Add(legendPanel);
        layout.Children.Add(_plotCanvas);

        var card = new Border
        {
            Padding = new Thickness(14, 12),
            Child = layout,
        };
        card.Classes.Add("mac-card");
        Content = card;

        ActualThemeVariantChanged += (_, _) => Redraw();
        AttachedToVisualTree += (_, _) => Redraw();
    }

    /// <summary>追加一对最新采样点并保持 30 点滚动窗口。</summary>
    public void PushSample(double valueA, double valueB)
    {
        var safeA = double.IsFinite(valueA) ? Math.Max(0, valueA) : 0;
        var safeB = double.IsFinite(valueB) ? Math.Max(0, valueB) : 0;

        _seriesA.Add(safeA);
        _seriesB.Add(safeB);

        while (_seriesA.Count > MaxSamples) _seriesA.RemoveAt(0);
        while (_seriesB.Count > MaxSamples) _seriesB.RemoveAt(0);

        _legendValueA.Text = FormatValue(safeA);
        _legendValueB.Text = FormatValue(safeB);
        Redraw();
    }

    /// <summary>清空历史采样数据。</summary>
    public void ClearSamples()
    {
        _seriesA.Clear();
        _seriesB.Clear();
        _legendValueA.Text = string.Empty;
        _legendValueB.Text = string.Empty;
        Redraw();
    }

    /// <summary>更新标题、图例文字并重绘（用于运行期语言切换）。</summary>
    public void Configure(string title, string labelA, string labelB, LiveMetricAxisMode mode, string brushKeyA, string brushKeyB)
    {
        ChartTitle = title;
        SeriesALabel = labelA;
        SeriesBLabel = labelB;
        AxisMode = mode;
        _brushKeyA = brushKeyA;
        _brushKeyB = brushKeyB;
        if (_seriesA.Count > 0)
        {
            _legendValueA.Text = FormatValue(_seriesA[^1]);
            _legendValueB.Text = FormatValue(_seriesB[^1]);
        }

        Redraw();
    }

    private void Redraw()
    {
        var brushA = ResolveThemeBrush(_brushKeyA, Color.FromArgb(0xFF, 0x25, 0x63, 0xEB));
        var brushB = ResolveThemeBrush(_brushKeyB, Color.FromArgb(0xFF, 0x1F, 0x9D, 0x47));
        var gridBrush = ResolveThemeBrush("LanStashSeparatorBrush", Color.FromArgb(0x33, 0x80, 0x80, 0x80));
        var mutedBrush = ResolveThemeBrush("LanStashMutedTextBrush", Color.FromArgb(0xFF, 0x7E, 0x87, 0x9B));

        _legendDotA.Fill = brushA;
        _legendDotB.Fill = brushB;

        _plotCanvas.Children.Clear();

        var width = _plotCanvas.Bounds.Width;
        var height = _plotCanvas.Bounds.Height;
        if (width < PlotLeftPadding + PlotRightPadding + 20 || height < PlotTopPadding + PlotBottomPadding + 20)
        {
            return;
        }

        var plotWidth = width - PlotLeftPadding - PlotRightPadding;
        var plotHeight = height - PlotTopPadding - PlotBottomPadding;
        var maxVal = ComputeScaleMax();

        // 绘制 3 条水平网格线与纵轴刻度（100% / 50% / 0% 或自适应速率上限）
        double[] gridRatios = [0.0, 0.5, 1.0];
        foreach (var ratio in gridRatios)
        {
            var y = PlotTopPadding + plotHeight * (1.0 - ratio);
            var line = new Line
            {
                StartPoint = new Point(PlotLeftPadding, y),
                EndPoint = new Point(PlotLeftPadding + plotWidth, y),
                Stroke = gridBrush,
                StrokeThickness = 1,
                StrokeDashArray = ratio > 0 ? new AvaloniaList<double> { 3, 3 } : null,
            };
            _plotCanvas.Children.Add(line);

            var axisText = new TextBlock
            {
                Text = FormatValue(maxVal * ratio),
                FontSize = 10.5,
                Foreground = mutedBrush,
                Width = PlotLeftPadding - 6,
                TextAlignment = TextAlignment.Right,
            };
            Canvas.SetLeft(axisText, 0);
            Canvas.SetTop(axisText, y - 7);
            _plotCanvas.Children.Add(axisText);
        }

        if (_seriesA.Count == 0)
        {
            return;
        }

        DrawSeries(_seriesB, brushB, maxVal, plotWidth, plotHeight);
        DrawSeries(_seriesA, brushA, maxVal, plotWidth, plotHeight);
    }

    private void DrawSeries(IReadOnlyList<double> values, IBrush strokeBrush, double maxVal, double plotWidth, double plotHeight)
    {
        if (values.Count == 0) return;

        var count = values.Count;
        var baseY = PlotTopPadding + plotHeight;
        var points = new List<Point>(count);

        for (var i = 0; i < count; i++)
        {
            var x = count == 1
                ? PlotLeftPadding + plotWidth
                : PlotLeftPadding + plotWidth * (MaxSamples - count + i) / (MaxSamples - 1.0);
            var ratio = maxVal > 0 ? Math.Clamp(values[i] / maxVal, 0.0, 1.0) : 0.0;
            var y = baseY - plotHeight * ratio;
            points.Add(new Point(x, y));
        }

        if (points.Count >= 2)
        {
            var areaPoints = new List<Point>(points.Count + 2)
            {
                new(points[0].X, baseY),
            };
            areaPoints.AddRange(points);
            areaPoints.Add(new Point(points[^1].X, baseY));

            var baseColor = strokeBrush is ISolidColorBrush solid
                ? solid.Color
                : Color.FromArgb(0xFF, 0x25, 0x63, 0xEB);

            var gradientFill = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0x42, baseColor.R, baseColor.G, baseColor.B), 0.0),
                    new GradientStop(Color.FromArgb(0x06, baseColor.R, baseColor.G, baseColor.B), 1.0),
                },
            };

            var polygon = new Polygon
            {
                Fill = gradientFill,
                IsHitTestVisible = false,
            };
            foreach (var pt in areaPoints)
            {
                polygon.Points.Add(pt);
            }

            _plotCanvas.Children.Add(polygon);

            var polyline = new Polyline
            {
                Stroke = strokeBrush,
                StrokeThickness = 2.2,
                StrokeJoin = PenLineJoin.Round,
                StrokeLineCap = PenLineCap.Round,
                IsHitTestVisible = false,
            };
            foreach (var pt in points)
            {
                polyline.Points.Add(pt);
            }

            _plotCanvas.Children.Add(polyline);
        }

        // 在最新采样点绘制柔和光晕 + 中心圆点标识
        var last = points[^1];
        if (strokeBrush is ISolidColorBrush dotSolid)
        {
            var halo = new Ellipse
            {
                Width = 14,
                Height = 14,
                Fill = new SolidColorBrush(Color.FromArgb(0x36, dotSolid.Color.R, dotSolid.Color.G, dotSolid.Color.B)),
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(halo, last.X - 7);
            Canvas.SetTop(halo, last.Y - 7);
            _plotCanvas.Children.Add(halo);
        }

        var dot = new Ellipse
        {
            Width = 7,
            Height = 7,
            Fill = strokeBrush,
            Stroke = ResolveThemeBrush("LanStashCardSurfaceBrush", Colors.White),
            StrokeThickness = 1.5,
            IsHitTestVisible = false,
        };
        Canvas.SetLeft(dot, last.X - 3.5);
        Canvas.SetTop(dot, last.Y - 3.5);
        _plotCanvas.Children.Add(dot);
    }

    private double ComputeScaleMax()
    {
        if (AxisMode == LiveMetricAxisMode.Percentage)
        {
            return 100.0;
        }

        var peak = 0.0;
        foreach (var v in _seriesA) peak = Math.Max(peak, v);
        foreach (var v in _seriesB) peak = Math.Max(peak, v);

        if (peak <= 1024) return 1024;
        // 向上取整至简洁的二进制友好上限，避免折线紧贴顶边。
        var padded = peak * 1.2;
        var magnitude = Math.Pow(2, Math.Ceiling(Math.Log2(padded)));
        return Math.Max(1024, magnitude);
    }

    private string FormatValue(double value) => AxisMode switch
    {
        LiveMetricAxisMode.Percentage => $"{Math.Round(Math.Clamp(value, 0, 100)):0}%",
        _ => DisplayFormatters.FormatSpeed((long)Math.Max(0, Math.Round(value))),
    };

    private IBrush ResolveThemeBrush(string key, Color fallback)
    {
        if (Avalonia.Application.Current is { } app &&
            app.TryFindResource(key, app.ActualThemeVariant, out var resource) &&
            resource is IBrush brush)
        {
            return brush;
        }

        return new SolidColorBrush(fallback);
    }
}
