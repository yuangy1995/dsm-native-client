using System.Text.Json;
using LanStash.Domain;

namespace LanStash.Infrastructure;

public sealed partial class DsmRepository
{
    public async Task<FilePage> ListFilesAsync(
        string path,
        CancellationToken cancellationToken = default) =>
        await ListFilesAsync(
            path,
            0,
            500,
            FileListOptions.Default,
            cancellationToken).ConfigureAwait(false);

    public async Task<FilePage> ListFilesAsync(
        string path,
        int offset,
        int limit,
        CancellationToken cancellationToken = default) =>
        await ListFilesAsync(
            path,
            offset,
            limit,
            FileListOptions.Default,
            cancellationToken).ConfigureAwait(false);

    public async Task<FilePage> ListFilesAsync(
        string path,
        int offset,
        int limit,
        FileListOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        if (path.Length != 0 && !DsmFixtureParser.ValidListPath(path))
            throw new ArgumentException("file.list.invalid-path", nameof(path));
        const string api = "SYNO.FileStation.List";
        var capability = Required(api);
        if (_profile.Id != _session.ProfileId || string.IsNullOrEmpty(_session.Sid) || capability.Name != api || capability.MinVersion > 2 || capability.MaxVersion < 1)
            throw new NotSupportedException("file.list.unsupported");
        var version = Math.Min(2, capability.MaxVersion);
        var method = path.Length == 0 ? "list_share" : "list";
        var effectiveOptions = method == "list_share"
            ? options.NormalizeForSharedRoot()
            : options;
        var parameters = new Dictionary<string, string>
        {
            ["offset"] = offset.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["limit"] = Math.Min(limit, 500).ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["sort_by"] = ShareParameterString(api, SortFieldValue(effectiveOptions.SortField)),
            ["sort_direction"] = ShareParameterString(api, SortDirectionValue(effectiveOptions.SortDirection)),
            ["additional"] = "[\"real_path\",\"size\",\"owner\",\"time\",\"perm\",\"volume_status\"]",
        };
        if (method == "list")
        {
            parameters["folder_path"] = ShareParameterString(api, path);
            var fileType = TypeFilterValue(effectiveOptions.TypeFilter);
            if (fileType is not null)
            {
                parameters["filetype"] = ShareParameterString(api, fileType);
            }
        }
        var data = await _api.CallAsync(
            _profile, _session, capability with { MinVersion = version, MaxVersion = version },
            method,
            parameters,
            cancellationToken).ConfigureAwait(false);
        var page = ParseFilePage(
            data,
            method == "list" ? "files" : "shares",
            offset,
            Math.Min(limit, 500));
        var prefix = path + "/";
        if (page.Items.Any(item => !item.Path.StartsWith(prefix, StringComparison.Ordinal) ||
            item.Path[prefix.Length..].Contains('/')))
            throw new InvalidDataException("file.list.outside-directory");
        return page;
    }

    private static string SortFieldValue(FileListSortField field) => field switch
    {
        FileListSortField.Name => "name",
        FileListSortField.Size => "size",
        FileListSortField.ModifiedTime => "mtime",
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    private static string SortDirectionValue(FileListSortDirection direction) => direction switch
    {
        FileListSortDirection.Ascending => "asc",
        FileListSortDirection.Descending => "desc",
        _ => throw new ArgumentOutOfRangeException(nameof(direction)),
    };

    private static string? TypeFilterValue(FileListTypeFilter filter) => filter switch
    {
        FileListTypeFilter.All => null,
        FileListTypeFilter.Files => "file",
        FileListTypeFilter.Folders => "dir",
        _ => throw new ArgumentOutOfRangeException(nameof(filter)),
    };

    public async Task<byte[]> ReadFileRangeAsync(
        string remotePath,
        long offset,
        long length,
        CancellationToken cancellationToken = default)
    {
        var result = await ReadFileRangeResultAsync(
            remotePath,
            offset,
            length,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.RequestedStart != 0 || result.RequestedLength != result.TotalLength)
        {
            throw new FileRangeContractException(
                FileRangeContractFailure.UnsafeSegmentedRead,
                "The byte-array compatibility API cannot prove consistency across multiple ranges.",
                result.StatusCode);
        }
        return result.Bytes;
    }

    public Task<FileRangeReadResult> ReadFileRangeResultAsync(
        string remotePath,
        long offset,
        long length,
        string? expectedContentVersion = null,
        long? expectedTotalLength = null,
        CancellationToken cancellationToken = default) =>
        _api.ReadFileRangeResultAsync(
            _profile,
            _session,
            Required("SYNO.FileStation.Download"),
            remotePath,
            offset,
            length,
            expectedContentVersion,
            expectedTotalLength,
            cancellationToken);

    public Task StreamFolderArchiveAsync(
        string remotePath,
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> writeChunkAsync,
        CancellationToken cancellationToken = default) =>
        _api.StreamFolderArchiveAsync(
            _profile,
            _session,
            Required("SYNO.FileStation.Download"),
            remotePath,
            writeChunkAsync,
            cancellationToken);

    public Task StreamArchiveAsync(IReadOnlyList<string> remotePaths,
        Func<ReadOnlyMemory<byte>, CancellationToken, ValueTask> writeChunkAsync,
        CancellationToken cancellationToken = default) =>
        _api.StreamArchiveAsync(_profile, _session, Required("SYNO.FileStation.Download"), remotePaths, writeChunkAsync, cancellationToken);

    public async Task<IReadOnlyList<FileItem>> SearchFilesAsync(
        string path,
        string query,
        CancellationToken cancellationToken = default)
    {
        // 旧调用方与页面搜索使用同一生命周期，避免首批截断和取消后遗漏清理。
        var result = await ((IFileSearchRepository)this).SearchAsync(
            new FileSearchRequest(path, query, Recursive: true), cancellationToken).ConfigureAwait(false);
        return result.Items;
    }

    public async Task CreateFolderAsync(
        string parentPath,
        string name,
        CancellationToken cancellationToken = default)
    {
        ValidateName(name);
        var capability = Required("SYNO.FileStation.CreateFolder");
        var folderPath = string.IsNullOrWhiteSpace(parentPath) ? "/" : parentPath;
        await CallAsync(
            "SYNO.FileStation.CreateFolder",
            "create",
            new Dictionary<string, string>
            {
                ["folder_path"] = DsmApiClient.EncodeParameter(capability, folderPath),
                ["name"] = DsmApiClient.EncodeParameter(capability, name.Trim()),
                ["force_parent"] = "false",
            },
            cancellationToken).ConfigureAwait(false);
        await VerifyFileExistsAsync(parentPath, name.Trim(), cancellationToken).ConfigureAwait(false);
    }

    public async Task RenameAsync(
        string path,
        string newName,
        CancellationToken cancellationToken = default)
    {
        ValidateName(newName);
        var capability = Required("SYNO.FileStation.Rename");
        await CallAsync(
            "SYNO.FileStation.Rename",
            "rename",
            new Dictionary<string, string>
            {
                ["path"] = DsmApiClient.EncodeParameter(capability, path),
                ["name"] = DsmApiClient.EncodeParameter(capability, newName.Trim()),
            },
            cancellationToken).ConfigureAwait(false);
        var parent = path.Contains('/') ? path[..path.LastIndexOf('/')] : string.Empty;
        await VerifyFileExistsAsync(parent, newName.Trim(), cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteFilesAsync(
        IReadOnlyList<string> paths,
        CancellationToken cancellationToken = default)
    {
        if (paths.Count == 0)
        {
            throw new ArgumentException(UserText.Key("WinShared73a4d6d9c92df71c"), nameof(paths));
        }
        await CallVoidAsync(
            "SYNO.FileStation.Delete",
            "start",
            new Dictionary<string, string>
            {
                ["path"] = JsonSerializer.Serialize(paths),
                ["recursive"] = "true",
                ["accurate_progress"] = "true",
            },
            cancellationToken).ConfigureAwait(false);
        await WaitUntilAsync(
            async () =>
            {
                foreach (var group in paths.GroupBy(ParentPath))
                {
                    var page = await ListFilesAsync(group.Key, cancellationToken).ConfigureAwait(false);
                    var remaining = page.Items.Select(item => item.Path).ToHashSet(StringComparer.Ordinal);
                    if (group.Any(remaining.Contains))
                    {
                        return false;
                    }
                }
                return true;
            },
            UserText.Key("WinSharedfea22978bfdec072"),
            cancellationToken).ConfigureAwait(false);
    }

    private static string ParentPath(string path)
    {
        var index = path.LastIndexOf('/');
        return index > 0 ? path[..index] : string.Empty;
    }

    private async Task VerifyFileExistsAsync(
        string parent,
        string name,
        CancellationToken cancellationToken)
    {
        var page = await ListFilesAsync(
            string.IsNullOrWhiteSpace(parent) ? "/" : parent,
            cancellationToken).ConfigureAwait(false);
        if (!page.Items.Any(item => string.Equals(item.Name, name, StringComparison.Ordinal)))
        {
            throw new DsmException(
                UserText.Key("WinShared0dc50225eea5c275"),
                UserText.Key("WinShared6e75c1fff5138b30"));
        }
    }
}
