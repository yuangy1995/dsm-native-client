namespace LanStash.Domain;

public sealed record ApiCapability(
    string Name,
    string Path,
    int MinVersion,
    int MaxVersion,
    string RequestFormat)
{
    public int SelectVersion(int preferred) => Math.Clamp(preferred, MinVersion, MaxVersion);
}

public enum DsmErrorKind
{
    Unknown,
    InvalidAddress,
    InsecureAddress,
    InvalidQuickConnectId,
    QuickConnectNotFound,
    QuickConnectOffline,
    QuickConnectDirectUnavailable,
    QuickConnectServiceUnavailable,
    QuickConnectInvalidResponse,
    QuickConnectRelayDisabled,
    QuickConnectRelayUnavailable,
    QuickConnectIdentityMismatch,
    NetworkUnavailable,
    RequestTimeout,
}

public static class UserText
{
    public const string ResourcePrefix = "loc:";

    public static string Key(string resourceKey) => $"{ResourcePrefix}{resourceKey}";
}

public sealed class DsmException(
    string message,
    string recovery,
    int? code = null,
    bool authenticationFailure = false,
    DsmErrorKind kind = DsmErrorKind.Unknown) : Exception(message)
{
    public string Recovery { get; } = recovery;
    public int? Code { get; } = code;
    public bool AuthenticationFailure { get; } = authenticationFailure;
    public DsmErrorKind Kind { get; } = kind;
}

public enum DsmBinaryResponseFailure
{
    EmptyBody,
    UnexpectedMediaType,
    ResponseTooLarge,
}

public sealed class DsmBinaryResponseException(
    DsmBinaryResponseFailure failure,
    string message) : Exception(message)
{
    public DsmBinaryResponseFailure Failure { get; } = failure;
}

public sealed record DsmBinaryResponse(
    byte[] Bytes,
    string MediaType);

public sealed class DsmReadContractUnsupportedException() :
    NotSupportedException("The API client does not implement fixed-version read JSON calls.");

public interface IDsmApiClient
{
    bool CanUploadPackage => false;
    Task<System.Text.Json.Nodes.JsonObject> UploadPackageAsync(NasProfile profile, DsmSession session,
        ApiCapability capability, Stream source, long length, CancellationToken cancellationToken = default) =>
        Task.FromException<System.Text.Json.Nodes.JsonObject>(new NotSupportedException());
    bool CanConnectConsoleSocket => false;
    bool CanReadConsoleAssets => false;
    Task<VirtualMachineConsoleDocument> ReadConsoleAssetAsync(NasProfile profile, DsmSession session,
        VirtualMachineConsolePolicy policy, Uri resource, CancellationToken cancellationToken = default) =>
        Task.FromException<VirtualMachineConsoleDocument>(new NotSupportedException());
    Task<System.Net.WebSockets.WebSocket> ConnectConsoleSocketAsync(NasProfile profile, DsmSession session,
        VirtualMachineConsolePolicy policy, CancellationToken cancellationToken = default) =>
        Task.FromException<System.Net.WebSockets.WebSocket>(new NotSupportedException());
    bool CanReadConsoleDocument => false;
    Task<VirtualMachineConsoleDocument> ReadConsoleDocumentAsync(NasProfile profile, DsmSession session,
        VirtualMachineConsolePolicy policy, CancellationToken cancellationToken = default) =>
        Task.FromException<VirtualMachineConsoleDocument>(new NotSupportedException());
    IAsyncEnumerable<ChatRealtimeEvent> ObserveChatRealtimeAsync(NasProfile profile, DsmSession session,
        CancellationToken cancellationToken = default) => ChatRealtimeStreams.Empty(cancellationToken);

    Uri GetBaseUri(NasProfile profile);
    Task<IReadOnlyDictionary<string, ApiCapability>> DiscoverAsync(
        NasProfile profile,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<string, ApiCapability>> DiscoverAsync(
        NasProfile profile,
        DsmConnectionSource source,
        CancellationToken cancellationToken = default) =>
        DiscoverAsync(profile, cancellationToken);
    Task<DsmSession> LoginAsync(
        NasProfile profile,
        string password,
        string? otp,
        CancellationToken cancellationToken = default);
    Task<DsmSession> LoginAsync(
        NasProfile profile,
        string password,
        string? otp,
        DsmConnectionSource source,
        CancellationToken cancellationToken = default) =>
        LoginAsync(profile, password, otp, cancellationToken);
    Task<DsmSession> LoginAsync(
        NasProfile profile,
        string password,
        string? otp,
        DsmConnectionSource source,
        ApiCapability? authCapability,
        string? deviceId = null,
        CancellationToken cancellationToken = default) =>
        LoginAsync(profile, password, otp, source, cancellationToken);
    Task LogoutAsync(
        NasProfile profile,
        DsmSession session,
        CancellationToken cancellationToken = default);
    Task LogoutAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability? authCapability,
        CancellationToken cancellationToken = default) =>
        LogoutAsync(profile, session, cancellationToken);
    Task<System.Text.Json.Nodes.JsonObject> CallAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string method,
        IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken cancellationToken = default);

    // Photos 使用 JSON 业务参数、固定版本和独立媒体路径，不能复用文件扫描契约。
    Task<ISynologyPhotoPreviewCompletion> SubscribePhotoPreviewAsync(NasProfile profile, DsmSession session,
        long unitId, CancellationToken cancellationToken = default) =>
        Task.FromException<ISynologyPhotoPreviewCompletion>(new SynologyPhotoException(SynologyPhotoFailure.Unavailable));
    Task<SynologyPhotoWriteReceipt> UploadPhotoPreviewAsync(NasProfile profile, DsmSession session, ApiCapability capability,
        long unitId, SynologyPhotoConvertedPreview preview, CancellationToken cancellationToken = default) =>
        Task.FromResult(new SynologyPhotoWriteReceipt(SynologyPhotoWriteStatus.Rejected, Failure: SynologyPhotoFailure.Unavailable));
    Task<SynologyPhotoWriteReceipt> UploadPhotoConvertedMediaAsync(NasProfile profile, DsmSession session, ApiCapability capability,
        long unitId, SynologyPhotoConvertedPreview? preview, string? video, CancellationToken cancellationToken = default) =>
        Task.FromResult(new SynologyPhotoWriteReceipt(SynologyPhotoWriteStatus.Rejected, Failure: SynologyPhotoFailure.Unavailable));
    Task<SynologyPhotoWriteReceipt> UploadPhotoFaceAsync(NasProfile profile, DsmSession session, ApiCapability capability,
        long faceId, byte[] jpeg, CancellationToken cancellationToken = default) =>
        Task.FromResult(new SynologyPhotoWriteReceipt(SynologyPhotoWriteStatus.Rejected, Failure: SynologyPhotoFailure.Unavailable));
    Task<SynologyPhotoWriteReceipt> WritePhotoAsync(NasProfile profile, DsmSession session,
        ApiCapability capability, int requiredVersion, string method, IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken = default) => Task.FromResult(new SynologyPhotoWriteReceipt(SynologyPhotoWriteStatus.Rejected, Failure: SynologyPhotoFailure.Unavailable));
    Task<SynologyPhotoWriteReceipt> UploadPhotoAsync(NasProfile profile, DsmSession session,
        ApiCapability capability, SynologyPhotoUploadTransport upload, Stream source, IProgress<long>? progress = null,
        CancellationToken cancellationToken = default) => Task.FromResult(new SynologyPhotoWriteReceipt(SynologyPhotoWriteStatus.Rejected, Failure: SynologyPhotoFailure.Unavailable));
    Task<System.Text.Json.Nodes.JsonObject> CallPhotoJsonAsync(
        NasProfile profile, DsmSession session, ApiCapability capability, int requiredVersion,
        string method, IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken cancellationToken = default) =>
        Task.FromException<System.Text.Json.Nodes.JsonObject>(new SynologyPhotoException(SynologyPhotoFailure.Unavailable));
    Task<System.Text.Json.Nodes.JsonArray> CallPhotoArrayAsync(NasProfile profile, DsmSession session, ApiCapability capability,
        int requiredVersion, string method, CancellationToken cancellationToken = default) =>
        Task.FromException<System.Text.Json.Nodes.JsonArray>(new SynologyPhotoException(SynologyPhotoFailure.Unavailable));
    Task<byte[]> ReadPhotoThumbnailAsync(NasProfile profile, DsmSession session,
        SynologyPhotoThumbnail thumbnail, bool large, CancellationToken cancellationToken = default) =>
        Task.FromException<byte[]>(new SynologyPhotoException(SynologyPhotoFailure.Unavailable));
    Task<byte[]> ReadPhotoThumbnailSizeAsync(NasProfile profile, DsmSession session,
        SynologyPhotoThumbnail thumbnail, SynologyPhotoThumbnailSize size, CancellationToken cancellationToken = default) =>
        Task.FromException<byte[]>(new SynologyPhotoException(SynologyPhotoFailure.Unavailable));
    Task<IReadOnlyMediaSource> OpenPhotoMediaAsync(NasProfile profile, DsmSession session,
        SynologyPhotoMediaRequest request, CancellationToken cancellationToken = default) =>
        Task.FromException<IReadOnlyMediaSource>(new SynologyPhotoException(SynologyPhotoFailure.Unavailable));
    Task<SynologyPhotoBinaryResult> DownloadPhotoAsync(NasProfile profile, DsmSession session,
        SynologyPhotoMediaRequest request, string destination, long? expectedBytes, bool archive,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
        Task.FromException<SynologyPhotoBinaryResult>(new SynologyPhotoException(SynologyPhotoFailure.Unavailable));
    Task DownloadPhotoOriginalAsync(NasProfile profile, DsmSession session,
        SynologyPhotoMediaRequest request, string destination, long expectedBytes,
        IProgress<long>? progress = null, CancellationToken cancellationToken = default) =>
        Task.FromException(new SynologyPhotoException(SynologyPhotoFailure.Unavailable));

    /// <summary>
    /// 使用契约指定的固定版本执行只读调用，并要求 DSM 返回严格的对象型 JSON data。
    /// 旧测试替身默认不支持此窄契约，以免在未验证版本和响应形态时静默降级。
    /// 网卡 list v2 的已记录数组变体仅规整为 interfaces 对象，不放宽其他响应。
    /// </summary>
    Task<System.Text.Json.Nodes.JsonObject> CallReadJsonObjectAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        int requiredVersion,
        string method,
        IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken cancellationToken = default) =>
        Task.FromException<System.Text.Json.Nodes.JsonObject>(
            new DsmReadContractUnsupportedException());

    /// <summary>
    /// Chat 专用单附件 multipart 提交；不得以 File Station 上传能力替代。
    /// </summary>
    Task<ChatAttachmentUploadTransportResult> SendChatAttachmentAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        ChatAttachmentUploadRequest request,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ChatAttachmentUploadTransportResult(
            ChatAttachmentUploadTransportStatus.Unsupported,
            ErrorCategory: MutationErrorCategory.Unsupported,
            DiagnosticTag: "chat.attachment-send.unsupported"));

    /// <summary>
    /// Chat 专用附件另存为读取；仅把服务端二进制写入调用方提供的目标流。
    /// </summary>
    Task<ChatAttachmentContentReadResult> ReadChatAttachmentContentAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        ChatAttachmentContentReadRequest request,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new ChatAttachmentContentReadResult(
            ChatAttachmentContentReadStatus.Unsupported,
            BytesWritten: 0,
            DestinationWasCleared: false,
            ErrorCategory: MutationErrorCategory.Unsupported,
            DiagnosticTag: "chat.attachment-save.unsupported"));

    Task<FileShareLinkTransportResult> CreateFileShareLinkAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileShareLinkTransportResult(
            FileShareLinkTransportStatus.Unsupported,
            ErrorCategory: MutationErrorCategory.Unsupported,
            DiagnosticTag: "file.share.create.unsupported"));

    Task<FileShareLinkTransportResult> DeleteFileShareLinkAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string id,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileShareLinkTransportResult(
            FileShareLinkTransportStatus.Unsupported,
            ErrorCategory: MutationErrorCategory.Unsupported,
            DiagnosticTag: "file.share.delete.unsupported"));

    Task<FilePermissionTransportResult> CheckFileMutationPermissionAsync(
        NasProfile profile, DsmSession session, ApiCapability capability,
        string folderPath, string name,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FilePermissionTransportResult(
            FilePermissionTransportStatus.Unsupported,
            MutationErrorCategory.Unsupported,
            "file.mutation.permission.unsupported"));

    Task<FileMutationTransportResult> CreateFolderMutationAsync(
        NasProfile profile, DsmSession session, ApiCapability capability,
        string parentPath, string name,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileMutationTransportResult(
            FileMutationTransportStatus.Unsupported,
            MutationErrorCategory.Unsupported,
            "file.create-folder.unsupported"));

    Task<FileMutationTransportResult> RenameFileMutationAsync(
        NasProfile profile, DsmSession session, ApiCapability capability,
        string path, string newName,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileMutationTransportResult(
            FileMutationTransportStatus.Unsupported,
            MutationErrorCategory.Unsupported,
            "file.rename.unsupported"));

    Task<FileCopyMoveStartTransportResult> StartFileCopyMoveAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string sourcePath,
        string destinationDirectoryPath,
        bool removeSource,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileCopyMoveStartTransportResult(
            FileMutationTransportStatus.Unsupported,
            ErrorCategory: MutationErrorCategory.Unsupported,
            DiagnosticTag: "file.copy-move.unsupported"));

    Task<FileCopyMoveStartTransportResult> StartFileCopyMoveAsync(
        NasProfile profile, DsmSession session, ApiCapability capability,
        string sourcePath, string destinationDirectoryPath, bool removeSource, bool overwrite,
        CancellationToken cancellationToken = default) => overwrite
        ? Task.FromResult(new FileCopyMoveStartTransportResult(FileMutationTransportStatus.Unsupported,
            ErrorCategory: MutationErrorCategory.Unsupported))
        : StartFileCopyMoveAsync(profile, session, capability, sourcePath, destinationDirectoryPath, removeSource, cancellationToken);

    Task<FileCopyMoveTaskTransportResult> ReadFileCopyMoveStatusAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string taskId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileCopyMoveTaskTransportResult(
            FileCopyMoveTaskTransportStatus.Unsupported,
            MutationErrorCategory.Unsupported,
            "file.copy-move.status-unsupported"));

    Task<FileRecycleStartTransportResult> StartMoveToRecycleAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string sourcePath,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileRecycleStartTransportResult(
            FileMutationTransportStatus.Unsupported,
            ErrorCategory: MutationErrorCategory.Unsupported,
            DiagnosticTag: "file.recycle.move.unsupported"));

    Task<FileRecycleTaskTransportResult> ReadFileRecycleStatusAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string taskId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileRecycleTaskTransportResult(
            FileRecycleTaskTransportStatus.Unsupported,
            MutationErrorCategory.Unsupported,
            "file.recycle.status-unsupported"));

    Task<FileRecycleStartTransportResult> StartNonRecursiveFileDeleteAsync(
        NasProfile profile, DsmSession session, ApiCapability capability, string sourcePath,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileRecycleStartTransportResult(FileMutationTransportStatus.Unsupported,
            ErrorCategory: MutationErrorCategory.Unsupported, DiagnosticTag: "file.delete.unsupported"));

    Task<FileArchiveCompressionStartTransportResult> StartFileArchiveCompressionAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        IReadOnlyList<string> sourcePaths,
        string destinationPath,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileArchiveCompressionStartTransportResult(
            FileMutationTransportStatus.Unsupported,
            ErrorCategory: MutationErrorCategory.Unsupported,
            DiagnosticTag: "file.archive-compression.unsupported"));

    Task<FileArchiveCompressionStartTransportResult> StartFileArchiveCompressionAsync(
        NasProfile profile, DsmSession session, ApiCapability capability,
        IReadOnlyList<string> sourcePaths, string destinationPath, FileArchiveCompressionOptions options,
        CancellationToken cancellationToken = default) =>
        options == new FileArchiveCompressionOptions()
            ? StartFileArchiveCompressionAsync(profile, session, capability, sourcePaths, destinationPath, cancellationToken)
            : Task.FromResult(new FileArchiveCompressionStartTransportResult(FileMutationTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Unsupported, DiagnosticTag: "file.archive-compression.options-unsupported"));

    Task<FileArchiveCompressionTaskTransportResult> ReadFileArchiveCompressionStatusAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string taskId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileArchiveCompressionTaskTransportResult(
            FileArchiveCompressionTaskTransportStatus.Unsupported,
            MutationErrorCategory.Unsupported,
            "file.archive-compression.status-unsupported"));

    Task<FileArchiveCompressionStopTransportResult> StopFileArchiveCompressionAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string taskId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileArchiveCompressionStopTransportResult(
            FileMutationTransportStatus.Unsupported,
            MutationErrorCategory.Unsupported,
            "file.archive-compression.stop-unsupported"));

    Task<IReadOnlyList<FileArchiveExtractionListedItem>>
        ListFileArchiveExtractionItemsAsync(
            NasProfile profile,
            DsmSession session,
            ApiCapability capability,
            string sourcePath,
            CancellationToken cancellationToken = default) =>
        Task.FromException<IReadOnlyList<FileArchiveExtractionListedItem>>(
            new NotSupportedException(
                "The API client does not implement archive extraction listing."));

    Task<FileArchiveExtractionStartTransportResult> StartFileArchiveExtractionAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string sourcePath,
        string destinationFolder,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileArchiveExtractionStartTransportResult(
            FileMutationTransportStatus.Unsupported,
            ErrorCategory: MutationErrorCategory.Unsupported,
            DiagnosticTag: "file.archive-extraction.unsupported"));

    Task<IReadOnlyList<FileArchiveExtractionListedItem>> ListFileArchiveExtractionItemsAsync(
        NasProfile profile, DsmSession session, ApiCapability capability, string sourcePath,
        FileArchiveExtractionOptions options, CancellationToken cancellationToken = default) =>
        options == new FileArchiveExtractionOptions()
            ? ListFileArchiveExtractionItemsAsync(profile, session, capability, sourcePath, cancellationToken)
            : Task.FromException<IReadOnlyList<FileArchiveExtractionListedItem>>(new NotSupportedException());

    Task<FileArchiveExtractionStartTransportResult> StartFileArchiveExtractionAsync(
        NasProfile profile, DsmSession session, ApiCapability capability, string sourcePath, string destinationFolder,
        FileArchiveExtractionOptions options, CancellationToken cancellationToken = default) =>
        options == new FileArchiveExtractionOptions()
            ? StartFileArchiveExtractionAsync(profile, session, capability, sourcePath, destinationFolder, cancellationToken)
            : Task.FromResult(new FileArchiveExtractionStartTransportResult(FileMutationTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Unsupported));

    Task<FileArchiveExtractionTaskTransportResult> ReadFileArchiveExtractionStatusAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string taskId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileArchiveExtractionTaskTransportResult(
            FileArchiveExtractionTaskTransportStatus.Unsupported,
            MutationErrorCategory.Unsupported,
            "file.archive-extraction.status-unsupported"));

    Task<FileArchiveExtractionStopTransportResult> StopFileArchiveExtractionAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string taskId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileArchiveExtractionStopTransportResult(
            FileMutationTransportStatus.Unsupported,
            MutationErrorCategory.Unsupported,
            "file.archive-extraction.stop-unsupported"));

    Task<DsmBinaryResponse> ReadBinaryAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string method,
        IReadOnlyDictionary<string, string>? parameters,
        string acceptedMediaTypePrefix,
        int maximumBytes,
        CancellationToken cancellationToken = default) =>
        Task.FromException<DsmBinaryResponse>(
            new NotSupportedException("The API client does not implement bounded binary responses."));
    Task<DsmBinaryResponse> ReadFileStationDefaultBackgroundAsync(NasProfile profile, DsmSession session, string filename, int maximumBytes, CancellationToken token = default) =>
        Task.FromException<DsmBinaryResponse>(new NotSupportedException("file.theme.default.unsupported"));
    Task<FileStationThemeUploadTransportResult> UploadFileStationThemeImageAsync(NasProfile profile, DsmSession session, ApiCapability capability,
        FileStationThemeImageKind kind, string filename, ReadOnlyMemory<byte> content, CancellationToken token = default) =>
        Task.FromResult(new FileStationThemeUploadTransportResult(false, false, Error: MutationErrorCategory.Unsupported));
    Task<byte[]> ReadFileRangeAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string remotePath,
        long offset,
        long length,
        CancellationToken cancellationToken = default);

    Task<FileRangeReadResult> ReadFileRangeResultAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string remotePath,
        long offset,
        long length,
        string? expectedContentVersion = null,
        long? expectedTotalLength = null,
        CancellationToken cancellationToken = default) =>
        Task.FromException<FileRangeReadResult>(
            new NotSupportedException("The API client does not implement the strict file range contract."));

    Task StreamFolderArchiveAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string remotePath,
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> writeChunkAsync,
        CancellationToken cancellationToken = default) =>
        Task.FromException(new NotSupportedException(
            "The API client does not implement folder archive downloads."));

    Task StreamArchiveAsync(NasProfile profile, DsmSession session, ApiCapability capability, IReadOnlyList<string> remotePaths,
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> writeChunkAsync,
        CancellationToken cancellationToken = default) => remotePaths.Count == 1
            ? StreamFolderArchiveAsync(profile, session, capability, remotePaths[0], writeChunkAsync, cancellationToken)
            : Task.FromException(new NotSupportedException("The API client does not implement selection archive downloads."));

    Task<FileUploadTransportResult> UploadFileAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        FileUploadRequest request,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new FileUploadTransportResult(
            FileUploadTransportStatus.Unsupported,
            MutationErrorCategory.Unsupported,
            "file.upload.unsupported"));

    Task<DownloadTaskFileCreateTransportResult> CreateDownloadTaskFromFileAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        DownloadTaskFileCreateRequest request,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new DownloadTaskFileCreateTransportResult(
            DownloadTaskFileCreateTransportStatus.Unsupported,
            ErrorCategory: MutationErrorCategory.Unsupported,
            DiagnosticTag: "download-station.create.file.unsupported"));
}

/// <summary>
/// 固定用于 <c>SYNO.Chat.Post.create</c> v5 的单附件上传输入。
/// 调用方拥有并负责关闭 Content；传输层只读取该流一次。
/// </summary>
public sealed record ChatAttachmentUploadRequest(
    string ConversationId,
    string Message,
    string FileName,
    Stream Content,
    long Length);

public enum ChatAttachmentUploadTransportStatus
{
    Accepted,
    ConfirmedFailure,
    CancelledBeforeSubmission,
    CancellationRequestedAfterSubmission,
    SubmittedButUnverified,
    Unsupported,
}

/// <summary>
/// 单次 Chat 附件提交的传输事实。Accepted 仍须由仓储回读精确消息确认。
/// </summary>
public sealed record ChatAttachmentUploadTransportResult(
    ChatAttachmentUploadTransportStatus Status,
    string? CandidateMessageId = null,
    MutationErrorCategory? ErrorCategory = null,
    string? DiagnosticTag = null);

/// <summary>
/// 固定用于 <c>SYNO.Chat.Post.File.get</c> v2 的流式读取输入。
/// ExpectedLength 必须来自消息附件元数据；Destination 必须由调用方创建为初始为空的可写、
/// 可定位流，且调用方负责关闭。
/// </summary>
public sealed record ChatAttachmentContentReadRequest(
    string MessageId,
    Stream Destination,
    long ExpectedLength);
