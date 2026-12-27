using LanStash.Application.Session;
using LanStash.Application.Transfers;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;

namespace LanStash.Application.Features.Files;

/// <summary>
/// File Station 核心交互与跨 NAS 编排控制器：
/// - 维护路径栈（后退 / 前进 / 上级）、视图模式、排序、分组、多选与可持久化最近访问；
/// - 编排单文件/多文件/递归目录上传下载、多选 ZIP 流式下载、事务性临时落盘防损坏；
/// - 编排跨 NAS 文件/目录复制与经 100% 回读核验后才允许删源的跨 NAS 移动；
/// - 全部异步结果均通过 WorkspaceOwnerLease 校验，防止切号后污染新工作区。
/// </summary>
public sealed class FileBrowserController
{
    private readonly IFileRepository _fileRepository;
    private readonly TransferCenter _transferCenter;
    private readonly RecentFilesStore _recentStore;
    private readonly Stack<string> _backHistory = new();
    private readonly Stack<string> _forwardHistory = new();
    private Guid _activeProfileId = Guid.Empty;

    public FileBrowserController(IFileRepository fileRepository, TransferCenter transferCenter)
        : this(fileRepository, transferCenter, null)
    {
    }

    public FileBrowserController(
        IFileRepository fileRepository,
        TransferCenter transferCenter,
        RecentFilesStore? recentStore)
    {
        _fileRepository = fileRepository ?? throw new ArgumentNullException(nameof(fileRepository));
        _transferCenter = transferCenter ?? throw new ArgumentNullException(nameof(transferCenter));
        _recentStore = recentStore ?? new RecentFilesStore();
    }

    public string CurrentPath { get; private set; } = "/";
    public FileViewMode ViewMode { get; set; } = FileViewMode.Grid;
    public FileSortField SortField { get; set; } = FileSortField.Name;
    public bool SortDescending { get; set; }
    public FileGroupingMode GroupingMode { get; set; } = FileGroupingMode.None;
    public bool CanGoBack => _backHistory.Count > 0;
    public bool CanGoForward => _forwardHistory.Count > 0;
    public bool CanGoUp => CurrentPath != "/";
    public IReadOnlyList<FileItem> RecentItems => _recentStore.GetItems(_activeProfileId);

    public async Task<IReadOnlyList<FileItem>> LoadDirectoryAsync(
        ConnectedWorkspaceContext workspace,
        string path,
        bool pushHistory = true,
        CancellationToken ct = default)
    {
        var normalized = NormalizePath(path);
        var previousPath = CurrentPath;

        var page = normalized == "/"
            ? await _fileRepository.ListSharesAsync(
                workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                descending: SortDescending, ct: ct).ConfigureAwait(false)
            : await _fileRepository.ListFolderAsync(
                workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                normalized, sortBy: SortField, descending: SortDescending, ct: ct).ConfigureAwait(false);

        if (!workspace.Lease.IsCurrent)
        {
            return [];
        }

        _activeProfileId = workspace.Owner.ProfileId;
        if (pushHistory && !string.Equals(previousPath, normalized, StringComparison.Ordinal))
        {
            _backHistory.Push(previousPath);
            _forwardHistory.Clear();
        }

        CurrentPath = normalized;
        return ApplySort(page.Items);
    }

    public async Task<IReadOnlyList<FileItem>> GoBackAsync(ConnectedWorkspaceContext workspace, CancellationToken ct = default)
    {
        if (_backHistory.Count == 0)
        {
            return await LoadDirectoryAsync(workspace, CurrentPath, pushHistory: false, ct).ConfigureAwait(false);
        }

        var prev = _backHistory.Pop();
        var current = CurrentPath;
        var items = await LoadDirectoryAsync(workspace, prev, pushHistory: false, ct).ConfigureAwait(false);
        if (workspace.Lease.IsCurrent && !string.Equals(current, prev, StringComparison.Ordinal))
        {
            _forwardHistory.Push(current);
        }

        return items;
    }

    public async Task<IReadOnlyList<FileItem>> GoForwardAsync(ConnectedWorkspaceContext workspace, CancellationToken ct = default)
    {
        if (_forwardHistory.Count == 0)
        {
            return await LoadDirectoryAsync(workspace, CurrentPath, pushHistory: false, ct).ConfigureAwait(false);
        }

        var next = _forwardHistory.Pop();
        var current = CurrentPath;
        var items = await LoadDirectoryAsync(workspace, next, pushHistory: false, ct).ConfigureAwait(false);
        if (workspace.Lease.IsCurrent && !string.Equals(current, next, StringComparison.Ordinal))
        {
            _backHistory.Push(current);
        }

        return items;
    }

    public Task<IReadOnlyList<FileItem>> GoUpAsync(ConnectedWorkspaceContext workspace, CancellationToken ct = default)
    {
        var parent = GetParentPath(CurrentPath);
        return LoadDirectoryAsync(workspace, parent, pushHistory: true, ct);
    }

    public void RecordRecent(FileItem item) => _recentStore.Record(_activeProfileId, item);

    public void RecordRecent(Guid profileId, FileItem item)
    {
        _activeProfileId = profileId;
        _recentStore.Record(profileId, item);
    }

    public IReadOnlyList<FileItem> GetRecentItems(Guid profileId) => _recentStore.GetItems(profileId);

    public bool RemoveRecentItem(string path, Guid? profileId = null) =>
        _recentStore.Remove(profileId ?? _activeProfileId, path);

    public Task ClearRecentAsync(Guid? profileId = null, CancellationToken ct = default) =>
        _recentStore.ClearAsync(profileId ?? _activeProfileId, ct);

    /// <summary>
    /// 按当前 SortField（Name / Size / Type[Kind] / ModifiedTime / Owner）与 SortDescending 排序（文件夹优先）。
    /// </summary>
    public IReadOnlyList<FileItem> ApplySort(IEnumerable<FileItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var ordered = items.OrderByDescending(static i => i.IsDirectory);
        ordered = (SortField, SortDescending) switch
        {
            (FileSortField.Size, false) => ordered.ThenBy(static i => i.Size).ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase),
            (FileSortField.Size, true) => ordered.ThenByDescending(static i => i.Size).ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase),
            (FileSortField.ModifiedTime, false) => ordered.ThenBy(static i => i.Time?.ModifiedTime ?? 0).ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase),
            (FileSortField.ModifiedTime, true) => ordered.ThenByDescending(static i => i.Time?.ModifiedTime ?? 0).ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase),
            (FileSortField.Type, false) => ordered.ThenBy(static i => i.FileType ?? i.Extension, StringComparer.OrdinalIgnoreCase).ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase),
            (FileSortField.Type, true) => ordered.ThenByDescending(static i => i.FileType ?? i.Extension, StringComparer.OrdinalIgnoreCase).ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase),
            (FileSortField.Owner, false) => ordered.ThenBy(static i => i.Owner?.User ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase),
            (FileSortField.Owner, true) => ordered.ThenByDescending(static i => i.Owner?.User ?? string.Empty, StringComparer.OrdinalIgnoreCase).ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase),
            (_, true) => ordered.ThenByDescending(static i => i.Name, StringComparer.OrdinalIgnoreCase),
            _ => ordered.ThenBy(static i => i.Name, StringComparer.OrdinalIgnoreCase),
        };
        return ordered.ToArray();
    }

    /// <summary>
    /// 按当前 GroupingMode（None / Type / Date / Size）与排序规则分组文件列表。
    /// </summary>
    public IReadOnlyList<FileItemGroup> ApplySortAndGroup(IEnumerable<FileItem> items, DateTimeOffset? now = null)
    {
        var sorted = ApplySort(items);
        if (GroupingMode == FileGroupingMode.None)
        {
            return sorted.Count == 0 ? [] : [new FileItemGroup("All", sorted)];
        }

        var reference = now ?? DateTimeOffset.UtcNow;
        var grouped = GroupingMode switch
        {
            FileGroupingMode.Type => sorted.GroupBy(ClassifyGroupType),
            FileGroupingMode.Date => sorted.GroupBy(i => ClassifyGroupDate(i, reference)),
            FileGroupingMode.Size => sorted.GroupBy(ClassifyGroupSize),
            _ => sorted.GroupBy(static _ => "All"),
        };

        return grouped
            .Select(g => new FileItemGroup(g.Key, g.ToArray()))
            .ToArray();
    }

    /// <summary>
    /// 事务性下载：先流式写入 .lanstash.part 临时文件，完整落盘后再原子重命名到目标路径。
    /// </summary>
    public async Task DownloadToFileAsync(
        ConnectedWorkspaceContext workspace,
        IReadOnlyList<FileItem> items,
        string localDestinationPath)
    {
        var displayName = items.Count == 1 ? items[0].Name : $"{items[0].Name} (+{items.Count - 1})";
        var totalBytes = items.Sum(static i => i.Size);
        var (task, token) = _transferCenter.Enqueue(
            workspace.Owner,
            TransferTaskKind.Download,
            displayName,
            items[0].Path,
            localDestinationPath,
            totalBytes);

        var tempPath = $"{localDestinationPath}.{Guid.NewGuid():N}.lanstash.part";
        try
        {
            await using var remoteStream = await _fileRepository.OpenDownloadStreamAsync(
                workspace.ActiveConnectionProfile,
                workspace.Capabilities,
                workspace.Session,
                items.Select(static i => i.Path).ToArray(),
                "download",
                ct: token).ConfigureAwait(false);

            await WriteStreamAtomicallyAsync(remoteStream, tempPath, localDestinationPath, task.Id, totalBytes, token)
                .ConfigureAwait(false);
            _transferCenter.Complete(task.Id, TransferTaskState.Succeeded);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempPath);
            _transferCenter.Complete(task.Id, TransferTaskState.Cancelled);
        }
        catch (Exception ex)
        {
            TryDeleteFile(tempPath);
            _transferCenter.Complete(task.Id, TransferTaskState.Failed, ex.Message);
            throw;
        }
    }

    /// <summary>
    /// 多项或目录流式打包下载为本地 ZIP 文件（通过 SYNO.FileStation.Download 多路径接口）。
    /// </summary>
    public async Task DownloadAsZipAsync(
        ConnectedWorkspaceContext workspace,
        IReadOnlyList<FileItem> items,
        string localZipPath,
        CancellationToken ct = default)
    {
        if (items is null || items.Count == 0)
        {
            throw new ArgumentException("At least one item is required for ZIP download.", nameof(items));
        }

        var displayName = Path.GetFileName(localZipPath);
        var totalBytes = items.Sum(static i => i.Size);
        var (task, taskToken) = _transferCenter.Enqueue(
            workspace.Owner,
            TransferTaskKind.Download,
            displayName,
            items.Count == 1 ? items[0].Path : $"{items[0].Path} (+{items.Count - 1})",
            localZipPath,
            totalBytes);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, taskToken);
        var token = linked.Token;
        var tempPath = $"{localZipPath}.{Guid.NewGuid():N}.lanstash.part";

        try
        {
            await using var zipStream = await _fileRepository.OpenDownloadZipStreamAsync(
                workspace.ActiveConnectionProfile,
                workspace.Capabilities,
                workspace.Session,
                items.Select(static i => i.Path).ToArray(),
                token).ConfigureAwait(false);

            await WriteStreamAtomicallyAsync(zipStream, tempPath, localZipPath, task.Id, totalBytes, token)
                .ConfigureAwait(false);
            _transferCenter.Complete(task.Id, TransferTaskState.Succeeded);
        }
        catch (OperationCanceledException)
        {
            TryDeleteFile(tempPath);
            _transferCenter.Complete(task.Id, TransferTaskState.Cancelled);
            throw;
        }
        catch (Exception ex)
        {
            TryDeleteFile(tempPath);
            _transferCenter.Complete(task.Id, TransferTaskState.Failed, ex.Message);
            throw;
        }
    }

    /// <summary>
    /// 递归下载远端目录到本地文件系统目录（逐文件事务性落盘并校防路径逃逸）。
    /// </summary>
    public async Task<FolderTransferResult> DownloadFolderAsDirectoryAsync(
        ConnectedWorkspaceContext workspace,
        FileItem remoteFolder,
        string localTargetParentDirectory,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(remoteFolder);
        if (!remoteFolder.IsDirectory || !IsSafeSingleName(remoteFolder.Name))
        {
            return new FolderTransferResult(
                new MutationResult(MutationResultStatus.ConfirmedFailure, "file.folder_download", false, false,
                    new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation),
                0, 1, 0, 0);
        }

        var rootLocalDir = Path.Combine(Path.GetFullPath(localTargetParentDirectory), remoteFolder.Name);
        var (task, taskToken) = _transferCenter.Enqueue(
            workspace.Owner,
            TransferTaskKind.Download,
            remoteFolder.Name,
            remoteFolder.Path,
            rootLocalDir,
            0);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, taskToken);
        var token = linked.Token;

        var succeeded = 0;
        var failed = 0;
        var skipped = 0;
        var createdFolders = 0;
        long completedBytes = 0;
        long discoveredBytes = 0;

        try
        {
            // 先递归扫描全部待下载条目以获得精确总字节数与目录树。
            var directoriesToCreate = new List<string> { rootLocalDir };
            var filesToDownload = new List<(FileItem RemoteFile, string LocalPath)>();
            var queue = new Queue<(string RemotePath, string LocalDir)>();
            queue.Enqueue((NormalizePath(remoteFolder.Path), rootLocalDir));

            while (queue.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var (currentRemote, currentLocal) = queue.Dequeue();
                var children = await ListAllFolderChildrenAsync(workspace, currentRemote, token).ConfigureAwait(false);
                foreach (var child in children)
                {
                    if (!IsSafeSingleName(child.Name))
                    {
                        skipped++;
                        continue;
                    }

                    var targetPath = Path.Combine(currentLocal, child.Name);
                    if (child.IsDirectory)
                    {
                        directoriesToCreate.Add(targetPath);
                        queue.Enqueue((child.Path, targetPath));
                    }
                    else
                    {
                        filesToDownload.Add((child, targetPath));
                        discoveredBytes += Math.Max(0, child.Size);
                    }
                }
            }

            foreach (var dir in directoriesToCreate)
            {
                token.ThrowIfCancellationRequested();
                Directory.CreateDirectory(dir);
                createdFolders++;
            }

            foreach (var (remoteFile, localPath) in filesToDownload)
            {
                token.ThrowIfCancellationRequested();
                var tempPath = $"{localPath}.{Guid.NewGuid():N}.lanstash.part";
                try
                {
                    await using var remoteStream = await _fileRepository.OpenDownloadStreamAsync(
                        workspace.ActiveConnectionProfile,
                        workspace.Capabilities,
                        workspace.Session,
                        [remoteFile.Path],
                        "download",
                        ct: token).ConfigureAwait(false);

                    await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                    {
                        var buffer = new byte[65536];
                        while (true)
                        {
                            var read = await remoteStream.ReadAsync(buffer, token).ConfigureAwait(false);
                            if (read == 0) break;
                            await fs.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                            completedBytes += read;
                            _transferCenter.ReportProgress(task.Id, completedBytes, discoveredBytes);
                        }

                        await fs.FlushAsync(token).ConfigureAwait(false);
                    }

                    File.Move(tempPath, localPath, overwrite: true);
                    succeeded++;
                }
                catch (OperationCanceledException)
                {
                    TryDeleteFile(tempPath);
                    throw;
                }
                catch
                {
                    TryDeleteFile(tempPath);
                    failed++;
                }
            }

            var finalStatus = failed == 0
                ? MutationResultStatus.ConfirmedSuccess
                : succeeded > 0 ? MutationResultStatus.PartialSuccess : MutationResultStatus.ConfirmedFailure;
            _transferCenter.Complete(task.Id, failed == 0 ? TransferTaskState.Succeeded : TransferTaskState.Failed);

            return new FolderTransferResult(
                new MutationResult(finalStatus, "file.folder_download", true, false,
                    new MutationResultCounts(succeeded, failed, 0),
                    failed > 0 ? MutationErrorCategory.Network : null),
                succeeded, failed, skipped, createdFolders);
        }
        catch (OperationCanceledException)
        {
            _transferCenter.Complete(task.Id, TransferTaskState.Cancelled);
            return new FolderTransferResult(
                new MutationResult(MutationResultStatus.CancellationRequestedAfterSubmission, "file.folder_download", true, true,
                    new MutationResultCounts(succeeded, failed, 0)),
                succeeded, failed, skipped, createdFolders);
        }
        catch (Exception ex)
        {
            _transferCenter.Complete(task.Id, TransferTaskState.Failed, ex.Message);
            throw;
        }
    }

    public async Task<MutationResult> UploadLocalFileAsync(
        ConnectedWorkspaceContext workspace,
        string localFilePath,
        string destinationFolderPath,
        string overwrite = "false")
    {
        var fileInfo = new FileInfo(localFilePath);
        var (task, token) = _transferCenter.Enqueue(
            workspace.Owner,
            TransferTaskKind.Upload,
            fileInfo.Name,
            localFilePath,
            destinationFolderPath,
            fileInfo.Length);

        try
        {
            await using var stream = new FileStream(localFilePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            var result = await _fileRepository.UploadFileAsync(
                workspace.ActiveConnectionProfile,
                workspace.Capabilities,
                workspace.Session,
                destinationFolderPath,
                fileInfo.Name,
                stream,
                overwrite,
                ct: token).ConfigureAwait(false);

            var finalState = result.Status switch
            {
                MutationResultStatus.ConfirmedSuccess => TransferTaskState.Succeeded,
                MutationResultStatus.SubmittedButUnverified => TransferTaskState.UnknownNeedsReview,
                _ => TransferTaskState.Failed,
            };
            _transferCenter.Complete(task.Id, finalState);
            return result;
        }
        catch (OperationCanceledException)
        {
            _transferCenter.Complete(task.Id, TransferTaskState.Cancelled);
            return new MutationResult(MutationResultStatus.CancellationRequestedAfterSubmission, "file.upload", true, true, new MutationResultCounts(0, 0, 1));
        }
        catch (Exception ex)
        {
            _transferCenter.Complete(task.Id, TransferTaskState.Failed, ex.Message);
            throw;
        }
    }

    /// <summary>
    /// 递归上传本地文件夹至 NAS 目标目录（客户端编排目录创建与逐文件上传，统一汇总进度至 TransferCenter）。
    /// </summary>
    public async Task<FolderTransferResult> UploadFolderAsync(
        ConnectedWorkspaceContext workspace,
        string localFolderPath,
        string remoteDestinationParentPath,
        string overwrite = "false",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(localFolderPath) || !Directory.Exists(localFolderPath))
        {
            return new FolderTransferResult(
                new MutationResult(MutationResultStatus.ConfirmedFailure, "file.folder_upload", false, false,
                    new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation),
                0, 1, 0, 0);
        }

        var normalizedDestParent = NormalizePath(remoteDestinationParentPath);
        if (normalizedDestParent == "/")
        {
            return new FolderTransferResult(
                new MutationResult(MutationResultStatus.ConfirmedFailure, "file.folder_upload", false, false,
                    new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation),
                0, 1, 0, 0);
        }

        var rootDirInfo = new DirectoryInfo(localFolderPath);
        var allFiles = rootDirInfo.EnumerateFiles("*", SearchOption.AllDirectories).ToArray();
        var allDirs = rootDirInfo.EnumerateDirectories("*", SearchOption.AllDirectories)
            .OrderBy(static d => d.FullName.Length)
            .ToArray();
        var totalBytes = allFiles.Sum(static f => f.Length);
        var rootRemoteFolder = $"{normalizedDestParent}/{rootDirInfo.Name}";

        var (task, taskToken) = _transferCenter.Enqueue(
            workspace.Owner,
            TransferTaskKind.Upload,
            rootDirInfo.Name,
            localFolderPath,
            rootRemoteFolder,
            totalBytes);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, taskToken);
        var token = linked.Token;

        var succeeded = 0;
        var failed = 0;
        var unknown = 0;
        var createdFolders = 0;
        long uploadedBytes = 0;

        try
        {
            token.ThrowIfCancellationRequested();
            await _fileRepository.CreateFolderAsync(
                workspace.ActiveConnectionProfile,
                workspace.Capabilities,
                workspace.Session,
                normalizedDestParent,
                rootDirInfo.Name,
                forceParent: true,
                ct: token).ConfigureAwait(false);
            createdFolders++;

            foreach (var subDir in allDirs)
            {
                token.ThrowIfCancellationRequested();
                var relative = Path.GetRelativePath(rootDirInfo.FullName, subDir.FullName).Replace('\\', '/');
                var parentRelative = Path.GetDirectoryName(relative)?.Replace('\\', '/');
                var remoteParent = string.IsNullOrEmpty(parentRelative) || parentRelative == "."
                    ? rootRemoteFolder
                    : $"{rootRemoteFolder}/{parentRelative}";
                await _fileRepository.CreateFolderAsync(
                    workspace.ActiveConnectionProfile,
                    workspace.Capabilities,
                    workspace.Session,
                    remoteParent,
                    subDir.Name,
                    forceParent: true,
                    ct: token).ConfigureAwait(false);
                createdFolders++;
            }

            foreach (var file in allFiles)
            {
                token.ThrowIfCancellationRequested();
                var relativeDir = Path.GetRelativePath(rootDirInfo.FullName, file.DirectoryName ?? rootDirInfo.FullName).Replace('\\', '/');
                var remoteDir = string.IsNullOrEmpty(relativeDir) || relativeDir == "."
                    ? rootRemoteFolder
                    : $"{rootRemoteFolder}/{relativeDir}";

                try
                {
                    await using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                    var res = await _fileRepository.UploadFileAsync(
                        workspace.ActiveConnectionProfile,
                        workspace.Capabilities,
                        workspace.Session,
                        remoteDir,
                        file.Name,
                        stream,
                        overwrite,
                        createParents: true,
                        ct: token).ConfigureAwait(false);

                    if (res.Status == MutationResultStatus.ConfirmedSuccess)
                    {
                        succeeded++;
                    }
                    else if (res.Status == MutationResultStatus.SubmittedButUnverified)
                    {
                        unknown++;
                    }
                    else
                    {
                        failed++;
                    }

                    uploadedBytes += file.Length;
                    _transferCenter.ReportProgress(task.Id, uploadedBytes, totalBytes);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    failed++;
                }
            }

            MutationResultStatus finalStatus;
            TransferTaskState taskState;
            if (failed == 0 && unknown == 0)
            {
                finalStatus = MutationResultStatus.ConfirmedSuccess;
                taskState = TransferTaskState.Succeeded;
            }
            else if (succeeded > 0)
            {
                finalStatus = MutationResultStatus.PartialSuccess;
                taskState = unknown > 0 ? TransferTaskState.UnknownNeedsReview : TransferTaskState.Failed;
            }
            else if (unknown > 0)
            {
                finalStatus = MutationResultStatus.SubmittedButUnverified;
                taskState = TransferTaskState.UnknownNeedsReview;
            }
            else
            {
                finalStatus = MutationResultStatus.ConfirmedFailure;
                taskState = TransferTaskState.Failed;
            }

            _transferCenter.Complete(task.Id, taskState);
            return new FolderTransferResult(
                new MutationResult(finalStatus, "file.folder_upload", true, true,
                    new MutationResultCounts(succeeded, failed, unknown)),
                succeeded, failed, 0, createdFolders);
        }
        catch (OperationCanceledException)
        {
            _transferCenter.Complete(task.Id, TransferTaskState.Cancelled);
            return new FolderTransferResult(
                new MutationResult(MutationResultStatus.CancellationRequestedAfterSubmission, "file.folder_upload", true, true,
                    new MutationResultCounts(succeeded, failed, Math.Max(1, unknown))),
                succeeded, failed, 0, createdFolders);
        }
        catch (Exception ex)
        {
            _transferCenter.Complete(task.Id, TransferTaskState.Failed, ex.Message);
            throw;
        }
    }

    /// <summary>
    /// 跨 NAS 复制单文件：从源 NAS 流式下载至受控临时区，再上传到目标 NAS；绝不在未确认目标完整落盘前删源。
    /// </summary>
    public async Task<MutationResult> CrossNasCopyFileAsync(
        ConnectedWorkspaceContext sourceWorkspace,
        ConnectedWorkspaceContext targetWorkspace,
        FileItem sourceFile,
        string targetFolderPath,
        string overwrite = "false")
    {
        var (task, token) = _transferCenter.Enqueue(
            targetWorkspace.Owner,
            TransferTaskKind.CrossNasCopy,
            sourceFile.Name,
            $"{sourceWorkspace.SavedProfile.DisplayName}:{sourceFile.Path}",
            $"{targetWorkspace.SavedProfile.DisplayName}:{targetFolderPath}",
            sourceFile.Size);

        var tempFile = Path.Combine(Path.GetTempPath(), $"lanstash-xnas-{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var remoteStream = await _fileRepository.OpenDownloadStreamAsync(
                sourceWorkspace.ActiveConnectionProfile,
                sourceWorkspace.Capabilities,
                sourceWorkspace.Session,
                [sourceFile.Path],
                "download",
                ct: token).ConfigureAwait(false))
            await using (var tempStream = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await remoteStream.CopyToAsync(tempStream, token).ConfigureAwait(false);
            }

            await using var uploadStream = new FileStream(tempFile, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            var result = await _fileRepository.UploadFileAsync(
                targetWorkspace.ActiveConnectionProfile,
                targetWorkspace.Capabilities,
                targetWorkspace.Session,
                targetFolderPath,
                sourceFile.Name,
                uploadStream,
                overwrite,
                ct: token).ConfigureAwait(false);

            _transferCenter.Complete(task.Id, result.Status == MutationResultStatus.ConfirmedSuccess
                ? TransferTaskState.Succeeded
                : TransferTaskState.UnknownNeedsReview);
            return result;
        }
        catch (OperationCanceledException)
        {
            _transferCenter.Complete(task.Id, TransferTaskState.Cancelled);
            return new MutationResult(MutationResultStatus.CancellationRequestedAfterSubmission, "file.cross_nas_copy", true, true, new MutationResultCounts(0, 0, 1));
        }
        catch (Exception ex)
        {
            _transferCenter.Complete(task.Id, TransferTaskState.Failed, ex.Message);
            throw;
        }
        finally
        {
            TryDeleteFile(tempFile);
        }
    }

    /// <summary>
    /// 跨 NAS 批量复制（支持文件与递归目录）。
    /// </summary>
    public Task<CrossNasTransferResult> CrossNasCopyAsync(
        ConnectedWorkspaceContext sourceWorkspace,
        ConnectedWorkspaceContext targetWorkspace,
        IReadOnlyList<FileItem> sourceItems,
        string targetFolderPath,
        FileConflictResolution conflictResolution = FileConflictResolution.Skip,
        CancellationToken ct = default) =>
        ExecuteCrossNasTransferAsync(
            sourceWorkspace,
            targetWorkspace,
            sourceItems,
            targetFolderPath,
            isMove: false,
            confirmDeleteSourceAfterVerifiedTransfer: false,
            conflictResolution,
            ct);

    /// <summary>
    /// 跨 NAS 经核验移动：仅在 confirmDeleteSourceAfterVerifiedTransfer 为 true、且该源条目及其全部递归子项 100% 传输成功、
    /// 零跳过子项且经目标 NAS 回读校验存在后，才允许删除源 NAS 条目。
    /// </summary>
    public Task<CrossNasTransferResult> CrossNasMoveAsync(
        ConnectedWorkspaceContext sourceWorkspace,
        ConnectedWorkspaceContext targetWorkspace,
        IReadOnlyList<FileItem> sourceItems,
        string targetFolderPath,
        bool confirmDeleteSourceAfterVerifiedTransfer,
        FileConflictResolution conflictResolution = FileConflictResolution.Skip,
        CancellationToken ct = default) =>
        ExecuteCrossNasTransferAsync(
            sourceWorkspace,
            targetWorkspace,
            sourceItems,
            targetFolderPath,
            isMove: true,
            confirmDeleteSourceAfterVerifiedTransfer,
            conflictResolution,
            ct);

    private async Task<CrossNasTransferResult> ExecuteCrossNasTransferAsync(
        ConnectedWorkspaceContext sourceWorkspace,
        ConnectedWorkspaceContext targetWorkspace,
        IReadOnlyList<FileItem> sourceItems,
        string targetFolderPath,
        bool isMove,
        bool confirmDeleteSourceAfterVerifiedTransfer,
        FileConflictResolution conflictResolution,
        CancellationToken ct)
    {
        var operation = isMove ? "file.cross_nas_move" : "file.cross_nas_copy";
        if (conflictResolution == FileConflictResolution.Cancel)
        {
            return new CrossNasTransferResult(
                new MutationResult(MutationResultStatus.CancelledBeforeSubmission, operation, false, false,
                    new MutationResultCounts(0, 0, 0)),
                0, 0, 0, 0, []);
        }

        var normalizedTarget = NormalizePath(targetFolderPath);
        if (sourceItems is null || sourceItems.Count == 0 || normalizedTarget == "/")
        {
            return new CrossNasTransferResult(
                new MutationResult(MutationResultStatus.ConfirmedFailure, operation, false, false,
                    new MutationResultCounts(0, 1, 0), MutationErrorCategory.Validation),
                0, 0, 1, 0, []);
        }

        var displayName = sourceItems.Count == 1 ? sourceItems[0].Name : $"{sourceItems[0].Name} (+{sourceItems.Count - 1})";
        var (task, taskToken) = _transferCenter.Enqueue(
            targetWorkspace.Owner,
            isMove ? TransferTaskKind.CrossNasMove : TransferTaskKind.CrossNasCopy,
            displayName,
            $"{sourceWorkspace.SavedProfile.DisplayName}:{sourceItems[0].Path}",
            $"{targetWorkspace.SavedProfile.DisplayName}:{normalizedTarget}",
            sourceItems.Sum(static i => i.Size));

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, taskToken);
        var token = linked.Token;

        var transferredFiles = 0;
        var skippedFiles = 0;
        var failedFiles = 0;
        var verifiedReadyToDelete = new List<string>();
        var overwriteParam = conflictResolution == FileConflictResolution.Overwrite ? "true" : "skip";

        try
        {
            foreach (var rootItem in sourceItems)
            {
                token.ThrowIfCancellationRequested();
                var (rootTransferred, rootSkipped, rootFailed, rootVerified) = await TransferSingleRootCrossNasAsync(
                    sourceWorkspace, targetWorkspace, rootItem, normalizedTarget, conflictResolution, overwriteParam, token)
                    .ConfigureAwait(false);

                transferredFiles += rootTransferred;
                skippedFiles += rootSkipped;
                failedFiles += rootFailed;

                // 安全门禁：只有零跳过、零失败且经目标回读确认后，源路径才允许进入可删集合。
                if (rootVerified && rootSkipped == 0 && rootFailed == 0)
                {
                    verifiedReadyToDelete.Add(rootItem.Path);
                }
            }

            var sourceDeleted = 0;
            if (isMove && confirmDeleteSourceAfterVerifiedTransfer && verifiedReadyToDelete.Count > 0)
            {
                var deleteResult = await _fileRepository.DeleteAsync(
                    sourceWorkspace.ActiveConnectionProfile,
                    sourceWorkspace.Capabilities,
                    sourceWorkspace.Session,
                    verifiedReadyToDelete,
                    recursive: true,
                    ct: token).ConfigureAwait(false);

                if (deleteResult.Status == MutationResultStatus.ConfirmedSuccess)
                {
                    sourceDeleted = verifiedReadyToDelete.Count;
                }
            }

            var unverifiedDeleteCount = isMove && confirmDeleteSourceAfterVerifiedTransfer
                ? Math.Max(0, verifiedReadyToDelete.Count - sourceDeleted)
                : 0;
            var incompleteMoveCount = isMove && confirmDeleteSourceAfterVerifiedTransfer
                ? Math.Max(0, sourceItems.Count - sourceDeleted - unverifiedDeleteCount)
                : 0;
            var reportFailed = failedFiles + (failedFiles == 0 ? incompleteMoveCount : 0);
            var reportUnknown = unverifiedDeleteCount;

            MutationResultStatus status;
            if (reportFailed == 0 && reportUnknown == 0)
            {
                status = MutationResultStatus.ConfirmedSuccess;
            }
            else if (transferredFiles > 0)
            {
                status = MutationResultStatus.PartialSuccess;
            }
            else if (reportUnknown > 0)
            {
                status = MutationResultStatus.SubmittedButUnverified;
            }
            else
            {
                status = MutationResultStatus.ConfirmedFailure;
                reportFailed = Math.Max(1, reportFailed);
            }

            _transferCenter.Complete(task.Id, status == MutationResultStatus.ConfirmedSuccess
                ? TransferTaskState.Succeeded
                : TransferTaskState.Failed);

            return new CrossNasTransferResult(
                new MutationResult(status, operation, true, true,
                    new MutationResultCounts(transferredFiles, reportFailed, reportUnknown)),
                transferredFiles,
                skippedFiles,
                failedFiles,
                sourceDeleted,
                verifiedReadyToDelete);
        }
        catch (OperationCanceledException)
        {
            _transferCenter.Complete(task.Id, TransferTaskState.Cancelled);
            return new CrossNasTransferResult(
                new MutationResult(MutationResultStatus.CancellationRequestedAfterSubmission, operation, true, true,
                    new MutationResultCounts(transferredFiles, failedFiles, Math.Max(1, sourceItems.Count - verifiedReadyToDelete.Count))),
                transferredFiles, skippedFiles, failedFiles, 0, verifiedReadyToDelete);
        }
        catch (Exception ex)
        {
            _transferCenter.Complete(task.Id, TransferTaskState.Failed, ex.Message);
            throw;
        }
    }

    private async Task<(int Transferred, int Skipped, int Failed, bool AllVerified)> TransferSingleRootCrossNasAsync(
        ConnectedWorkspaceContext sourceWorkspace,
        ConnectedWorkspaceContext targetWorkspace,
        FileItem item,
        string targetParentFolder,
        FileConflictResolution conflictResolution,
        string overwriteParam,
        CancellationToken ct)
    {
        if (!item.IsDirectory)
        {
            var destPath = $"{targetParentFolder}/{item.Name}";
            if (conflictResolution == FileConflictResolution.Skip &&
                await RemotePathExistsAsync(targetWorkspace, targetParentFolder, item.Name, ct).ConfigureAwait(false))
            {
                return (0, 1, 0, false);
            }

            var ok = await StreamSingleFileCrossNasAndVerifyAsync(
                sourceWorkspace, targetWorkspace, item, targetParentFolder, destPath, overwriteParam, ct).ConfigureAwait(false);
            return ok ? (1, 0, 0, true) : (0, 0, 1, false);
        }

        // 递归目录跨 NAS 传输。
        var targetRootFolder = $"{targetParentFolder}/{item.Name}";
        await _fileRepository.CreateFolderAsync(
            targetWorkspace.ActiveConnectionProfile,
            targetWorkspace.Capabilities,
            targetWorkspace.Session,
            targetParentFolder,
            item.Name,
            forceParent: true,
            ct: ct).ConfigureAwait(false);

        var transferred = 0;
        var skipped = 0;
        var failed = 0;
        var allVerified = true;

        var queue = new Queue<(string SourceDir, string TargetDir)>();
        queue.Enqueue((NormalizePath(item.Path), targetRootFolder));

        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (srcDir, dstDir) = queue.Dequeue();
            var children = await ListAllFolderChildrenAsync(sourceWorkspace, srcDir, ct).ConfigureAwait(false);
            foreach (var child in children)
            {
                if (!IsSafeSingleName(child.Name))
                {
                    skipped++;
                    allVerified = false;
                    continue;
                }

                if (child.IsDirectory)
                {
                    var childTargetDir = $"{dstDir}/{child.Name}";
                    await _fileRepository.CreateFolderAsync(
                        targetWorkspace.ActiveConnectionProfile,
                        targetWorkspace.Capabilities,
                        targetWorkspace.Session,
                        dstDir,
                        child.Name,
                        forceParent: true,
                        ct: ct).ConfigureAwait(false);
                    queue.Enqueue((child.Path, childTargetDir));
                }
                else
                {
                    var childTargetPath = $"{dstDir}/{child.Name}";
                    if (conflictResolution == FileConflictResolution.Skip &&
                        await RemotePathExistsAsync(targetWorkspace, dstDir, child.Name, ct).ConfigureAwait(false))
                    {
                        skipped++;
                        allVerified = false;
                        continue;
                    }

                    var ok = await StreamSingleFileCrossNasAndVerifyAsync(
                        sourceWorkspace, targetWorkspace, child, dstDir, childTargetPath, overwriteParam, ct).ConfigureAwait(false);
                    if (ok)
                    {
                        transferred++;
                    }
                    else
                    {
                        failed++;
                        allVerified = false;
                    }
                }
            }
        }

        return (transferred, skipped, failed, allVerified && skipped == 0 && failed == 0);
    }

    private async Task<bool> StreamSingleFileCrossNasAndVerifyAsync(
        ConnectedWorkspaceContext sourceWorkspace,
        ConnectedWorkspaceContext targetWorkspace,
        FileItem sourceFile,
        string targetFolderPath,
        string targetFilePath,
        string overwriteParam,
        CancellationToken ct)
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"lanstash-xnas-{Guid.NewGuid():N}.tmp");
        try
        {
            long expectedBytes;
            await using (var remoteStream = await _fileRepository.OpenDownloadStreamAsync(
                sourceWorkspace.ActiveConnectionProfile,
                sourceWorkspace.Capabilities,
                sourceWorkspace.Session,
                [sourceFile.Path],
                "download",
                ct: ct).ConfigureAwait(false))
            await using (var tempStream = new FileStream(tempFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                await remoteStream.CopyToAsync(tempStream, ct).ConfigureAwait(false);
                await tempStream.FlushAsync(ct).ConfigureAwait(false);
                expectedBytes = tempStream.Length;
            }

            await using (var uploadStream = new FileStream(tempFile, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
            {
                var uploadResult = await _fileRepository.UploadFileAsync(
                    targetWorkspace.ActiveConnectionProfile,
                    targetWorkspace.Capabilities,
                    targetWorkspace.Session,
                    targetFolderPath,
                    sourceFile.Name,
                    uploadStream,
                    overwriteParam,
                    createParents: true,
                    ct: ct).ConfigureAwait(false);

                if (uploadResult.Status != MutationResultStatus.ConfirmedSuccess)
                {
                    return false;
                }
            }

            // 回读确认目标 NAS 文件已完整落盘且大小匹配。
            var info = await _fileRepository.GetInfoAsync(
                targetWorkspace.ActiveConnectionProfile,
                targetWorkspace.Capabilities,
                targetWorkspace.Session,
                [targetFilePath],
                ct).ConfigureAwait(false);

            var landed = info.FirstOrDefault(i => string.Equals(i.Path, targetFilePath, StringComparison.Ordinal));
            return landed is not null && !landed.IsDirectory && (expectedBytes == 0 || landed.Size == expectedBytes);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
        finally
        {
            TryDeleteFile(tempFile);
        }
    }

    private async Task<bool> RemotePathExistsAsync(
        ConnectedWorkspaceContext workspace,
        string parentFolder,
        string fileName,
        CancellationToken ct)
    {
        try
        {
            var fullPath = $"{parentFolder.TrimEnd('/')}/{fileName}";
            var info = await _fileRepository.GetInfoAsync(
                workspace.ActiveConnectionProfile,
                workspace.Capabilities,
                workspace.Session,
                [fullPath],
                ct).ConfigureAwait(false);
            return info.Any(i => string.Equals(i.Path, fullPath, StringComparison.Ordinal));
        }
        catch (AppErrorException ex) when (ex.Category == AppErrorCategory.NotFound)
        {
            return false;
        }
    }

    private async Task<IReadOnlyList<FileItem>> ListAllFolderChildrenAsync(
        ConnectedWorkspaceContext workspace,
        string folderPath,
        CancellationToken ct)
    {
        var items = new List<FileItem>();
        var offset = 0;
        const int pageSize = 500;
        while (true)
        {
            var page = await _fileRepository.ListFolderAsync(
                workspace.ActiveConnectionProfile,
                workspace.Capabilities,
                workspace.Session,
                folderPath,
                offset: offset,
                limit: pageSize,
                ct: ct).ConfigureAwait(false);
            items.AddRange(page.Items);
            offset += page.Items.Count;
            if (page.Items.Count == 0 || offset >= page.Total)
            {
                break;
            }
        }

        return items;
    }

    private async Task WriteStreamAtomicallyAsync(
        Stream remoteStream,
        string tempPath,
        string localDestinationPath,
        Guid taskId,
        long totalBytes,
        CancellationToken token)
    {
        var dir = Path.GetDirectoryName(localDestinationPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        long downloaded = 0;
        await using (var localFile = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            var buffer = new byte[65536];
            while (true)
            {
                var read = await remoteStream.ReadAsync(buffer, token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                await localFile.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                downloaded += read;
                _transferCenter.ReportProgress(taskId, downloaded, totalBytes);
            }

            await localFile.FlushAsync(token).ConfigureAwait(false);
        }

        File.Move(tempPath, localDestinationPath, overwrite: true);
    }

    private static string ClassifyGroupType(FileItem item)
    {
        if (item.IsDirectory) return "Folder";
        return FilePreviewClassifier.Classify(item) switch
        {
            FilePreviewKind.Image => "Image",
            FilePreviewKind.Video => "Video",
            FilePreviewKind.Audio => "Audio",
            FilePreviewKind.Pdf or FilePreviewKind.OfficeReadOnly or FilePreviewKind.TextCode => "Document",
            FilePreviewKind.Archive => "Archive",
            _ => "Other",
        };
    }

    private static string ClassifyGroupDate(FileItem item, DateTimeOffset now)
    {
        if (item.Time?.ModifiedTime is not { } mtime || mtime <= 0)
        {
            return "Unknown";
        }

        var modified = DateTimeOffset.FromUnixTimeSeconds(mtime);
        var age = now - modified;
        if (age.TotalDays < 1) return "Today";
        if (age.TotalDays <= 7) return "Last7Days";
        if (age.TotalDays <= 30) return "Last30Days";
        if (modified.Year == now.Year) return "ThisYear";
        return "Older";
    }

    private static string ClassifyGroupSize(FileItem item)
    {
        if (item.IsDirectory) return "Folder";
        if (item.Size <= 0) return "Empty";
        if (item.Size < 1024 * 1024) return "Small";
        if (item.Size < 100L * 1024 * 1024) return "Medium";
        return "Large";
    }

    private static bool IsSafeSingleName(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        name is not ("." or "..") &&
        name.IndexOfAny(['/', '\\', '\0']) < 0 &&
        !name.Any(char.IsControl) &&
        name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    public static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path == "/")
        {
            return "/";
        }

        var normalized = path.Replace('\\', '/').TrimEnd('/');
        return normalized.StartsWith('/') ? normalized : "/" + normalized;
    }

    public static string GetParentPath(string path)
    {
        var normalized = NormalizePath(path);
        if (normalized == "/")
        {
            return "/";
        }

        var idx = normalized.LastIndexOf('/');
        return idx <= 0 ? "/" : normalized[..idx];
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }
}
