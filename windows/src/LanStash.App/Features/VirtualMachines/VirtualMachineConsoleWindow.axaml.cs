using System.Diagnostics;
using System.Drawing;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.VirtualMachines;
using LanStash.Infrastructure.Features.VirtualMachines;
using Microsoft.Web.WebView2.Core;

namespace LanStash.App.Features.VirtualMachines;

/// <summary>
/// 虚拟机远程桌面隔离交互控制台窗口（对齐 macOS VirtualMachineConsoleView + Android VmmConsoleView）：
/// - 使用独立临时目录的 WebView2 承载官方 noVNC 前端，不向网页安装任何 Cookie 或凭据；
/// - 全部静态资源（HTML/JS/CSS/字体/图标/语言包）与二进制 WSS RFB 帧均经由原生 VmmConsoleTransport 走受信任会话与固定证书指纹校验；
/// - 支持实时桌面渲染与键鼠控制、发送 Ctrl+Alt+Del（RFB Type 4）、手动重连、全屏切换及窗口关闭/切账号自动清理。
/// </summary>
public sealed partial class VirtualMachineConsoleWindow : Window
{
    private enum ConsoleState
    {
        Connecting,
        Connected,
        Disconnected,
        Failed,
        AccessDenied,
        TrustRequired,
        RuntimeMissing,
    }

    private const int MaxPendingOutboundBytes = 4 * 1024 * 1024;

    private readonly ConnectedWorkspaceContext? _workspace;
    private readonly string _guestId;
    private readonly string _guestName;
    private readonly object _outboundSync = new();

    private VmmConsoleSession? _consoleSession;
    private VmmConsoleTransport? _transport;
    private WebView2HostControl? _webViewHost;
    private CoreWebView2? _coreWebView;
    private CancellationTokenSource? _sessionCts;
    private Channel<byte[]>? _outboundQueue;
    private int _pendingOutboundBytes;
    private int _sessionGeneration;
    private ConsoleState _state = ConsoleState.Connecting;
    private WindowState _stateBeforeFullscreen = WindowState.Normal;
    private bool _isClosing;
    private bool _socketOpenRequested;

    public Guid ProfileId => _workspace?.SavedProfile.Id ?? Guid.Empty;
    public string GuestId => _guestId;

    /// <summary>无参构造函数（供 Avalonia XAML 设计器加载）。</summary>
    public VirtualMachineConsoleWindow()
    {
        _workspace = null;
        _guestId = string.Empty;
        _guestName = string.Empty;
        InitializeComponent();
    }

    public VirtualMachineConsoleWindow(
        ConnectedWorkspaceContext workspace,
        VmmConsoleSession initialSession)
    {
        _workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
        _consoleSession = initialSession ?? throw new ArgumentNullException(nameof(initialSession));
        _guestId = initialSession.GuestId;
        _guestName = initialSession.GuestName;

        InitializeComponent();
        UpdateHeaderMetadata(initialSession);
        TransitionToState(ConsoleState.Connecting);

        Opened += (_, _) => _ = StartConsoleSessionAsync(initialSession);
        Closed += (_, _) => CleanupSessionAndHost();
    }

    private void UpdateHeaderMetadata(VmmConsoleSession session)
    {
        var l10n = LocalizationService.Current;
        Title = l10n.Format("VmmConsoleModalTitle", session.GuestName);
        ConsoleTitleText.Text = session.GuestName;
        var kbLabel = string.Equals(session.KeyboardLayout, "Default", StringComparison.OrdinalIgnoreCase)
            ? l10n.GetString("VmmKeyboardDefault")
            : session.KeyboardLayout;
        ConsoleMetaText.Text = $"{session.NavigationUri.GetLeftPart(UriPartial.Authority)} · {kbLabel}";
    }

    private async Task StartConsoleSessionAsync(VmmConsoleSession session)
    {
        if (_isClosing || _workspace is null)
        {
            return;
        }

        TeardownActiveTransport();
        var generation = Interlocked.Increment(ref _sessionGeneration);
        _consoleSession = session;
        _socketOpenRequested = false;
        UpdateHeaderMetadata(session);
        TransitionToState(ConsoleState.Connecting);

        if (!WebView2HostControl.IsWebView2RuntimeAvailable())
        {
            TransitionToState(ConsoleState.RuntimeMissing);
            return;
        }

        _sessionCts = new CancellationTokenSource();
        _transport = new VmmConsoleTransport(
            _workspace.ActiveConnectionProfile,
            _workspace.Session,
            session,
            AppRuntimeServices.Current.CreateApiClient,
            AppRuntimeServices.Current.CertificatePinStore,
            isRelayConnection: _workspace.Route == ConnectionRoute.QuickConnect);

        // 连接 30 秒超时保护：超时未完成 WSS 握手则停止加载并提示重试。
        var cts = _sessionCts;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(30), cts.Token).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_isClosing && _sessionGeneration == generation && _state == ConsoleState.Connecting)
                    {
                        FailSession(null);
                    }
                });
            }
            catch (OperationCanceledException)
            {
            }
        });

        RecreateWebViewHost();
        await Task.CompletedTask;
    }

    private void RecreateWebViewHost()
    {
        DisposeWebViewHostOnly();

        var host = new WebView2HostControl
        {
            DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 14, 17, 23),
        };
        // 连接中保持底层宿主已挂载以驱动加载，同时隐藏 Win32 表面避免遮挡 OverlayPanel 加载提示。
        host.SetSurfaceVisible(_state == ConsoleState.Connected);
        host.CoreWebView2Ready += WebViewHost_CoreWebView2Ready;
        host.RuntimeUnavailable += (_, _) => Dispatcher.UIThread.Post(() => TransitionToState(ConsoleState.RuntimeMissing));
        host.InitializationFailed += (_, _) => Dispatcher.UIThread.Post(() => FailSession(null));

        _webViewHost = host;
        WebViewHostContainer.Child = host;
        WebViewHostContainer.IsVisible = true;
    }

    private async void WebViewHost_CoreWebView2Ready(object? sender, CoreWebView2 webView)
    {
        if (_isClosing || _consoleSession is null)
        {
            return;
        }

        _coreWebView = webView;
        webView.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        webView.WebResourceRequested += CoreWebView_WebResourceRequested;
        webView.NavigationStarting += CoreWebView_NavigationStarting;
        webView.NewWindowRequested += CoreWebView_NewWindowRequested;
        webView.WebMessageReceived += CoreWebView_WebMessageReceived;
        webView.ProcessFailed += CoreWebView_ProcessFailed;

        try
        {
            var bridgeScript = VmmConsoleBridgeScript.BuildWebView2InitScript(_consoleSession);
            await webView.AddScriptToExecuteOnDocumentCreatedAsync(bridgeScript);
            if (_isClosing || !ReferenceEquals(_coreWebView, webView))
            {
                return;
            }

            webView.Navigate(_consoleSession.NavigationUri.AbsoluteUri);
        }
        catch (Exception ex)
        {
            FailSession(ex);
        }
    }

    private void CoreWebView_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (_isClosing || _consoleSession is null)
        {
            e.Cancel = true;
            return;
        }

        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var candidate) ||
            !VmmConsoleSecurityRules.AllowsNavigation(_consoleSession.NavigationUri, candidate))
        {
            e.Cancel = true;
        }
    }

    private static void CoreWebView_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
    }

    private void CoreWebView_ProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        Dispatcher.UIThread.Post(() => FailSession(null));
    }

    private void CoreWebView_WebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (_isClosing || _coreWebView is null || _transport is null || _consoleSession is null || _sessionCts is null)
        {
            e.Response = _coreWebView?.Environment.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "Cache-Control: no-store");
            return;
        }

        if (!string.Equals(e.Request.Method, "GET", StringComparison.OrdinalIgnoreCase) ||
            !Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var candidateUri))
        {
            e.Response = _coreWebView.Environment.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "Cache-Control: no-store");
            return;
        }

        var origin = new Uri(_consoleSession.NavigationUri.GetLeftPart(UriPartial.Authority));
        var isMainDoc = VmmConsoleSecurityRules.AllowsNavigation(_consoleSession.NavigationUri, candidateUri);
        var isAllowedAsset = isMainDoc || VmmConsoleSecurityRules.ResolveAllowedAssetMimeType(origin, candidateUri) is not null;
        if (!isAllowedAsset)
        {
            // 非白名单请求直接返回合成 403 空响应，彻底阻断网络穿透。
            e.Response = _coreWebView.Environment.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "Cache-Control: no-store");
            return;
        }

        var deferral = e.GetDeferral();
        var transport = _transport;
        var ct = _sessionCts.Token;
        var webView = _coreWebView;
        var generation = _sessionGeneration;

        _ = Task.Run(async () =>
        {
            try
            {
                var payload = await transport.FetchResourceAsync(candidateUri, ct).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        if (!_isClosing && _sessionGeneration == generation && ReferenceEquals(_coreWebView, webView))
                        {
                            var headers =
                                $"Content-Type: {payload.ContentType}\r\n" +
                                $"Content-Security-Policy: {payload.ContentSecurityPolicy}\r\n" +
                                "Cache-Control: no-store\r\n" +
                                "Referrer-Policy: no-referrer\r\n" +
                                "X-Content-Type-Options: nosniff";
                            var stream = new MemoryStream(payload.Data, writable: false);
                            e.Response = webView.Environment.CreateWebResourceResponse(stream, 200, "OK", headers);
                        }
                        else
                        {
                            // 关闭或重连切换时仍显式返回合成 403，禁止回落至 WebView2 原生直连网络栈。
                            try
                            {
                                e.Response = webView.Environment.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "Cache-Control: no-store");
                            }
                            catch
                            {
                            }
                        }
                    }
                    finally
                    {
                        deferral.Complete();
                    }
                });
            }
            catch (Exception ex)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    try
                    {
                        try
                        {
                            var statusCode = !_isClosing && _sessionGeneration == generation && ReferenceEquals(_coreWebView, webView) ? 404 : 403;
                            var reason = statusCode == 404 ? "Not Found" : "Forbidden";
                            e.Response = webView.Environment.CreateWebResourceResponse(Stream.Null, statusCode, reason, "Cache-Control: no-store");
                        }
                        catch
                        {
                        }

                        if (!_isClosing && _sessionGeneration == generation && (isMainDoc || IsFatalError(ex)))
                        {
                            FailSession(ex);
                        }
                    }
                    finally
                    {
                        deferral.Complete();
                    }
                });
            }
        });
    }

    private void CoreWebView_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (_isClosing || _transport is null || _consoleSession is null || _sessionCts is null)
        {
            return;
        }

        // 严格校验消息来源为当前受信任的控制台页面地址，忽略其它来源消息。
        if (!Uri.TryCreate(e.Source, UriKind.Absolute, out var sourceUri) ||
            !VmmConsoleSecurityRules.AllowsNavigation(_consoleSession.NavigationUri, sourceUri))
        {
            return;
        }

        string rawJson;
        try
        {
            rawJson = e.TryGetWebMessageAsString();
        }
        catch
        {
            return;
        }

        var generation = _sessionGeneration;
        var transport = _transport;
        var session = _consoleSession;
        var ct = _sessionCts.Token;

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("kind", out var kindProp))
            {
                return;
            }

            var kind = kindProp.GetString();
            switch (kind)
            {
                case "locale":
                {
                    var reqId = root.TryGetProperty("reqId", out var idEl) && idEl.TryGetInt32(out var idVal) ? idVal : 0;
                    var urlStr = root.TryGetProperty("url", out var uEl) ? uEl.GetString() : null;
                    _ = HandleLocaleRequestAsync(generation, transport, session, reqId, urlStr, ct);
                    break;
                }
                case "open":
                {
                    var urlStr = root.TryGetProperty("url", out var uEl) ? uEl.GetString() : null;
                    _ = HandleSocketOpenAsync(generation, transport, session, urlStr, ct);
                    break;
                }
                case "send":
                {
                    var b64 = root.TryGetProperty("data", out var dEl) ? dEl.GetString() : null;
                    HandleSocketSend(generation, b64);
                    break;
                }
                case "close":
                {
                    if (_state == ConsoleState.Connected)
                    {
                        TransitionToState(ConsoleState.Disconnected);
                    }

                    TeardownActiveTransport();
                    break;
                }
            }
        }
        catch
        {
        }
    }

    private async Task HandleLocaleRequestAsync(
        int generation,
        VmmConsoleTransport transport,
        VmmConsoleSession session,
        int reqId,
        string? urlStr,
        CancellationToken ct)
    {
        if (_isClosing || _sessionGeneration != generation)
        {
            return;
        }

        var origin = new Uri(session.NavigationUri.GetLeftPart(UriPartial.Authority));
        if (!Uri.TryCreate(urlStr, UriKind.Absolute, out var uri) ||
            VmmConsoleSecurityRules.ResolveAllowedAssetMimeType(origin, uri) != "application/json")
        {
            PostBridgeMessage(generation, new { kind = "localeResult", reqId, ok = false, text = string.Empty });
            return;
        }

        try
        {
            var payload = await transport.FetchResourceAsync(uri, ct).ConfigureAwait(false);
            var text = Encoding.UTF8.GetString(payload.Data);
            PostBridgeMessage(generation, new { kind = "localeResult", reqId, ok = true, text });
        }
        catch (Exception ex)
        {
            PostBridgeMessage(generation, new { kind = "localeResult", reqId, ok = false, text = string.Empty });
            if (IsFatalError(ex))
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_isClosing && _sessionGeneration == generation && ReferenceEquals(_transport, transport))
                    {
                        FailSession(ex);
                    }
                });
            }
        }
    }

    private async Task HandleSocketOpenAsync(
        int generation,
        VmmConsoleTransport transport,
        VmmConsoleSession session,
        string? urlStr,
        CancellationToken ct)
    {
        if (_isClosing || _socketOpenRequested || _sessionGeneration != generation)
        {
            return;
        }

        if (!Uri.TryCreate(urlStr, UriKind.Absolute, out var candidate) ||
            !IsMatchingSocketUri(session.SocketUri, candidate))
        {
            PostBridgeMessage(generation, new { kind = "socketError" });
            return;
        }

        _socketOpenRequested = true;

        try
        {
            await transport.ConnectSocketAsync(ct).ConfigureAwait(false);
            if (_isClosing || ct.IsCancellationRequested || _sessionGeneration != generation)
            {
                return;
            }

            var queue = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(2048)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.Wait,
            });
            lock (_outboundSync)
            {
                if (_isClosing || _sessionGeneration != generation || !ReferenceEquals(_transport, transport))
                {
                    queue.Writer.TryComplete();
                    return;
                }

                _outboundQueue = queue;
                _pendingOutboundBytes = 0;
            }

            PostBridgeMessage(generation, new { kind = "socketOpen" });
            Dispatcher.UIThread.Post(() =>
            {
                if (!_isClosing && _sessionGeneration == generation && ReferenceEquals(_transport, transport))
                {
                    TransitionToState(ConsoleState.Connected);
                    _webViewHost?.FocusWebView();
                }
            });

            _ = Task.Run(() => RunSendLoopAsync(generation, transport, queue.Reader, ct));
            _ = Task.Run(() => RunReceiveLoopAsync(generation, transport, ct));
        }
        catch (Exception ex)
        {
            PostBridgeMessage(generation, new { kind = "socketError" });
            Dispatcher.UIThread.Post(() =>
            {
                if (!_isClosing && _sessionGeneration == generation && ReferenceEquals(_transport, transport))
                {
                    FailSession(ex);
                }
            });
        }
    }

    private void HandleSocketSend(int generation, string? base64)
    {
        if (_isClosing || _sessionGeneration != generation || string.IsNullOrEmpty(base64) || base64.Length > 1_398_104)
        {
            return;
        }

        try
        {
            var bytes = Convert.FromBase64String(base64);
            if (bytes.Length == 0 || bytes.Length > VmmConsoleBridgeScript.MaxOutboundFrameBytes)
            {
                return;
            }

            bool enqueued;
            lock (_outboundSync)
            {
                if (_outboundQueue is null || _pendingOutboundBytes + bytes.Length > MaxPendingOutboundBytes)
                {
                    enqueued = false;
                }
                else
                {
                    enqueued = _outboundQueue.Writer.TryWrite(bytes);
                    if (enqueued)
                    {
                        _pendingOutboundBytes += bytes.Length;
                    }
                }
            }

            if (!enqueued)
            {
                PostBridgeMessage(generation, new { kind = "sendAck", bytes = bytes.Length, ok = false });
            }
        }
        catch
        {
        }
    }

    private async Task RunSendLoopAsync(int generation, VmmConsoleTransport transport, ChannelReader<byte[]> reader, CancellationToken ct)
    {
        try
        {
            await foreach (var frame in reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                try
                {
                    await transport.SendBinaryAsync(frame, ct).ConfigureAwait(false);
                }
                finally
                {
                    lock (_outboundSync)
                    {
                        _pendingOutboundBytes = Math.Max(0, _pendingOutboundBytes - frame.Length);
                    }
                }

                PostBridgeMessage(generation, new { kind = "sendAck", bytes = frame.Length, ok = true });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            PostBridgeMessage(generation, new { kind = "socketError" });
            Dispatcher.UIThread.Post(() =>
            {
                if (!_isClosing && _sessionGeneration == generation && ReferenceEquals(_transport, transport))
                {
                    FailSession(ex);
                }
            });
        }
    }

    private async Task RunReceiveLoopAsync(int generation, VmmConsoleTransport transport, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && !transport.IsClosed)
            {
                var payload = await transport.ReceiveBinaryMessageAsync(ct).ConfigureAwait(false);
                if (payload is null)
                {
                    PostBridgeMessage(generation, new { kind = "socketClose", wasClean = true });
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (!_isClosing && _sessionGeneration == generation && ReferenceEquals(_transport, transport))
                        {
                            TransitionToState(ConsoleState.Disconnected);
                        }
                    });
                    return;
                }

                // 按 256 KiB 分片有序交付画面帧，并用 InvokeAsync 施加自然背压防止高频画面更新堆积内存。
                var offset = 0;
                while (offset < payload.Length)
                {
                    ct.ThrowIfCancellationRequested();
                    var len = Math.Min(VmmConsoleBridgeScript.ReceiveChunkBytes, payload.Length - offset);
                    var isLast = offset + len >= payload.Length;
                    var b64 = Convert.ToBase64String(payload, offset, len);
                    await PostBridgeMessageAsync(generation, new { kind = "socketChunk", data = b64, isLast }).ConfigureAwait(false);
                    offset += len;
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            PostBridgeMessage(generation, new { kind = "socketError" });
            Dispatcher.UIThread.Post(() =>
            {
                if (!_isClosing && _sessionGeneration == generation && ReferenceEquals(_transport, transport))
                {
                    FailSession(ex);
                }
            });
        }
    }

    private void PostBridgeMessage(int generation, object payload)
    {
        if (_isClosing || _sessionGeneration != generation)
        {
            return;
        }

        var json = JsonSerializer.Serialize(payload);
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isClosing && _sessionGeneration == generation && _coreWebView is not null)
            {
                try
                {
                    _coreWebView.PostWebMessageAsString(json);
                }
                catch
                {
                }
            }
        });
    }

    private Task PostBridgeMessageAsync(int generation, object payload)
    {
        if (_isClosing || _sessionGeneration != generation)
        {
            return Task.CompletedTask;
        }

        var json = JsonSerializer.Serialize(payload);
        return Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (!_isClosing && _sessionGeneration == generation && _coreWebView is not null)
            {
                try
                {
                    _coreWebView.PostWebMessageAsString(json);
                }
                catch
                {
                }
            }
        }).GetTask();
    }

    private void TransitionToState(ConsoleState next)
    {
        _state = next;
        var l10n = LocalizationService.Current;

        SendCtrlAltDelButton.IsEnabled = next == ConsoleState.Connected;
        var isConnected = next == ConsoleState.Connected;
        OverlayPanel.IsVisible = !isConnected;
        WebViewHostContainer.IsVisible = next is ConsoleState.Connecting or ConsoleState.Connected;
        _webViewHost?.SetSurfaceVisible(isConnected);
        OverlayLoadingBar.IsVisible = next == ConsoleState.Connecting;
        OverlayActionsPanel.IsVisible = next is not (ConsoleState.Connecting or ConsoleState.Connected);
        OverlayOpenBrowserButton.IsVisible = next == ConsoleState.RuntimeMissing;

        switch (next)
        {
            case ConsoleState.Connecting:
                SetStatusPill(l10n.GetString("VmmConsoleStateConnecting"), "LanStashAccentBrush", "LanStashAccentSoftBrush");
                OverlayIcon.Data = MacIcons.Parse(MacIcons.Monitor);
                OverlayTitleText.Text = l10n.GetString("VmmConsoleStateConnecting");
                OverlayMessageText.Text = l10n.GetString("VmmConsoleConnectingHint");
                break;
            case ConsoleState.Connected:
                SetStatusPill(l10n.GetString("VmmConsoleStateConnected"), "LanStashSuccessBrush", "LanStashSuccessSoftBrush");
                break;
            case ConsoleState.Disconnected:
                SetStatusPill(l10n.GetString("VmmConsoleStateDisconnected"), "LanStashMutedTextBrush", "LanStashCardBrush");
                OverlayIcon.Data = MacIcons.Parse(MacIcons.Monitor);
                OverlayTitleText.Text = l10n.GetString("VmmConsoleStateDisconnected");
                OverlayMessageText.Text = l10n.GetString("VmmConsoleDisconnectedHint");
                break;
            case ConsoleState.AccessDenied:
                SetStatusPill(l10n.GetString("VmmConsoleStateAccessDenied"), "LanStashDangerBrush", "LanStashDangerSoftBrush");
                OverlayIcon.Data = MacIcons.Parse(MacIcons.Shield);
                OverlayTitleText.Text = l10n.GetString("VmmConsoleStateAccessDenied");
                OverlayMessageText.Text = l10n.GetString("VmmConsoleAccessDeniedHint");
                break;
            case ConsoleState.TrustRequired:
                SetStatusPill(l10n.GetString("VmmConsoleStateTrustRequired"), "LanStashWarningBrush", "LanStashWarningSoftBrush");
                OverlayIcon.Data = MacIcons.Parse(MacIcons.Shield);
                OverlayTitleText.Text = l10n.GetString("VmmConsoleStateTrustRequired");
                OverlayMessageText.Text = l10n.GetString("VmmConsoleTrustRequiredHint");
                break;
            case ConsoleState.RuntimeMissing:
                SetStatusPill(l10n.GetString("VmmConsoleStateRuntimeMissing"), "LanStashWarningBrush", "LanStashWarningSoftBrush");
                OverlayIcon.Data = MacIcons.Parse(MacIcons.Warning);
                OverlayTitleText.Text = l10n.GetString("VmmConsoleStateRuntimeMissing");
                OverlayMessageText.Text = l10n.GetString("VmmConsoleRuntimeMissingHint");
                break;
            default:
                SetStatusPill(l10n.GetString("VmmConsoleStateFailed"), "LanStashDangerBrush", "LanStashDangerSoftBrush");
                OverlayIcon.Data = MacIcons.Parse(MacIcons.Error);
                OverlayTitleText.Text = l10n.GetString("VmmConsoleStateFailed");
                OverlayMessageText.Text = l10n.GetString("VmmConsoleFailedHint");
                break;
        }
    }

    private void SetStatusPill(string text, string dotBrushKey, string bgBrushKey)
    {
        StatusPillText.Text = text;
        if (Avalonia.Application.Current is { } app)
        {
            if (app.TryFindResource(dotBrushKey, app.ActualThemeVariant, out var dotRes) && dotRes is IBrush dotBrush)
            {
                StatusDot.Fill = dotBrush;
            }

            if (app.TryFindResource(bgBrushKey, app.ActualThemeVariant, out var bgRes) && bgRes is IBrush bgBrush)
            {
                StatusPillBorder.Background = bgBrush;
            }
        }
    }

    private void FailSession(Exception? ex)
    {
        if (_isClosing)
        {
            return;
        }

        ConsoleState next;
        if (IsCertificateTrustError(ex))
        {
            next = ConsoleState.TrustRequired;
        }
        else if (ex is AppErrorException appEx)
        {
            next = appEx.Category switch
            {
                AppErrorCategory.AuthenticationRequired or AppErrorCategory.PermissionDenied => ConsoleState.AccessDenied,
                AppErrorCategory.TlsUntrusted or AppErrorCategory.TlsCertificateChanged => ConsoleState.TrustRequired,
                _ => _state == ConsoleState.Connected ? ConsoleState.Disconnected : ConsoleState.Failed,
            };
        }
        else
        {
            next = _state == ConsoleState.Connected ? ConsoleState.Disconnected : ConsoleState.Failed;
        }

        TeardownActiveTransport();
        TransitionToState(next);
    }

    private static bool IsCertificateTrustError(Exception? ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            if (current is CertificateTrustRequiredException or AuthenticationException)
            {
                return true;
            }

            if (current is AppErrorException
                {
                    Category: AppErrorCategory.TlsUntrusted or AppErrorCategory.TlsCertificateChanged
                })
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsFatalError(Exception ex) =>
        IsCertificateTrustError(ex) ||
        ex is AppErrorException
        {
            Category: AppErrorCategory.AuthenticationRequired
                or AppErrorCategory.PermissionDenied
        };

    private static bool IsMatchingSocketUri(Uri expected, Uri candidate)
    {
        if (candidate.Scheme is not ("ws" or "wss"))
        {
            return false;
        }

        var expectedPort = expected.IsDefaultPort ? (expected.Scheme == "wss" ? 443 : 80) : expected.Port;
        var candidatePort = candidate.IsDefaultPort ? (candidate.Scheme == "wss" ? 443 : 80) : candidate.Port;
        return string.Equals(expected.IdnHost, candidate.IdnHost, StringComparison.OrdinalIgnoreCase) &&
               expectedPort == candidatePort &&
               string.Equals(expected.AbsolutePath, candidate.AbsolutePath, StringComparison.Ordinal) &&
               string.Equals(expected.Query, candidate.Query, StringComparison.Ordinal) &&
               string.IsNullOrEmpty(candidate.Fragment);
    }

    private async void SendCtrlAltDelButton_Click(object? sender, RoutedEventArgs e)
    {
        var transport = _transport;
        var cts = _sessionCts;
        var generation = _sessionGeneration;
        if (transport is null || _state != ConsoleState.Connected || cts is null)
        {
            return;
        }

        try
        {
            await transport.SendCtrlAltDeleteAsync(cts.Token);
            if (_isClosing || _sessionGeneration != generation)
            {
                return;
            }

            AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetString("VmmConsoleCadSentToast"), ToastKind.Info);
            _webViewHost?.FocusWebView();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (!_isClosing && _sessionGeneration == generation && ReferenceEquals(_transport, transport))
            {
                FailSession(ex);
            }
        }
    }

    private async void ReconnectButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isClosing || _workspace is null || string.IsNullOrEmpty(_guestId))
        {
            return;
        }

        ReconnectButton.IsEnabled = false;
        OverlayReconnectButton.IsEnabled = false;
        try
        {
            TransitionToState(ConsoleState.Connecting);
            var freshSession = await AppRuntimeServices.Current.VirtualMachineRepository.GetConsoleSessionAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _guestId);
            await StartConsoleSessionAsync(freshSession);
        }
        catch (Exception ex)
        {
            FailSession(ex);
        }
        finally
        {
            ReconnectButton.IsEnabled = true;
            OverlayReconnectButton.IsEnabled = true;
        }
    }

    private void FullscreenButton_Click(object? sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.FullScreen)
        {
            WindowState = _stateBeforeFullscreen == WindowState.FullScreen ? WindowState.Normal : _stateBeforeFullscreen;
            FullscreenIcon.Data = MacIcons.Parse(MacIcons.Fullscreen);
        }
        else
        {
            _stateBeforeFullscreen = WindowState;
            WindowState = WindowState.FullScreen;
            FullscreenIcon.Data = MacIcons.Parse(MacIcons.FullscreenExit);
        }
    }

    private void OpenInBrowserFallbackButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_consoleSession is null)
        {
            return;
        }

        var cleanOrigin = new Uri(_consoleSession.NavigationUri.GetLeftPart(UriPartial.Authority));
        if (!VmmConsoleSecurityRules.IsSecureOrigin(cleanOrigin) ||
            !VmmConsoleSecurityRules.AllowsNavigation(_consoleSession.NavigationUri, _consoleSession.NavigationUri))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _consoleSession.NavigationUri.AbsoluteUri,
                UseShellExecute = true,
            });
        }
        catch
        {
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("VmmConsoleOpenBrowserFailedToast"),
                ToastKind.Warning);
        }
    }

    private void TeardownActiveTransport()
    {
        lock (_outboundSync)
        {
            _outboundQueue?.Writer.TryComplete();
            _outboundQueue = null;
            _pendingOutboundBytes = 0;
        }

        var cts = Interlocked.Exchange(ref _sessionCts, null);
        if (cts is not null)
        {
            try
            {
                cts.Cancel();
            }
            catch
            {
            }
        }

        var transport = Interlocked.Exchange(ref _transport, null);
        if (transport is not null)
        {
            transport.Dispose();
        }
    }

    private void DisposeWebViewHostOnly()
    {
        if (_coreWebView is not null)
        {
            _coreWebView.WebResourceRequested -= CoreWebView_WebResourceRequested;
            _coreWebView.NavigationStarting -= CoreWebView_NavigationStarting;
            _coreWebView.NewWindowRequested -= CoreWebView_NewWindowRequested;
            _coreWebView.WebMessageReceived -= CoreWebView_WebMessageReceived;
            _coreWebView.ProcessFailed -= CoreWebView_ProcessFailed;
            _coreWebView = null;
        }

        if (_webViewHost is not null)
        {
            _webViewHost.DisposeWebView();
            WebViewHostContainer.Child = null;
            _webViewHost = null;
        }
    }

    private void CleanupSessionAndHost()
    {
        if (_isClosing)
        {
            return;
        }

        _isClosing = true;
        TeardownActiveTransport();
        DisposeWebViewHostOnly();
    }
}
