using System.Text.Json;
using LanStash.Domain.Features.Files;
using LanStash.Domain.Storage;

namespace LanStash.Application.Features.Files;

public sealed record CloudDriveConfiguration(
    bool FeatureEnabled,
    int JournalFormatVersion,
    IReadOnlyList<CloudDriveMapping> Mappings)
{
    public const int CurrentJournalVersion = 10;
    public static CloudDriveConfiguration Default { get; } = new(false, CurrentJournalVersion, []);
}

/// <summary>
/// Windows Cloud Files 云盘配置与保护门禁协调器：
/// - 首次使用须在设置中显式启用并持久化；
/// - 逐映射分别授权编辑与删除；
/// - 保留 v10 日志格式校验，旧版本拒绝覆盖未知新格式。
/// </summary>
public sealed class CloudDriveCoordinator
{
    private readonly string _configPath;
    private CloudDriveConfiguration _config;

    public CloudDriveConfiguration Current => _config;

    /// <summary>
    /// 磁盘配置文件为更高日志版本（&gt; v10）时置为只读保护，拒绝覆盖写回以免破坏新版数据。
    /// </summary>
    public bool IsReadOnlyFutureFormat { get; }

    public CloudDriveCoordinator(string configPath)
    {
        _configPath = configPath;
        (_config, IsReadOnlyFutureFormat) = Load(configPath);
    }

    public void SetFeatureEnabled(bool enabled)
    {
        _config = _config with { FeatureEnabled = enabled };
        Save();
    }

    public CloudDriveMapping AddMapping(
        Guid profileId,
        string account,
        string remoteFolderPath,
        string localSyncRootPath)
    {
        if (!_config.FeatureEnabled)
        {
            throw new InvalidOperationException("Cloud Files must be explicitly enabled before adding mappings.");
        }

        var mapping = new CloudDriveMapping(
            Guid.NewGuid(),
            profileId,
            account,
            FileBrowserController.NormalizePath(remoteFolderPath),
            Path.GetFullPath(localSyncRootPath),
            IsEnabled: true,
            AllowEditing: false,
            AllowDeletion: false,
            IsPaused: false);

        var updated = _config.Mappings.Concat([mapping]).ToArray();
        _config = _config with { Mappings = updated };
        Save();
        return mapping;
    }

    public void UpdatePermissions(Guid mappingId, bool allowEditing, bool allowDeletion)
    {
        var updated = _config.Mappings
            .Select(m => m.Id == mappingId ? m with { AllowEditing = allowEditing, AllowDeletion = allowDeletion } : m)
            .ToArray();
        _config = _config with { Mappings = updated };
        Save();
    }

    public void SetPausedForProfile(Guid profileId, bool paused)
    {
        var updated = _config.Mappings
            .Select(m => m.ProfileId == profileId ? m with { IsPaused = paused } : m)
            .ToArray();
        _config = _config with { Mappings = updated };
        Save();
    }

    public void RemoveMapping(Guid mappingId)
    {
        // 移除本地映射绝不删除 NAS 远端文件。
        var updated = _config.Mappings.Where(m => m.Id != mappingId).ToArray();
        _config = _config with { Mappings = updated };
        Save();
    }

    private void Save()
    {
        if (IsReadOnlyFutureFormat)
        {
            return;
        }

        var json = JsonSerializer.Serialize(_config, new JsonSerializerOptions { WriteIndented = true });
        AtomicTextFile.WriteAllText(_configPath, json);
    }

    private static (CloudDriveConfiguration Config, bool IsFutureFormat) Load(string path)
    {
        if (!File.Exists(path))
        {
            return (CloudDriveConfiguration.Default, false);
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<CloudDriveConfiguration>(File.ReadAllText(path));
            if (loaded is null)
            {
                return (CloudDriveConfiguration.Default, false);
            }

            if (loaded.JournalFormatVersion > CloudDriveConfiguration.CurrentJournalVersion)
            {
                // 拒绝覆盖未知新格式，保留原文件内容进入只读保护模式。
                return (CloudDriveConfiguration.Default, true);
            }

            return (loaded, false);
        }
        catch
        {
            return (CloudDriveConfiguration.Default, false);
        }
    }
}
