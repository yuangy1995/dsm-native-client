using LanStash.Application.Session;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;

namespace LanStash.Application.Features.Files;

public sealed record StorageAnalysisTarget(string Name, string Path);

public enum StorageAnalysisCategoryKind
{
    Photos,
    Videos,
    Audio,
    Documents,
    Archives,
    NoExtension,
    Other,
}

public sealed record StorageAnalysisShare(
    string Name,
    string Path,
    long UsedBytes,
    int FileCount,
    int UnmeasuredFileCount);

public sealed record StorageAnalysisDirectory(
    string Name,
    string Path,
    long UsedBytes,
    int FileCount,
    int UnmeasuredFileCount);

public sealed record StorageAnalysisCategory(
    StorageAnalysisCategoryKind Kind,
    long UsedBytes,
    int FileCount);

public sealed record StorageAnalysisOwner(
    string OwnerName,
    long UsedBytes,
    int FileCount);

public sealed record StorageDuplicateGroup(
    string Key,
    long SizeBytes,
    string? Md5Hash,
    IReadOnlyList<FileItem> Files)
{
    public long ReclaimableBytes => Files.Count > 1 ? SizeBytes * (Files.Count - 1) : 0;
}

public sealed record StorageActivityBucket(
    string BucketKey,
    long UsedBytes,
    int FileCount);

public sealed record StorageAnalysisProgress(
    string Stage,
    int Completed,
    int Total,
    string? CurrentPath = null);

public sealed record StorageAnalysisOptions(
    int TopDirectoriesLimit = 20,
    int LargeFilesLimit = 50,
    int RecentFilesLimit = 50,
    bool ComputeDuplicateMd5 = true,
    int MaxDuplicateMd5Candidates = 100,
    int MaxFilesPerTarget = 50_000);

public sealed record StorageAnalysisReport(
    DateTimeOffset GeneratedAt,
    long TotalUsedBytes,
    int TotalFileCount,
    int TotalDirectoryCount,
    IReadOnlyList<StorageAnalysisShare> TopShares,
    IReadOnlyList<StorageAnalysisDirectory> TopDirectories,
    IReadOnlyList<StorageAnalysisCategory> FileTypes,
    IReadOnlyList<FileItem> LargeFiles,
    IReadOnlyList<StorageDuplicateGroup> PotentialDuplicates,
    bool DuplicatesLimited,
    bool DuplicateMd5Unavailable,
    int DuplicateMd5FailedChecks,
    IReadOnlyList<StorageAnalysisOwner> Owners,
    IReadOnlyList<StorageActivityBucket> RecentActivity,
    IReadOnlyList<FileItem> RecentlyModifiedFiles);

/// <summary>
/// 客户端主动空间分析引擎（对齐 macOS StorageAnalysisEngine.swift）：
/// 基于 IFileRepository 遍历目标共享/目录，汇总共享排行、文件类型（含 .jfif 归入 Photos）、大文件、
/// 同尺寸/可选 MD5 潜在重复项、所有者占用与近期活跃度，支持进度回调与取消。
/// </summary>
public sealed class StorageAnalysisEngine(IFileRepository fileRepository)
{
    private static readonly HashSet<string> PhotoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".jfif", ".png", ".gif", ".heic", ".heif", ".hif", ".webp", ".tif", ".tiff", ".bmp", ".raw", ".dng",
    };

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".avi", ".mkv", ".webm", ".mpeg", ".mpg", ".ts", ".m2ts", ".mts", ".flv", ".wmv", ".3gp",
    };

    private static readonly HashSet<string> AudioExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".m4a", ".aac", ".flac", ".wav", ".ogg", ".opus", ".ape", ".alac", ".wma",
    };

    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".md", ".markdown", ".rtf", ".csv", ".tsv", ".json", ".xml", ".pages", ".numbers", ".key",
    };

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".tbz", ".xz", ".dmg", ".iso",
    };

    public Task<StorageAnalysisReport> AnalyzeAsync(
        ConnectedWorkspaceContext workspace,
        IReadOnlyList<StorageAnalysisTarget>? targets = null,
        StorageAnalysisOptions? options = null,
        IProgress<StorageAnalysisProgress>? progress = null,
        CancellationToken ct = default) =>
        AnalyzeAsync(
            workspace.ActiveConnectionProfile,
            workspace.Capabilities,
            workspace.Session,
            targets,
            options,
            progress,
            ct);

    public async Task<StorageAnalysisReport> AnalyzeAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        AuthSession session,
        IReadOnlyList<StorageAnalysisTarget>? targets = null,
        StorageAnalysisOptions? options = null,
        IProgress<StorageAnalysisProgress>? progress = null,
        CancellationToken ct = default)
    {
        var opts = options ?? new StorageAnalysisOptions();
        var effectiveTargets = targets is { Count: > 0 }
            ? DeduplicateTargets(targets)
            : await DiscoverAllShareTargetsAsync(profile, capabilities, session, ct).ConfigureAwait(false);

        var allFiles = new List<FileItem>();
        var shareUsages = new List<StorageAnalysisShare>();
        var dirUsages = new Dictionary<string, UsageAccumulator>(StringComparer.Ordinal);
        var categoryUsages = new Dictionary<StorageAnalysisCategoryKind, UsageAccumulator>();
        var ownerUsages = new Dictionary<string, UsageAccumulator>(StringComparer.OrdinalIgnoreCase);
        var activityUsages = new Dictionary<string, UsageAccumulator>(StringComparer.Ordinal);

        var totalDirectories = 0;
        var now = DateTimeOffset.UtcNow;

        for (var i = 0; i < effectiveTargets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var target = effectiveTargets[i];
            progress?.Report(new StorageAnalysisProgress("scanning", i, effectiveTargets.Count, target.Path));

            var shareAcc = new UsageAccumulator();
            var targetFilesCount = 0;
            var queue = new Queue<string>();
            queue.Enqueue(target.Path);

            while (queue.Count > 0 && targetFilesCount < opts.MaxFilesPerTarget)
            {
                ct.ThrowIfCancellationRequested();
                var currentFolder = queue.Dequeue();
                var children = await ListFolderAllPagesAsync(profile, capabilities, session, currentFolder, ct)
                    .ConfigureAwait(false);

                foreach (var child in children)
                {
                    if (child.IsDirectory)
                    {
                        totalDirectories++;
                        // 排除 #recycle 避免把回收站重复计入主目录空间热点。
                        if (!string.Equals(child.Name, "#recycle", StringComparison.OrdinalIgnoreCase))
                        {
                            queue.Enqueue(child.Path);
                        }
                    }
                    else
                    {
                        targetFilesCount++;
                        allFiles.Add(child);
                        shareAcc.Add(child.Size);
                        AccumulateDirectories(child, target.Path, dirUsages);

                        var category = ClassifyCategory(child);
                        GetOrCreate(categoryUsages, category).Add(child.Size);

                        var ownerName = child.Owner?.User is { } rawOwner && !string.IsNullOrWhiteSpace(rawOwner)
                            ? rawOwner
                            : "(Unknown)";
                        GetOrCreate(ownerUsages, ownerName).Add(child.Size);

                        var bucket = ClassifyActivityBucket(child, now);
                        GetOrCreate(activityUsages, bucket).Add(child.Size);

                        if (targetFilesCount >= opts.MaxFilesPerTarget)
                        {
                            break;
                        }
                    }
                }
            }

            shareUsages.Add(new StorageAnalysisShare(
                target.Name,
                target.Path,
                shareAcc.UsedBytes,
                shareAcc.FileCount,
                shareAcc.UnmeasuredFileCount));
        }

        var (duplicates, duplicatesLimited, md5Unavailable, md5Failed) = await DetectDuplicatesAsync(
            profile, capabilities, session, allFiles, opts, progress, ct).ConfigureAwait(false);

        progress?.Report(new StorageAnalysisProgress("completed", effectiveTargets.Count, effectiveTargets.Count));

        var topShares = shareUsages
            .OrderByDescending(static s => s.UsedBytes)
            .ThenBy(static s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var topDirectories = dirUsages
            .Select(static kv => new StorageAnalysisDirectory(
                Name: GetLastSegment(kv.Key),
                Path: kv.Key,
                UsedBytes: kv.Value.UsedBytes,
                FileCount: kv.Value.FileCount,
                UnmeasuredFileCount: kv.Value.UnmeasuredFileCount))
            .OrderByDescending(static d => d.UsedBytes)
            .Take(Math.Max(1, opts.TopDirectoriesLimit))
            .ToArray();

        var fileTypes = categoryUsages
            .Select(static kv => new StorageAnalysisCategory(kv.Key, kv.Value.UsedBytes, kv.Value.FileCount))
            .OrderByDescending(static c => c.UsedBytes)
            .ToArray();

        var largeFiles = allFiles
            .OrderByDescending(static f => f.Size)
            .ThenBy(static f => f.Path, StringComparer.Ordinal)
            .Take(Math.Max(1, opts.LargeFilesLimit))
            .ToArray();

        var owners = ownerUsages
            .Select(static kv => new StorageAnalysisOwner(kv.Key, kv.Value.UsedBytes, kv.Value.FileCount))
            .OrderByDescending(static o => o.UsedBytes)
            .ToArray();

        var activityOrder = new[] { "Last7Days", "Last30Days", "Last90Days", "Last365Days", "Older", "Unknown" };
        var recentActivity = activityOrder
            .Where(activityUsages.ContainsKey)
            .Select(k => new StorageActivityBucket(k, activityUsages[k].UsedBytes, activityUsages[k].FileCount))
            .ToArray();

        var recentlyModifiedFiles = allFiles
            .Where(static f => (f.Time?.ModifiedTime ?? 0) > 0)
            .OrderByDescending(static f => f.Time!.ModifiedTime)
            .Take(Math.Max(1, opts.RecentFilesLimit))
            .ToArray();

        return new StorageAnalysisReport(
            GeneratedAt: now,
            TotalUsedBytes: allFiles.Sum(static f => Math.Max(0, f.Size)),
            TotalFileCount: allFiles.Count,
            TotalDirectoryCount: totalDirectories,
            TopShares: topShares,
            TopDirectories: topDirectories,
            FileTypes: fileTypes,
            LargeFiles: largeFiles,
            PotentialDuplicates: duplicates,
            DuplicatesLimited: duplicatesLimited,
            DuplicateMd5Unavailable: md5Unavailable,
            DuplicateMd5FailedChecks: md5Failed,
            Owners: owners,
            RecentActivity: recentActivity,
            RecentlyModifiedFiles: recentlyModifiedFiles);
    }

    public static StorageAnalysisCategoryKind ClassifyCategory(FileItem file)
    {
        var ext = file.Extension;
        if (string.IsNullOrEmpty(ext))
        {
            return StorageAnalysisCategoryKind.NoExtension;
        }

        if (PhotoExtensions.Contains(ext)) return StorageAnalysisCategoryKind.Photos;
        if (VideoExtensions.Contains(ext)) return StorageAnalysisCategoryKind.Videos;
        if (AudioExtensions.Contains(ext)) return StorageAnalysisCategoryKind.Audio;
        if (DocumentExtensions.Contains(ext)) return StorageAnalysisCategoryKind.Documents;
        if (ArchiveExtensions.Contains(ext)) return StorageAnalysisCategoryKind.Archives;
        return StorageAnalysisCategoryKind.Other;
    }

    /// <summary>
    /// 剔除被父目录覆盖的子目录目标，防止重复统计同一批文件（对齐 macOS StorageAnalysisEngine）。
    /// </summary>
    public static IReadOnlyList<StorageAnalysisTarget> DeduplicateTargets(IReadOnlyList<StorageAnalysisTarget> targets)
    {
        var cleaned = new List<StorageAnalysisTarget>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in targets)
        {
            var normalized = FileBrowserController.NormalizePath(t.Path);
            if (normalized == "/" || !seen.Add(normalized))
            {
                continue;
            }

            var displayName = string.IsNullOrWhiteSpace(t.Name) ? GetLastSegment(normalized) : t.Name.Trim();
            cleaned.Add(new StorageAnalysisTarget(displayName, normalized));
        }

        var ordered = cleaned
            .OrderBy(static t => t.Path.Split('/', StringSplitOptions.RemoveEmptyEntries).Length)
            .ThenBy(static t => t.Path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var nonOverlapping = new List<StorageAnalysisTarget>();
        foreach (var target in ordered)
        {
            var covered = nonOverlapping.Any(ancestor =>
                target.Path.StartsWith(ancestor.Path + "/", StringComparison.Ordinal));
            if (!covered)
            {
                nonOverlapping.Add(target);
            }
        }

        return nonOverlapping;
    }

    private async Task<IReadOnlyList<StorageAnalysisTarget>> DiscoverAllShareTargetsAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, CancellationToken ct)
    {
        var targets = new List<StorageAnalysisTarget>();
        var offset = 0;
        const int pageSize = 500;
        while (true)
        {
            var page = await fileRepository.ListSharesAsync(profile, capabilities, session, offset, pageSize, ct: ct)
                .ConfigureAwait(false);
            foreach (var share in page.Items)
            {
                targets.Add(new StorageAnalysisTarget(share.Name, share.Path));
            }

            offset += page.Items.Count;
            if (page.Items.Count == 0 || offset >= page.Total)
            {
                break;
            }
        }

        return DeduplicateTargets(targets);
    }

    private async Task<IReadOnlyList<FileItem>> ListFolderAllPagesAsync(
        NasProfile profile, CapabilitySet capabilities, AuthSession session, string folderPath, CancellationToken ct)
    {
        var items = new List<FileItem>();
        var offset = 0;
        const int pageSize = 500;
        while (true)
        {
            var page = await fileRepository.ListFolderAsync(
                profile, capabilities, session, folderPath, offset: offset, limit: pageSize, ct: ct)
                .ConfigureAwait(false);
            items.AddRange(page.Items);
            offset += page.Items.Count;
            if (page.Items.Count == 0 || offset >= page.Total)
            {
                break;
            }
        }

        return items;
    }

    private async Task<(IReadOnlyList<StorageDuplicateGroup> Groups, bool Limited, bool Md5Unavailable, int FailedChecks)> DetectDuplicatesAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        AuthSession session,
        IReadOnlyList<FileItem> files,
        StorageAnalysisOptions options,
        IProgress<StorageAnalysisProgress>? progress,
        CancellationToken ct)
    {
        var sameSizeGroups = files
            .Where(static f => f.Size > 0)
            .GroupBy(static f => f.Size)
            .Where(static g => g.Count() > 1)
            .OrderByDescending(static g => g.Key)
            .ToArray();

        if (!options.ComputeDuplicateMd5)
        {
            var sizeGroups = sameSizeGroups
                .Select(g => new StorageDuplicateGroup(
                    Key: $"size:{g.Key}",
                    SizeBytes: g.Key,
                    Md5Hash: null,
                    Files: g.OrderBy(static f => f.Path, StringComparer.Ordinal).ToArray()))
                .OrderByDescending(static g => g.ReclaimableBytes)
                .ToArray();
            return (sizeGroups, false, false, 0);
        }

        var allCandidates = sameSizeGroups.SelectMany(static g => g).ToArray();
        var candidates = allCandidates.Take(Math.Max(1, options.MaxDuplicateMd5Candidates)).ToArray();
        var wasLimited = allCandidates.Length > candidates.Length;

        var byHash = new Dictionary<string, (long Size, string Hash, List<FileItem> Items)>(StringComparer.Ordinal);
        var unavailable = false;
        var failedChecks = 0;

        for (var i = 0; i < candidates.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var file = candidates[i];
            progress?.Report(new StorageAnalysisProgress("hashing", i, candidates.Length, file.Path));

            try
            {
                var md5 = await fileRepository.ComputeFileMd5Async(profile, capabilities, session, file.Path, ct)
                    .ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(md5))
                {
                    failedChecks++;
                    continue;
                }

                var key = $"{file.Size}:{md5}";
                if (!byHash.TryGetValue(key, out var bucket))
                {
                    bucket = (file.Size, md5, []);
                    byHash[key] = bucket;
                }

                bucket.Items.Add(file);
            }
            catch (AppErrorException ex) when (ex.Category is AppErrorCategory.ApiUnavailable or AppErrorCategory.VersionUnsupported)
            {
                unavailable = true;
                break;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                failedChecks++;
            }
        }

        if (unavailable)
        {
            // MD5 能力不可用时退回按同尺寸给出候选组并明确标记 DuplicateMd5Unavailable=true。
            var fallback = sameSizeGroups
                .Select(g => new StorageDuplicateGroup(
                    Key: $"size:{g.Key}",
                    SizeBytes: g.Key,
                    Md5Hash: null,
                    Files: g.OrderBy(static f => f.Path, StringComparer.Ordinal).ToArray()))
                .OrderByDescending(static g => g.ReclaimableBytes)
                .ToArray();
            return (fallback, wasLimited, true, failedChecks);
        }

        var groups = byHash
            .Where(static kv => kv.Value.Items.Count > 1)
            .Select(static kv => new StorageDuplicateGroup(
                Key: kv.Key,
                SizeBytes: kv.Value.Size,
                Md5Hash: kv.Value.Hash,
                Files: kv.Value.Items.OrderBy(static f => f.Path, StringComparer.Ordinal).ToArray()))
            .OrderByDescending(static g => g.ReclaimableBytes)
            .ToArray();

        return (groups, wasLimited, false, failedChecks);
    }

    private static void AccumulateDirectories(FileItem file, string rootPath, Dictionary<string, UsageAccumulator> usages)
    {
        var prefix = rootPath + "/";
        if (!file.Path.StartsWith(prefix, StringComparison.Ordinal))
        {
            return;
        }

        var directory = FileBrowserController.GetParentPath(file.Path);
        while (directory.StartsWith(prefix, StringComparison.Ordinal) && directory.Length > rootPath.Length)
        {
            GetOrCreate(usages, directory).Add(file.Size);
            var parent = FileBrowserController.GetParentPath(directory);
            if (string.Equals(parent, directory, StringComparison.Ordinal))
            {
                break;
            }

            directory = parent;
        }
    }

    private static string ClassifyActivityBucket(FileItem file, DateTimeOffset now)
    {
        if (file.Time?.ModifiedTime is not { } mtime || mtime <= 0)
        {
            return "Unknown";
        }

        var days = (now - DateTimeOffset.FromUnixTimeSeconds(mtime)).TotalDays;
        if (days <= 7) return "Last7Days";
        if (days <= 30) return "Last30Days";
        if (days <= 90) return "Last90Days";
        if (days <= 365) return "Last365Days";
        return "Older";
    }

    private static string GetLastSegment(string path)
    {
        var trimmed = path.TrimEnd('/');
        var idx = trimmed.LastIndexOf('/');
        return idx >= 0 ? trimmed[(idx + 1)..] : trimmed;
    }

    private static UsageAccumulator GetOrCreate<TKey>(Dictionary<TKey, UsageAccumulator> map, TKey key)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var acc))
        {
            acc = new UsageAccumulator();
            map[key] = acc;
        }

        return acc;
    }

    private sealed class UsageAccumulator
    {
        public long UsedBytes { get; private set; }
        public int FileCount { get; private set; }
        public int UnmeasuredFileCount { get; private set; }

        public void Add(long size)
        {
            FileCount++;
            if (size >= 0)
            {
                UsedBytes += size;
            }
            else
            {
                UnmeasuredFileCount++;
            }
        }
    }
}
