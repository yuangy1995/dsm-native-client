using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace LanStash.App.Common;

/// <summary>
/// Avalonia 原生 HWND 隔离 WebView2 宿主控件：
/// - 每次创建分配独立的临时 UserDataFolder，绝不共享 Cookie/缓存/历史；
/// - 宿主销毁时先关闭控制器，再后台等待对应 WebView2 浏览器进程退出后彻底删除隔离目录；
/// - 自动跟随容器尺寸与 DPI 缩放同步物理像素边界，支持自定义深浅色背景防止白屏闪烁；
/// - 本机未安装 WebView2 Runtime 时触发 RuntimeUnavailable 事件并优雅降级，不抛出未捕获崩溃。
/// </summary>
public sealed class WebView2HostControl : NativeControlHost
{
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipChildren = 0x02000000;
    private const int WsClipSiblings = 0x04000000;

    private static int _staleFolderSweepStarted;

    private IntPtr _hostHwnd;
    private CoreWebView2Environment? _environment;
    private CoreWebView2Controller? _controller;
    private TopLevel? _attachedTopLevel;
    private string? _userDataFolder;
    private uint _browserProcessId;
    private bool _surfaceVisible = true;
    private bool _isDisposed;
    private bool _initStarted;

    public Color DefaultBackgroundColor { get; set; } = Color.FromArgb(255, 17, 20, 26);

    public CoreWebView2? CoreWebView2 => _controller?.CoreWebView2;

    public event EventHandler<CoreWebView2>? CoreWebView2Ready;
    public event EventHandler<string>? InitializationFailed;
    public event EventHandler? RuntimeUnavailable;

    public WebView2HostControl()
    {
        Focusable = true;
    }

    /// <summary>检查本机是否具备可用的 WebView2 Runtime。</summary>
    public static bool IsWebView2RuntimeAvailable()
    {
        try
        {
            var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            return !string.IsNullOrWhiteSpace(version);
        }
        catch
        {
            return false;
        }
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _hostHwnd = CreateWindowEx(
            0,
            "static",
            string.Empty,
            WsChild | WsVisible | WsClipChildren | WsClipSiblings,
            0,
            0,
            Math.Max(1, (int)Math.Round(Bounds.Width)),
            Math.Max(1, (int)Math.Round(Bounds.Height)),
            parent.Handle,
            IntPtr.Zero,
            IntPtr.Zero,
            IntPtr.Zero);

        if (_hostHwnd != IntPtr.Zero && !_initStarted)
        {
            _initStarted = true;
            Dispatcher.UIThread.Post(() => _ = InitializeWebViewAsync());
        }

        return new PlatformHandle(_hostHwnd, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        DisposeWebView();
        if (_hostHwnd != IntPtr.Zero)
        {
            DestroyWindow(_hostHwnd);
            _hostHwnd = IntPtr.Zero;
        }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty || change.Property == IsVisibleProperty)
        {
            SyncControllerBounds();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_attachedTopLevel is not null)
        {
            _attachedTopLevel.ScalingChanged -= TopLevel_ScalingChanged;
        }

        _attachedTopLevel = TopLevel.GetTopLevel(this);
        if (_attachedTopLevel is not null)
        {
            _attachedTopLevel.ScalingChanged += TopLevel_ScalingChanged;
        }

        SyncControllerBounds();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_attachedTopLevel is not null)
        {
            _attachedTopLevel.ScalingChanged -= TopLevel_ScalingChanged;
            _attachedTopLevel = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void TopLevel_ScalingChanged(object? sender, EventArgs e) => SyncControllerBounds();

    /// <summary>
    /// 控制 Win32 WebView2 表面的显隐（同时保持宿主继续挂载并后台加载），
    /// 避免原生 HWND 空域遮挡同级 XAML 加载层或错误恢复卡片。
    /// </summary>
    public void SetSurfaceVisible(bool visible)
    {
        _surfaceVisible = visible;
        SyncControllerBounds();
    }

    public void FocusWebView()
    {
        if (_controller is not null && !_isDisposed)
        {
            try
            {
                _controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
            }
            catch
            {
            }
        }
    }

    public void DisposeWebView()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        var controller = _controller;
        var folder = _userDataFolder;
        var browserPid = _browserProcessId;
        _controller = null;
        _environment = null;
        _userDataFolder = null;
        _browserProcessId = 0;

        if (controller is not null)
        {
            try
            {
                controller.IsVisible = false;
                controller.Close();
            }
            catch
            {
            }
        }

        if (!string.IsNullOrWhiteSpace(folder))
        {
            ScheduleIsolatedFolderCleanup(folder, browserPid);
        }
    }

    private async Task InitializeWebViewAsync()
    {
        if (_isDisposed || _hostHwnd == IntPtr.Zero)
        {
            return;
        }

        if (!IsWebView2RuntimeAvailable())
        {
            RuntimeUnavailable?.Invoke(this, EventArgs.Empty);
            return;
        }

        try
        {
            ScheduleStaleFolderSweepOnce();

            var folder = Path.Combine(
                Path.GetTempPath(),
                "LanStashWebView2",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            _userDataFolder = folder;

            var options = new CoreWebView2EnvironmentOptions
            {
                AllowSingleSignOnUsingOSPrimaryAccount = false,
            };

            var env = await CoreWebView2Environment.CreateAsync(
                browserExecutableFolder: null,
                userDataFolder: folder,
                options: options);

            if (_isDisposed || _hostHwnd == IntPtr.Zero)
            {
                ScheduleIsolatedFolderCleanup(folder, 0);
                return;
            }

            _environment = env;
            var controller = await env.CreateCoreWebView2ControllerAsync(_hostHwnd);
            if (_isDisposed || _hostHwnd == IntPtr.Zero)
            {
                uint pid = 0;
                try
                {
                    pid = controller.CoreWebView2?.BrowserProcessId ?? 0;
                }
                catch
                {
                }

                try
                {
                    controller.Close();
                }
                catch
                {
                }

                ScheduleIsolatedFolderCleanup(folder, pid);
                return;
            }

            _controller = controller;
            controller.DefaultBackgroundColor = DefaultBackgroundColor;

            var webView = controller.CoreWebView2;
            _browserProcessId = webView.BrowserProcessId;

            var settings = webView.Settings;
            settings.AreDefaultContextMenusEnabled = false;
            settings.AreDevToolsEnabled = false;
            settings.AreBrowserAcceleratorKeysEnabled = false;
            settings.AreDefaultScriptDialogsEnabled = false;
            settings.IsStatusBarEnabled = false;
            settings.IsZoomControlEnabled = false;
            settings.IsPinchZoomEnabled = false;
            settings.IsGeneralAutofillEnabled = false;
            settings.IsPasswordAutosaveEnabled = false;
            settings.IsSwipeNavigationEnabled = false;
            settings.IsBuiltInErrorPageEnabled = false;

            SyncControllerBounds();
            CoreWebView2Ready?.Invoke(this, webView);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            RuntimeUnavailable?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            if (!_isDisposed)
            {
                InitializationFailed?.Invoke(this, ex.Message);
            }
        }
    }

    private void SyncControllerBounds()
    {
        if (_controller is null || _isDisposed)
        {
            return;
        }

        try
        {
            var scaling = (_attachedTopLevel ?? TopLevel.GetTopLevel(this))?.RenderScaling ?? 1.0;
            var width = Math.Max(1, (int)Math.Round(Bounds.Width * scaling));
            var height = Math.Max(1, (int)Math.Round(Bounds.Height * scaling));
            _controller.Bounds = new Rectangle(0, 0, width, height);
            _controller.IsVisible = _surfaceVisible && IsVisible && Bounds.Width > 0 && Bounds.Height > 0;
        }
        catch
        {
        }
    }

    private static void ScheduleStaleFolderSweepOnce()
    {
        if (Interlocked.Exchange(ref _staleFolderSweepStarted, 1) != 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var root = Path.Combine(Path.GetTempPath(), "LanStashWebView2");
                if (!Directory.Exists(root))
                {
                    return;
                }

                var threshold = DateTime.UtcNow.AddHours(-2);
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    try
                    {
                        if (Directory.GetLastWriteTimeUtc(dir) < threshold)
                        {
                            Directory.Delete(dir, recursive: true);
                        }
                    }
                    catch
                    {
                    }
                }
            }
            catch
            {
            }
        });
    }

    private static void ScheduleIsolatedFolderCleanup(string folderPath, uint browserPid)
    {
        _ = Task.Run(async () =>
        {
            if (browserPid > 0)
            {
                try
                {
                    using var proc = Process.GetProcessById((int)browserPid);
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    await proc.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                }
                catch
                {
                }
            }

            for (var attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    if (Directory.Exists(folderPath))
                    {
                        Directory.Delete(folderPath, recursive: true);
                    }

                    return;
                }
                catch
                {
                    await Task.Delay(300).ConfigureAwait(false);
                }
            }
        });
    }

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle,
        string lpClassName,
        string lpWindowName,
        int dwStyle,
        int x,
        int y,
        int nWidth,
        int nHeight,
        IntPtr hWndParent,
        IntPtr hMenu,
        IntPtr hInstance,
        IntPtr lpParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hWnd);
}
