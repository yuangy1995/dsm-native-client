using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace LanStash.App.Common;

/// <summary>
/// 框选（橡皮筋矩形多选）纯几何工具：供 UI 控制器与单元测试共享，确保反向拖拽与相交判定零边界误差。
/// </summary>
public static class MarqueeGeometry
{
    public static Rect ComputeSelectionRect(Point anchor, Point current)
    {
        var left = Math.Min(anchor.X, current.X);
        var top = Math.Min(anchor.Y, current.Y);
        var width = Math.Abs(current.X - anchor.X);
        var height = Math.Abs(current.Y - anchor.Y);
        return new Rect(left, top, width, height);
    }

    public static Rect ClampToBounds(Rect rect, Size boundsSize)
    {
        if (boundsSize.Width <= 0 || boundsSize.Height <= 0)
        {
            return default;
        }

        var left = Math.Clamp(rect.X, 0, boundsSize.Width);
        var top = Math.Clamp(rect.Y, 0, boundsSize.Height);
        var right = Math.Clamp(rect.Right, 0, boundsSize.Width);
        var bottom = Math.Clamp(rect.Bottom, 0, boundsSize.Height);
        return new Rect(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));
    }

    public static bool Intersects(Rect selectionRect, Rect itemRect)
    {
        if (selectionRect.Width <= 0 && selectionRect.Height <= 0)
        {
            return false;
        }

        return selectionRect.Intersects(itemRect);
    }
}

/// <summary>
/// 原生桌面橡皮筋框选（Marquee Box Selection）控制器：
/// - 在目标宿主容器上通过 Tunnel 阶段监听左键按下/移动/松开，绘制半透明主题强调色选框；
/// - 记录滚动偏移锚点并支持靠近上下边缘自动平滑滚动，拖拽长列表时起点锚定不漂移；
/// - 支持 Ctrl 增量框选、点击空白处清空选区、Esc 随时取消框选，并在拖选期间抑制误触单点事件。
/// </summary>
public sealed class MarqueeSelectionController : IDisposable
{
    private const double DragActivationThreshold = 6.0;
    private const double EdgeAutoScrollMargin = 30.0;
    private const double MaxAutoScrollStep = 18.0;

    private readonly Control _surface;
    private readonly Canvas _overlayCanvas;
    private readonly Border _selectionBox;
    private readonly Func<Visual?, PointerPressedEventArgs, bool> _canStartMarquee;
    private readonly Func<ScrollViewer?> _getScrollViewer;
    private readonly Func<Rect, IReadOnlyList<object>> _hitTestItems;
    private readonly Action<IReadOnlyList<object>, bool> _applySelection;
    private readonly Action<bool> _onBlankClick;
    private readonly Action? _onMarqueeStarted;
    private readonly Action<bool>? _onMarqueeEnded;
    private readonly DispatcherTimer _autoScrollTimer;

    private bool _isArmed;
    private bool _isDragging;
    private bool _isAdditive;
    private bool _startedOnBlank;
    private Point _anchorOverlayPoint;
    private Vector _anchorScrollOffset;
    private Point _currentOverlayPoint;
    private IPointer? _capturedPointer;
    private bool _disposed;

    public bool IsDragging => _isDragging;

    public MarqueeSelectionController(
        Control surface,
        Canvas overlayCanvas,
        Func<Visual?, PointerPressedEventArgs, bool> canStartMarquee,
        Func<ScrollViewer?> getScrollViewer,
        Func<Rect, IReadOnlyList<object>> hitTestItems,
        Action<IReadOnlyList<object>, bool> applySelection,
        Action<bool> onBlankClick,
        Action? onMarqueeStarted = null,
        Action<bool>? onMarqueeEnded = null)
    {
        _surface = surface;
        _overlayCanvas = overlayCanvas;
        _canStartMarquee = canStartMarquee;
        _getScrollViewer = getScrollViewer;
        _hitTestItems = hitTestItems;
        _applySelection = applySelection;
        _onBlankClick = onBlankClick;
        _onMarqueeStarted = onMarqueeStarted;
        _onMarqueeEnded = onMarqueeEnded;

        _selectionBox = new Border
        {
            IsVisible = false,
            IsHitTestVisible = false,
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1.2),
            Background = new SolidColorBrush(Color.Parse("#2E2563EB")),
            BorderBrush = new SolidColorBrush(Color.Parse("#CC2563EB")),
        };
        _overlayCanvas.Children.Add(_selectionBox);

        _autoScrollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(28) };
        _autoScrollTimer.Tick += AutoScrollTimer_Tick;

        _surface.AddHandler(InputElement.PointerPressedEvent, OnSurfacePointerPressed, RoutingStrategies.Tunnel, handledEventsToo: false);
        _surface.AddHandler(InputElement.PointerMovedEvent, OnSurfacePointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        _surface.AddHandler(InputElement.PointerReleasedEvent, OnSurfacePointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        _surface.PointerCaptureLost += OnSurfacePointerCaptureLost;
    }

    /// <summary>
    /// 通用交互控件过滤：点击滚动条、按钮、输入框、下拉框、复选框或弹出菜单时绝不启动框选。
    /// </summary>
    public static bool IsInteractiveChrome(Visual? source, Visual stopAt)
    {
        var cur = source;
        while (cur is not null && !ReferenceEquals(cur, stopAt))
        {
            if (cur is ScrollBar or Thumb or Button or TextBox or ComboBox or Slider or CheckBox or MenuItem)
            {
                return true;
            }

            cur = cur.GetVisualParent();
        }

        return false;
    }

    /// <summary>
    /// 供空白点击判断调用：告知当前按下点是否命中空白区（非数据项），供外部区分空白清选与卡片点击。
    /// </summary>
    public void MarkStartedOnBlank(bool isBlank) => _startedOnBlank = isBlank;

    public void Cancel()
    {
        if (!_isArmed && !_isDragging)
        {
            return;
        }

        var wasDragging = _isDragging;
        ResetState();
        if (wasDragging)
        {
            _onMarqueeEnded?.Invoke(false);
        }
    }

    private void OnSurfacePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var props = e.GetCurrentPoint(_surface).Properties;
        if (!props.IsLeftButtonPressed)
        {
            Cancel();
            return;
        }

        var srcVisual = e.Source as Visual;
        if (IsInteractiveChrome(srcVisual, _surface))
        {
            return;
        }

        _startedOnBlank = false;
        if (!_canStartMarquee(srcVisual, e))
        {
            return;
        }

        _isArmed = true;
        _isDragging = false;
        _isAdditive = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        _anchorOverlayPoint = e.GetPosition(_overlayCanvas);
        _currentOverlayPoint = _anchorOverlayPoint;
        _anchorScrollOffset = _getScrollViewer()?.Offset ?? default;
    }

    private void OnSurfacePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_disposed || (!_isArmed && !_isDragging))
        {
            return;
        }

        if (!e.GetCurrentPoint(_surface).Properties.IsLeftButtonPressed)
        {
            if (_isDragging)
            {
                FinishMarquee(completed: true);
            }
            else
            {
                ResetState();
            }

            return;
        }

        _currentOverlayPoint = e.GetPosition(_overlayCanvas);
        if (!_isDragging)
        {
            var dx = _currentOverlayPoint.X - _anchorOverlayPoint.X;
            var dy = _currentOverlayPoint.Y - _anchorOverlayPoint.Y;
            if (Math.Sqrt(dx * dx + dy * dy) < DragActivationThreshold)
            {
                return;
            }

            _isDragging = true;
            _capturedPointer = e.Pointer;
            try
            {
                e.Pointer.Capture(_surface);
            }
            catch
            {
            }

            _onMarqueeStarted?.Invoke();
            _selectionBox.IsVisible = true;
            _autoScrollTimer.Start();
        }

        UpdateMarqueeVisualAndSelection();
        e.Handled = true;
    }

    private void OnSurfacePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_disposed || (!_isArmed && !_isDragging))
        {
            return;
        }

        if (_isDragging)
        {
            UpdateMarqueeVisualAndSelection();
            FinishMarquee(completed: true);
            e.Handled = true;
            return;
        }

        var wasBlank = _startedOnBlank;
        var hasModifier = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        ResetState();
        if (wasBlank)
        {
            _onBlankClick(hasModifier);
        }
    }

    private void OnSurfacePointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_isDragging)
        {
            FinishMarquee(completed: true);
        }
        else
        {
            ResetState();
        }
    }

    private void AutoScrollTimer_Tick(object? sender, EventArgs e)
    {
        if (_disposed || !_isDragging)
        {
            _autoScrollTimer.Stop();
            return;
        }

        var sv = _getScrollViewer();
        if (sv is null || sv.Viewport.Height <= 0)
        {
            return;
        }

        var svTopLeft = sv.TranslatePoint(default, _overlayCanvas);
        if (svTopLeft is null)
        {
            return;
        }

        var top = svTopLeft.Value.Y;
        var bottom = top + sv.Bounds.Height;
        double deltaY = 0;

        if (_currentOverlayPoint.Y < top + EdgeAutoScrollMargin)
        {
            var ratio = Math.Clamp((top + EdgeAutoScrollMargin - _currentOverlayPoint.Y) / EdgeAutoScrollMargin, 0.15, 1.5);
            deltaY = -MaxAutoScrollStep * ratio;
        }
        else if (_currentOverlayPoint.Y > bottom - EdgeAutoScrollMargin)
        {
            var ratio = Math.Clamp((_currentOverlayPoint.Y - (bottom - EdgeAutoScrollMargin)) / EdgeAutoScrollMargin, 0.15, 1.5);
            deltaY = MaxAutoScrollStep * ratio;
        }

        if (Math.Abs(deltaY) < 0.5)
        {
            return;
        }

        var maxY = Math.Max(0, sv.Extent.Height - sv.Viewport.Height);
        var nextY = Math.Clamp(sv.Offset.Y + deltaY, 0, maxY);
        if (Math.Abs(nextY - sv.Offset.Y) > 0.25)
        {
            sv.Offset = new Vector(sv.Offset.X, nextY);
            UpdateMarqueeVisualAndSelection();
        }
    }

    private void UpdateMarqueeVisualAndSelection()
    {
        var sv = _getScrollViewer();
        var currentOffset = sv?.Offset ?? default;
        var effectiveAnchor = new Point(
            _anchorOverlayPoint.X - (currentOffset.X - _anchorScrollOffset.X),
            _anchorOverlayPoint.Y - (currentOffset.Y - _anchorScrollOffset.Y));

        var rawRect = MarqueeGeometry.ComputeSelectionRect(effectiveAnchor, _currentOverlayPoint);
        var clampedRect = MarqueeGeometry.ClampToBounds(rawRect, _overlayCanvas.Bounds.Size);

        Canvas.SetLeft(_selectionBox, clampedRect.X);
        Canvas.SetTop(_selectionBox, clampedRect.Y);
        _selectionBox.Width = clampedRect.Width;
        _selectionBox.Height = clampedRect.Height;

        // 命中测试使用未裁切逻辑矩形 rawRect，确保边缘自动滚动后已滚出可视区上/下沿的锚定项不丢选。
        var hitItems = _hitTestItems(rawRect);
        _applySelection(hitItems, _isAdditive);
    }

    private void FinishMarquee(bool completed)
    {
        ResetState();
        _onMarqueeEnded?.Invoke(completed);
    }

    private void ResetState()
    {
        _isArmed = false;
        _isDragging = false;
        _startedOnBlank = false;
        _autoScrollTimer.Stop();
        _selectionBox.IsVisible = false;

        if (_capturedPointer is not null)
        {
            try
            {
                _capturedPointer.Capture(null);
            }
            catch
            {
            }

            _capturedPointer = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ResetState();
        _autoScrollTimer.Tick -= AutoScrollTimer_Tick;
        _surface.RemoveHandler(InputElement.PointerPressedEvent, OnSurfacePointerPressed);
        _surface.RemoveHandler(InputElement.PointerMovedEvent, OnSurfacePointerMoved);
        _surface.RemoveHandler(InputElement.PointerReleasedEvent, OnSurfacePointerReleased);
        _surface.PointerCaptureLost -= OnSurfacePointerCaptureLost;
        _overlayCanvas.Children.Remove(_selectionBox);
    }
}
