using System.Collections.Concurrent;
using System.Text.Json;
using LanStash.Application.Appearance;
using LanStash.Application.Clipboard;
using LanStash.Application.Features.Files;
using LanStash.Application.Session;
using LanStash.Application.Transfers;
using LanStash.Domain.Auth;
using LanStash.Domain.Features.Chat;
using LanStash.Domain.Features.Containers;
using LanStash.Domain.Features.Downloads;
using LanStash.Domain.Features.Files;
using LanStash.Domain.Features.NasAdmin;
using LanStash.Domain.Features.Photos;
using LanStash.Domain.Features.VirtualMachines;
using LanStash.Domain.Storage;
using LanStash.Infrastructure.Discovery;
using LanStash.Infrastructure.Features.Auth;
using LanStash.Infrastructure.Features.Chat;
using LanStash.Infrastructure.Features.Containers;
using LanStash.Infrastructure.Features.Downloads;
using LanStash.Infrastructure.Features.Files;
using LanStash.Infrastructure.Features.NasAdmin;
using LanStash.Infrastructure.Features.Photos;
using LanStash.Infrastructure.Features.VirtualMachines;
using LanStash.Infrastructure.Recovery;
using LanStash.Infrastructure.Security;
using LanStash.Infrastructure.Transport;

namespace LanStash.App.Services;

/// <summary>
/// 应用内底部 Toast 通知语义级别。
/// </summary>
public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>
/// 应用内底部 Toast 通知载荷，支持可选动作按钮（如复制链接或打开文件夹）。
/// </summary>
public sealed record ToastNotification(
    string Message,
    ToastKind Kind = ToastKind.Info,
    string? ActionLabel = null,
    Action? OnAction = null);

/// <summary>
/// 持久化至 app-preferences.json 的本机通用偏好（不绑定任何 NAS 账号或凭据）。
/// </summary>
public sealed record AppPreferencesSnapshot(
    bool CloseToTrayEnabled = false,
    int DownloadChunkSizeMb = 16,
    string? DefaultDownloadDirectory = null,
    Dictionary<string, bool>? SidebarGroupExpanded = null,
    Dictionary<string, bool>? DisabledModules = null);

/// <summary>
/// Windows 客户端生产组合根：集中管理隔离数据路径、安全存储、受保护恢复存储、
/// 认证与多 NAS 会话协调器、各业务仓储、外观与通用偏好及应用内 Toast 总线。
/// </summary>
public sealed class AppRuntimeServices : IDisposable
{
    public static readonly int[] AllowedDownloadChunkSizesMb = [4, 8, 16, 32, 64];

    private static readonly JsonSerializerOptions PreferencesJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public static AppRuntimeServices Current { get; } = new();

    public string AppDataDirectory { get; }
    public string PreferencesPath { get; }
    public ICertificatePinStore CertificatePinStore { get; }
    public WindowsCertificateTrustHandler CertificateTrustHandler { get; }
    public AppearancePreferencesStore AppearanceStore { get; }
    public IProtectedRecoveryStore RecoveryStore { get; }
    public AppSessionCoordinator SessionCoordinator { get; }
    public IFileRepository FileRepository { get; }
    public IPhotosRepository PhotosRepository { get; }
    public IChatRepository ChatRepository { get; }
    public IDownloadStationRepository DownloadRepository { get; }
    public IContainerRepository ContainerRepository { get; }
    public INasAdminRepository NasAdminRepository { get; }
    public IVirtualMachineRepository VirtualMachineRepository { get; }
    public TransferCenter TransferCenter { get; }
    public FileClipboardService ClipboardService { get; }
    public RecentFilesStore RecentFiles { get; }
    public CloudDriveCoordinator CloudDrive { get; }

    public event EventHandler<ToastNotification>? ToastRequested;
    public event EventHandler? PreferencesChanged;
    public event EventHandler<int>? ChatUnreadCountChanged;

    private readonly object _preferencesGate = new();
    private readonly ConcurrentDictionary<Guid, int> _chatUnreadByProfile = new();
    private readonly DsmQuickConnectResolver _quickConnectResolver;
    private AppPreferencesSnapshot _preferences;

    public int ChatUnreadCount =>
        SessionCoordinator.ActiveWorkspace is { } active
            ? GetChatUnreadCount(active.SavedProfile.Id)
            : 0;

    public bool CloseToTrayEnabled
    {
        get
        {
            lock (_preferencesGate)
            {
                return _preferences.CloseToTrayEnabled;
            }
        }
        set
        {
            UpdatePreferences(p => p with { CloseToTrayEnabled = value });
        }
    }

    public int DownloadChunkSizeMb
    {
        get
        {
            lock (_preferencesGate)
            {
                return NormalizeChunkSize(_preferences.DownloadChunkSizeMb);
            }
        }
        set
        {
            var normalized = NormalizeChunkSize(value);
            UpdatePreferences(p => p with { DownloadChunkSizeMb = normalized });
        }
    }

    public string DefaultDownloadDirectory
    {
        get
        {
            lock (_preferencesGate)
            {
                return _preferences.DefaultDownloadDirectory ?? string.Empty;
            }
        }
        set
        {
            var normalized = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            UpdatePreferences(p => p with { DefaultDownloadDirectory = normalized });
        }
    }

    private AppRuntimeServices()
    {
        AppDataDirectory = AppPaths.ResolveDataDirectory();
        Directory.CreateDirectory(AppDataDirectory);
        PreferencesPath = Path.Combine(AppDataDirectory, "app-preferences.json");
        _preferences = LoadPreferences(PreferencesPath);

        CertificatePinStore = new FileCertificatePinStore(AppPaths.GetCertificatePinsPath(AppDataDirectory));
        CertificateTrustHandler = new WindowsCertificateTrustHandler(CertificatePinStore);
        AppearanceStore = new AppearancePreferencesStore(AppPaths.GetAppearancePath(AppDataDirectory));
        RecoveryStore = new WindowsProtectedRecoveryStore(AppPaths.GetRecoveryDirectory(AppDataDirectory));

        var profileStore = new FileProfileStore(AppPaths.GetProfilesPath(AppDataDirectory));
        var sessionStore = new DpapiSessionSecureStore(AppPaths.GetSessionsDirectory(AppDataDirectory));
        var passwordStore = new DpapiPasswordSecureStore(AppPaths.GetCredentialsDirectory(AppDataDirectory));
        var authRepository = new DsmAuthRepository(CreateApiClient);
        _quickConnectResolver = new DsmQuickConnectResolver();

        SessionCoordinator = new AppSessionCoordinator(
            profileStore,
            sessionStore,
            passwordStore,
            CertificatePinStore,
            authRepository,
            _quickConnectResolver);

        FileRepository = new DsmFileRepository(CreateApiClient);
        PhotosRepository = new DsmPhotosRepository(CreateApiClient);
        ChatRepository = new DsmChatRepository(CreateApiClient);
        DownloadRepository = new DsmDownloadRepository(CreateApiClient);
        ContainerRepository = new DsmContainerRepository(CreateApiClient);
        NasAdminRepository = new DsmNasAdminRepository(CreateApiClient);
        VirtualMachineRepository = new DsmVirtualMachineRepository(CreateApiClient);
        TransferCenter = new TransferCenter();
        ClipboardService = new FileClipboardService();
        RecentFiles = new RecentFilesStore(Path.Combine(AppDataDirectory, "recent-files.json"));
        CloudDrive = new CloudDriveCoordinator(AppPaths.GetCloudDriveConfigPath(AppDataDirectory));
    }

    public DsmApiClient CreateApiClient(NasProfile profile) =>
        new(CertificateTrustHandler, profile.Id, profile.EffectivePort, profile.PinnedCertificateSha256);

    /// <summary>
    /// 广播应用内底部 Toast 提示，可选附带一键操作按钮（如复制链接、在资源管理器中显示）。
    /// </summary>
    public void ShowToast(
        string message,
        ToastKind kind = ToastKind.Info,
        string? actionLabel = null,
        Action? onAction = null)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        ToastRequested?.Invoke(this, new ToastNotification(message, kind, actionLabel, onAction));
    }

    /// <summary>
    /// 查询指定 NAS 配置当前的 Synology Chat 未读消息数。
    /// </summary>
    public int GetChatUnreadCount(Guid profileId) =>
        profileId != Guid.Empty && _chatUnreadByProfile.TryGetValue(profileId, out var count) ? count : 0;

    /// <summary>
    /// 上报当前活动 NAS 的 Synology Chat 聚合未读消息数（兼容旧单参调用）。
    /// </summary>
    public void ReportChatUnreadCount(int count)
    {
        if (SessionCoordinator.ActiveWorkspace is { } active)
        {
            ReportChatUnreadCount(active.SavedProfile.Id, count);
        }
    }

    /// <summary>
    /// 按 NAS profileId 隔离上报 Synology Chat 聚合未读消息数，仅在对应 NAS 为当前活动工作区时刷新侧边栏未读徽章。
    /// </summary>
    public void ReportChatUnreadCount(Guid profileId, int count)
    {
        if (profileId == Guid.Empty)
        {
            return;
        }

        var normalized = Math.Max(0, count);
        var previous = GetChatUnreadCount(profileId);
        if (normalized == 0)
        {
            _chatUnreadByProfile.TryRemove(profileId, out _);
        }
        else
        {
            _chatUnreadByProfile[profileId] = normalized;
        }

        if (previous != normalized && SessionCoordinator.ActiveWorkspace?.SavedProfile.Id == profileId)
        {
            ChatUnreadCountChanged?.Invoke(this, normalized);
        }
    }

    /// <summary>
    /// 断开或登出指定 NAS 时清理其未读消息缓存，避免切换设备后残留旧徽章。
    /// </summary>
    public void ClearChatUnreadCount(Guid profileId)
    {
        if (profileId == Guid.Empty)
        {
            return;
        }

        if (_chatUnreadByProfile.TryRemove(profileId, out _))
        {
            ChatUnreadCountChanged?.Invoke(this, ChatUnreadCount);
        }
    }

    /// <summary>
    /// 获取当前生效的默认下载目录（未显式配置时自动回退至当前用户的 Downloads 目录）。
    /// </summary>
    public string GetEffectiveDownloadDirectory()
    {
        var configured = DefaultDownloadDirectory;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        var profileDir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profileDir))
        {
            return Path.Combine(profileDir, "Downloads");
        }

        return Path.Combine(AppDataDirectory, "downloads");
    }

    public bool GetSidebarGroupExpanded(string groupKey, bool defaultExpanded)
    {
        lock (_preferencesGate)
        {
            if (_preferences.SidebarGroupExpanded is { } map &&
                map.TryGetValue(groupKey, out var expanded))
            {
                return expanded;
            }

            return defaultExpanded;
        }
    }

    public void SetSidebarGroupExpanded(string groupKey, bool expanded)
    {
        UpdatePreferences(p =>
        {
            var next = p.SidebarGroupExpanded is null
                ? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, bool>(p.SidebarGroupExpanded, StringComparer.OrdinalIgnoreCase);
            next[groupKey] = expanded;
            return p with { SidebarGroupExpanded = next };
        }, notify: false);
    }

    public bool IsModuleEnabled(string moduleKey)
    {
        lock (_preferencesGate)
        {
            if (_preferences.DisabledModules is { } map &&
                map.TryGetValue(moduleKey, out var disabled))
            {
                return !disabled;
            }

            return true;
        }
    }

    public void SetModuleEnabled(string moduleKey, bool enabled)
    {
        UpdatePreferences(p =>
        {
            var next = p.DisabledModules is null
                ? new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, bool>(p.DisabledModules, StringComparer.OrdinalIgnoreCase);
            if (enabled)
            {
                next.Remove(moduleKey);
            }
            else
            {
                next[moduleKey] = true;
            }

            return p with { DisabledModules = next };
        });
    }

    /// <summary>
    /// 计算本机应用数据目录（含预览缓存与受保护配置）当前占用的总字节数。
    /// </summary>
    public long GetTotalAppDataSizeBytes()
    {
        if (!Directory.Exists(AppDataDirectory))
        {
            return 0;
        }

        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(AppDataDirectory, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch
                {
                    // 忽略已被并发移除或临时锁定的文件。
                }
            }
        }
        catch
        {
            return total;
        }

        return total;
    }

    public void Dispose()
    {
        TransferCenter.Dispose();
        _quickConnectResolver.Dispose();
    }

    private static int NormalizeChunkSize(int sizeMb) =>
        AllowedDownloadChunkSizesMb.Contains(sizeMb) ? sizeMb : 16;

    private void UpdatePreferences(Func<AppPreferencesSnapshot, AppPreferencesSnapshot> updater, bool notify = true)
    {
        AppPreferencesSnapshot snapshot;
        lock (_preferencesGate)
        {
            _preferences = updater(_preferences);
            snapshot = _preferences;
        }

        try
        {
            var json = JsonSerializer.Serialize(snapshot, PreferencesJsonOptions);
            AtomicTextFile.WriteAllText(PreferencesPath, json);
        }
        catch
        {
            // 偏好写盘失败不阻断当前交互。
        }

        if (notify)
        {
            PreferencesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private static AppPreferencesSnapshot LoadPreferences(string path)
    {
        if (!File.Exists(path))
        {
            return new AppPreferencesSnapshot();
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<AppPreferencesSnapshot>(File.ReadAllText(path), PreferencesJsonOptions);
            if (loaded is null)
            {
                return new AppPreferencesSnapshot();
            }

            return loaded with { DownloadChunkSizeMb = NormalizeChunkSize(loaded.DownloadChunkSizeMb) };
        }
        catch
        {
            return new AppPreferencesSnapshot();
        }
    }
}
