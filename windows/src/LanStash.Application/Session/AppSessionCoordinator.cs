using System.Net;
using System.Net.Sockets;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Infrastructure.Discovery;

namespace LanStash.Application.Session;

/// <summary>
/// 分步连接状态阶段，用于向登录界面反馈精准的连接进度。
/// </summary>
public enum ConnectionProgressStage
{
    ResolvingQuickConnect,
    ProbingLan,
    CheckingCertificate,
    Authenticating,
    DiscoveringCapabilities,
    LoadingPrivileges,
}

/// <summary>
/// 连接阶段变更事件参数。
/// </summary>
public sealed class ConnectionProgressEventArgs(
    Guid profileId,
    ConnectionProgressStage stage,
    string? detail = null) : EventArgs
{
    public Guid ProfileId { get; } = profileId;
    public ConnectionProgressStage Stage { get; } = stage;
    public string? Detail { get; } = detail;
}

/// <summary>
/// 单个已连接 NAS 的在线工作区上下文，持有独立连接配置、能力集合、会话、权限与代次租约。
/// </summary>
public sealed class ConnectedWorkspaceContext
{
    public NasProfile SavedProfile { get; private set; }
    public NasProfile ActiveConnectionProfile { get; private set; }
    public CapabilitySet Capabilities { get; private set; }
    public AuthSession Session { get; private set; }
    public DesktopAppPrivileges Privileges { get; private set; }
    public ConnectionRoute Route { get; private set; }
    public WorkspaceOwner Owner { get; }
    public WorkspaceOwnerLease Lease { get; }
    public WorkspaceSection ActiveSection { get; set; } = WorkspaceSection.Files();

    public ConnectedWorkspaceContext(
        NasProfile savedProfile,
        NasProfile activeConnectionProfile,
        CapabilitySet capabilities,
        AuthSession session,
        DesktopAppPrivileges privileges,
        ConnectionRoute route,
        WorkspaceOwner owner,
        WorkspaceOwnerLease lease)
    {
        SavedProfile = savedProfile;
        ActiveConnectionProfile = activeConnectionProfile;
        Capabilities = capabilities;
        Session = session;
        Privileges = privileges;
        Route = route;
        Owner = owner;
        Lease = lease;
    }

    public void UpdateSavedProfile(NasProfile profile) => SavedProfile = profile;

    public void UpdateRoute(NasProfile connectionProfile, CapabilitySet capabilities, ConnectionRoute route)
    {
        ActiveConnectionProfile = connectionProfile;
        Capabilities = capabilities;
        Route = route;
    }
}

/// <summary>
/// 多 NAS 会话与连接协调器：
/// - 支持多台 NAS 同时在线并按 profileId 保活；
/// - 每次连接/切换/断开严格维护 WorkspaceOwner 代次租约；
/// - 支持 QuickConnect 直连优先与中继回退、证书指纹信任更新、2FA 信任设备 DID 持久化、分步进度上报及设备排序。
/// </summary>
public sealed class AppSessionCoordinator
{
    private readonly IProfileStore _profileStore;
    private readonly ISessionSecureStore _sessionStore;
    private readonly IPasswordSecureStore _passwordStore;
    private readonly ICertificatePinStore _certificatePinStore;
    private readonly IAuthRepository _authRepository;
    private readonly DsmQuickConnectResolver _quickConnectResolver;

    private readonly List<NasProfile> _profiles = [];
    private readonly Dictionary<Guid, ConnectedWorkspaceContext> _connected = [];
    private long _generationCounter;

    public IReadOnlyList<NasProfile> Profiles => _profiles;
    public IReadOnlyCollection<ConnectedWorkspaceContext> ConnectedWorkspaces => _connected.Values;
    public Guid? SelectedProfileId { get; private set; }
    public ConnectedWorkspaceContext? ActiveWorkspace =>
        SelectedProfileId is { } id && _connected.TryGetValue(id, out var ctx) ? ctx : null;

    public event EventHandler? StateChanged;
    public event EventHandler<ConnectionProgressEventArgs>? ConnectionProgressChanged;

    public AppSessionCoordinator(
        IProfileStore profileStore,
        ISessionSecureStore sessionStore,
        IPasswordSecureStore passwordStore,
        ICertificatePinStore certificatePinStore,
        IAuthRepository authRepository,
        DsmQuickConnectResolver quickConnectResolver)
    {
        _profileStore = profileStore;
        _sessionStore = sessionStore;
        _passwordStore = passwordStore;
        _certificatePinStore = certificatePinStore;
        _authRepository = authRepository;
        _quickConnectResolver = quickConnectResolver;
    }

    public bool IsProfileConnected(Guid profileId) => _connected.ContainsKey(profileId);

    public ConnectedWorkspaceContext? GetWorkspace(Guid profileId) =>
        _connected.TryGetValue(profileId, out var context) ? context : null;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var loaded = await _profileStore.LoadAllAsync(cancellationToken).ConfigureAwait(false);
        _profiles.Clear();
        _profiles.AddRange(loaded);
        SelectedProfileId = _profiles.FirstOrDefault()?.Id;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public Task<ConnectedWorkspaceContext> ConnectAsync(
        NasProfile profile,
        string account,
        string password,
        string? otpCode = null,
        bool rememberPassword = false,
        bool autoLoginEnabled = false,
        CancellationToken cancellationToken = default) =>
        ConnectAsync(
            profile,
            account,
            password,
            otpCode,
            rememberPassword,
            autoLoginEnabled,
            rememberDevice: profile.RememberDeviceEnabled,
            progress: null,
            cancellationToken: cancellationToken);

    /// <summary>
    /// 支持分步连接进度反馈与 2FA 信任设备 DID 记忆的登录重载。
    /// </summary>
    public async Task<ConnectedWorkspaceContext> ConnectAsync(
        NasProfile profile,
        string account,
        string password,
        string? otpCode,
        bool rememberPassword,
        bool autoLoginEnabled,
        bool rememberDevice,
        IProgress<ConnectionProgressStage>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var (connectionProfile, capabilities, route) = await ResolveAndDiscoverAsync(profile, progress, cancellationToken)
            .ConfigureAwait(false);

        ReportStage(profile.Id, ConnectionProgressStage.Authenticating, progress);
        var savedDeviceId = await _sessionStore.LoadDeviceIdAsync(profile.Id, cancellationToken).ConfigureAwait(false);
        var enableDeviceToken = rememberDevice || profile.RememberDeviceEnabled || !string.IsNullOrEmpty(savedDeviceId);

        var session = await _authRepository.LoginAsync(
            connectionProfile,
            capabilities,
            account,
            password,
            otpCode,
            savedDeviceId,
            deviceName: null,
            enableDeviceToken: enableDeviceToken,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        ReportStage(profile.Id, ConnectionProgressStage.LoadingPrivileges, progress);
        var privileges = await _authRepository.ReadDesktopPrivilegesAsync(
            connectionProfile,
            capabilities,
            session,
            cancellationToken).ConfigureAwait(false);

        var effectiveRemember = rememberPassword || autoLoginEnabled;
        var updatedProfile = new NasProfile(
            profile.Id,
            profile.DisplayName,
            profile.Host,
            profile.Port,
            profile.PortOverride,
            account.Trim(),
            profile.PinnedCertificateSha256,
            profile.LastDsmBuild,
            autoLoginEnabled: autoLoginEnabled && effectiveRemember,
            rememberDeviceEnabled: rememberDevice || profile.RememberDeviceEnabled);

        UpsertProfile(updatedProfile);
        await _profileStore.SaveAllAsync(_profiles, cancellationToken).ConfigureAwait(false);
        await _sessionStore.SaveAsync(updatedProfile.Id, session, cancellationToken).ConfigureAwait(false);

        if (enableDeviceToken && !string.IsNullOrWhiteSpace(session.Did))
        {
            await _sessionStore.SaveDeviceIdAsync(updatedProfile.Id, session.Did, cancellationToken).ConfigureAwait(false);
        }

        if (effectiveRemember)
        {
            await _passwordStore.SaveAsync(updatedProfile.Id, password, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await _passwordStore.RemoveAsync(updatedProfile.Id, cancellationToken).ConfigureAwait(false);
        }

        return RegisterConnectedWorkspace(updatedProfile, connectionProfile, capabilities, session, privileges, route, account.Trim());
    }

    /// <summary>
    /// 启动自动登录：优先选择开启 AutoLoginEnabled 的设备，先恢复会话；若会话失效且存有密码则自动重登。
    /// </summary>
    public async Task<ConnectedWorkspaceContext?> TryAutoLoginAsync(CancellationToken cancellationToken = default)
    {
        var target = _profiles.FirstOrDefault(static p => p.AutoLoginEnabled);
        if (target is null)
        {
            return null;
        }

        SelectedProfileId = target.Id;
        var restored = await TryRestoreSessionAsync(target.Id, cancellationToken).ConfigureAwait(false);
        if (restored is not null)
        {
            return restored;
        }

        var password = await _passwordStore.LoadAsync(target.Id, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(target.UsernameHint) || string.IsNullOrEmpty(password))
        {
            return null;
        }

        return await ConnectAsync(
            target,
            target.UsernameHint,
            password,
            otpCode: null,
            rememberPassword: true,
            autoLoginEnabled: true,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<ConnectedWorkspaceContext?> TryRestoreSessionAsync(
        Guid profileId,
        CancellationToken cancellationToken = default)
    {
        var profile = _profiles.FirstOrDefault(p => p.Id == profileId);
        if (profile is null)
        {
            return null;
        }

        var session = await _sessionStore.LoadAsync(profileId, cancellationToken).ConfigureAwait(false);
        if (session is null)
        {
            return null;
        }

        try
        {
            var (connectionProfile, capabilities, route) = await ResolveAndDiscoverAsync(profile, progress: null, cancellationToken)
                .ConfigureAwait(false);
            ReportStage(profile.Id, ConnectionProgressStage.LoadingPrivileges, progress: null);
            var privileges = await _authRepository.ReadDesktopPrivilegesAsync(
                connectionProfile,
                capabilities,
                session,
                cancellationToken).ConfigureAwait(false);

            return RegisterConnectedWorkspace(
                profile,
                connectionProfile,
                capabilities,
                session,
                privileges,
                route,
                profile.UsernameHint ?? "user");
        }
        catch (AppErrorException ex) when (ex.Category == AppErrorCategory.AuthenticationRequired)
        {
            await _sessionStore.RemoveAsync(profileId, cancellationToken).ConfigureAwait(false);
            return null;
        }
    }

    public void SelectProfile(Guid profileId)
    {
        if (_profiles.All(p => p.Id != profileId))
        {
            return;
        }

        SelectedProfileId = profileId;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void TrustCertificate(CertificateReviewPrompt prompt)
    {
        _certificatePinStore.SetPinnedFingerprint(prompt.Host, prompt.Port, prompt.PresentedSha256);
        var idx = _profiles.FindIndex(p => p.Id == prompt.ProfileId);
        if (idx >= 0)
        {
            _profiles[idx] = _profiles[idx].WithPinnedCertificate(prompt.PresentedSha256);
        }
    }

    /// <summary>
    /// 彻底吊销指定服务器证书钉扎：同时删除 ICertificatePinStore 记录，
    /// 并清除所有匹配该 host:port 或指纹的已保存配置、在线工作区上下文与 profiles.json 中的 PinnedCertificateSha256，
    /// 防止已吊销证书继续被显式指纹静默信任。
    /// </summary>
    public async Task<bool> RevokeCertificatePinAsync(
        string hostPortKey,
        string? fingerprintSha256 = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedKey = (hostPortKey ?? string.Empty).Trim().ToLowerInvariant();
        var (targetHost, targetPort) = ParseHostPortKey(normalizedKey);

        // 先尝试从钉扎库读取原指纹，便于同步清理使用 QuickConnect ID 保存但钉扎了相同指纹的配置。
        var existingFingerprint = !string.IsNullOrEmpty(targetHost) && targetPort is > 0
            ? _certificatePinStore.GetPinnedFingerprint(targetHost, targetPort.Value)
            : null;
        var normalizedFingerprint = NasProfile.NormalizeFingerprint(fingerprintSha256)
            ?? NasProfile.NormalizeFingerprint(existingFingerprint);

        var pinRemoved = false;
        if (!string.IsNullOrEmpty(normalizedKey))
        {
            pinRemoved = await _certificatePinStore.RemovePinAsync(normalizedKey, cancellationToken).ConfigureAwait(false);
        }

        if (!string.IsNullOrEmpty(targetHost) && targetPort is > 0)
        {
            _certificatePinStore.RemovePinnedFingerprint(targetHost, targetPort.Value);
        }

        bool MatchesProfile(NasProfile candidate)
        {
            if (string.IsNullOrEmpty(candidate.PinnedCertificateSha256))
            {
                return false;
            }

            if (normalizedFingerprint is not null &&
                string.Equals(candidate.PinnedCertificateSha256, normalizedFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            var candidateKey = $"{candidate.Host.Trim().ToLowerInvariant()}:{candidate.EffectivePort}";
            return !string.IsNullOrEmpty(normalizedKey) &&
                   string.Equals(candidateKey, normalizedKey, StringComparison.OrdinalIgnoreCase);
        }

        var profilesModified = false;
        var workspacesModified = false;

        for (var i = 0; i < _profiles.Count; i++)
        {
            var profile = _profiles[i];
            var activeMatches = _connected.TryGetValue(profile.Id, out var connectedCtx) &&
                                MatchesProfile(connectedCtx.ActiveConnectionProfile);
            if (MatchesProfile(profile) || (activeMatches && !string.IsNullOrEmpty(profile.PinnedCertificateSha256)))
            {
                var cleared = profile.WithPinnedCertificate(null);
                _profiles[i] = cleared;
                profilesModified = true;

                if (connectedCtx is not null)
                {
                    connectedCtx.UpdateSavedProfile(cleared);
                    workspacesModified = true;
                }
            }
        }

        foreach (var ctx in _connected.Values)
        {
            if (MatchesProfile(ctx.SavedProfile))
            {
                ctx.UpdateSavedProfile(ctx.SavedProfile.WithPinnedCertificate(null));
                workspacesModified = true;
            }

            if (MatchesProfile(ctx.ActiveConnectionProfile))
            {
                ctx.UpdateRoute(
                    ctx.ActiveConnectionProfile.WithPinnedCertificate(null),
                    ctx.Capabilities,
                    ctx.Route);
                workspacesModified = true;
            }
        }

        if (profilesModified)
        {
            await _profileStore.SaveAllAsync(_profiles, cancellationToken).ConfigureAwait(false);
        }

        if (pinRemoved || profilesModified || workspacesModified)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        return pinRemoved || profilesModified || workspacesModified;
    }

    private static (string Host, int? Port) ParseHostPortKey(string hostPortKey)
    {
        if (string.IsNullOrWhiteSpace(hostPortKey))
        {
            return (string.Empty, null);
        }

        var lastColon = hostPortKey.LastIndexOf(':');
        if (lastColon > 0 &&
            int.TryParse(hostPortKey[(lastColon + 1)..], out var port) &&
            port is >= 1 and <= 65535)
        {
            return (hostPortKey[..lastColon], port);
        }

        return (hostPortKey, null);
    }

    public async Task RenameProfileAsync(Guid profileId, string newDisplayName, CancellationToken cancellationToken = default)
    {
        var idx = _profiles.FindIndex(p => p.Id == profileId);
        if (idx < 0)
        {
            return;
        }

        var updated = _profiles[idx].WithDisplayName(newDisplayName);
        _profiles[idx] = updated;
        if (_connected.TryGetValue(profileId, out var ctx))
        {
            ctx.UpdateSavedProfile(updated);
        }

        await _profileStore.SaveAllAsync(_profiles, cancellationToken).ConfigureAwait(false);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 网络变化时静默复查已连接的 QuickConnect 工作区，若切回局域网则热升级为局域网直连。
    /// </summary>
    public async Task ReevaluateRoutesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var ctx in _connected.Values.ToArray())
        {
            if (!ctx.SavedProfile.IsQuickConnectCandidate || ctx.Route == ConnectionRoute.Local)
            {
                continue;
            }

            try
            {
                var (connectionProfile, capabilities, route) = await ResolveAndDiscoverAsync(ctx.SavedProfile, progress: null, cancellationToken)
                    .ConfigureAwait(false);
                if (route == ConnectionRoute.Local && ctx.Lease.IsCurrent)
                {
                    ctx.UpdateRoute(connectionProfile, capabilities, route);
                    StateChanged?.Invoke(this, EventArgs.Empty);
                }
            }
            catch
            {
                // 静默探测失败不中断当前已有连接。
            }
        }
    }

    public async Task MoveProfileAsync(int fromIndex, int toIndex, CancellationToken cancellationToken = default)
    {
        if (fromIndex < 0 || fromIndex >= _profiles.Count || toIndex < 0 || toIndex >= _profiles.Count || fromIndex == toIndex)
        {
            return;
        }

        var item = _profiles[fromIndex];
        _profiles.RemoveAt(fromIndex);
        _profiles.Insert(toIndex, item);
        await _profileStore.SaveAllAsync(_profiles, cancellationToken).ConfigureAwait(false);
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 按 profileId 与相对位移（如 -1 上移 / +1 下移）调整设备列表顺序。
    /// </summary>
    public Task MoveProfileAsync(Guid profileId, int delta, CancellationToken cancellationToken = default)
    {
        var fromIndex = _profiles.FindIndex(p => p.Id == profileId);
        if (fromIndex < 0 || delta == 0)
        {
            return Task.CompletedTask;
        }

        var toIndex = Math.Clamp(fromIndex + delta, 0, _profiles.Count - 1);
        return MoveProfileAsync(fromIndex, toIndex, cancellationToken);
    }

    public async Task RemoveProfileAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        await DisconnectProfileAsync(profileId, logoutRemote: true, cancellationToken).ConfigureAwait(false);
        _profiles.RemoveAll(p => p.Id == profileId);
        await _passwordStore.RemoveAsync(profileId, cancellationToken).ConfigureAwait(false);
        await _sessionStore.RemoveDeviceIdAsync(profileId, cancellationToken).ConfigureAwait(false);
        await _profileStore.SaveAllAsync(_profiles, cancellationToken).ConfigureAwait(false);
        if (SelectedProfileId == profileId)
        {
            SelectedProfileId = _connected.Keys.FirstOrDefault() is var connectedId && connectedId != Guid.Empty
                ? connectedId
                : _profiles.FirstOrDefault()?.Id;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 清除指定 NAS 配置的 2FA 信任设备标识（DID），下次登录将重新要求动态口令验证。
    /// </summary>
    public async Task ClearTrustedDeviceAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        await _sessionStore.RemoveDeviceIdAsync(profileId, cancellationToken).ConfigureAwait(false);
        var idx = _profiles.FindIndex(p => p.Id == profileId);
        if (idx >= 0 && _profiles[idx].RememberDeviceEnabled)
        {
            var updated = _profiles[idx].WithRememberDevice(false);
            _profiles[idx] = updated;
            if (_connected.TryGetValue(profileId, out var ctx))
            {
                ctx.UpdateSavedProfile(updated);
            }

            await _profileStore.SaveAllAsync(_profiles, cancellationToken).ConfigureAwait(false);
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// 断开单台 NAS 工作区（吊销其租约并清理本机会话），同时保持其余已连接 NAS 在线存活；
    /// 若断开的是当前活动设备且仍有其他在线设备，自动切换至下一个在线工作区。
    /// </summary>
    public async Task DisconnectProfileAsync(
        Guid profileId,
        bool logoutRemote = true,
        CancellationToken cancellationToken = default)
    {
        Exception? remoteError = null;
        if (_connected.TryGetValue(profileId, out var context))
        {
            context.Lease.Revoke();
            _connected.Remove(profileId);
            if (logoutRemote)
            {
                try
                {
                    await _authRepository.LogoutAsync(
                        context.ActiveConnectionProfile,
                        context.Capabilities,
                        context.Session,
                        cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    remoteError = ex;
                }
            }
        }

        // 即使远端退出请求失败，也必须清除本机会话记录（保留 DID 信任设备以便下次重连）。
        await _sessionStore.RemoveAsync(profileId, cancellationToken).ConfigureAwait(false);

        if (SelectedProfileId == profileId && _connected.Count > 0)
        {
            var nextOnline = _profiles.FirstOrDefault(p => _connected.ContainsKey(p.Id))?.Id
                ?? _connected.Keys.First();
            SelectedProfileId = nextOnline;
        }

        StateChanged?.Invoke(this, EventArgs.Empty);

        if (remoteError is not null)
        {
            throw remoteError;
        }
    }

    public Task LogoutAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        DisconnectProfileAsync(profileId, logoutRemote: true, cancellationToken);

    public Task<string?> LoadSavedPasswordAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        _passwordStore.LoadAsync(profileId, cancellationToken);

    /// <summary>
    /// 判断主机名或 IP 是否属于本机回环、RFC 1918 私有局域网或 IPv6 本地地址（fc00::/7、fe80::/10、::1）。
    /// </summary>
    public static bool IsPrivateLanHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var trimmed = host.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']') && trimmed.Length > 2)
        {
            trimmed = trimmed[1..^1];
        }

        if (string.Equals(trimmed, "localhost", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!IPAddress.TryParse(trimmed, out var ip))
        {
            return false;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            return bytes[0] == 127 ||
                   bytes[0] == 10 ||
                   (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
                   (bytes[0] == 192 && bytes[1] == 168) ||
                   (bytes[0] == 169 && bytes[1] == 254);
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (IPAddress.IsLoopback(ip))
            {
                return true;
            }

            var bytes = ip.GetAddressBytes();
            var isUniqueLocal = (bytes[0] & 0xFE) == 0xFC; // fc00::/7
            var isLinkLocal = bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80; // fe80::/10
            return isUniqueLocal || isLinkLocal;
        }

        return false;
    }

    private async Task<(NasProfile ConnectionProfile, CapabilitySet Capabilities, ConnectionRoute Route)>
        ResolveAndDiscoverAsync(
            NasProfile profile,
            IProgress<ConnectionProgressStage>? progress,
            CancellationToken cancellationToken)
    {
        if (!profile.IsQuickConnectCandidate)
        {
            var isLan = IsPrivateLanHost(profile.Host);
            if (isLan)
            {
                ReportStage(profile.Id, ConnectionProgressStage.ProbingLan, progress);
            }

            ReportStage(profile.Id, ConnectionProgressStage.CheckingCertificate, progress);
            ReportStage(profile.Id, ConnectionProgressStage.DiscoveringCapabilities, progress);
            var capabilities = await _authRepository.DiscoverAsync(profile, cancellationToken).ConfigureAwait(false);
            var route = isLan ? ConnectionRoute.Local : ConnectionRoute.External;
            return (profile, capabilities, route);
        }

        ReportStage(profile.Id, ConnectionProgressStage.ResolvingQuickConnect, progress);
        var (candidates, controlHost) = await _quickConnectResolver.ResolveServerInfoAsync(profile.Host, cancellationToken)
            .ConfigureAwait(false);

        // 并发快速探测所有直连候选（每候选 5 秒限时），避免串行死等超时；优先取局域网直连。
        if (candidates.Count > 0)
        {
            ReportStage(profile.Id, ConnectionProgressStage.ProbingLan, progress);
            ReportStage(profile.Id, ConnectionProgressStage.CheckingCertificate, progress);
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            probeCts.CancelAfter(TimeSpan.FromSeconds(5));

            var probeTasks = candidates.Select(async candidate =>
            {
                var target = new NasProfile(
                    profile.Id,
                    profile.DisplayName,
                    candidate.Host,
                    candidate.Port,
                    usernameHint: profile.UsernameHint,
                    pinnedCertificateSha256: profile.PinnedCertificateSha256,
                    autoLoginEnabled: profile.AutoLoginEnabled,
                    rememberDeviceEnabled: profile.RememberDeviceEnabled);
                try
                {
                    var caps = await _authRepository.DiscoverAsync(target, probeCts.Token).ConfigureAwait(false);
                    return (Success: true, Target: target, Caps: caps, Route: candidate.Route, CertEx: (CertificateTrustRequiredException?)null);
                }
                catch (CertificateTrustRequiredException certEx)
                {
                    return (Success: false, Target: target, Caps: CapabilitySet.Empty, Route: candidate.Route, CertEx: (CertificateTrustRequiredException?)certEx);
                }
                catch
                {
                    return (Success: false, Target: target, Caps: CapabilitySet.Empty, Route: candidate.Route, CertEx: (CertificateTrustRequiredException?)null);
                }
            }).ToArray();

            var results = await Task.WhenAll(probeTasks).ConfigureAwait(false);
            var localHit = results.FirstOrDefault(static r => r.Success && r.Route == ConnectionRoute.Local);
            if (localHit.Success)
            {
                ReportStage(profile.Id, ConnectionProgressStage.DiscoveringCapabilities, progress);
                return (localHit.Target, localHit.Caps, localHit.Route);
            }

            var externalHit = results.FirstOrDefault(static r => r.Success);
            if (externalHit.Success)
            {
                ReportStage(profile.Id, ConnectionProgressStage.DiscoveringCapabilities, progress);
                return (externalHit.Target, externalHit.Caps, externalHit.Route);
            }

            var certFailure = results.FirstOrDefault(static r => r.CertEx is not null).CertEx;
            if (certFailure is not null)
            {
                throw certFailure;
            }
        }

        ReportStage(profile.Id, ConnectionProgressStage.ResolvingQuickConnect, progress);
        var relay = await _quickConnectResolver.RequestRelayAsync(profile.Host, controlHost, cancellationToken)
            .ConfigureAwait(false);
        if (relay is not null)
        {
            var relayProfile = new NasProfile(
                profile.Id,
                profile.DisplayName,
                relay.Host,
                relay.Port,
                usernameHint: profile.UsernameHint,
                pinnedCertificateSha256: profile.PinnedCertificateSha256,
                autoLoginEnabled: profile.AutoLoginEnabled,
                rememberDeviceEnabled: profile.RememberDeviceEnabled);
            ReportStage(profile.Id, ConnectionProgressStage.CheckingCertificate, progress);
            ReportStage(profile.Id, ConnectionProgressStage.DiscoveringCapabilities, progress);
            var capabilities = await _authRepository.DiscoverAsync(relayProfile, cancellationToken)
                .ConfigureAwait(false);
            return (relayProfile, capabilities, ConnectionRoute.QuickConnect);
        }

        throw new AppErrorException(AppErrorCategory.NetworkUnavailable, true, "ErrorNetworkUnavailable");
    }

    private void ReportStage(Guid profileId, ConnectionProgressStage stage, IProgress<ConnectionProgressStage>? progress)
    {
        try
        {
            progress?.Report(stage);
        }
        catch
        {
            // 进度回调仅用于界面状态提示，绝不能中断认证与自动登录主流程。
        }

        try
        {
            ConnectionProgressChanged?.Invoke(this, new ConnectionProgressEventArgs(profileId, stage));
        }
        catch
        {
            // 防止外部订阅者异常导致启动自动登录或重连失败。
        }
    }

    private ConnectedWorkspaceContext RegisterConnectedWorkspace(
        NasProfile savedProfile,
        NasProfile connectionProfile,
        CapabilitySet capabilities,
        AuthSession session,
        DesktopAppPrivileges privileges,
        ConnectionRoute route,
        string account)
    {
        if (_connected.TryGetValue(savedProfile.Id, out var existing))
        {
            existing.Lease.Revoke();
        }

        var generation = Interlocked.Increment(ref _generationCounter);
        var owner = new WorkspaceOwner(savedProfile.Id, account, generation);
        var lease = new WorkspaceOwnerLease(owner, () =>
            _connected.TryGetValue(savedProfile.Id, out var current) ? current.Owner : null);

        var context = new ConnectedWorkspaceContext(
            savedProfile,
            connectionProfile,
            capabilities,
            session,
            privileges,
            route,
            owner,
            lease);

        _connected[savedProfile.Id] = context;
        SelectedProfileId = savedProfile.Id;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return context;
    }

    private void UpsertProfile(NasProfile profile)
    {
        var idx = _profiles.FindIndex(p => p.Id == profile.Id);
        if (idx >= 0)
        {
            _profiles[idx] = profile;
        }
        else
        {
            _profiles.Add(profile);
        }
    }
}
