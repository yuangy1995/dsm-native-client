namespace LanStash.Domain.Common;

/// <summary>
/// 与 macOS DsmCore.AppErrorCategory 对齐的统一错误分类。
/// </summary>
public enum AppErrorCategory
{
    NetworkUnavailable,
    Timeout,
    TlsUntrusted,
    TlsCertificateChanged,
    AuthenticationRequired,
    OtpRequired,
    PermissionDenied,
    ApiUnavailable,
    VersionUnsupported,
    NotFound,
    Conflict,
    LocalStorageFull,
    RemoteStorageFull,
    ServerBusy,
    PartialFailure,
    Cancelled,
    InvalidResponse,
    Unknown,
}

/// <summary>
/// 面向领域与界面的结构化异常，不向用户暴露技术细节或敏感凭据。
/// </summary>
public sealed class AppErrorException : Exception
{
    public AppErrorCategory Category { get; }
    public bool IsRetryable { get; }
    public string SafeMessageKey { get; }
    public int? DsmCode { get; }
    public int? HttpStatus { get; }
    public Guid RequestId { get; }

    public AppErrorException(
        AppErrorCategory category,
        bool isRetryable,
        string safeMessageKey,
        int? dsmCode = null,
        int? httpStatus = null,
        Guid? requestId = null,
        Exception? innerException = null)
        : base(safeMessageKey, innerException)
    {
        Category = category;
        IsRetryable = isRetryable;
        SafeMessageKey = safeMessageKey;
        DsmCode = dsmCode;
        HttpStatus = httpStatus;
        RequestId = requestId ?? Guid.NewGuid();
    }
}
