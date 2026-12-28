using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Features.Files;
using LanStash.Application.Session;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;

namespace LanStash.App.Features.Files;

public sealed partial class FileWorkspaceView
{
    private CancellationToken ResetLoadCts()
    {
        Interlocked.Increment(ref _loadGeneration);
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        return _loadCts.Token;
    }

    private async Task LoadCurrentSectionAsync()
    {
        switch (_sectionKind)
        {
            case WorkspaceSectionKind.Recycle:
                await LoadRecycleSectionAsync();
                break;
            case WorkspaceSectionKind.Recent:
                LoadRecentSection();
                break;
            case WorkspaceSectionKind.Favorites:
                await LoadFavoritesSectionAsync();
                break;
            case WorkspaceSectionKind.SharedLinks:
                await LoadShareLinksSectionAsync();
                break;
            case WorkspaceSectionKind.RemoteLocations:
                await LoadRemoteLocationsSectionAsync();
                break;
            default:
                await LoadPathAsync(_controller.CurrentPath == "/" ? _initialPath : _controller.CurrentPath, pushHistory: false);
                break;
        }
    }

    private async Task LoadPathAsync(string path, bool pushHistory)
    {
        if (_workspace is null)
        {
            return;
        }

        var normalizedTarget = FileBrowserController.NormalizePath(path);
        var isSameDirectoryRefresh = !pushHistory &&
                                     _sectionKind == WorkspaceSectionKind.Files &&
                                     !_isShowingServerSearchResults &&
                                     _visibleItems.Count > 0 &&
                                     string.Equals(normalizedTarget, _controller.CurrentPath, StringComparison.Ordinal);
        var savedScrollOffset = isSameDirectoryRefresh ? GetActiveFileScrollViewer()?.Offset : null;

        var ct = ResetLoadCts();
        var generation = _loadGeneration;
        _sectionKind = WorkspaceSectionKind.Files;
        _isShowingServerSearchResults = false;
        _activeAdvancedSearchQuery = null;
        UnindexedSearchWarningBanner.IsVisible = false;
        UpdateSectionHeaderChrome();
        if (!isSameDirectoryRefresh)
        {
            SetLoading(true);
        }

        try
        {
            _allItems = await _controller.LoadDirectoryAsync(_workspace, path, pushHistory, ct);
            if (ct.IsCancellationRequested || generation != _loadGeneration || !_workspace.Lease.IsCurrent)
            {
                return;
            }

            RebuildBreadcrumbs();
            UpdateSectionHeaderChrome();
            SetLoading(false);
            ApplyFilterAndRender();

            if (savedScrollOffset is { } offset)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!_isDisposed && GetActiveFileScrollViewer() is { } sv)
                    {
                        sv.Offset = offset;
                    }
                }, DispatcherPriority.Loaded);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (generation == _loadGeneration)
            {
                ShowErrorState(LocalizationService.Current.GetErrorMessage(ex));
            }
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                SetLoading(false);
            }
        }
    }

    private async Task LoadRecycleSectionAsync()
    {
        if (_workspace is null)
        {
            return;
        }

        var ct = ResetLoadCts();
        var generation = _loadGeneration;
        UpdateSectionHeaderChrome();
        SetLoading(true);

        try
        {
            var items = await AppRuntimeServices.Current.FileRepository.ListRecycleItemsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                sharePath: null,
                ct: ct);
            if (ct.IsCancellationRequested || generation != _loadGeneration)
            {
                return;
            }

            _allItems = items;
            SetLoading(false);
            ApplyFilterAndRender();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (generation == _loadGeneration)
            {
                ShowErrorState(LocalizationService.Current.GetErrorMessage(ex));
            }
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                SetLoading(false);
            }
        }
    }

    private void LoadRecentSection()
    {
        UpdateSectionHeaderChrome();
        if (_workspace is null)
        {
            _allItems = [];
        }
        else
        {
            _allItems = _controller.GetRecentItems(_workspace.Owner.ProfileId);
        }

        ClearRecentButton.IsEnabled = _allItems.Count > 0;
        ApplyFilterAndRender();
    }

    private async Task LoadFavoritesSectionAsync()
    {
        if (_workspace is null)
        {
            return;
        }

        var ct = ResetLoadCts();
        var generation = _loadGeneration;
        UpdateSectionHeaderChrome();
        SetLoading(true);

        try
        {
            var favs = await AppRuntimeServices.Current.FileRepository.ListFavoritesAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                ct);
            if (ct.IsCancellationRequested || generation != _loadGeneration)
            {
                return;
            }

            _favoritePaths.Clear();
            foreach (var f in favs)
            {
                _favoritePaths.Add(f.Path);
            }

            _allItems = favs.Select(static f => new FileItem(f.Name, f.Path, IsDirectory: true)).ToArray();
            SetLoading(false);
            ApplyFilterAndRender();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (generation == _loadGeneration)
            {
                ShowErrorState(LocalizationService.Current.GetErrorMessage(ex));
            }
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                SetLoading(false);
            }
        }
    }

    private async Task LoadShareLinksSectionAsync()
    {
        if (_workspace is null)
        {
            return;
        }

        var ct = ResetLoadCts();
        var generation = _loadGeneration;
        UpdateSectionHeaderChrome();
        SetLoading(true);

        try
        {
            var links = await AppRuntimeServices.Current.FileRepository.ListShareLinksAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                ct);
            if (ct.IsCancellationRequested || generation != _loadGeneration)
            {
                return;
            }

            _allShareLinks = links;
            SetLoading(false);
            ApplyShareLinksFilter();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (generation == _loadGeneration)
            {
                ShowErrorState(LocalizationService.Current.GetErrorMessage(ex));
            }
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                SetLoading(false);
            }
        }
    }

    private void ApplyShareLinksFilter()
    {
        var keyword = (SearchBox.Text ?? string.Empty).Trim();
        var filtered = string.IsNullOrEmpty(keyword)
            ? _allShareLinks
            : _allShareLinks.Where(l =>
                l.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                l.Path.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                l.Url.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToArray();

        _shareLinkRows.Clear();
        foreach (var link in filtered)
        {
            _shareLinkRows.Add(new FileShareLinkPresentation(link));
        }

        ItemCountText.Text = LocalizationService.Current.Format("FilesItemCount", _shareLinkRows.Count);
        if (_shareLinkRows.Count == 0)
        {
            ShowEmptyStateForCurrentSection(isFiltered: _allShareLinks.Count > 0 && !string.IsNullOrEmpty(keyword));
            return;
        }

        HideAllContentStates();
        ShareLinksListView.IsVisible = true;
    }

    private async Task LoadRemoteLocationsSectionAsync()
    {
        if (_workspace is null)
        {
            return;
        }

        var ct = ResetLoadCts();
        var generation = _loadGeneration;
        UpdateSectionHeaderChrome();
        SetLoading(true);

        // 为远程挂载与 VFS 探测设置独立上限超时，防止异常挂载/接口挂起导致“远程位置”永久卡在加载态。
        using var boundedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        boundedCts.CancelAfter(TimeSpan.FromSeconds(10));
        var probeCt = boundedCts.Token;

        var rendered = false;
        try
        {
            var repo = AppRuntimeServices.Current.FileRepository;
            var profile = _workspace.ActiveConnectionProfile;
            var caps = _workspace.Capabilities;
            var session = _workspace.Session;

            var mountsTask = Task.Run<IReadOnlyList<RemoteLocationPresentation>>(async () =>
            {
                var items = new List<RemoteLocationPresentation>();
                try
                {
                    var mountSnapshot = await repo.ListMountsAsync(profile, caps, session, probeCt).ConfigureAwait(false);
                    foreach (var remote in mountSnapshot.RemoteMounts)
                    {
                        items.Add(new RemoteLocationPresentation(remote));
                    }

                    foreach (var iso in mountSnapshot.IsoMounts)
                    {
                        items.Add(new RemoteLocationPresentation(iso));
                    }

                    return items;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    // 回退至虚拟文件夹查询，兼容不支持 Mount.List 的设备（并发查询避免串行超时）。
                    var vfTasks = new[] { "cifs", "nfs", "iso" }.Select(async kind =>
                    {
                        try
                        {
                            var vfolders = await repo.ListVirtualFoldersAsync(profile, caps, session, kind, probeCt).ConfigureAwait(false);
                            return vfolders
                                .Select(vf => new RemoteLocationPresentation(new RemoteMountEntry(
                                    vf.Path, vf.RealPath ?? vf.Path, kind, AutoMount: false, IsIso: kind == "iso")))
                                .ToArray();
                        }
                        catch
                        {
                            return Array.Empty<RemoteLocationPresentation>();
                        }
                    });

                    var batches = await Task.WhenAll(vfTasks).ConfigureAwait(false);
                    foreach (var batch in batches)
                    {
                        items.AddRange(batch);
                    }

                    return items;
                }
            }, probeCt);

            var vfsTask = Task.Run<IReadOnlyList<RemoteLocationPresentation>>(async () =>
            {
                try
                {
                    var vfsProfiles = await repo.ListVfsProfilesAsync(profile, caps, session, probeCt).ConfigureAwait(false);
                    return vfsProfiles.Select(static p => new RemoteLocationPresentation(p)).ToArray();
                }
                catch
                {
                    // 当前 NAS 未启用或无权读取 VFS 远程连接时不阻断本地挂载显示。
                    return Array.Empty<RemoteLocationPresentation>();
                }
            }, probeCt);

            var collected = new List<RemoteLocationPresentation>();
            try
            {
                await Task.WhenAll(mountsTask, vfsTask);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // 单源超时触发取消时继续渲染已收集到的结果（或干净空态），绝不留在加载态。
            }

            if (mountsTask.Status == TaskStatus.RanToCompletion)
            {
                collected.AddRange(mountsTask.Result);
            }

            if (vfsTask.Status == TaskStatus.RanToCompletion)
            {
                collected.AddRange(vfsTask.Result);
            }

            if (ct.IsCancellationRequested || generation != _loadGeneration)
            {
                return;
            }

            _allRemoteLocations = collected;
            SetLoading(false);
            ApplyRemoteLocationsFilter();
            rendered = true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // 用户已切换至其他分区，新分区接管界面状态。
        }
        catch (Exception ex)
        {
            if (generation == _loadGeneration)
            {
                ItemCountText.Text = LocalizationService.Current.Format("FilesItemCount", 0);
                ShowErrorState(LocalizationService.Current.GetErrorMessage(ex));
                rendered = true;
            }
        }
        finally
        {
            if (generation == _loadGeneration)
            {
                SetLoading(false);
                if (!rendered && _sectionKind == WorkspaceSectionKind.RemoteLocations)
                {
                    _allRemoteLocations = [];
                    ApplyRemoteLocationsFilter();
                }
            }
        }
    }

    private void ApplyRemoteLocationsFilter()
    {
        var keyword = (SearchBox.Text ?? string.Empty).Trim();
        var filtered = _allRemoteLocations.Where(r =>
            (_remoteFilterCategory == "all" || string.Equals(r.Category, _remoteFilterCategory, StringComparison.OrdinalIgnoreCase)) &&
            (string.IsNullOrEmpty(keyword) ||
             r.DisplayName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
             r.SourceSummary.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
             r.MountPoint.Contains(keyword, StringComparison.OrdinalIgnoreCase))).ToArray();

        _remoteLocationRows.Clear();
        foreach (var row in filtered)
        {
            _remoteLocationRows.Add(row);
        }

        ItemCountText.Text = LocalizationService.Current.Format("FilesItemCount", _remoteLocationRows.Count);
        if (_remoteLocationRows.Count == 0)
        {
            var isFiltered = _allRemoteLocations.Count > 0 && (_remoteFilterCategory != "all" || !string.IsNullOrEmpty(keyword));
            ShowEmptyStateForCurrentSection(isFiltered);
            return;
        }

        HideAllContentStates();
        RemoteLocationsListView.IsVisible = true;
    }

    private void ApplyFilterAndRender()
    {
        CancelAndDisposeCts(ref _thumbCts);
        _thumbCts = new CancellationTokenSource();
        var ct = _thumbCts.Token;

        var keyword = (SearchBox.Text ?? string.Empty).Trim();
        ClearSearchButton.IsVisible = !string.IsNullOrEmpty(keyword) || _isShowingServerSearchResults;

        if (_sectionKind == WorkspaceSectionKind.SharedLinks)
        {
            ApplyShareLinksFilter();
            return;
        }

        if (_sectionKind == WorkspaceSectionKind.RemoteLocations)
        {
            ApplyRemoteLocationsFilter();
            return;
        }

        var filtered = string.IsNullOrEmpty(keyword) || _isShowingServerSearchResults
            ? _allItems
            : _allItems.Where(i => i.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToArray();

        var sortedGroups = _controller.ApplySortAndGroup(filtered);
        var preservedSelection = new HashSet<string>(_selectedPaths, StringComparer.Ordinal);

        DisposeVisibleThumbnails();
        _visibleItems.Clear();
        _groupedSections.Clear();

        foreach (var group in sortedGroups)
        {
            var groupPresentationItems = new ObservableCollection<FilePresentationItem>();
            foreach (var item in group.Items)
            {
                var vm = new FilePresentationItem(item, _gridSizeMode)
                {
                    IsSelected = preservedSelection.Contains(item.Path),
                };
                _visibleItems.Add(vm);
                groupPresentationItems.Add(vm);
            }

            _groupedSections.Add(new FileGroupSection(LocalizeGroupHeader(group.GroupKey), groupPresentationItems));
        }

        _selectedPaths.IntersectWith(_visibleItems.Select(static i => i.Path));
        ItemCountText.Text = LocalizationService.Current.Format("FilesItemCount", _visibleItems.Count);
        RefreshSelectionDependentUi();

        if (_visibleItems.Count == 0)
        {
            var isFiltered = (_allItems.Count > 0 && !string.IsNullOrEmpty(keyword)) || _isShowingServerSearchResults;
            ShowEmptyStateForCurrentSection(isFiltered);
            return;
        }

        SetLoading(false);
        ErrorStatePanel.IsVisible = false;
        UpdateViewModeVisuals();
        _ = LoadThumbnailsAsync(_visibleItems.Where(static i => i.Item.SupportsThumbnail).Take(300).ToArray(), ct);
    }

    private static string LocalizeGroupHeader(string groupKey)
    {
        var l10n = LocalizationService.Current;
        return groupKey switch
        {
            "Folder" => l10n.GetString("FilesGroupLabelFolder"),
            "Image" => l10n.GetString("FilesGroupLabelImage"),
            "Video" => l10n.GetString("FilesGroupLabelVideo"),
            "Audio" => l10n.GetString("FilesGroupLabelAudio"),
            "Document" => l10n.GetString("FilesGroupLabelDocument"),
            "Archive" => l10n.GetString("FilesGroupLabelArchive"),
            "Other" => l10n.GetString("FilesGroupLabelOther"),
            "Today" => l10n.GetString("FilesGroupLabelToday"),
            "Last7Days" => l10n.GetString("FilesGroupLabelLast7Days"),
            "Last30Days" => l10n.GetString("FilesGroupLabelLast30Days"),
            "ThisYear" => l10n.GetString("FilesGroupLabelThisYear"),
            "Older" => l10n.GetString("FilesGroupLabelOlder"),
            "Empty" => l10n.GetString("FilesGroupLabelEmpty"),
            "Small" => l10n.GetString("FilesGroupLabelSmall"),
            "Medium" => l10n.GetString("FilesGroupLabelMedium"),
            "Large" => l10n.GetString("FilesGroupLabelLarge"),
            "Unknown" => l10n.GetString("FilesGroupLabelUnknown"),
            _ => l10n.GetString("FilesGroupNone"),
        };
    }

    private async Task LoadThumbnailsAsync(IReadOnlyList<FilePresentationItem> targets, CancellationToken ct)
    {
        if (targets.Count == 0 || _workspace is null)
        {
            return;
        }

        using var gate = new SemaphoreSlim(4);
        var tasks = targets.Select(async vm =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var bytes = await AppRuntimeServices.Current.FileRepository.GetThumbnailAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    vm.Item.Path,
                    "medium",
                    ct).ConfigureAwait(false);
                if (bytes is not { Length: > 0 } || ct.IsCancellationRequested)
                {
                    return;
                }

                using var ms = new MemoryStream(bytes);
                var bmp = Bitmap.DecodeToWidth(ms, 180);
                Dispatcher.UIThread.Post(() => vm.Thumbnail = bmp);
            }
            catch
            {
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    // ==================== 导航与搜索事件 ====================

    private async void BackButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || !_controller.CanGoBack)
        {
            return;
        }

        var ct = ResetLoadCts();
        SetLoading(true);
        try
        {
            _allItems = await _controller.GoBackAsync(_workspace, ct);
            RebuildBreadcrumbs();
            UpdateSectionHeaderChrome();
            SetLoading(false);
            ApplyFilterAndRender();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ShowErrorState(LocalizationService.Current.GetErrorMessage(ex));
        }
        finally
        {
            SetLoading(false);
        }
    }

    private async void ForwardButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || !_controller.CanGoForward)
        {
            return;
        }

        var ct = ResetLoadCts();
        SetLoading(true);
        try
        {
            _allItems = await _controller.GoForwardAsync(_workspace, ct);
            RebuildBreadcrumbs();
            UpdateSectionHeaderChrome();
            SetLoading(false);
            ApplyFilterAndRender();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ShowErrorState(LocalizationService.Current.GetErrorMessage(ex));
        }
        finally
        {
            SetLoading(false);
        }
    }

    private void UpButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_controller.CanGoUp)
        {
            _ = LoadPathAsync(FileBrowserController.GetParentPath(_controller.CurrentPath), pushHistory: true);
        }
    }

    private void RefreshButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isShowingServerSearchResults && _activeAdvancedSearchQuery is not null)
        {
            _ = ExecuteServerSearchAsync(_activeAdvancedSearchQuery);
            return;
        }

        _ = LoadCurrentSectionAsync();
    }

    private void SearchBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        ClearSearchButton.IsVisible = !string.IsNullOrWhiteSpace(SearchBox.Text) || _isShowingServerSearchResults;
        if (!_isRecursiveSearchMode || _sectionKind != WorkspaceSectionKind.Files)
        {
            ApplyFilterAndRender();
        }
    }

    private void SubmitSearchButton_Click(object? sender, RoutedEventArgs e)
    {
        var text = (SearchBox.Text ?? string.Empty).Trim();
        if (_isRecursiveSearchMode && _sectionKind == WorkspaceSectionKind.Files && !string.IsNullOrEmpty(text))
        {
            var scopeFolders = ResolveSearchScopeFolders();
            _ = ExecuteServerSearchAsync(new FileSearchQuery(scopeFolders, text, Recursive: true));
        }
        else
        {
            ApplyFilterAndRender();
        }
    }

    private void SearchBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            var text = (SearchBox.Text ?? string.Empty).Trim();
            if (_isRecursiveSearchMode && _sectionKind == WorkspaceSectionKind.Files && !string.IsNullOrEmpty(text))
            {
                var scopeFolders = ResolveSearchScopeFolders();
                _ = ExecuteServerSearchAsync(new FileSearchQuery(scopeFolders, text, Recursive: true));
            }
            else
            {
                ApplyFilterAndRender();
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ClearSearchButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    private void SearchScopeToggleButton_Click(object? sender, RoutedEventArgs e)
    {
        _isRecursiveSearchMode = !_isRecursiveSearchMode;
        UpdateSearchScopeVisuals();
        if (!_isRecursiveSearchMode && _isShowingServerSearchResults)
        {
            ExitServerSearchButton_Click(sender, e);
        }
        else if (_isRecursiveSearchMode && !string.IsNullOrWhiteSpace(SearchBox.Text) && _sectionKind == WorkspaceSectionKind.Files)
        {
            _ = ExecuteServerSearchAsync(new FileSearchQuery(ResolveSearchScopeFolders(), SearchBox.Text.Trim(), Recursive: true));
        }
    }

    private void ClearSearchButton_Click(object? sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        if (_isShowingServerSearchResults)
        {
            ExitServerSearchButton_Click(sender, e);
        }
        else if (_sectionKind == WorkspaceSectionKind.RemoteLocations && _remoteFilterCategory != "all")
        {
            SetRemoteFilterCategory("all");
        }
        else
        {
            ApplyFilterAndRender();
        }
    }

    private void ExitServerSearchButton_Click(object? sender, RoutedEventArgs e)
    {
        _isShowingServerSearchResults = false;
        _activeAdvancedSearchQuery = null;
        UnindexedSearchWarningBanner.IsVisible = false;
        SearchBox.Text = string.Empty;
        _ = LoadPathAsync(_controller.CurrentPath, pushHistory: false);
    }

    private IReadOnlyList<string> ResolveSearchScopeFolders()
    {
        if (_controller.CurrentPath != "/")
        {
            return [_controller.CurrentPath];
        }

        var shares = _allItems.Where(static i => i.IsDirectory).Select(static i => i.Path).ToArray();
        return shares.Length > 0 ? shares : ["/"];
    }

    private async Task ExecuteServerSearchAsync(FileSearchQuery query)
    {
        if (_workspace is null)
        {
            return;
        }

        var ct = ResetLoadCts();
        _sectionKind = WorkspaceSectionKind.Files;
        _isShowingServerSearchResults = true;
        _activeAdvancedSearchQuery = query;
        UpdateSectionHeaderChrome();
        SetLoading(true, "FilesSearchingText");

        try
        {
            var result = await AppRuntimeServices.Current.FileRepository.SearchFilesAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                query,
                maxResults: 1000,
                ct: ct);
            if (ct.IsCancellationRequested)
            {
                return;
            }

            _allItems = result.Items;
            UnindexedSearchWarningBanner.IsVisible = result.HasNotIndexShare;
            SetLoading(false);
            ApplyFilterAndRender();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ShowErrorState(LocalizationService.Current.GetErrorMessage(ex));
        }
        finally
        {
            SetLoading(false);
        }
    }

    // ==================== 核心文件操作（上传 / 下载 / 剪切板 / 跨 NAS / 重命名 / 还原 / 删除） ====================

    private void EmptyPrimaryActionButton_Click(object? sender, RoutedEventArgs e) =>
        UploadFilesMenuItem_Click(sender, e);

    private async void UploadFilesMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        if (_controller.CurrentPath == "/")
        {
            ShowToastInfo(LocalizationService.Current.GetString("FilesRootWriteDisabledTooltip"), ToastKind.Warning);
            return;
        }

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            Title = LocalizationService.Current.GetString("FilesUploadFilesMenu"),
        });
        if (files.Count == 0)
        {
            return;
        }

        var localPaths = files
            .Select(static f => f.TryGetLocalPath())
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToArray();

        await UploadLocalPathsAsync(localPaths);
    }

    private async void UploadFolderMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        if (_controller.CurrentPath == "/")
        {
            ShowToastInfo(LocalizationService.Current.GetString("FilesRootWriteDisabledTooltip"), ToastKind.Warning);
            return;
        }

        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = true,
            Title = LocalizationService.Current.GetString("FilesUploadFolderMenu"),
        });
        if (folders.Count == 0)
        {
            return;
        }

        var localPaths = folders
            .Select(static f => f.TryGetLocalPath())
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Cast<string>()
            .ToArray();

        await UploadLocalPathsAsync(localPaths);
    }

    private async Task UploadLocalPathsAsync(IReadOnlyList<string> localPaths)
    {
        if (_workspace is null || _controller.CurrentPath == "/" || localPaths.Count == 0)
        {
            return;
        }

        var succeeded = 0;
        var failed = 0;
        foreach (var localPath in localPaths)
        {
            try
            {
                if (Directory.Exists(localPath))
                {
                    var folderResult = await _controller.UploadFolderAsync(_workspace, localPath, _controller.CurrentPath);
                    succeeded += folderResult.SucceededFiles + (folderResult.CreatedFolders > 0 && folderResult.SucceededFiles == 0 ? 1 : 0);
                    failed += folderResult.FailedFiles;
                }
                else if (File.Exists(localPath))
                {
                    var res = await _controller.UploadLocalFileAsync(_workspace, localPath, _controller.CurrentPath);
                    if (res.Status == MutationResultStatus.ConfirmedSuccess)
                    {
                        succeeded++;
                    }
                    else
                    {
                        failed++;
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
            }
        }

        if (succeeded > 0)
        {
            ShowToastInfo(
                LocalizationService.Current.Format("FilesUploadSummaryToast", succeeded, failed),
                failed == 0 ? ToastKind.Success : ToastKind.Warning);
        }

        await LoadPathAsync(_controller.CurrentPath, pushHistory: false);
    }

    private async void NewFolderButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        if (_controller.CurrentPath == "/")
        {
            ShowToastInfo(LocalizationService.Current.GetString("FilesRootWriteDisabledTooltip"), ToastKind.Warning);
            return;
        }

        var name = await DialogHelper.ShowTextInputAsync(
            owner,
            LocalizationService.Current.GetString("FilesNewFolderDialogTitle"),
            LocalizationService.Current.GetString("FilesNewFolderPrompt"),
            watermark: LocalizationService.Current.GetString("FilesNewFolderPlaceholder"));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.FileRepository.CreateFolderAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _controller.CurrentPath,
                name);
            ShowToastInfo(LocalizationService.Current.GetString("FilesFolderCreatedToast"), ToastKind.Success);
            await LoadPathAsync(_controller.CurrentPath, pushHistory: false);
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task CreateBlankFileAsync()
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _controller.CurrentPath == "/")
        {
            return;
        }

        var name = await DialogHelper.ShowTextInputAsync(
            owner,
            LocalizationService.Current.GetString("FilesNewBlankFileDialogTitle"),
            LocalizationService.Current.GetString("FilesNewBlankFilePrompt"),
            watermark: LocalizationService.Current.GetString("FilesNewBlankFilePlaceholder"));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            using var empty = new MemoryStream();
            await AppRuntimeServices.Current.FileRepository.UploadFileAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _controller.CurrentPath,
                name,
                empty,
                overwrite: "false");
            ShowToastInfo(LocalizationService.Current.GetString("FilesBlankFileCreatedToast"), ToastKind.Success);
            await LoadPathAsync(_controller.CurrentPath, pushHistory: false);
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private void PreviewSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        if (SelectedItems is [var item] && !item.IsDirectory)
        {
            OpenPreview(item);
        }
    }

    private async void DownloadSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedItems;
        if (selected.Count == 0 || _workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        if (selected.Count > 1 || selected[0].IsDirectory)
        {
            await DownloadSelectedAsZipAsync();
            return;
        }

        var target = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = selected[0].Name,
        });
        var localPath = target?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return;
        }

        try
        {
            await _controller.DownloadToFileAsync(_workspace, selected, localPath);
            ShowToastInfo(
                LocalizationService.Current.GetString("ToastDownloadCompleted"),
                ToastKind.Success,
                LocalizationService.Current.GetString("FilesShowInExplorerAction"),
                () => WindowsNetworkDriveService.RevealFileInExplorer(localPath));
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task DownloadSelectedAsZipAsync()
    {
        var selected = SelectedItems;
        if (selected.Count == 0 || _workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var suggestedName = selected.Count == 1
            ? $"{selected[0].Name}.zip"
            : $"{selected[0].Name}.zip";
        var target = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggestedName,
        });
        var localPath = target?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return;
        }

        try
        {
            await _controller.DownloadAsZipAsync(_workspace, selected, localPath);
            ShowToastInfo(
                LocalizationService.Current.GetString("ToastDownloadCompleted"),
                ToastKind.Success,
                LocalizationService.Current.GetString("FilesShowInExplorerAction"),
                () => WindowsNetworkDriveService.RevealFileInExplorer(localPath));
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task DownloadSelectedFolderAsync(FileItem folder)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || !folder.IsDirectory)
        {
            return;
        }

        var targets = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = false,
            Title = LocalizationService.Current.GetString("FilesContextDownloadFolder"),
        });
        var localParent = targets.FirstOrDefault()?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localParent))
        {
            return;
        }

        try
        {
            var result = await _controller.DownloadFolderAsDirectoryAsync(_workspace, folder, localParent);
            ShowToastInfo(
                LocalizationService.Current.Format("FilesFolderDownloadSummaryToast", result.SucceededFiles, result.FailedFiles),
                result.FailedFiles == 0 ? ToastKind.Success : ToastKind.Warning,
                LocalizationService.Current.GetString("FilesShowInExplorerAction"),
                () => WindowsNetworkDriveService.RevealFileInExplorer(Path.Combine(localParent, folder.Name)));
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private void CopySelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedItems;
        if (_workspace is null || selected.Count == 0)
        {
            return;
        }

        AppRuntimeServices.Current.ClipboardService.Copy(_workspace.Owner, selected);
        UpdatePasteButtonState();
        ShowToastInfo(LocalizationService.Current.GetString("ToastCopiedToClipboard"), ToastKind.Info);
    }

    private void CutSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedItems;
        if (_workspace is null || selected.Count == 0)
        {
            return;
        }

        AppRuntimeServices.Current.ClipboardService.Cut(_workspace.Owner, selected);
        UpdatePasteButtonState();
        ShowToastInfo(LocalizationService.Current.GetString("ToastCutToClipboard"), ToastKind.Info);
    }

    private async void PasteButton_Click(object? sender, RoutedEventArgs e)
    {
        var clipboard = AppRuntimeServices.Current.ClipboardService;
        if (_workspace is null || ResolveHostWindow() is not { } owner || clipboard.Current is not { } payload || _controller.CurrentPath == "/")
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var conflicts = clipboard.FindConflictingNames(_allItems);
        var resolution = FileConflictResolution.Skip;
        if (conflicts.Count > 0)
        {
            var choice = await DialogHelper.ShowThreeChoiceAsync(
                owner,
                l10n.GetString("PasteConflictTitle"),
                l10n.Format("PasteConflictMessage", string.Join(", ", conflicts.Take(3))),
                l10n.GetString("PasteConflictReplace"),
                l10n.GetString("PasteConflictSkip"),
                l10n.GetString("ActionCancel"),
                isPrimaryDestructive: true);

            // 关闭窗口或按 Esc 始终返回 Cancel，绝不静默跳过或覆盖。
            if (choice == ThreeChoiceResult.Cancel)
            {
                return;
            }

            resolution = choice == ThreeChoiceResult.Primary
                ? FileConflictResolution.Overwrite
                : FileConflictResolution.Skip;
        }

        try
        {
            if (!clipboard.IsCrossNas(_workspace.Owner.ProfileId))
            {
                await AppRuntimeServices.Current.FileRepository.CopyOrMoveAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    payload.Items.Select(static i => i.Path).ToArray(),
                    _controller.CurrentPath,
                    payload.MoveSource,
                    overwrite: resolution == FileConflictResolution.Overwrite);

                if (payload.MoveSource)
                {
                    clipboard.Clear();
                }

                ShowToastInfo(
                    l10n.GetString(payload.MoveSource ? "FilesMoveCompletedToast" : "FilesCopyCompletedToast"),
                    ToastKind.Success);
            }
            else if (AppRuntimeServices.Current.SessionCoordinator.GetWorkspace(payload.SourceOwner.ProfileId) is { } sourceWorkspace)
            {
                if (payload.MoveSource)
                {
                    var confirmDeleteSource = await DialogHelper.ShowConfirmAsync(
                        owner,
                        l10n.GetString("FilesCrossNasMoveConfirmTitle"),
                        l10n.Format(
                            "FilesCrossNasMoveConfirmMessage",
                            payload.Items.Count,
                            sourceWorkspace.SavedProfile.DisplayName,
                            _workspace.SavedProfile.DisplayName),
                        l10n.GetString("FilesCrossNasMoveConfirmAction"),
                        l10n.GetString("ActionCancel"),
                        isDestructive: true);
                    if (!confirmDeleteSource)
                    {
                        return;
                    }

                    var moveResult = await _controller.CrossNasMoveAsync(
                        sourceWorkspace,
                        _workspace,
                        payload.Items,
                        _controller.CurrentPath,
                        confirmDeleteSourceAfterVerifiedTransfer: true,
                        conflictResolution: resolution);

                    if (moveResult.SourceDeletedCount == payload.Items.Count)
                    {
                        clipboard.Clear();
                    }

                    ShowToastInfo(
                        l10n.Format("FilesCrossNasMoveSummaryToast", moveResult.TransferredFiles, moveResult.SourceDeletedCount, moveResult.SkippedFiles),
                        moveResult.FailedFiles == 0 ? ToastKind.Success : ToastKind.Warning);
                }
                else
                {
                    var copyResult = await _controller.CrossNasCopyAsync(
                        sourceWorkspace,
                        _workspace,
                        payload.Items,
                        _controller.CurrentPath,
                        conflictResolution: resolution);
                    ShowToastInfo(
                        l10n.Format("FilesCrossNasCopySummaryToast", copyResult.TransferredFiles, copyResult.SkippedFiles, copyResult.FailedFiles),
                        copyResult.FailedFiles == 0 ? ToastKind.Success : ToastKind.Warning);
                }
            }
            else
            {
                ShowToastInfo(l10n.GetString("FilesCrossNasSourceDisconnected"), ToastKind.Warning);
                return;
            }

            UpdatePasteButtonState();
            await LoadPathAsync(_controller.CurrentPath, pushHistory: false);
        }
        catch (Exception ex)
        {
            ShowToastInfo(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task MoveItemsByDragAsync(IReadOnlyList<string> sourcePaths, string destinationFolder)
    {
        if (_workspace is null || sourcePaths.Count == 0 || string.IsNullOrWhiteSpace(destinationFolder))
        {
            return;
        }

        var normalizedDest = FileBrowserController.NormalizePath(destinationFolder);
        var validSources = sourcePaths
            .Select(FileBrowserController.NormalizePath)
            .Where(src => !string.Equals(src, normalizedDest, StringComparison.Ordinal) &&
                          !normalizedDest.StartsWith(src + "/", StringComparison.Ordinal) &&
                          !string.Equals(FileBrowserController.GetParentPath(src), normalizedDest, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (validSources.Length == 0)
        {
            return;
        }

        var originalParent = FileBrowserController.GetParentPath(validSources[0]);
        var movedNames = validSources.Select(static p => Path.GetFileName(p)).Where(static n => !string.IsNullOrWhiteSpace(n)).ToArray();

        try
        {
            await AppRuntimeServices.Current.FileRepository.CopyOrMoveAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                validSources,
                normalizedDest,
                removeSource: true,
                overwrite: false);

            _lastDragMoveUndo = new DragMoveUndoRecord(movedNames, originalParent, normalizedDest);
            var l10n = LocalizationService.Current;
            ShowToastInfo(
                l10n.Format("FilesDragMovedToast", validSources.Length, Path.GetFileName(normalizedDest)),
                ToastKind.Success,
                l10n.GetString("FilesUndoAction"),
                () => _ = UndoLastDragMoveAsync());

            await LoadPathAsync(_controller.CurrentPath, pushHistory: false);
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task UndoLastDragMoveAsync()
    {
        if (_workspace is null || _lastDragMoveUndo is not { } record)
        {
            return;
        }

        var movedPaths = record.MovedItemNames
            .Select(name => $"{record.DestinationFolderPath.TrimEnd('/')}/{name}")
            .ToArray();
        _lastDragMoveUndo = null;

        try
        {
            await AppRuntimeServices.Current.FileRepository.CopyOrMoveAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                movedPaths,
                record.OriginalFolderPath,
                removeSource: true,
                overwrite: false);
            ShowToastInfo(LocalizationService.Current.GetString("FilesUndoMoveCompletedToast"), ToastKind.Success);
            await LoadPathAsync(_controller.CurrentPath, pushHistory: false);
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void RenameSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || SelectedItems is not [var target])
        {
            return;
        }

        if (_sectionKind == WorkspaceSectionKind.Files && _controller.CurrentPath == "/" && !_isShowingServerSearchResults)
        {
            return;
        }

        var newName = await DialogHelper.ShowTextInputAsync(
            owner,
            LocalizationService.Current.GetString("FilesRenameDialogTitle"),
            LocalizationService.Current.GetString("FilesRenamePrompt"),
            initialValue: target.Name);
        if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName, target.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.FileRepository.RenameAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                target.Path,
                newName);
            ShowToastInfo(LocalizationService.Current.GetString("FilesRenamedToast"), ToastKind.Success);
            await LoadCurrentSectionAsync();
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task ToggleFavoriteAsync(FileItem item, bool currentlyFavorite)
    {
        if (_workspace is null || !item.IsDirectory)
        {
            return;
        }

        try
        {
            if (currentlyFavorite)
            {
                await AppRuntimeServices.Current.FileRepository.RemoveFavoriteAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    item.Path);
                _favoritePaths.Remove(item.Path);
                ShowToastInfo(LocalizationService.Current.GetString("FilesFavoriteRemovedToast"), ToastKind.Success);
                if (_sectionKind == WorkspaceSectionKind.Favorites)
                {
                    await LoadFavoritesSectionAsync();
                }
            }
            else
            {
                await AppRuntimeServices.Current.FileRepository.AddFavoriteAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    item.Path,
                    item.Name);
                _favoritePaths.Add(item.Path);
                ShowToastInfo(LocalizationService.Current.GetString("ToastFavoriteAdded"), ToastKind.Success);
            }
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private void RemoveRecentItem(FileItem item)
    {
        if (_workspace is null)
        {
            return;
        }

        _controller.RemoveRecentItem(item.Path, _workspace.Owner.ProfileId);
        LoadRecentSection();
    }

    private async void ClearRecentButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _allItems.Count == 0)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("FilesRecentClearConfirmTitle"),
            l10n.GetString("FilesRecentClearConfirmMessage"),
            l10n.GetString("FilesRecentClearAllButton"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        await _controller.ClearRecentAsync(_workspace.Owner.ProfileId);
        LoadRecentSection();
        ShowToastInfo(l10n.GetString("FilesRecentClearedToast"), ToastKind.Success);
    }

    private async void RestoreSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedItems;
        if (_workspace is null || ResolveHostWindow() is not { } owner || selected.Count == 0)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var destination = InferRecycleRestoreDestination(selected[0].Path);
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("FilesRecycleRestoreConfirmTitle"),
            l10n.Format("FilesRecycleRestoreConfirmMessage", selected.Count, destination),
            l10n.GetString("FilesRecycleRestoreButton"),
            l10n.GetString("ActionCancel"));
        if (!confirmed)
        {
            return;
        }

        try
        {
            var result = await AppRuntimeServices.Current.FileRepository.RestoreFromRecycleAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                selected.Select(static i => i.Path).ToArray(),
                destination);

            ShowToastInfo(
                l10n.GetString(result.Status == MutationResultStatus.ConfirmedSuccess
                    ? "FilesRecycleRestoredToast"
                    : "FilesOperationPartialToast"),
                result.Status == MutationResultStatus.ConfirmedSuccess ? ToastKind.Success : ToastKind.Warning);
            await LoadRecycleSectionAsync();
        }
        catch (Exception ex)
        {
            ShowToastInfo(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private static string InferRecycleRestoreDestination(string recycleItemPath)
    {
        var normalized = FileBrowserController.NormalizePath(recycleItemPath);
        var recycleIdx = normalized.IndexOf("/#recycle", StringComparison.OrdinalIgnoreCase);
        if (recycleIdx > 0)
        {
            var shareRoot = normalized[..recycleIdx];
            var afterRecycle = normalized[(recycleIdx + "/#recycle".Length)..];
            var parentSub = FileBrowserController.GetParentPath(afterRecycle);
            return parentSub == "/" ? shareRoot : $"{shareRoot}{parentSub}";
        }

        return FileBrowserController.GetParentPath(normalized);
    }

    private async void EmptyRecycleButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isDestructiveActionInFlight || _workspace is null || ResolveHostWindow() is not { } owner || _allItems.Count == 0)
        {
            return;
        }

        _isDestructiveActionInFlight = true;
        try
        {
            var l10n = LocalizationService.Current;
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("FilesRecycleEmptyConfirmTitle"),
                l10n.Format("FilesRecycleEmptyConfirmMessage", _allItems.Count),
                l10n.GetString("FilesRecycleEmptyButton"),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed)
            {
                return;
            }

            var result = await AppRuntimeServices.Current.FileRepository.DeleteAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _allItems.Select(static i => i.Path).ToArray(),
                recursive: true);

            if (result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                ShowToastInfo(l10n.GetString("FilesRecycleEmptiedToast"), ToastKind.Success);
            }
            else
            {
                ShowToastInfo(
                    FormatMutationFailure(result),
                    result.Status is MutationResultStatus.SubmittedButUnverified or MutationResultStatus.PartialSuccess
                        ? ToastKind.Warning
                        : ToastKind.Error);
            }

            await LoadRecycleSectionAsync();
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _isDestructiveActionInFlight = false;
        }
    }

    private async void DeleteSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedItems;
        if (_isDestructiveActionInFlight || _workspace is null || ResolveHostWindow() is not { } owner || selected.Count == 0)
        {
            return;
        }

        if (_sectionKind == WorkspaceSectionKind.Files && _controller.CurrentPath == "/" && !_isShowingServerSearchResults)
        {
            return;
        }

        _isDestructiveActionInFlight = true;
        try
        {
            var l10n = LocalizationService.Current;
            var isPermanent = _sectionKind == WorkspaceSectionKind.Recycle;
            var title = l10n.GetString(isPermanent ? "FilesDeletePermanentTitle" : "FilesDeleteConfirmTitle");
            var message = l10n.Format(isPermanent ? "FilesDeletePermanentMessage" : "FilesDeleteConfirmMessage", selected.Count);

            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                title,
                message,
                l10n.GetString("ActionDelete"),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed)
            {
                return;
            }

            var result = await AppRuntimeServices.Current.FileRepository.DeleteAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                selected.Select(static i => i.Path).ToArray(),
                recursive: true);

            if (result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                ShowToastInfo(l10n.GetString("FilesDeletedToast"), ToastKind.Success);
            }
            else
            {
                ShowToastInfo(
                    FormatMutationFailure(result),
                    result.Status is MutationResultStatus.SubmittedButUnverified or MutationResultStatus.PartialSuccess
                        ? ToastKind.Warning
                        : ToastKind.Error);
            }

            await LoadCurrentSectionAsync();
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _isDestructiveActionInFlight = false;
        }
    }

    // ==================== 分享链接与远程位置行内按钮 ====================

    private async void CopyShareLinkButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FileShareLinkPresentation row } || !row.HasUrl)
        {
            return;
        }

        if (ResolveHostWindow()?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(row.Url);
            ShowToastInfo(LocalizationService.Current.GetString("FilesShareUrlCopiedToast"), ToastKind.Success);
        }
    }

    private async void EditShareLinkButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FileShareLinkPresentation row })
        {
            await ShowEditShareLinkDialogAsync(row.Link);
        }
    }

    private async void DeleteShareLinkButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isDestructiveActionInFlight || _workspace is null || ResolveHostWindow() is not { } owner || sender is not Button { Tag: FileShareLinkPresentation row })
        {
            return;
        }

        _isDestructiveActionInFlight = true;
        try
        {
            var l10n = LocalizationService.Current;
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("FilesShareDeleteConfirmTitle"),
                l10n.Format("FilesShareDeleteConfirmMessage", row.Name),
                l10n.GetString("ActionDelete"),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed)
            {
                return;
            }

            var result = await AppRuntimeServices.Current.FileRepository.DeleteShareLinkAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                row.Id);
            if (result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                ShowToastInfo(l10n.GetString("FilesShareDeletedToast"), ToastKind.Success);
            }
            else
            {
                ShowToastInfo(FormatMutationFailure(result), ToastKind.Warning);
            }

            await LoadShareLinksSectionAsync();
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _isDestructiveActionInFlight = false;
        }
    }

    private void RemoteFilterChip_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string cat })
        {
            SetRemoteFilterCategory(cat);
        }
    }

    private void SetRemoteFilterCategory(string category)
    {
        _remoteFilterCategory = category;
        RemoteFilterAllBtn.Classes.Set("active", category == "all");
        RemoteFilterCifsBtn.Classes.Set("active", category == "cifs");
        RemoteFilterNfsBtn.Classes.Set("active", category == "nfs");
        RemoteFilterIsoBtn.Classes.Set("active", category == "iso");
        RemoteFilterVfsBtn.Classes.Set("active", category == "vfs");
        ApplyRemoteLocationsFilter();
    }

    private void RemoteLocationsListView_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (RemoteLocationsListView.SelectedItem is RemoteLocationPresentation row && row.CanBrowse)
        {
            _ = LoadPathAsync(row.MountPoint, pushHistory: true);
        }
    }

    private void OpenRemoteLocationButton_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: RemoteLocationPresentation row } && row.CanBrowse)
        {
            _ = LoadPathAsync(row.MountPoint, pushHistory: true);
        }
    }

    private async void ConnectVfsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || sender is not Button { Tag: RemoteLocationPresentation { VfsProfileId: { } id } })
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.FileRepository.ConnectVfsProfileAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                id);
            ShowToastInfo(LocalizationService.Current.GetString("FilesRemoteConnectedToast"), ToastKind.Success);
            await LoadRemoteLocationsSectionAsync();
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void DisconnectVfsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || sender is not Button { Tag: RemoteLocationPresentation { VfsProfileId: { } id } row })
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("FilesRemoteDisconnectConfirmTitle"),
            l10n.Format("FilesRemoteDisconnectConfirmMessage", row.DisplayName),
            l10n.GetString("FilesRemoteDisconnectButton"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.FileRepository.DisconnectVfsProfileAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                id);
            ShowToastInfo(l10n.GetString("FilesRemoteDisconnectedToast"), ToastKind.Success);
            await LoadRemoteLocationsSectionAsync();
        }
        catch (Exception ex)
        {
            ShowToastInfo(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void UnmountRemoteButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isDestructiveActionInFlight || _workspace is null || ResolveHostWindow() is not { } owner || sender is not Button { Tag: RemoteLocationPresentation row })
        {
            return;
        }

        _isDestructiveActionInFlight = true;
        try
        {
            var l10n = LocalizationService.Current;
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("FilesRemoteUnmountConfirmTitle"),
                l10n.Format("FilesRemoteUnmountConfirmMessage", row.DisplayName),
                l10n.GetString("FilesRemoteUnmountButton"),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed)
            {
                return;
            }

            var result = row.IsIso
                ? await AppRuntimeServices.Current.FileRepository.UnmountIsoAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    row.MountPoint)
                : await AppRuntimeServices.Current.FileRepository.UnmountRemoteFolderAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    row.MountPoint);

            if (result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                ShowToastInfo(l10n.GetString("FilesRemoteUnmountedToast"), ToastKind.Success);
            }
            else
            {
                ShowToastInfo(FormatMutationFailure(result), ToastKind.Warning);
            }

            await LoadRemoteLocationsSectionAsync();
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _isDestructiveActionInFlight = false;
        }
    }

    private async void DeleteVfsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isDestructiveActionInFlight || _workspace is null || ResolveHostWindow() is not { } owner || sender is not Button { Tag: RemoteLocationPresentation { VfsProfileId: { } id } row })
        {
            return;
        }

        _isDestructiveActionInFlight = true;
        try
        {
            var l10n = LocalizationService.Current;
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("FilesRemoteDeleteVfsConfirmTitle"),
                l10n.Format("FilesRemoteDeleteVfsConfirmMessage", row.DisplayName),
                l10n.GetString("ActionDelete"),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed)
            {
                return;
            }

            var result = await AppRuntimeServices.Current.FileRepository.DeleteVfsProfileAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                id);
            if (result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                ShowToastInfo(l10n.GetString("FilesRemoteVfsDeletedToast"), ToastKind.Success);
            }
            else
            {
                ShowToastInfo(FormatMutationFailure(result), ToastKind.Warning);
            }

            await LoadRemoteLocationsSectionAsync();
        }
        catch (Exception ex)
        {
            ShowToastInfo(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _isDestructiveActionInFlight = false;
        }
    }
}
