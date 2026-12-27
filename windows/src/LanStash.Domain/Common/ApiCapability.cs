namespace LanStash.Domain.Common;

public enum DsmRequestFormat
{
    Form,
    Json,
}

/// <summary>
/// 单个 DSM API 的能力发现条目，对齐 SYNO.API.Info 响应结构。
/// </summary>
public sealed record ApiCapability(
    string Name,
    string Path,
    int MinVersion,
    int MaxVersion,
    DsmRequestFormat RequestFormat,
    int? SelectedVersion = null,
    bool Verified = false)
{
    public ApiCapability SelectVersion(int minSupported, int maxSupported)
    {
        var lower = Math.Max(MinVersion, minSupported);
        var upper = Math.Min(MaxVersion, maxSupported);
        if (lower > upper)
        {
            throw new AppErrorException(
                AppErrorCategory.VersionUnsupported,
                isRetryable: false,
                safeMessageKey: "ErrorVersionUnsupported");
        }

        return this with { SelectedVersion = upper };
    }

    public bool SupportsVersion(int version) => version >= MinVersion && version <= MaxVersion;
}

/// <summary>
/// 当前连接的能力集合，按 API 名称索引。
/// </summary>
public sealed class CapabilitySet
{
    private readonly IReadOnlyDictionary<string, ApiCapability> _values;

    public static CapabilitySet Empty { get; } = new(new Dictionary<string, ApiCapability>(StringComparer.Ordinal));

    public CapabilitySet(IReadOnlyDictionary<string, ApiCapability> values)
    {
        _values = new Dictionary<string, ApiCapability>(values, StringComparer.Ordinal);
    }

    public int Count => _values.Count;

    public ApiCapability? this[string apiName] =>
        _values.TryGetValue(apiName, out var capability) ? capability : null;

    public bool TryFind(string apiName, out ApiCapability capability) =>
        _values.TryGetValue(apiName, out capability!);

    public ApiCapability Require(string apiName, int minSupported, int maxSupported)
    {
        if (!_values.TryGetValue(apiName, out var capability))
        {
            throw new AppErrorException(
                AppErrorCategory.ApiUnavailable,
                isRetryable: false,
                safeMessageKey: "ErrorApiUnavailable");
        }

        return capability.SelectVersion(minSupported, maxSupported);
    }

    public IReadOnlyList<ApiCapability> All =>
        _values.Values.OrderBy(static c => c.Name, StringComparer.Ordinal).ToArray();
}
