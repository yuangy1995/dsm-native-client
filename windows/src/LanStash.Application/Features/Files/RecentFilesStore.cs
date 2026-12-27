using System.Text.Json;
using LanStash.Domain.Features.Files;
using LanStash.Domain.Storage;

namespace LanStash.Application.Features.Files;

/// <summary>
/// 按 NAS ProfileId 隔离的“最近访问文件”持久化存储；
/// 支持跨标签页与跨视图实例共享，避免切换页面后丢失最近访问记录。
/// </summary>
public sealed class RecentFilesStore
{
    public const int MaxItemsPerProfile = 50;

    private readonly object _sync = new();
    private readonly string? _storagePath;
    private readonly Dictionary<Guid, List<FileItem>> _byProfile;

    public event EventHandler<Guid>? Changed;

    public RecentFilesStore(string? storagePath = null)
    {
        _storagePath = string.IsNullOrWhiteSpace(storagePath) ? null : storagePath;
        _byProfile = Load(_storagePath);
    }

    public IReadOnlyList<FileItem> GetItems(Guid profileId)
    {
        lock (_sync)
        {
            return _byProfile.TryGetValue(profileId, out var list)
                ? list.ToArray()
                : [];
        }
    }

    public void Record(Guid profileId, FileItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (string.IsNullOrWhiteSpace(item.Path))
        {
            return;
        }

        lock (_sync)
        {
            if (!_byProfile.TryGetValue(profileId, out var list))
            {
                list = [];
                _byProfile[profileId] = list;
            }

            list.RemoveAll(r => string.Equals(r.Path, item.Path, StringComparison.Ordinal));
            list.Insert(0, item);
            if (list.Count > MaxItemsPerProfile)
            {
                list.RemoveRange(MaxItemsPerProfile, list.Count - MaxItemsPerProfile);
            }

            SaveLocked();
        }

        Changed?.Invoke(this, profileId);
    }

    public bool Remove(Guid profileId, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var removed = false;
        lock (_sync)
        {
            if (_byProfile.TryGetValue(profileId, out var list))
            {
                removed = list.RemoveAll(r => string.Equals(r.Path, path, StringComparison.Ordinal)) > 0;
                if (removed)
                {
                    SaveLocked();
                }
            }
        }

        if (removed)
        {
            Changed?.Invoke(this, profileId);
        }

        return removed;
    }

    public void Clear(Guid profileId)
    {
        lock (_sync)
        {
            if (_byProfile.Remove(profileId))
            {
                SaveLocked();
            }
        }

        Changed?.Invoke(this, profileId);
    }

    public Task ClearAsync(Guid profileId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Clear(profileId);
        return Task.CompletedTask;
    }

    private void SaveLocked()
    {
        if (_storagePath is null)
        {
            return;
        }

        try
        {
            var payload = new Dictionary<string, List<FileItem>>(StringComparer.Ordinal);
            foreach (var pair in _byProfile)
            {
                if (pair.Value.Count > 0)
                {
                    payload[pair.Key.ToString("D")] = pair.Value;
                }
            }

            var json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
            AtomicTextFile.WriteAllText(_storagePath, json);
        }
        catch
        {
            // 持久化失败不破坏内存状态，避免阻断文件浏览主流程。
        }
    }

    private static Dictionary<Guid, List<FileItem>> Load(string? path)
    {
        var result = new Dictionary<Guid, List<FileItem>>();
        if (path is null || !File.Exists(path))
        {
            return result;
        }

        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, List<FileItem>>>(File.ReadAllText(path));
            if (raw is null)
            {
                return result;
            }

            foreach (var pair in raw)
            {
                if (Guid.TryParse(pair.Key, out var profileId) && pair.Value is { Count: > 0 })
                {
                    result[profileId] = pair.Value.Take(MaxItemsPerProfile).ToList();
                }
            }
        }
        catch
        {
            // 历史文件损坏时返回空集合，避免启动异常。
        }

        return result;
    }
}
