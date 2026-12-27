using LanStash.Domain.Common;

namespace LanStash.Domain.Auth;

/// <summary>
/// 已登录的 DSM 会话，仅用于受保护存储与请求头/表单注入，禁止写入 URL 或日志。
/// </summary>
public sealed record AuthSession(
    string Sid,
    string? SynoToken,
    string? Did,
    bool IsPortalPort,
    int TransportVersion = AuthSession.CurrentTransportVersion)
{
    public const int CurrentTransportVersion = 2;

    /// <summary>
    /// 脱敏格式化，防止异常或诊断输出意外泄露 SID、SynoToken 或 DID。
    /// </summary>
    public override string ToString() =>
        $"AuthSession {{ Sid = [REDACTED], HasSynoToken = {!string.IsNullOrEmpty(SynoToken)}, HasDid = {!string.IsNullOrEmpty(Did)}, IsPortalPort = {IsPortalPort}, TransportVersion = {TransportVersion} }}";
}

/// <summary>
/// 来自 SYNO.Core.Desktop.Initdata 的当前账号内置模块授权快照。
/// 仅解码白名单内的 6 个模块键，管理员身份不替代具体套件权限。
/// </summary>
public sealed record DesktopAppPrivileges(
    bool IsAdmin,
    bool IsLoggedIn,
    bool FileStation,
    bool Chat,
    bool DownloadStation,
    bool ContainerManager,
    bool VirtualMachineManager,
    bool AdminCenter)
{
    public static DesktopAppPrivileges None { get; } = new(false, false, false, false, false, false, false, false);
}

public interface ISessionSecureStore
{
    Task SaveAsync(Guid profileId, AuthSession session, CancellationToken cancellationToken = default);
    Task<AuthSession?> LoadAsync(Guid profileId, CancellationToken cancellationToken = default);
    Task RemoveAsync(Guid profileId, CancellationToken cancellationToken = default);

    /// <summary>
    /// 按 profile 隔离保存 2FA 信任设备标识（DID），退出登录时保留以便下次免重复输入动态口令。
    /// </summary>
    Task SaveDeviceIdAsync(Guid profileId, string deviceId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    /// <summary>
    /// 读取指定 profile 已保存的 2FA 信任设备标识（DID）。
    /// </summary>
    Task<string?> LoadDeviceIdAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        Task.FromResult<string?>(null);

    /// <summary>
    /// 清除指定 profile 已保存的 2FA 信任设备标识（DID）。
    /// </summary>
    Task RemoveDeviceIdAsync(Guid profileId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

public interface IPasswordSecureStore
{
    Task SaveAsync(Guid profileId, string password, CancellationToken cancellationToken = default);
    Task<string?> LoadAsync(Guid profileId, CancellationToken cancellationToken = default);
    Task RemoveAsync(Guid profileId, CancellationToken cancellationToken = default);
}

public interface IProfileStore
{
    Task<IReadOnlyList<NasProfile>> LoadAllAsync(CancellationToken cancellationToken = default);
    Task SaveAllAsync(IReadOnlyList<NasProfile> profiles, CancellationToken cancellationToken = default);
}

public interface IAuthRepository
{
    Task<CapabilitySet> DiscoverAsync(NasProfile profile, CancellationToken cancellationToken = default);

    Task<AuthSession> LoginAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        string account,
        string password,
        string? otpCode = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 支持 SYNO.API.Auth v3-7 与 2FA 信任设备（device_id / device_name / enable_device_token）的登录重载。
    /// </summary>
    Task<AuthSession> LoginAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        string account,
        string password,
        string? otpCode,
        string? deviceId,
        string? deviceName = null,
        bool enableDeviceToken = false,
        CancellationToken cancellationToken = default) =>
        LoginAsync(profile, capabilities, account, password, otpCode, cancellationToken);

    Task LogoutAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        AuthSession session,
        CancellationToken cancellationToken = default);

    Task<DesktopAppPrivileges> ReadDesktopPrivilegesAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        AuthSession session,
        CancellationToken cancellationToken = default);
}
