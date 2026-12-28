using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;
using LanStash.Domain.Features.Photos;

namespace LanStash.App.Features.Photos;

public sealed partial class PhotosWorkspaceView
{
    private IReadOnlyList<PhotoTileItem> SelectedTiles =>
        _tiles.Where(static t => t.IsSelected).ToArray();

    private void UpdateBatchActionBar()
    {
        var count = _tiles.Count(static t => t.IsSelected);
        if (count > 0)
        {
            _isSelectionMode = true;
        }

        var inSelectMode = _isSelectionMode || count > 0;
        PhotosScrollViewer.Classes.Set("selection-mode", inSelectMode);
        ToggleSelectionModeButton.Classes.Set("active", inSelectMode);
        BatchActionBar.IsVisible = count > 0;
        if (count > 0)
        {
            BatchSelectionCountText.Text = LocalizationService.Current.Format("FilesSelectedCount", count);
        }

        foreach (var group in _dateGroups)
        {
            group.RefreshSelectionState();
        }
    }

    private void ToggleSelectionModeButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_isSelectionMode || SelectedTiles.Count > 0)
        {
            ClearPhotoSelection();
        }
        else
        {
            _isSelectionMode = true;
            UpdateBatchActionBar();
        }
    }

    private void SelectDateGroup_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PhotoDateGroup group })
        {
            return;
        }

        var shouldSelect = !group.AllSelected;
        if (shouldSelect)
        {
            _isSelectionMode = true;
        }

        foreach (var tile in group.Tiles)
        {
            tile.IsSelected = shouldSelect;
        }

        if (!shouldSelect && SelectedTiles.Count == 0)
        {
            _isSelectionMode = false;
        }

        UpdateBatchActionBar();
    }

    private void PhotoTileSelectBadge_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: PhotoTileItem tile })
        {
            return;
        }

        tile.IsSelected = !tile.IsSelected;
        _isSelectionMode = _isSelectionMode || tile.IsSelected;
        if (!tile.IsSelected && SelectedTiles.Count == 0)
        {
            _isSelectionMode = false;
        }

        _lastClickedTileIndex = _tiles.IndexOf(tile);
        UpdateBatchActionBar();
        e.Handled = true;
    }

    private void ClearPhotoSelection()
    {
        _isSelectionMode = false;
        foreach (var tile in _tiles)
        {
            tile.IsSelected = false;
        }

        _lastClickedTileIndex = -1;
        UpdateBatchActionBar();
    }

    private void SelectAllPhotosButton_Click(object? sender, RoutedEventArgs e)
    {
        _isSelectionMode = true;
        foreach (var tile in _tiles)
        {
            tile.IsSelected = true;
        }

        UpdateBatchActionBar();
    }

    private void ClearPhotoSelectionButton_Click(object? sender, RoutedEventArgs e) =>
        ClearPhotoSelection();

    private void PhotosWorkspace_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox && e.Key != Key.Escape)
        {
            return;
        }

        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (ctrl && e.Key == Key.F)
        {
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.A && PhotosScrollViewer.IsVisible)
        {
            SelectAllPhotosButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _marqueeController?.Cancel();
            if (_isSelectionMode || SelectedTiles.Count > 0)
            {
                ClearPhotoSelection();
                e.Handled = true;
            }
        }
        else if (e.Key == Key.Delete && SelectedTiles.Count > 0)
        {
            DeleteSelectedPhotosButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
        else if ((e.Key == Key.Enter || e.Key == Key.Space) && SelectedTiles is [var singleSelected])
        {
            OpenPhotoPreview(singleSelected);
            e.Handled = true;
        }
        else if (e.Key == Key.Back)
        {
            if (DrillDownHeaderPanel.IsVisible)
            {
                DrillDownBackButton_Click(sender, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (FolderBreadcrumbPanel.IsVisible && FolderBackButton.IsEnabled)
            {
                FolderBackButton_Click(sender, new RoutedEventArgs());
                e.Handled = true;
            }
        }
        else if (e.Key == Key.F5)
        {
            RefreshButton_Click(sender, new RoutedEventArgs());
            e.Handled = true;
        }
    }

    // ==================== 照片卡片点击 / 自然多选 / 橡皮筋框选 / 单击预览 ====================

    private static bool IsInsideControl(Visual? source, Visual target)
    {
        var cur = source;
        while (cur is not null)
        {
            if (ReferenceEquals(cur, target))
            {
                return true;
            }

            cur = cur.GetVisualParent();
        }

        return false;
    }

    private static PhotoTileItem? FindAncestorPhotoTile(Visual? source)
    {
        var cur = source;
        while (cur is not null)
        {
            if (cur is Border { Tag: PhotoTileItem tile })
            {
                return tile;
            }

            cur = cur.GetVisualParent();
        }

        return null;
    }

    private static PhotoCollectionCard? FindAncestorCollectionCard(Visual? source)
    {
        var cur = source;
        while (cur is not null)
        {
            if (cur is Border { Tag: PhotoCollectionCard card })
            {
                return card;
            }

            cur = cur.GetVisualParent();
        }

        return null;
    }

    private IReadOnlyList<object> HitTestPhotoTilesInOverlayRect(Rect selectionRect)
    {
        var hits = new List<object>();
        foreach (var visual in PhotoGroupsControl.GetVisualDescendants())
        {
            if (visual is Border { Tag: PhotoTileItem tile, IsVisible: true } border && border.Bounds.Width > 0 && border.Bounds.Height > 0)
            {
                var topLeft = border.TranslatePoint(default, PhotosMarqueeCanvas);
                if (topLeft is not null)
                {
                    var itemRect = new Rect(topLeft.Value, border.Bounds.Size);
                    if (MarqueeGeometry.Intersects(selectionRect, itemRect))
                    {
                        hits.Add(tile);
                    }
                }
            }
        }

        return hits;
    }

    private void ApplyPhotoMarqueeSelection(IReadOnlyList<object> hitObjects, bool isAdditive)
    {
        var hitSet = hitObjects.OfType<PhotoTileItem>().ToHashSet();
        foreach (var tile in _tiles)
        {
            tile.IsSelected = isAdditive
                ? _marqueeBaselineSelection.Contains(tile) || hitSet.Contains(tile)
                : hitSet.Contains(tile);
        }

        UpdateBatchActionBar();
    }

    private void PhotosScrollViewer_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed && FindAncestorPhotoTile(e.Source as Visual) is null)
        {
            _contextPhotoTile = null;
        }
    }

    private void CollectionsScrollViewer_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed && FindAncestorCollectionCard(e.Source as Visual) is null)
        {
            _contextCollectionCard = null;
        }
    }

    private void PhotoTile_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: PhotoTileItem tile })
        {
            return;
        }

        var idx = _tiles.IndexOf(tile);
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed)
        {
            _contextPhotoTile = tile;
            if (!tile.IsSelected)
            {
                foreach (var t in _tiles) t.IsSelected = ReferenceEquals(t, tile);
                _lastClickedTileIndex = idx;
                UpdateBatchActionBar();
            }

            return;
        }

        if (!props.IsLeftButtonPressed)
        {
            return;
        }

        // 若点击在右上角圆形勾选按钮上，交由 PhotoTileSelectBadge_Click 处理。
        if (e.Source is Visual src && src.GetSelfAndVisualAncestors().Any(static v => v is Button))
        {
            return;
        }

        _pressedPhotoTile = tile;
        _pressedTileOrigin = e.GetPosition(this);
    }

    private void PhotoTile_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_suppressNextTileRelease || _marqueeController?.IsDragging == true)
        {
            _pressedPhotoTile = null;
            return;
        }

        if (sender is not Border { Tag: PhotoTileItem tile } || !ReferenceEquals(_pressedPhotoTile, tile))
        {
            _pressedPhotoTile = null;
            return;
        }

        _pressedPhotoTile = null;
        var delta = e.GetPosition(this) - _pressedTileOrigin;
        if (Math.Sqrt(delta.X * delta.X + delta.Y * delta.Y) >= 8.0)
        {
            return;
        }

        var idx = _tiles.IndexOf(tile);
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (shift && _lastClickedTileIndex >= 0 && idx >= 0)
        {
            _isSelectionMode = true;
            var start = Math.Min(_lastClickedTileIndex, idx);
            var end = Math.Max(_lastClickedTileIndex, idx);
            for (var i = 0; i < _tiles.Count; i++)
            {
                if (i >= start && i <= end)
                {
                    _tiles[i].IsSelected = true;
                }
            }

            UpdateBatchActionBar();
            return;
        }

        if (ctrl || _isSelectionMode || SelectedTiles.Count > 0)
        {
            // 多选模式下单击任意照片即逐张勾选/取消勾选，想选 3 张就点 3 下，无需“全选此组”。
            tile.IsSelected = !tile.IsSelected;
            _lastClickedTileIndex = idx;
            if (!tile.IsSelected && SelectedTiles.Count == 0 && !ctrl)
            {
                _isSelectionMode = false;
            }
            else if (tile.IsSelected)
            {
                _isSelectionMode = true;
            }

            UpdateBatchActionBar();
            return;
        }

        // 普通浏览态下单击照片直接打开灯箱预览，不再意外勾选并弹出底部批量栏。
        _lastClickedTileIndex = idx;
        OpenPhotoPreview(tile);
    }

    private void PhotoTile_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Border { Tag: PhotoTileItem tile } && (_isSelectionMode || SelectedTiles.Count > 0))
        {
            OpenPhotoPreview(tile);
            e.Handled = true;
        }
    }

    private void OpenPhotoPreview(PhotoTileItem tile)
    {
        if (_workspace is null)
        {
            return;
        }

        var idx = _tiles.IndexOf(tile);
        if (idx < 0)
        {
            return;
        }

        var preview = new PhotoPreviewWindow(_workspace, _tiles.Select(static t => t.Item).ToArray(), idx, _drillAlbum?.Id);
        preview.ItemDeleted += (_, deleted) => RemovePhotoTileInPlace(deleted);
        preview.ItemUpdated += (_, updated) => UpdatePhotoTileInPlace(updated);
        if (ResolveHostWindow() is { } owner)
        {
            preview.Show(owner);
        }
        else
        {
            preview.Show();
        }
    }

    private void RemovePhotoTileInPlace(PhotoItem deleted)
    {
        var tile = _tiles.FirstOrDefault(t => t.Item.Id == deleted.Id && t.Item.Space == deleted.Space);
        if (tile is null)
        {
            return;
        }

        _tiles.Remove(tile);
        for (var i = _dateGroups.Count - 1; i >= 0; i--)
        {
            var grp = _dateGroups[i];
            if (grp.Tiles.Remove(tile))
            {
                if (grp.Tiles.Count == 0)
                {
                    _dateGroups.RemoveAt(i);
                }
                else
                {
                    grp.RefreshSelectionState();
                }

                break;
            }
        }

        if (tile.Thumbnail is { } bmp)
        {
            tile.Thumbnail = null;
            bmp.Dispose();
        }

        PhotoCountText.Text = LocalizationService.Current.Format("FilesItemCount", _tiles.Count);
        UpdateBatchActionBar();
    }

    private void UpdatePhotoTileInPlace(PhotoItem updated)
    {
        var tile = _tiles.FirstOrDefault(t => t.Item.Id == updated.Id && t.Item.Space == updated.Space);
        if (tile is not null)
        {
            tile.Item = updated;
        }
    }

    // ==================== 集合卡片点击（文件夹 / 智能分类 / 相册 / 人物 / 主题 / 标签 / 共享） ====================

    private void CollectionCard_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: PhotoCollectionCard card })
        {
            return;
        }

        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed)
        {
            _contextCollectionCard = card;
            return;
        }

        if (!props.IsLeftButtonPressed)
        {
            return;
        }

        OpenCollectionCard(card);
    }

    private void OpenCollectionCard(PhotoCollectionCard card)
    {
        switch (card.Kind)
        {
            case PhotoCollectionCardKind.Folder when card.Folder is { } folder:
                _folderStack.Add(new PhotoFolderBreadcrumb(folder.Id, folder.Name, IsLast: true));
                _activeMediaType = "all";
                SyncFolderBreadcrumbsUi();
                ResetPillCounts();
                _ = LoadCurrentViewAsync(resetPagination: true);
                break;

            case PhotoCollectionCardKind.SmartCategory when !string.IsNullOrEmpty(card.SmartCategoryKey):
                ClearDrillDownState();
                _drillSmartMode = card.SmartCategoryKey;
                ResetPillCounts();
                _ = LoadCurrentViewAsync(resetPagination: true);
                break;

            case PhotoCollectionCardKind.Album when card.Album is { } album:
                ClearDrillDownState();
                _drillAlbum = album;
                ResetPillCounts();
                _ = LoadCurrentViewAsync(resetPagination: true);
                break;

            case PhotoCollectionCardKind.Person when card.Person is { } person:
                _drillPerson = person;
                _drillSmartMode = null;
                ResetPillCounts();
                _ = LoadCurrentViewAsync(resetPagination: true);
                break;

            case PhotoCollectionCardKind.Place when card.Place is { } place:
                _drillPlace = place;
                _drillSmartMode = null;
                ResetPillCounts();
                _ = LoadCurrentViewAsync(resetPagination: true);
                break;

            case PhotoCollectionCardKind.Concept when card.Concept is { } concept:
                _drillConcept = concept;
                _drillSmartMode = null;
                ResetPillCounts();
                _ = LoadCurrentViewAsync(resetPagination: true);
                break;

            case PhotoCollectionCardKind.Tag when card.Tag is { } tag:
                _drillTag = tag;
                _drillSmartMode = null;
                ResetPillCounts();
                _ = LoadCurrentViewAsync(resetPagination: true);
                break;

            case PhotoCollectionCardKind.SharedItem when card.SharedItem is { AlbumId: { } sharedAlbumId } shared:
                ClearDrillDownState();
                _drillAlbum = new PhotoAlbum(sharedAlbumId, shared.Name, shared.ItemCount, IsShared: true, shared.Passphrase, 0, "normal", IsFrozen: false);
                ResetPillCounts();
                _ = LoadCurrentViewAsync(resetPagination: true);
                break;
        }
    }

    // ==================== 右键上下文菜单（照片卡片 + 文件夹/相册/人物/共享卡片） ====================

    private void PhotoTileContextMenu_Opening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu)
        {
            return;
        }

        menu.Items.Clear();
        var l10n = LocalizationService.Current;
        var selected = SelectedTiles;
        var target = _contextPhotoTile ?? selected.FirstOrDefault();
        if (target is null)
        {
            e.Cancel = true;
            return;
        }

        menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("FilesActionPreview.Content"), MacIcons.Eye, (_, _) => OpenPhotoPreview(target)));
        menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("PhotosBatchDownloadButton"), MacIcons.Download, (_, _) => DownloadSelectedPhotosButton_Click(null, new RoutedEventArgs())));
        menu.Items.Add(new Separator());

        menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("PhotosBatchAddToAlbumButton"), MacIcons.Layers, (_, _) => AddSelectedToAlbumButton_Click(null, new RoutedEventArgs())));
        if (_drillAlbum is not null)
        {
            menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("PhotosContextRemoveFromAlbum"), MacIcons.Close, (_, _) => _ = RemoveSelectedFromActiveAlbumAsync()));
            if (selected.Count == 1)
            {
                menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("PhotosContextSetAlbumCover"), MacIcons.Star, (_, _) => _ = SetAlbumCoverAsync(target.Item)));
            }
        }

        // 评分二级子菜单（清除评分 / 1★..5★）
        var ratingMenu = new MenuItem
        {
            Header = l10n.GetString("PhotosContextSetRating"),
            Icon = new PathIcon { Width = 13, Height = 13, Data = MacIcons.Parse(MacIcons.Star) },
        };
        ratingMenu.Items.Add(CreatePhotoMenuItem(l10n.GetString("PhotosRatingClear"), MacIcons.Close, (_, _) => _ = SetRatingForSelectedAsync(0)));
        for (var stars = 1; stars <= 5; stars++)
        {
            var captured = stars;
            ratingMenu.Items.Add(CreatePhotoMenuItem(new string('★', stars), MacIcons.Star, (_, _) => _ = SetRatingForSelectedAsync(captured)));
        }

        menu.Items.Add(ratingMenu);
        menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("PhotosBatchTagButton"), MacIcons.Pin, (_, _) => TagSelectedPhotosButton_Click(null, new RoutedEventArgs())));

        if (selected.Count == 1)
        {
            menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("PhotosContextEditInfo"), MacIcons.Edit, (_, _) => _ = EditPhotoInfoDialogAsync(target)));
        }

        menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("FilesActionShare.Content"), MacIcons.Share, (_, _) => ShareSelectedPhotosButton_Click(null, new RoutedEventArgs())));
        menu.Items.Add(new Separator());
        menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("ActionDelete"), MacIcons.Trash, (_, _) => DeleteSelectedPhotosButton_Click(null, new RoutedEventArgs())));
    }

    private void CollectionCardContextMenu_Opening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (sender is not ContextMenu menu || _contextCollectionCard is not { } card)
        {
            e.Cancel = true;
            return;
        }

        menu.Items.Clear();
        var l10n = LocalizationService.Current;
        if (card.CanOpen)
        {
            menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("FilesContextOpenFolder"), MacIcons.FolderOpen, (_, _) => OpenCollectionCard(card)));
        }

        if (card.Folder is { } folder)
        {
            menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("FilesActionRename.Content"), MacIcons.Edit, (_, _) => _ = RenamePhotoFolderAsync(folder)));
            menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("ActionDelete"), MacIcons.Trash, (_, _) => _ = DeletePhotoFolderAsync(folder)));
        }
        else if (card.Album is { } album)
        {
            menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("FilesActionRename.Content"), MacIcons.Edit, (_, _) => _ = RenameAlbumAsync(album)));
            menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("FilesActionShare.Content"), MacIcons.Share, (_, _) => _ = ShareAlbumAsync(album)));
            menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("ActionDelete"), MacIcons.Trash, (_, _) => _ = DeleteAlbumAsync(album)));
        }
        else if (card.Person is { } person)
        {
            menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("FilesActionRename.Content"), MacIcons.Edit, (_, _) => _ = RenamePersonAsync(person)));
        }
        else if (card.SharedItem is { } shared)
        {
            if (card.CanCopyShareLink)
            {
                menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("FilesShareCopyUrlButton"), MacIcons.Copy, (_, _) => _ = CopyTextToClipboardAsync(shared.SharingLink!)));
            }

            if (card.CanDeleteShareLink && shared.AlbumId.HasValue)
            {
                menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("ActionDelete"), MacIcons.Trash, (_, _) => _ = DeletePhotoShareLinkAsync(shared.AlbumId.Value, shared.Name)));
            }
        }
        else if (card.PhotoRequest is { SharingLink: { } requestLink })
        {
            menu.Items.Add(CreatePhotoMenuItem(l10n.GetString("FilesShareCopyUrlButton"), MacIcons.Copy, (_, _) => _ = CopyTextToClipboardAsync(requestLink)));
        }

        if (menu.Items.Count == 0)
        {
            e.Cancel = true;
        }
    }

    private static MenuItem CreatePhotoMenuItem(string header, string iconData, EventHandler<RoutedEventArgs> onClick)
    {
        var item = new MenuItem
        {
            Header = header,
            Icon = new PathIcon { Width = 13, Height = 13, Data = MacIcons.Parse(iconData) },
        };
        item.Click += onClick;
        return item;
    }

    // ==================== 上传（文件 / 文件夹 / 拖放 / 目标文件夹或相册选择 + TransferCenter） ====================

    private void OnPhotosDragOver(object? sender, DragEventArgs e)
    {
        var files = e.DataTransfer.TryGetFiles();
        if (files is { Length: > 0 })
        {
            e.DragEffects = DragDropEffects.Copy;
            DropUploadOverlay.IsVisible = true;
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
            DropUploadOverlay.IsVisible = false;
        }
    }

    private void OnPhotosDragLeave(object? sender, DragEventArgs e) =>
        DropUploadOverlay.IsVisible = false;

    private async void OnPhotosDrop(object? sender, DragEventArgs e)
    {
        DropUploadOverlay.IsVisible = false;
        var dropped = e.DataTransfer.TryGetFiles();
        if (dropped is not { Length: > 0 })
        {
            return;
        }

        var paths = CollectSupportedMediaLocalPaths(dropped.Select(static f => f.TryGetLocalPath()));
        if (paths.Count == 0)
        {
            ShowPhotosToast(LocalizationService.Current.GetString("PhotosNoSupportedMediaDropped"), ToastKind.Warning);
            return;
        }

        await PromptTargetAndUploadMediaAsync(paths);
    }

    private async void UploadFilesMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            AllowMultiple = true,
            Title = LocalizationService.Current.GetString("PhotosUploadFilesMenu"),
            FileTypeFilter = [FilePickerFileTypes.ImageAll, FilePickerFileTypes.All],
        });
        if (files.Count == 0)
        {
            return;
        }

        var paths = CollectSupportedMediaLocalPaths(files.Select(static f => f.TryGetLocalPath()));
        if (paths.Count == 0)
        {
            ShowPhotosToast(LocalizationService.Current.GetString("PhotosNoSupportedMediaDropped"), ToastKind.Warning);
            return;
        }

        await PromptTargetAndUploadMediaAsync(paths);
    }

    private async void UploadFolderMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            AllowMultiple = true,
            Title = LocalizationService.Current.GetString("PhotosUploadFolderMenu"),
        });
        if (folders.Count == 0)
        {
            return;
        }

        var paths = CollectSupportedMediaLocalPaths(folders.Select(static f => f.TryGetLocalPath()));
        if (paths.Count == 0)
        {
            ShowPhotosToast(LocalizationService.Current.GetString("PhotosNoSupportedMediaDropped"), ToastKind.Warning);
            return;
        }

        await PromptTargetAndUploadMediaAsync(paths);
    }

    private static List<string> CollectSupportedMediaLocalPaths(IEnumerable<string?> rawPaths)
    {
        var results = new List<string>();
        foreach (var raw in rawPaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (Directory.Exists(raw))
            {
                foreach (var file in Directory.EnumerateFiles(raw, "*", SearchOption.AllDirectories))
                {
                    if (PhotoItem.IsSupportedMediaExtension(file))
                    {
                        results.Add(file);
                    }
                }
            }
            else if (File.Exists(raw) && PhotoItem.IsSupportedMediaExtension(raw))
            {
                results.Add(raw);
            }
        }

        return results.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private async Task PromptTargetAndUploadMediaAsync(IReadOnlyList<string> localFiles)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || localFiles.Count == 0)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var repo = AppRuntimeServices.Current.PhotosRepository;

        // 预取目标文件夹与相册供用户按需选择（默认定位到当前所在文件夹或相册）。
        if (_cachedRootFolders.Count == 0)
        {
            try
            {
                _cachedRootFolders = await repo.ListFoldersAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, _space);
            }
            catch
            {
            }
        }

        if (_cachedAlbums.Count == 0)
        {
            try
            {
                _cachedAlbums = await repo.ListAlbumsAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session);
            }
            catch
            {
            }
        }

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(new TextBlock
        {
            Text = l10n.Format("PhotosUploadConfirmSummary", localFiles.Count),
            FontSize = 13,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        });

        var rootFolderId = _folderStack.Count > 0 && _folderStack[0].FolderId > 0 ? _folderStack[0].FolderId : 0L;
        if (rootFolderId <= 0)
        {
            try
            {
                var rootFolder = await repo.GetRootFolderAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, _space);
                if (rootFolder is { Id: > 0 })
                {
                    rootFolderId = rootFolder.Id;
                }
            }
            catch
            {
            }
        }

        var folderCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        folderCombo.Items.Add(new ComboBoxItem { Tag = rootFolderId, Content = l10n.GetString("PhotosFoldersRootLabel") });
        var folderSelectedIdx = 0;
        for (var i = 0; i < _cachedRootFolders.Count; i++)
        {
            var f = _cachedRootFolders[i];
            folderCombo.Items.Add(new ComboBoxItem { Tag = f.Id, Content = f.Name });
            if (_activePage == PhotoWorkspacePage.Folders && f.Id == CurrentFolderId)
            {
                folderSelectedIdx = i + 1;
            }
        }

        folderCombo.SelectedIndex = folderSelectedIdx;

        var albumCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        albumCombo.Items.Add(new ComboBoxItem { Tag = (long?)null, Content = l10n.GetString("PhotosUploadNoAlbumOption") });
        var albumSelectedIdx = 0;
        for (var i = 0; i < _cachedAlbums.Count; i++)
        {
            var a = _cachedAlbums[i];
            albumCombo.Items.Add(new ComboBoxItem { Tag = (long?)a.Id, Content = a.Name });
            if (_drillAlbum is not null && a.Id == _drillAlbum.Id)
            {
                albumSelectedIdx = i + 1;
            }
        }

        albumCombo.SelectedIndex = albumSelectedIdx;

        root.Children.Add(new TextBlock { Text = l10n.GetString("PhotosUploadTargetFolderLabel"), FontSize = 12, FontWeight = Avalonia.Media.FontWeight.Medium });
        root.Children.Add(folderCombo);
        root.Children.Add(new TextBlock { Text = l10n.GetString("PhotosUploadTargetAlbumLabel"), FontSize = 12, FontWeight = Avalonia.Media.FontWeight.Medium });
        root.Children.Add(albumCombo);

        var confirmed = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("PhotosUploadDialogTitle"),
            root,
            width: 460,
            height: 310,
            primaryLabel: l10n.GetString("PhotosUploadButton.Content"),
            onPrimary: () => Task.FromResult(true),
            closeLabel: l10n.GetString("ActionCancel"));
        if (!confirmed)
        {
            return;
        }

        var targetFolderId = (folderCombo.SelectedItem as ComboBoxItem)?.Tag is long fid ? fid : 0L;
        var targetAlbumId = (albumCombo.SelectedItem as ComboBoxItem)?.Tag as long?;

        var totalBytes = localFiles.Sum(static p => new FileInfo(p).Length);
        var transferCenter = AppRuntimeServices.Current.TransferCenter;
        var displayName = localFiles.Count == 1
            ? Path.GetFileName(localFiles[0])
            : l10n.Format("PhotosUploadBatchName", localFiles.Count);
        var (task, token) = transferCenter.Enqueue(
            _workspace.Owner,
            TransferTaskKind.Upload,
            displayName,
            localFiles[0],
            l10n.GetString("SidebarPhotosLabel.Text"),
            totalBytes);

        var succeeded = 0;
        var failed = 0;
        long uploadedBytes = 0;

        try
        {
            foreach (var filePath in localFiles)
            {
                token.ThrowIfCancellationRequested();
                var fi = new FileInfo(filePath);
                try
                {
                    await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
                    if (targetAlbumId.HasValue)
                    {
                        var res = await repo.UploadPhotoToAlbumAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Capabilities,
                            _workspace.Session,
                            _space,
                            targetFolderId,
                            targetAlbumId.Value,
                            fi.Name,
                            stream,
                            token);
                        if (res.UploadedToLibrary) succeeded++;
                        else failed++;
                    }
                    else
                    {
                        var res = await repo.UploadPhotoAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Capabilities,
                            _workspace.Session,
                            _space,
                            targetFolderId,
                            fi.Name,
                            stream,
                            token);
                        if (res.Status == MutationResultStatus.ConfirmedSuccess) succeeded++;
                        else failed++;
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    failed++;
                }

                uploadedBytes += fi.Length;
                transferCenter.ReportProgress(task.Id, uploadedBytes, totalBytes);
            }

            transferCenter.Complete(task.Id, failed == 0 ? TransferTaskState.Succeeded : TransferTaskState.Failed);
            ShowPhotosToast(
                l10n.Format("FilesUploadSummaryToast", succeeded, failed),
                failed == 0 ? ToastKind.Success : ToastKind.Warning);
            await LoadCurrentViewAsync(resetPagination: true);
        }
        catch (OperationCanceledException)
        {
            transferCenter.Complete(task.Id, TransferTaskState.Cancelled);
        }
        catch (Exception ex)
        {
            var safeMessage = l10n.GetErrorMessage(ex);
            transferCenter.Complete(task.Id, TransferTaskState.Failed, safeMessage);
            ShowPhotosToast(safeMessage, ToastKind.Error);
        }
    }

    // ==================== 下载原图、相册/文件夹/标签/评分/分享/删除操作 ====================

    private async void DownloadSelectedPhotosButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedTiles;
        if (_workspace is null || ResolveHostWindow() is not { } owner || selected.Count == 0)
        {
            return;
        }

        var suggested = selected.Count == 1 ? selected[0].Item.Filename : "photos.zip";
        var target = await owner.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggested,
        });
        var localPath = target?.TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(localPath))
        {
            return;
        }

        var totalBytes = selected.Sum(static t => t.Item.FileSize);
        var (task, token) = AppRuntimeServices.Current.TransferCenter.Enqueue(
            _workspace.Owner,
            TransferTaskKind.Download,
            Path.GetFileName(localPath),
            selected[0].Item.Filename,
            localPath,
            totalBytes,
            localTargetPath: localPath);

        var tempPath = $"{localPath}.{Guid.NewGuid():N}.lanstash.part";
        try
        {
            await using var stream = await AppRuntimeServices.Current.PhotosRepository.OpenDownloadStreamAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                selected[0].Item.Space,
                selected.Select(static t => t.Item.Id).ToArray(),
                token);

            await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[65536];
                long copied = 0;
                int read;
                while ((read = await stream.ReadAsync(buffer, token)) > 0)
                {
                    await fs.WriteAsync(buffer.AsMemory(0, read), token);
                    copied += read;
                    AppRuntimeServices.Current.TransferCenter.ReportProgress(task.Id, copied, totalBytes);
                }

                await fs.FlushAsync(token);
            }

            File.Move(tempPath, localPath, overwrite: true);
            AppRuntimeServices.Current.TransferCenter.Complete(task.Id, TransferTaskState.Succeeded);
            ShowPhotosToast(
                LocalizationService.Current.GetString("ToastDownloadCompleted"),
                ToastKind.Success,
                LocalizationService.Current.GetString("FilesShowInExplorerAction"),
                () => WindowsNetworkDriveService.RevealFileInExplorer(localPath));
        }
        catch (OperationCanceledException)
        {
            TryDeleteTempFile(tempPath);
            AppRuntimeServices.Current.TransferCenter.Complete(task.Id, TransferTaskState.Cancelled);
        }
        catch (Exception ex)
        {
            TryDeleteTempFile(tempPath);
            var safeMessage = LocalizationService.Current.GetErrorMessage(ex);
            AppRuntimeServices.Current.TransferCenter.Complete(task.Id, TransferTaskState.Failed, safeMessage);
            ShowPhotosToast(safeMessage, ToastKind.Error);
        }
    }

    private void CreateContextButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_activePage == PhotoWorkspacePage.Folders)
        {
            CreateFolderButton_Click(sender, e);
        }
        else
        {
            _ = CreateAlbumAsync();
        }
    }

    private async void CreateFolderButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var name = await DialogHelper.ShowTextInputAsync(
            owner,
            l10n.GetString("FilesNewFolderDialogTitle"),
            l10n.GetString("FilesNewFolderPrompt"),
            watermark: l10n.GetString("FilesNewFolderPlaceholder"));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            var repo = AppRuntimeServices.Current.PhotosRepository;
            var parentId = CurrentFolderId;
            if (parentId <= 0)
            {
                var rootFolder = await repo.GetRootFolderAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    _space);
                if (rootFolder is { Id: > 0 })
                {
                    parentId = rootFolder.Id;
                    if (_folderStack.Count > 0)
                    {
                        _folderStack[0] = _folderStack[0] with { FolderId = rootFolder.Id };
                        SyncFolderBreadcrumbsUi();
                    }
                }
            }

            await repo.CreateFolderAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _space,
                parentId,
                name);
            ShowPhotosToast(l10n.GetString("FilesFolderCreatedToast"), ToastKind.Success);
            await LoadCurrentViewAsync(resetPagination: true);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task RenamePhotoFolderAsync(PhotoFolder folder)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var newName = await DialogHelper.ShowTextInputAsync(
            owner,
            l10n.GetString("FilesRenameDialogTitle"),
            l10n.GetString("FilesRenamePrompt"),
            initialValue: folder.Name);
        if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName, folder.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.PhotosRepository.RenameFolderAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                folder.Space,
                folder.Id,
                newName);
            ShowPhotosToast(l10n.GetString("FilesRenamedToast"), ToastKind.Success);
            await LoadCurrentViewAsync(resetPagination: true);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task DeletePhotoFolderAsync(PhotoFolder folder)
    {
        if (_isDestructiveActionInFlight || _workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        _isDestructiveActionInFlight = true;
        try
        {
            var l10n = LocalizationService.Current;
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("PhotosDeleteFolderConfirmTitle"),
                l10n.Format("PhotosDeleteFolderConfirmMessage", folder.Name),
                l10n.GetString("ActionDelete"),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed)
            {
                return;
            }

            var result = await AppRuntimeServices.Current.PhotosRepository.DeleteFolderAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                folder.Space,
                folder.Id);
            if (result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                ShowPhotosToast(l10n.GetString("FilesDeletedToast"), ToastKind.Success);
            }
            else
            {
                ShowPhotosToast(FormatPhotoMutationFailure(result), ToastKind.Warning);
            }

            await LoadCurrentViewAsync(resetPagination: true);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _isDestructiveActionInFlight = false;
        }
    }

    private async Task CreateAlbumAsync()
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var name = await DialogHelper.ShowTextInputAsync(
            owner,
            l10n.GetString("PhotosCreateAlbumDialogTitle"),
            l10n.GetString("PhotosAlbumNamePrompt"));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            var selectedIds = SelectedTiles.Select(static t => t.Item.Id).ToArray();
            await AppRuntimeServices.Current.PhotosRepository.CreateNormalAlbumAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                name,
                selectedIds.Length > 0 ? selectedIds : null);
            ShowPhotosToast(l10n.GetString("PhotosAlbumCreatedToast"), ToastKind.Success);
            if (_activePage == PhotoWorkspacePage.Albums && !IsInAlbumDrillDown)
            {
                await LoadCurrentViewAsync(resetPagination: true);
            }
        }
        catch (Exception ex)
        {
            ShowPhotosToast(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void RenameActiveAlbumButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_drillAlbum is not null)
        {
            await RenameAlbumAsync(_drillAlbum);
        }
    }

    private async Task RenameAlbumAsync(PhotoAlbum album)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var newName = await DialogHelper.ShowTextInputAsync(
            owner,
            l10n.GetString("PhotosRenameAlbumTitle"),
            l10n.GetString("PhotosAlbumNamePrompt"),
            initialValue: album.Name);
        if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName, album.Name, StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.PhotosRepository.RenameAlbumAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                album.Id,
                newName);
            if (_drillAlbum?.Id == album.Id)
            {
                _drillAlbum = _drillAlbum with { Name = newName };
                UpdateContextSubBar();
            }

            ShowPhotosToast(l10n.GetString("FilesRenamedToast"), ToastKind.Success);
            await LoadCurrentViewAsync(resetPagination: true);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void DeleteActiveAlbumButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_drillAlbum is not null)
        {
            await DeleteAlbumAsync(_drillAlbum);
        }
    }

    private async Task DeleteAlbumAsync(PhotoAlbum album)
    {
        if (_isDestructiveActionInFlight || _workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        _isDestructiveActionInFlight = true;
        try
        {
            var l10n = LocalizationService.Current;
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("PhotosDeleteAlbumConfirmTitle"),
                l10n.Format("PhotosDeleteAlbumConfirmMessage", album.Name),
                l10n.GetString("ActionDelete"),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed)
            {
                return;
            }

            var result = await AppRuntimeServices.Current.PhotosRepository.DeleteAlbumAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                album.Id);
            if (result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                if (_drillAlbum?.Id == album.Id)
                {
                    ClearDrillDownState();
                }

                ShowPhotosToast(l10n.GetString("PhotosAlbumDeletedToast"), ToastKind.Success);
            }
            else
            {
                ShowPhotosToast(FormatPhotoMutationFailure(result), ToastKind.Warning);
            }

            await LoadCurrentViewAsync(resetPagination: true);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _isDestructiveActionInFlight = false;
        }
    }

    private async void AddSelectedToAlbumButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedTiles;
        if (_workspace is null || ResolveHostWindow() is not { } owner || selected.Count == 0)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var repo = AppRuntimeServices.Current.PhotosRepository;
        try
        {
            _cachedAlbums = await repo.ListAlbumsAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(l10n.GetErrorMessage(ex), ToastKind.Error);
            return;
        }

        var root = new StackPanel { Spacing = 10 };
        var albumCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var album in _cachedAlbums)
        {
            albumCombo.Items.Add(new ComboBoxItem { Tag = album.Id, Content = $"{album.Name} ({album.ItemCount})" });
        }

        var newAlbumBox = new TextBox { PlaceholderText = l10n.GetString("PhotosNewAlbumNameOptionalPlaceholder") };
        newAlbumBox.Classes.Add("mac-input");
        if (albumCombo.Items.Count > 0)
        {
            albumCombo.SelectedIndex = 0;
        }

        root.Children.Add(new TextBlock { Text = l10n.GetString("PhotosSelectExistingAlbumLabel"), FontSize = 12, FontWeight = Avalonia.Media.FontWeight.Medium });
        root.Children.Add(albumCombo);
        root.Children.Add(new TextBlock { Text = l10n.GetString("PhotosOrCreateNewAlbumLabel"), FontSize = 12, FontWeight = Avalonia.Media.FontWeight.Medium });
        root.Children.Add(newAlbumBox);

        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("PhotosBatchAddToAlbumButton"),
            root,
            width: 440,
            height: 280,
            primaryLabel: l10n.GetString("ActionConfirm"),
            onPrimary: async () =>
            {
                var ids = selected.Select(static t => t.Item.Id).ToArray();
                var newName = (newAlbumBox.Text ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(newName))
                {
                    await repo.CreateNormalAlbumAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, newName, ids);
                    return true;
                }

                if ((albumCombo.SelectedItem as ComboBoxItem)?.Tag is long albumId)
                {
                    await repo.AddItemsToAlbumAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, albumId, ids);
                    return true;
                }

                return false;
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (ok)
        {
            ShowPhotosToast(l10n.GetString("PhotosAddedToAlbumToast"), ToastKind.Success);
        }
    }

    private async Task RemoveSelectedFromActiveAlbumAsync()
    {
        var selected = SelectedTiles;
        if (_workspace is null || _drillAlbum is null || ResolveHostWindow() is not { } owner || selected.Count == 0)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var confirmed = await DialogHelper.ShowConfirmAsync(
            owner,
            l10n.GetString("PhotosRemoveFromAlbumConfirmTitle"),
            l10n.Format("PhotosRemoveFromAlbumConfirmMessage", selected.Count, _drillAlbum.Name),
            l10n.GetString("ActionConfirm"),
            l10n.GetString("ActionCancel"),
            isDestructive: true);
        if (!confirmed)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.PhotosRepository.RemoveItemsFromAlbumAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _drillAlbum.Id,
                selected.Select(static t => t.Item.Id).ToArray());
            ShowPhotosToast(l10n.GetString("PhotosRemovedFromAlbumToast"), ToastKind.Success);
            await LoadCurrentViewAsync(resetPagination: true);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task SetAlbumCoverAsync(PhotoItem item)
    {
        if (_workspace is null || _drillAlbum is null)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.PhotosRepository.SetAlbumCoverAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _drillAlbum.Id,
                item.Id);
            ShowPhotosToast(LocalizationService.Current.GetString("PhotosAlbumCoverUpdatedToast"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task SetRatingForSelectedAsync(int rating)
    {
        var selected = SelectedTiles;
        if (_workspace is null || selected.Count == 0)
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.PhotosRepository.SetItemRatingAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                selected[0].Item.Space,
                selected.Select(static t => t.Item.Id).ToArray(),
                rating);
            foreach (var tile in selected)
            {
                tile.Item = tile.Item with { Rating = rating };
            }

            ShowPhotosToast(LocalizationService.Current.GetString("PhotosRatingUpdatedToast"), ToastKind.Success);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void CreateTagButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var name = await DialogHelper.ShowTextInputAsync(
            owner,
            l10n.GetString("PhotosCreateTagButton"),
            l10n.GetString("PhotosTagNamePrompt"));
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.PhotosRepository.CreateTagAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                _space,
                name);
            await RefreshAvailableTagsAsync();
            ShowPhotosToast(l10n.GetString("PhotosTagCreatedToast"), ToastKind.Success);
            await LoadCurrentViewAsync(resetPagination: true);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void TagSelectedPhotosButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedTiles;
        if (_workspace is null || ResolveHostWindow() is not { } owner || selected.Count == 0)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        await RefreshAvailableTagsAsync();

        var root = new StackPanel { Spacing = 10 };
        var tagCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var tag in _availableTags)
        {
            tagCombo.Items.Add(new ComboBoxItem { Tag = tag.Id, Content = tag.Name });
        }

        if (tagCombo.Items.Count > 0)
        {
            tagCombo.SelectedIndex = 0;
        }

        var newTagBox = new TextBox { PlaceholderText = l10n.GetString("PhotosNewTagPlaceholder") };
        newTagBox.Classes.Add("mac-input");

        root.Children.Add(new TextBlock { Text = l10n.GetString("PhotosSelectExistingTagLabel"), FontSize = 12, FontWeight = Avalonia.Media.FontWeight.Medium });
        root.Children.Add(tagCombo);
        root.Children.Add(new TextBlock { Text = l10n.GetString("PhotosOrCreateNewTagLabel"), FontSize = 12, FontWeight = Avalonia.Media.FontWeight.Medium });
        root.Children.Add(newTagBox);

        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("PhotosBatchTagButton"),
            root,
            width: 440,
            height: 280,
            primaryLabel: l10n.GetString("ActionConfirm"),
            onPrimary: async () =>
            {
                var repo = AppRuntimeServices.Current.PhotosRepository;
                long? tagId = null;
                var newName = (newTagBox.Text ?? string.Empty).Trim();
                if (!string.IsNullOrEmpty(newName))
                {
                    var created = await repo.CreateTagAsync(_workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, _space, newName);
                    tagId = created?.Id;
                }
                else if ((tagCombo.SelectedItem as ComboBoxItem)?.Tag is long existingId)
                {
                    tagId = existingId;
                }

                if (!tagId.HasValue)
                {
                    return false;
                }

                await repo.AddTagToItemsAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    selected[0].Item.Space,
                    selected.Select(static t => t.Item.Id).ToArray(),
                    [tagId.Value]);
                return true;
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (ok)
        {
            await RefreshAvailableTagsAsync();
            ShowPhotosToast(l10n.GetString("PhotosTagAppliedToast"), ToastKind.Success);
        }
    }

    private async Task EditPhotoInfoDialogAsync(PhotoTileItem tile)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };
        var descBox = new TextBox
        {
            Text = tile.Item.Description ?? string.Empty,
            PlaceholderText = l10n.GetString("PhotosDescriptionPlaceholder"),
            AcceptsReturn = true,
            Height = 96,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        };
        descBox.Classes.Add("mac-input");

        var ratingCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        ratingCombo.Items.Add(new ComboBoxItem { Tag = 0, Content = l10n.GetString("PhotosRatingClear") });
        for (var s = 1; s <= 5; s++)
        {
            ratingCombo.Items.Add(new ComboBoxItem { Tag = s, Content = new string('★', s) });
        }

        ratingCombo.SelectedIndex = Math.Clamp(tile.Item.Rating, 0, 5);

        root.Children.Add(new TextBlock { Text = tile.Item.Filename, FontWeight = Avalonia.Media.FontWeight.SemiBold, FontSize = 13.5 });
        root.Children.Add(new TextBlock { Text = l10n.GetString("PhotosFilterRatingLabel"), FontSize = 12 });
        root.Children.Add(ratingCombo);
        root.Children.Add(new TextBlock { Text = l10n.GetString("PhotosDescriptionLabel"), FontSize = 12 });
        root.Children.Add(descBox);

        var saved = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("PhotosContextEditInfo"),
            root,
            width: 460,
            height: 340,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                var nextRating = (ratingCombo.SelectedItem as ComboBoxItem)?.Tag is int r ? r : tile.Item.Rating;
                var nextDesc = descBox.Text ?? string.Empty;
                await AppRuntimeServices.Current.PhotosRepository.UpdateItemMetadataAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    tile.Item.Space,
                    tile.Item.Id,
                    description: nextDesc,
                    rating: nextRating);
                tile.Item = tile.Item with { Description = nextDesc, Rating = nextRating };
                return true;
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (saved)
        {
            ShowPhotosToast(l10n.GetString("PhotosMetadataSavedToast"), ToastKind.Success);
        }
    }

    private async Task RenamePersonAsync(PhotoPerson person)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var newName = await DialogHelper.ShowTextInputAsync(
            owner,
            l10n.GetString("PhotosRenamePersonTitle"),
            l10n.GetString("PhotosRenamePersonPrompt"),
            initialValue: person.Name);
        if (string.IsNullOrWhiteSpace(newName))
        {
            return;
        }

        try
        {
            await AppRuntimeServices.Current.PhotosRepository.RenamePersonAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                person.Space,
                person.Id,
                newName);
            ShowPhotosToast(l10n.GetString("FilesRenamedToast"), ToastKind.Success);
            await LoadCurrentViewAsync(resetPagination: true);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void ShareActiveAlbumButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_drillAlbum is not null)
        {
            await ShareAlbumAsync(_drillAlbum);
        }
    }

    private async void ShareSelectedPhotosButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedTiles;
        if (_workspace is null || ResolveHostWindow() is not { } owner || selected.Count == 0)
        {
            return;
        }

        if (_drillAlbum is not null)
        {
            await ShareAlbumAsync(_drillAlbum);
            return;
        }

        // 先为选中照片创建临时分享相册，再生成可复制的分享链接。
        var l10n = LocalizationService.Current;
        var albumName = await DialogHelper.ShowTextInputAsync(
            owner,
            l10n.GetString("PhotosShareSelectionTitle"),
            l10n.GetString("PhotosShareSelectionAlbumPrompt"),
            initialValue: selected[0].Item.Filename);
        if (string.IsNullOrWhiteSpace(albumName))
        {
            return;
        }

        try
        {
            var created = await AppRuntimeServices.Current.PhotosRepository.CreateNormalAlbumAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                albumName,
                selected.Select(static t => t.Item.Id).ToArray());
            if (created is not null)
            {
                await ShareAlbumAsync(created);
            }
        }
        catch (Exception ex)
        {
            ShowPhotosToast(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async Task ShareAlbumAsync(PhotoAlbum album)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var pwdBox = new TextBox { PlaceholderText = l10n.GetString("FilesSharePasswordPlaceholder"), PasswordChar = '●' };
        pwdBox.Classes.Add("mac-input");
        pwdBox.Classes.Add("revealPasswordButton");

        var expiryPicker = new CalendarDatePicker
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = l10n.GetString("FilesShareExpiryPlaceholder"),
        };

        var root = new StackPanel
        {
            Spacing = 10,
            Children =
            {
                new TextBlock { Text = album.Name, FontSize = 13.5, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                new TextBlock { Text = l10n.GetString("FilesSharePasswordLabel"), FontSize = 12 },
                pwdBox,
                new TextBlock { Text = l10n.GetString("FilesShareExpiryLabel"), FontSize = 12 },
                expiryPicker,
            },
        };

        PhotoShareLinkResult? shareResult = null;
        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("FilesShareCreateDialogTitle"),
            root,
            width: 460,
            height: 330,
            primaryLabel: l10n.GetString("FilesShareCreateAction"),
            onPrimary: async () =>
            {
                long? expiryUnix = expiryPicker.SelectedDate is { } d
                    ? new DateTimeOffset(d.Date.AddDays(1).AddSeconds(-1), TimeZoneInfo.Local.GetUtcOffset(d.Date)).ToUnixTimeSeconds()
                    : null;
                shareResult = await AppRuntimeServices.Current.PhotosRepository.CreatePhotoShareLinkAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    album.Id,
                    password: string.IsNullOrWhiteSpace(pwdBox.Text) ? null : pwdBox.Text.Trim(),
                    expirationUnixSeconds: expiryUnix);
                return shareResult is not null && !string.IsNullOrWhiteSpace(shareResult.SharingLink);
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (ok && shareResult is { SharingLink: { } url })
        {
            await DialogHelper.ShowInfoWithCopyAsync(
                owner,
                l10n.GetString("FilesShareCreatedDialogTitle"),
                l10n.GetString("FilesShareCreatedDialogHint"),
                url,
                l10n.GetString("FilesShareCopyUrlButton"));
        }
    }

    private async void CopyPhotoShareCardLink_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PhotoCollectionCard card })
        {
            var url = card.SharedItem?.SharingLink ?? card.PhotoRequest?.SharingLink;
            if (!string.IsNullOrWhiteSpace(url))
            {
                await CopyTextToClipboardAsync(url);
            }
        }
    }

    private async void DeletePhotoShareCardLink_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PhotoCollectionCard { SharedItem: { AlbumId: { } albumId } item } })
        {
            await DeletePhotoShareLinkAsync(albumId, item.Name);
        }
    }

    private async Task DeletePhotoShareLinkAsync(long albumId, string name)
    {
        if (_isDestructiveActionInFlight || _workspace is null || ResolveHostWindow() is not { } owner)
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
                l10n.Format("FilesShareDeleteConfirmMessage", name),
                l10n.GetString("ActionDelete"),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed)
            {
                return;
            }

            var result = await AppRuntimeServices.Current.PhotosRepository.DeletePhotoShareLinkAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                albumId);
            if (result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                ShowPhotosToast(l10n.GetString("FilesShareDeletedToast"), ToastKind.Success);
            }
            else
            {
                ShowPhotosToast(FormatPhotoMutationFailure(result), ToastKind.Warning);
            }

            await LoadCurrentViewAsync(resetPagination: true);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _isDestructiveActionInFlight = false;
        }
    }

    private async void DeleteSelectedPhotosButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedTiles;
        if (_isDestructiveActionInFlight || _workspace is null || ResolveHostWindow() is not { } owner || selected.Count == 0)
        {
            return;
        }

        _isDestructiveActionInFlight = true;
        try
        {
            var l10n = LocalizationService.Current;
            var confirmed = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("FilesDeleteConfirmTitle"),
                l10n.Format("FilesDeleteConfirmMessage", selected.Count),
                l10n.GetString("ActionDelete"),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
            if (!confirmed)
            {
                return;
            }

            var result = await AppRuntimeServices.Current.PhotosRepository.DeleteItemsAsync(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                selected[0].Item.Space,
                selected.Select(static t => t.Item.Id).ToArray());

            if (result.Status == MutationResultStatus.ConfirmedSuccess)
            {
                ShowPhotosToast(l10n.GetString("FilesDeletedToast"), ToastKind.Success);
            }
            else
            {
                ShowPhotosToast(
                    FormatPhotoMutationFailure(result),
                    result.Status is MutationResultStatus.SubmittedButUnverified or MutationResultStatus.PartialSuccess
                        ? ToastKind.Warning
                        : ToastKind.Error);
            }

            await LoadCurrentViewAsync(resetPagination: true);
        }
        catch (Exception ex)
        {
            ShowPhotosToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
        }
        finally
        {
            _isDestructiveActionInFlight = false;
        }
    }

    private async Task CopyTextToClipboardAsync(string text)
    {
        if (ResolveHostWindow()?.Clipboard is { } cb)
        {
            await cb.SetTextAsync(text);
            ShowPhotosToast(LocalizationService.Current.GetString("FilesShareUrlCopiedToast"), ToastKind.Success);
        }
    }

    private void ShowPhotosToast(string message, ToastKind kind = ToastKind.Info, string? actionLabel = null, Action? onAction = null)
    {
        if (kind == ToastKind.Info && actionLabel is null)
        {
            _showToast(message);
        }
        else
        {
            AppRuntimeServices.Current.ShowToast(message, kind, actionLabel, onAction);
        }
    }

    private static void TryDeleteTempFile(string path)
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
