using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace LanStash.App.Common;

/// <summary>
/// 全应用轻量级原生过渡动画工具：
/// - 自动检测 Windows 系统「关闭动画 / 降低动态效果」（SPI_GETCLIENTAREAANIMATION），开启时退化为瞬间切换；
/// - 使用每控件代次令牌防快速连续切页导致的竞态残影，绝不让页面停留在半透明或错位状态。
/// </summary>
public static class MotionTransitions
{
    private const uint SpiGetClientAreaAnimation = 0x1042;
    private static readonly ConditionalWeakTable<Control, CancellationTokenSource> ActiveAnimations = new();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, out bool pvParam, uint fWinIni);

    /// <summary>检测当前 Windows 系统是否启用了客户端区域动画（关闭时返回 false）。</summary>
    public static bool IsAnimationsEnabled()
    {
        try
        {
            return SystemParametersInfo(SpiGetClientAreaAnimation, 0, out var enabled, 0) ? enabled : true;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// 为模块切换或二级分页切换播放平滑的淡入 + 轻微上移入场动画（默认 190ms CubicEaseOut）。
    /// </summary>
    public static void AnimateEnter(Control? control, double slideY = 8.0, int durationMs = 190)
    {
        if (control is null)
        {
            return;
        }

        CancelPending(control);

        if (!IsAnimationsEnabled() || durationMs <= 0)
        {
            control.Opacity = 1.0;
            if (control.RenderTransform is TranslateTransform existingTransform)
            {
                existingTransform.X = 0;
                existingTransform.Y = 0;
            }

            return;
        }

        var translate = control.RenderTransform as TranslateTransform;
        if (translate is null)
        {
            translate = new TranslateTransform(0, 0);
            control.RenderTransform = translate;
        }

        var cts = new CancellationTokenSource();
        ActiveAnimations.AddOrUpdate(control, cts);

        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(durationMs),
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0.0),
                    Setters =
                    {
                        new Setter(Visual.OpacityProperty, 0.0),
                        new Setter(TranslateTransform.YProperty, slideY),
                    },
                },
                new KeyFrame
                {
                    Cue = new Cue(1.0),
                    Setters =
                    {
                        new Setter(Visual.OpacityProperty, 1.0),
                        new Setter(TranslateTransform.YProperty, 0.0),
                    },
                },
            },
        };

        _ = RunAnimationSafeAsync(control, translate, animation, cts);
    }

    /// <summary>
    /// 为底部悬浮 Toast 或批量操作条播放柔和上浮入场动画。
    /// </summary>
    public static void AnimateFloatingShow(Control? control, double slideY = 14.0, int durationMs = 210)
    {
        if (control is null)
        {
            return;
        }

        control.IsVisible = true;
        AnimateEnter(control, slideY, durationMs);
    }

    /// <summary>
    /// 为侧边抽屉或检查器面板播放水平微移淡入动画。
    /// </summary>
    public static void AnimateDrawerReveal(Control? control, double slideX = 16.0, int durationMs = 180)
    {
        if (control is null)
        {
            return;
        }

        CancelPending(control);

        if (!IsAnimationsEnabled() || durationMs <= 0)
        {
            control.Opacity = 1.0;
            if (control.RenderTransform is TranslateTransform existingTransform)
            {
                existingTransform.X = 0;
                existingTransform.Y = 0;
            }

            return;
        }

        var translate = control.RenderTransform as TranslateTransform;
        if (translate is null)
        {
            translate = new TranslateTransform(0, 0);
            control.RenderTransform = translate;
        }

        var cts = new CancellationTokenSource();
        ActiveAnimations.AddOrUpdate(control, cts);

        var animation = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(durationMs),
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0.0),
                    Setters =
                    {
                        new Setter(Visual.OpacityProperty, 0.0),
                        new Setter(TranslateTransform.XProperty, slideX),
                    },
                },
                new KeyFrame
                {
                    Cue = new Cue(1.0),
                    Setters =
                    {
                        new Setter(Visual.OpacityProperty, 1.0),
                        new Setter(TranslateTransform.XProperty, 0.0),
                    },
                },
            },
        };

        _ = RunAnimationSafeAsync(control, translate, animation, cts);
    }

    private static async Task RunAnimationSafeAsync(
        Control control,
        TranslateTransform translate,
        Animation animation,
        CancellationTokenSource cts)
    {
        try
        {
            await animation.RunAsync(control, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                control.Opacity = 1.0;
                translate.X = 0;
                translate.Y = 0;
            }

            if (ActiveAnimations.TryGetValue(control, out var current) && ReferenceEquals(current, cts))
            {
                ActiveAnimations.Remove(control);
            }

            cts.Dispose();
        }
    }

    private static void CancelPending(Control control)
    {
        if (ActiveAnimations.TryGetValue(control, out var existing))
        {
            ActiveAnimations.Remove(control);
            try
            {
                existing.Cancel();
            }
            catch
            {
            }
        }
    }
}
