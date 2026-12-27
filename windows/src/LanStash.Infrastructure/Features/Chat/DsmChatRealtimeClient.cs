using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using LanStash.Domain.Auth;
using LanStash.Domain.Features.Chat;

namespace LanStash.Infrastructure.Features.Chat;

/// <summary>
/// Synology Chat Engine.IO 4/3 WebSocket 实时事件客户端：
/// - 认证凭据仅通过握手 Header 发送，绝不进入 URL；
/// - 挂载与 HTTPS 一致的 SHA-256 证书指纹校验，兼容自签名 NAS 与本地 HTTPS Mock 服务；
/// - 严格限制单帧上限 1 MiB（1,048,576 字节），超限立即断开；
/// - 内置 250ms 事件合并、最高 30 秒指数退避重连，以及断线期间每 5 秒 HTTP 轮询降级触发；
/// - 仅发出内容变更通知以触发 HTTP 回读，绝不直接覆写消息状态。
/// </summary>
public sealed class DsmChatRealtimeClient
{
    public const int MaxFrameBytes = 1_048_576;
    public const int MaxCoalescedQueueDepth = 8;
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultCoalesceWindow = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan DefaultPollingFallbackInterval = TimeSpan.FromSeconds(5);

    private readonly ICertificatePinStore? _certificatePinStore;
    private readonly Func<NasProfile, X509Certificate?, X509Chain?, SslPolicyErrors, bool>? _customCertificateValidator;
    private readonly TimeSpan _coalesceWindow;
    private readonly TimeSpan _pollingFallbackInterval;
    private readonly object _coalesceLock = new();
    private readonly object _stateLock = new();
    private int _pendingChangeEvents;
    private bool _coalesceScheduled;
    private ChatRealtimeConnectionState _connectionState = ChatRealtimeConnectionState.Disconnected;

    /// <summary>创建默认实时客户端（无自定义钉扎存储，仅接受系统受信任或配置内显式钉扎证书）。</summary>
    public DsmChatRealtimeClient()
        : this(certificatePinStore: null, customCertificateValidator: null, coalesceWindow: null, pollingFallbackInterval: null)
    {
    }

    /// <summary>创建支持证书指纹钉扎与自定义回调的实时客户端。</summary>
    public DsmChatRealtimeClient(
        ICertificatePinStore? certificatePinStore,
        Func<NasProfile, X509Certificate?, X509Chain?, SslPolicyErrors, bool>? customCertificateValidator = null,
        TimeSpan? coalesceWindow = null,
        TimeSpan? pollingFallbackInterval = null)
    {
        _certificatePinStore = certificatePinStore;
        _customCertificateValidator = customCertificateValidator;
        _coalesceWindow = coalesceWindow ?? DefaultCoalesceWindow;
        _pollingFallbackInterval = pollingFallbackInterval ?? DefaultPollingFallbackInterval;
    }

    /// <summary>实时内容或连接事件通知。</summary>
    public event EventHandler<ChatRealtimeEventKind>? EventReceived;

    /// <summary>实时通道连接状态变化通知。</summary>
    public event EventHandler<ChatRealtimeConnectionState>? ConnectionStateChanged;

    /// <summary>当前实时通道连接状态。</summary>
    public ChatRealtimeConnectionState ConnectionState
    {
        get
        {
            lock (_stateLock)
            {
                return _connectionState;
            }
        }
    }

    /// <summary>供单元测试替换连接逻辑的内部工厂钩子。</summary>
    internal Func<Uri, NasProfile, AuthSession, CancellationToken, Task<WebSocket>>? CustomSocketConnector { get; init; }

    public async Task RunAsync(
        NasProfile profile,
        AuthSession session,
        CancellationToken cancellationToken)
    {
        var backoffSeconds = 1;
        var eioVersion = 4;

        using var fallbackCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var fallbackTask = RunPollingFallbackLoopAsync(fallbackCts.Token);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                SetConnectionState(backoffSeconds == 1 && ConnectionState == ChatRealtimeConnectionState.Disconnected
                    ? ChatRealtimeConnectionState.Reconnecting
                    : ConnectionState);

                var uri = BuildSocketUri(profile, eioVersion);
                WebSocket? socket = null;
                try
                {
                    if (CustomSocketConnector is not null)
                    {
                        socket = await CustomSocketConnector(uri, profile, session, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        var clientSocket = CreateConfiguredSocket(profile, session);
                        socket = clientSocket;
                        await clientSocket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
                    }

                    backoffSeconds = 1;
                    SetConnectionState(ChatRealtimeConnectionState.Connected);
                    EventReceived?.Invoke(this, ChatRealtimeEventKind.Connected);
                    await ReceiveLoopAsync(socket, eioVersion, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch
                {
                    // 首次连接 EIO 4 失败时尝试降级 EIO 3
                    if (eioVersion == 4 && backoffSeconds == 1)
                    {
                        eioVersion = 3;
                    }
                }
                finally
                {
                    socket?.Dispose();
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                SetConnectionState(ChatRealtimeConnectionState.PollingFallback);
                EventReceived?.Invoke(this, ChatRealtimeEventKind.Disconnected);

                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(backoffSeconds), cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                backoffSeconds = ComputeNextBackoffSeconds(backoffSeconds);
                SetConnectionState(ChatRealtimeConnectionState.Reconnecting);
            }
        }
        finally
        {
            fallbackCts.Cancel();
            try
            {
                await fallbackTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 正常退出降级轮询循环。
            }

            SetConnectionState(ChatRealtimeConnectionState.Disconnected);
        }
    }

    internal ClientWebSocket CreateConfiguredSocket(NasProfile profile, AuthSession session)
    {
        var ws = new ClientWebSocket();
        var cookies = new List<string> { $"id={session.Sid}" };
        if (!string.IsNullOrEmpty(session.Did))
        {
            cookies.Add($"did={session.Did}");
        }

        ws.Options.SetRequestHeader("Cookie", string.Join("; ", cookies));
        if (!string.IsNullOrEmpty(session.SynoToken))
        {
            ws.Options.SetRequestHeader("X-SYNO-TOKEN", session.SynoToken);
        }

        ws.Options.RemoteCertificateValidationCallback = (_, certificate, chain, sslPolicyErrors) =>
            ValidateServerCertificate(profile, certificate, chain, sslPolicyErrors);

        return ws;
    }

    /// <summary>
    /// 与 WindowsCertificateTrustHandler 对齐的 TLS 证书 SHA-256 指纹校验逻辑。
    /// </summary>
    internal bool ValidateServerCertificate(
        NasProfile profile,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors)
    {
        if (_customCertificateValidator is not null)
        {
            return _customCertificateValidator(profile, certificate, chain, sslPolicyErrors);
        }

        if (certificate is null)
        {
            return false;
        }

        var presentedSha256 = Convert.ToHexString(certificate.GetCertHash(HashAlgorithmName.SHA256));
        var pinned = NasProfile.NormalizeFingerprint(profile.PinnedCertificateSha256)
            ?? _certificatePinStore?.GetPinnedFingerprint(profile.Host, profile.EffectivePort);

        if (pinned is not null)
        {
            return string.Equals(presentedSha256, pinned, StringComparison.OrdinalIgnoreCase);
        }

        return sslPolicyErrors == SslPolicyErrors.None;
    }

    internal static int ComputeNextBackoffSeconds(int currentSeconds) =>
        Math.Min((int)MaxBackoff.TotalSeconds, Math.Max(1, currentSeconds) * 2);

    internal static Uri BuildSocketUri(NasProfile profile, int eioVersion)
    {
        var baseUri = profile.BuildBaseUri();
        var builder = new UriBuilder(baseUri)
        {
            Scheme = "wss",
            Path = "/sc/socket.io/",
            Query = $"EIO={eioVersion}&transport=websocket",
        };
        return builder.Uri;
    }

    /// <summary>
    /// 合并 250ms 窗口内的连续内容变更事件，仅触发一次 HTTP 回读信号，事件队列深度上限为 8。
    /// </summary>
    internal void EnqueueCoalescedContentChange(CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
        {
            return;
        }

        var shouldSchedule = false;
        lock (_coalesceLock)
        {
            if (_pendingChangeEvents < MaxCoalescedQueueDepth)
            {
                _pendingChangeEvents++;
            }

            if (!_coalesceScheduled)
            {
                _coalesceScheduled = true;
                shouldSchedule = true;
            }
        }

        if (!shouldSchedule)
        {
            return;
        }

        _ = FlushCoalescedChangeAsync(ct);
    }

    private async Task FlushCoalescedChangeAsync(CancellationToken ct)
    {
        try
        {
            if (_coalesceWindow > TimeSpan.Zero)
            {
                await Task.Delay(_coalesceWindow, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            lock (_coalesceLock)
            {
                _pendingChangeEvents = 0;
                _coalesceScheduled = false;
            }

            return;
        }

        var hadEvents = false;
        lock (_coalesceLock)
        {
            hadEvents = _pendingChangeEvents > 0;
            _pendingChangeEvents = 0;
            _coalesceScheduled = false;
        }

        if (hadEvents && !ct.IsCancellationRequested)
        {
            EventReceived?.Invoke(this, ChatRealtimeEventKind.ContentChanged);
        }
    }

    private async Task RunPollingFallbackLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_pollingFallbackInterval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (ConnectionState is ChatRealtimeConnectionState.PollingFallback or ChatRealtimeConnectionState.Reconnecting &&
                !ct.IsCancellationRequested)
            {
                // 断线降级或重连等待期间每 5 秒发出一次内容变更信号以触发 HTTP 回读。
                EventReceived?.Invoke(this, ChatRealtimeEventKind.ContentChanged);
            }
        }
    }

    private void SetConnectionState(ChatRealtimeConnectionState newState)
    {
        var changed = false;
        lock (_stateLock)
        {
            if (_connectionState != newState)
            {
                _connectionState = newState;
                changed = true;
            }
        }

        if (changed)
        {
            ConnectionStateChanged?.Invoke(this, newState);
        }
    }

    private async Task ReceiveLoopAsync(WebSocket ws, int eioVersion, CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var frame = new MemoryStream();

        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            frame.SetLength(0);
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                if (frame.Length + result.Count > MaxFrameBytes)
                {
                    EventReceived?.Invoke(this, ChatRealtimeEventKind.OversizedFrameDisconnected);
                    if (ws.State == WebSocketState.Open)
                    {
                        await ws.CloseAsync(WebSocketCloseStatus.MessageTooBig, "Frame exceeds 1 MiB", ct).ConfigureAwait(false);
                    }

                    return;
                }

                frame.Write(buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Text)
            {
                var text = Encoding.UTF8.GetString(frame.GetBuffer(), 0, (int)frame.Length);
                if (text == "2")
                {
                    // Engine.IO ping -> pong
                    await ws.SendAsync(Encoding.UTF8.GetBytes("3"), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                }
                else if (eioVersion == 4 && text.StartsWith('0'))
                {
                    // Engine.IO v4 open 包收到后建立默认命名空间连接
                    await ws.SendAsync(Encoding.UTF8.GetBytes("40"), WebSocketMessageType.Text, true, ct).ConfigureAwait(false);
                }
                else if (text.StartsWith("42", StringComparison.Ordinal))
                {
                    // 绝不解析原始推送内容写入消息列表，仅经 250ms 合并后通知 HTTP 回读。
                    EnqueueCoalescedContentChange(ct);
                }
            }
        }
    }
}
