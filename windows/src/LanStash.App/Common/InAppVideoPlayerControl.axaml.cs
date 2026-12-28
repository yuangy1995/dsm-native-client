using System.Drawing;
using System.Text;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LanStash.App.Localization;
using LanStash.Infrastructure.Transport;
using Microsoft.Web.WebView2.Core;

namespace LanStash.App.Common;

/// <summary>
/// 基于隔离 WebView2 + LocalMediaStreamServer 的应用内流式视频与实况照片播放器：
/// - 严格 CSP 锁死仅允许同源 127.0.0.1 一次性随机令牌媒体流，禁止一切外部联网与 Cookie；
/// - 支持 HTTP Range 秒开与任意进度拖拽、倍速、音量、循环、全屏与键盘快捷键，无需下载整文件与联动外部应用；
/// - 遇系统缺失编码器或缺失 WebView2 Runtime 时平滑呈现应用内恢复卡片。
/// </summary>
public sealed partial class InAppVideoPlayerControl : UserControl, IDisposable
{
    private WebView2HostControl? _webViewHost;
    private CoreWebView2? _coreWebView;
    private LocalMediaStreamServer? _streamServer;
    private Uri? _pendingPlayerUri;
    private int _playbackGeneration;
    private Action? _externalFallbackAction;
    private Action? _retryAction;
    private bool _isDisposed;

    public event EventHandler? EscapePressed;
    public event EventHandler? NavigatePrevRequested;
    public event EventHandler? NavigateNextRequested;
    public event EventHandler? ToggleInfoRequested;

    public InAppVideoPlayerControl()
    {
        InitializeComponent();
    }

    public void LoadRemoteStream(
        string title,
        string contentType,
        long? fileSizeBytes,
        LocalMediaStreamServer.RangeStreamOpener streamOpener,
        bool isLivePhoto = false,
        bool autoPlay = true,
        Action? externalFallback = null)
    {
        _retryAction = () => LoadRemoteStream(title, contentType, fileSizeBytes, streamOpener, isLivePhoto, autoPlay, externalFallback);
        _externalFallbackAction = externalFallback;
        StopPlayback();

        var server = LocalMediaStreamServer.StartForRemoteStream(streamOpener, contentType, fileSizeBytes);
        StartWithServer(server, title, isLivePhoto, autoPlay);
    }

    public void LoadLocalFile(
        string title,
        string localFilePath,
        string contentType,
        bool isLivePhoto = false,
        bool autoPlay = true,
        Action? externalFallback = null)
    {
        _retryAction = () => LoadLocalFile(title, localFilePath, contentType, isLivePhoto, autoPlay, externalFallback);
        _externalFallbackAction = externalFallback;
        StopPlayback();

        var server = LocalMediaStreamServer.StartForLocalFile(localFilePath, contentType);
        StartWithServer(server, title, isLivePhoto, autoPlay);
    }

    public void StopPlayback()
    {
        Interlocked.Increment(ref _playbackGeneration);
        _pendingPlayerUri = null;
        FallbackOverlay.IsVisible = false;
        LoadingOverlay.IsVisible = false;
        _webViewHost?.SetSurfaceVisible(false);

        if (_coreWebView is not null)
        {
            try
            {
                _coreWebView.Navigate("about:blank");
            }
            catch
            {
            }
        }

        if (_streamServer is not null)
        {
            _streamServer.Dispose();
            _streamServer = null;
        }
    }

    private void StartWithServer(LocalMediaStreamServer server, string title, bool isLivePhoto, bool autoPlay)
    {
        _streamServer = server;
        if (!WebView2HostControl.IsWebView2RuntimeAvailable())
        {
            ShowFallback(
                LocalizationService.Current.GetString("MediaPlayerRuntimeMissingTitle"),
                LocalizationService.Current.GetString("MediaPlayerRuntimeMissingMessage"));
            return;
        }

        var l10n = LocalizationService.Current;
        var html = BuildPlayerHtml(
            mediaPath: server.MediaUri.AbsolutePath,
            liveBadgeLabel: l10n.GetString("PhotosLiveBadgeLabel"),
            speedLabel: l10n.GetString("MediaPlayerSpeedTooltip"),
            loopLabel: l10n.GetString("MediaPlayerLoopTooltip"),
            isLivePhoto: isLivePhoto,
            autoPlay: autoPlay);
        var csp = "default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; media-src 'self'; img-src 'self' data:; connect-src 'none'; frame-src 'none'; object-src 'none'; base-uri 'none'; form-action 'none'";
        var playerUri = server.RegisterStaticAsset(Encoding.UTF8.GetBytes(html), "text/html; charset=utf-8", csp);

        LoadingHintText.Text = l10n.GetString("MediaPlayerVideoLoading");
        LoadingOverlay.IsVisible = true;
        FallbackOverlay.IsVisible = false;
        WebViewContainer.IsVisible = true;

        EnsureWebViewHost();
        _webViewHost?.SetSurfaceVisible(false);
        _pendingPlayerUri = playerUri;

        if (_coreWebView is not null)
        {
            _coreWebView.Navigate(playerUri.AbsoluteUri);
        }
    }

    private void EnsureWebViewHost()
    {
        if (_webViewHost is not null)
        {
            return;
        }

        var host = new WebView2HostControl
        {
            DefaultBackgroundColor = Color.FromArgb(255, 13, 16, 23),
        };
        host.CoreWebView2Ready += WebViewHost_Ready;
        host.RuntimeUnavailable += WebViewHost_RuntimeUnavailable;
        host.InitializationFailed += WebViewHost_InitializationFailed;

        _webViewHost = host;
        WebViewContainer.Child = host;
    }

    private void WebViewHost_Ready(object? sender, CoreWebView2 webView)
    {
        if (_isDisposed)
        {
            return;
        }

        _coreWebView = webView;
        webView.NavigationStarting += CoreWebView_NavigationStarting;
        webView.NewWindowRequested += CoreWebView_NewWindowRequested;
        webView.WebMessageReceived += CoreWebView_WebMessageReceived;

        if (_pendingPlayerUri is not null)
        {
            webView.Navigate(_pendingPlayerUri.AbsoluteUri);
        }
    }

    private void WebViewHost_RuntimeUnavailable(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ShowFallback(
                LocalizationService.Current.GetString("MediaPlayerRuntimeMissingTitle"),
                LocalizationService.Current.GetString("MediaPlayerRuntimeMissingMessage"));
        });
    }

    private void WebViewHost_InitializationFailed(object? sender, string error)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ShowFallback(
                LocalizationService.Current.GetString("MediaPlayerVideoFailedTitle"),
                LocalizationService.Current.GetString("MediaPlayerVideoUnsupportedNotice"));
        });
    }

    private void CoreWebView_NavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (string.Equals(e.Uri, "about:blank", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (_pendingPlayerUri is null || !string.Equals(e.Uri, _pendingPlayerUri.AbsoluteUri, StringComparison.Ordinal))
        {
            e.Cancel = true;
        }
    }

    private static void CoreWebView_NewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
    }

    private void CoreWebView_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        // 严格核对来源 URI 为当前活跃播放器页面，防止切视频后旧页面迟到的 error:2 覆盖新视频。
        var expectedUri = _pendingPlayerUri?.AbsoluteUri;
        if (string.IsNullOrEmpty(expectedUri) ||
            !string.Equals(e.Source, expectedUri, StringComparison.Ordinal))
        {
            return;
        }

        string raw;
        try
        {
            raw = e.TryGetWebMessageAsString();
        }
        catch
        {
            return;
        }

        var generation = _playbackGeneration;
        Dispatcher.UIThread.Post(() =>
        {
            if (_isDisposed || _playbackGeneration != generation)
            {
                return;
            }

            if (string.Equals(raw, "ready", StringComparison.Ordinal))
            {
                LoadingOverlay.IsVisible = false;
                _webViewHost?.SetSurfaceVisible(true);
            }
            else if (string.Equals(raw, "escape", StringComparison.Ordinal))
            {
                EscapePressed?.Invoke(this, EventArgs.Empty);
            }
            else if (string.Equals(raw, "prev", StringComparison.Ordinal))
            {
                NavigatePrevRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (string.Equals(raw, "next", StringComparison.Ordinal))
            {
                NavigateNextRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (string.Equals(raw, "info", StringComparison.Ordinal))
            {
                ToggleInfoRequested?.Invoke(this, EventArgs.Empty);
            }
            else if (raw.StartsWith("error:", StringComparison.Ordinal))
            {
                ShowFallback(
                    LocalizationService.Current.GetString("MediaPlayerVideoFailedTitle"),
                    LocalizationService.Current.GetString("MediaPlayerVideoUnsupportedNotice"));
            }
        });
    }

    private void ShowFallback(string title, string message)
    {
        _pendingPlayerUri = null;
        LoadingOverlay.IsVisible = false;
        _webViewHost?.SetSurfaceVisible(false);
        WebViewContainer.IsVisible = false;
        if (_streamServer is not null)
        {
            _streamServer.Dispose();
            _streamServer = null;
        }

        FallbackTitleText.Text = title;
        FallbackMessageText.Text = message;
        FallbackExternalButton.IsVisible = _externalFallbackAction is not null;
        FallbackOverlay.IsVisible = true;
    }

    private void FallbackRetryButton_Click(object? sender, RoutedEventArgs e) => _retryAction?.Invoke();

    private void FallbackExternalButton_Click(object? sender, RoutedEventArgs e) => _externalFallbackAction?.Invoke();

    private static string BuildPlayerHtml(
        string mediaPath,
        string liveBadgeLabel,
        string speedLabel,
        string loopLabel,
        bool isLivePhoto,
        bool autoPlay)
    {
        var encodedSrc = JsonSerializer.Serialize(mediaPath);
        var encodedLive = JsonSerializer.Serialize(liveBadgeLabel);
        var encodedSpeedTitle = JsonSerializer.Serialize(speedLabel);
        var encodedLoopTitle = JsonSerializer.Serialize(loopLabel);
        var liveFlag = isLivePhoto ? "true" : "false";
        var autoPlayAttr = autoPlay ? "autoplay" : string.Empty;
        var loopAttr = isLivePhoto ? "loop" : string.Empty;

        return $$"""
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width,initial-scale=1" />
<style>
  * { box-sizing: border-box; margin: 0; padding: 0; user-select: none; }
  html, body { width: 100%; height: 100%; overflow: hidden; background: #0d1017; font-family: "Segoe UI", system-ui, sans-serif; color: #f4f6fa; }
  .stage { position: relative; width: 100%; height: 100%; display: flex; align-items: center; justify-content: center; background: radial-gradient(circle at center, #151b26 0%, #0b0e14 100%); }
  video { width: 100%; height: 100%; object-fit: contain; outline: none; background: transparent; }
  .top-bar { position: absolute; top: 14px; left: 16px; right: 16px; display: flex; align-items: center; justify-content: space-between; pointer-events: none; z-index: 5; }
  .pill { pointer-events: auto; display: inline-flex; align-items: center; gap: 6px; padding: 5px 11px; border-radius: 999px; background: rgba(15, 20, 28, 0.72); border: 1px solid rgba(255, 255, 255, 0.14); backdrop-filter: blur(12px); font-size: 12px; font-weight: 600; color: #f8fafc; }
  .live-dot { width: 7px; height: 7px; border-radius: 50%; background: #f5a63b; box-shadow: 0 0 8px #f5a63b; }
  .controls-ext { pointer-events: auto; display: flex; gap: 6px; }
  .ctl-btn { appearance: none; border: 1px solid rgba(255, 255, 255, 0.16); background: rgba(15, 20, 28, 0.74); color: #f4f6fa; border-radius: 999px; padding: 5px 11px; font-size: 12px; font-weight: 600; cursor: pointer; backdrop-filter: blur(12px); transition: background 0.15s, border-color 0.15s; }
  .ctl-btn:hover { background: rgba(37, 99, 235, 0.75); border-color: rgba(96, 165, 250, 0.75); }
  .ctl-btn.active { background: rgba(37, 99, 235, 0.88); border-color: #60a5fa; }
</style>
</head>
<body>
<div class="stage">
  <div class="top-bar">
    <div id="liveBadge" class="pill" style="display:none"><span class="live-dot"></span><span id="liveText"></span></div>
    <div class="controls-ext">
      <button id="speedBtn" class="ctl-btn" type="button">1×</button>
      <button id="loopBtn" class="ctl-btn" type="button">↻</button>
    </div>
  </div>
  <video id="player" controls {{autoPlayAttr}} {{loopAttr}} playsinline preload="metadata" controlsList="nodownload"></video>
</div>
<script>
(() => {
  const video = document.getElementById('player');
  const speedBtn = document.getElementById('speedBtn');
  const loopBtn = document.getElementById('loopBtn');
  const liveBadge = document.getElementById('liveBadge');
  const liveText = document.getElementById('liveText');
  const isLive = {{liveFlag}};
  const rates = [0.5, 0.75, 1, 1.25, 1.5, 2];
  let rateIdx = 2;
  let notifiedReady = false;

  const notify = msg => {
    try { window.chrome?.webview?.postMessage(msg); } catch {}
  };

  if (isLive) {
    liveText.textContent = {{encodedLive}};
    liveBadge.style.display = 'inline-flex';
    video.loop = true;
    loopBtn.classList.add('active');
  }
  speedBtn.title = {{encodedSpeedTitle}};
  loopBtn.title = {{encodedLoopTitle}};

  speedBtn.addEventListener('click', () => {
    rateIdx = (rateIdx + 1) % rates.length;
    video.playbackRate = rates[rateIdx];
    speedBtn.textContent = rates[rateIdx] + '×';
  });

  loopBtn.addEventListener('click', () => {
    video.loop = !video.loop;
    loopBtn.classList.toggle('active', video.loop);
  });

  const markReady = () => {
    if (!notifiedReady) {
      notifiedReady = true;
      notify('ready');
    }
  };

  video.addEventListener('loadedmetadata', markReady);
  video.addEventListener('canplay', markReady);
  video.addEventListener('playing', markReady);
  video.addEventListener('error', () => {
    const code = video.error ? video.error.code : 0;
    notify('error:' + code);
  });

  window.addEventListener('keydown', e => {
    if (e.key === 'Escape') {
      if (document.fullscreenElement) {
        document.exitFullscreen?.();
      } else {
        notify('escape');
      }
      return;
    }
    if (e.code === 'Space' && document.activeElement !== video) {
      e.preventDefault();
      if (video.paused) video.play().catch(() => {}); else video.pause();
    } else if ((e.key === 'ArrowLeft' || e.key === 'PageUp') && (isLive || e.shiftKey || e.key === 'PageUp' || document.activeElement !== video)) {
      e.preventDefault();
      notify('prev');
    } else if ((e.key === 'ArrowRight' || e.key === 'PageDown') && (isLive || e.shiftKey || e.key === 'PageDown' || document.activeElement !== video)) {
      e.preventDefault();
      notify('next');
    } else if ((e.key === 'i' || e.key === 'I') && !e.ctrlKey && !e.altKey && !e.metaKey) {
      notify('info');
    } else if (e.key === 'm' || e.key === 'M') {
      video.muted = !video.muted;
    } else if (e.key === 'f' || e.key === 'F') {
      if (document.fullscreenElement) document.exitFullscreen?.();
      else video.requestFullscreen?.();
    }
  });

  video.src = {{encodedSrc}};
  if ({{(autoPlay ? "true" : "false")}}) {
    video.play().catch(() => { markReady(); });
  }
})();
</script>
</body>
</html>
""";
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        StopPlayback();

        if (_coreWebView is not null)
        {
            _coreWebView.NavigationStarting -= CoreWebView_NavigationStarting;
            _coreWebView.NewWindowRequested -= CoreWebView_NewWindowRequested;
            _coreWebView.WebMessageReceived -= CoreWebView_WebMessageReceived;
            _coreWebView = null;
        }

        if (_webViewHost is not null)
        {
            _webViewHost.CoreWebView2Ready -= WebViewHost_Ready;
            _webViewHost.RuntimeUnavailable -= WebViewHost_RuntimeUnavailable;
            _webViewHost.InitializationFailed -= WebViewHost_InitializationFailed;
            _webViewHost.DisposeWebView();
            WebViewContainer.Child = null;
            _webViewHost = null;
        }
    }
}
