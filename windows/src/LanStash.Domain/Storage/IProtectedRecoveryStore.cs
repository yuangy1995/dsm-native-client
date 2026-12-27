namespace LanStash.Domain.Storage;

/// <summary>
/// 受保护恢复记录的作用域分区，按业务模块严格隔离存储目录与加密熵。
/// </summary>
public enum RecoveryScope
{
    CrossNas,
    PhotosUpload,
    PhotosManagement,
    DownloadActions,
    NasManagement,
}

/// <summary>
/// 读取恢复记录时发现损坏、篡改、越界或无法解密的持久化文件时抛出的异常。
/// 实现层必须原样保留损坏文件供人工排查，严禁静默删除或覆盖。
/// </summary>
public sealed class RecoveryStoreCorruptException : IOException
{
    public RecoveryScope Scope { get; }
    public string RecordKey { get; }
    public string PreservedFilePath { get; }

    public RecoveryStoreCorruptException(
        RecoveryScope scope,
        string recordKey,
        string preservedFilePath,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        Scope = scope;
        RecordKey = recordKey;
        PreservedFilePath = preservedFilePath;
    }
}

/// <summary>
/// 某个恢复分区的只读巡检结果。
/// </summary>
public sealed record RecoveryScopeInspection(
    RecoveryScope Scope,
    IReadOnlyList<string> ValidKeys,
    IReadOnlyList<string> CorruptFilePaths)
{
    public bool HasCorruptFiles => CorruptFilePaths.Count > 0;
}

/// <summary>
/// DPAPI 受保护的原子 JSON 恢复记录存储契约（遵循 WINDOWS_DEVELOPMENT_GUIDE_ZH.md §5.3）。
/// </summary>
public interface IProtectedRecoveryStore
{
    /// <summary>
    /// 原子加密保存指定作用域下的一条恢复记录；写入失败时原文件不受损且绝不落盘明文。
    /// </summary>
    Task SaveAsync<T>(
        RecoveryScope scope,
        string recordKey,
        T record,
        CancellationToken cancellationToken = default)
        where T : notnull;

    /// <summary>
    /// 读取并解密单条恢复记录；记录不存在返回 default，遇到损坏文件保留原件并抛出 RecoveryStoreCorruptException。
    /// </summary>
    Task<T?> LoadAsync<T>(
        RecoveryScope scope,
        string recordKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 读取并解密指定作用域下的全部恢复记录；任意记录损坏时保留全部文件并抛出 RecoveryStoreCorruptException。
    /// </summary>
    Task<IReadOnlyDictionary<string, T>> LoadAllAsync<T>(
        RecoveryScope scope,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 删除已确认完成的恢复记录（记录不存在时静默成功）。
    /// </summary>
    Task DeleteAsync(
        RecoveryScope scope,
        string recordKey,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 列出指定作用域下当前存在的记录键名。
    /// </summary>
    Task<IReadOnlyList<string>> ListKeysAsync(
        RecoveryScope scope,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 只读巡检指定作用域，区分可读记录与损坏文件且不修改任何磁盘文件。
    /// </summary>
    Task<RecoveryScopeInspection> InspectScopeAsync(
        RecoveryScope scope,
        CancellationToken cancellationToken = default);
}
