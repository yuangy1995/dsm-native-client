using LanStash.Domain.Auth;
using LanStash.Domain.Common;

namespace LanStash.Domain.Features.Files;

public interface IFileRepository
{
    Task<FileServiceInfo> GetServiceInfoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<FileListPage> ListSharesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        int offset = 0, int limit = 500, bool descending = false, CancellationToken ct = default);

    Task<FileListPage> ListFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string folderPath, int offset = 0, int limit = 500,
        FileSortField sortBy = FileSortField.Name, bool descending = false,
        string fileType = "all", CancellationToken ct = default);

    Task<IReadOnlyList<FileItem>> GetInfoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, CancellationToken ct = default);

    Task<byte[]?> GetThumbnailAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string path, string size = "medium", CancellationToken ct = default);

    Task<Stream> OpenDownloadStreamAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, string mode = "download",
        long? rangeStart = null, long? rangeEnd = null, CancellationToken ct = default);

    /// <summary>
    /// 通过 SYNO.FileStation.Download 多路径接口流式下载 ZIP 归档。
    /// </summary>
    Task<Stream> OpenDownloadZipStreamAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, CancellationToken ct = default);

    Task<MutationResult> UploadFileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string destinationFolderPath, string fileName, Stream content,
        string overwrite = "false", bool createParents = true, CancellationToken ct = default);

    Task<MutationResult> CreateFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string parentFolderPath, string folderName, bool forceParent = false, CancellationToken ct = default);

    Task<MutationResult> RenameAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string path, string newName, CancellationToken ct = default);

    Task<MutationResult> CopyOrMoveAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> sourcePaths, string destinationFolderPath,
        bool removeSource, bool overwrite, CancellationToken ct = default);

    Task<MutationResult> DeleteAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, bool recursive = true, CancellationToken ct = default);

    /// <summary>
    /// 列出指定共享文件夹或全部可见共享文件夹下的 #recycle 回收站条目。
    /// </summary>
    Task<IReadOnlyList<FileItem>> ListRecycleItemsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string? sharePath = null, CancellationToken ct = default);

    /// <summary>
    /// 从回收站还原文件或文件夹（固定 CopyMove v3，remove_src=true，overwrite=false，带回读校验）。
    /// </summary>
    Task<MutationResult> RestoreFromRecycleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> recyclePaths, string destinationPath, CancellationToken ct = default);

    Task<string> StartSearchAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        FileSearchQuery query, CancellationToken ct = default);

    Task<FileSearchPage> PollSearchAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, int offset = 0, int limit = 200, CancellationToken ct = default);

    Task StopAndCleanSearchAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, CancellationToken ct = default);

    /// <summary>
    /// 执行完整 4 步高级搜索（start -> 轮询 list -> 分页读取 -> finally 独立 stop/clean）。
    /// </summary>
    Task<FileSearchResult> SearchFilesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        FileSearchQuery query, int maxResults = 1000, CancellationToken ct = default);

    Task<DirectorySizeSnapshot> ComputeDirectorySizeAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, CancellationToken ct = default);

    Task<string?> ComputeFileMd5Async(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string filePath, CancellationToken ct = default);

    Task<IReadOnlyList<FileFavoriteItem>> ListFavoritesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> AddFavoriteAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string path, string name, CancellationToken ct = default);

    Task<MutationResult> RemoveFavoriteAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string path, CancellationToken ct = default);

    Task<IReadOnlyList<FileBackgroundTaskItem>> ListBackgroundTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> StopOrCleanBackgroundTaskAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string taskId, bool clean, CancellationToken ct = default);

    Task<MutationResult> ClearFinishedBackgroundTasksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> taskIds, CancellationToken ct = default);

    Task<IReadOnlyList<FileShareLinkItem>> ListShareLinksAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<FileShareLinkItem?> CreateShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> paths, string? password = null, string? dateExpired = null,
        bool enableUpload = false, CancellationToken ct = default);

    Task<FileShareLinkItem?> CreateShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        CreateShareLinkOptions options, CancellationToken ct = default);

    Task<MutationResult> UpdateShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        UpdateShareLinkRequest request, CancellationToken ct = default);

    Task<MutationResult> DeleteShareLinkAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string linkId, CancellationToken ct = default);

    Task<MutationResult> CompressAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        IReadOnlyList<string> sourcePaths, string destinationArchivePath,
        string format = "zip", string level = "moderate", string? password = null, CancellationToken ct = default);

    Task<MutationResult> CompressAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        CompressOptions options, CancellationToken ct = default);

    Task<IReadOnlyList<ArchiveEntryItem>> ListArchiveEntriesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string archivePath, string? password = null, CancellationToken ct = default);

    Task<IReadOnlyList<ArchiveEntryItem>> ListArchiveEntriesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string archivePath, string? password, string? codepage, int? itemId = null, CancellationToken ct = default);

    Task<MutationResult> ExtractArchiveAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string archivePath, string destinationFolderPath,
        bool overwrite = false, bool createSubfolder = true,
        IReadOnlyList<int>? itemIds = null, string? password = null, CancellationToken ct = default);

    Task<MutationResult> ExtractArchiveAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        ExtractArchiveOptions options, CancellationToken ct = default);

    Task<FileAclSnapshot> ReadPermissionsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string realPath, CancellationToken ct = default);

    Task<AclSelfDeniedResult> CheckAclSelfDeniedAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        FilePermissionWriteRequest request, CancellationToken ct = default);

    Task<MutationResult> SetFilePermissionsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        FilePermissionWriteRequest request, CancellationToken ct = default);

    Task<IReadOnlyList<FileItem>> ListVirtualFoldersAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string type, CancellationToken ct = default);

    Task<MountListSnapshot> ListMountsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> MountRemoteFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        RemoteMountRequest request, CancellationToken ct = default);

    Task<MutationResult> UnmountRemoteFolderAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string mountPoint, CancellationToken ct = default);

    Task<MutationResult> MountIsoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string isoPath, string mountPoint, bool autoMount = false, CancellationToken ct = default);

    Task<MutationResult> UnmountIsoAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string mountPoint, CancellationToken ct = default);

    Task<IReadOnlyList<VfsProtocolItem>> ListVfsProtocolsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<IReadOnlyList<VfsProfileItem>> ListVfsProfilesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> ConnectVfsProfileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string profileId, bool force = false, CancellationToken ct = default);

    Task<MutationResult> DisconnectVfsProfileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string connectionId, CancellationToken ct = default);

    Task<MutationResult> CreateVfsProfileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        VfsProfileCreateRequest request, CancellationToken ct = default);

    Task<MutationResult> DeleteVfsProfileAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string profileId, CancellationToken ct = default);

    Task<FileStationSettingsSnapshot> ReadSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct = default);

    Task<MutationResult> UpdateFileStationSettingsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        FileStationSettingsUpdate update, CancellationToken ct = default);

    Task<IReadOnlyList<BandwidthRuleItem>> ListBandwidthRulesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        string ownerType = "local_user", int offset = 0, int limit = 500, CancellationToken ct = default);

    Task<MutationResult> UpdateBandwidthRuleAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session,
        BandwidthRuleUpdate update, CancellationToken ct = default);
}
