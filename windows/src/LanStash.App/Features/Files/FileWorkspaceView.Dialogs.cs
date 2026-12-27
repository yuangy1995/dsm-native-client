using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Features.Files;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;

namespace LanStash.App.Features.Files;

public sealed partial class FileWorkspaceView
{
    // ==================== 1. 高级搜索对话框 ====================

    private async void AdvancedSearchButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };

        var keywordBox = CreateInputBox(
            l10n.GetString("FilesAdvSearchKeywordPlaceholder"),
            SearchBox.Text ?? string.Empty);
        var extensionBox = CreateInputBox(l10n.GetString("FilesAdvSearchExtensionPlaceholder"));
        var ownerBox = CreateInputBox(l10n.GetString("FilesAdvSearchOwnerPlaceholder"));
        var groupBox = CreateInputBox(l10n.GetString("FilesAdvSearchGroupPlaceholder"));

        var fileTypeCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        fileTypeCombo.Items.Add(new ComboBoxItem { Tag = "all", Content = l10n.GetString("FilesAdvSearchTypeAll") });
        fileTypeCombo.Items.Add(new ComboBoxItem { Tag = "file", Content = l10n.GetString("FilesAdvSearchTypeFile") });
        fileTypeCombo.Items.Add(new ComboBoxItem { Tag = "dir", Content = l10n.GetString("FilesAdvSearchTypeFolder") });
        fileTypeCombo.SelectedIndex = 0;

        var minSizeBox = CreateInputBox(l10n.GetString("FilesAdvSearchMinSizePlaceholder"));
        var maxSizeBox = CreateInputBox(l10n.GetString("FilesAdvSearchMaxSizePlaceholder"));
        var sizeUnitCombo = new ComboBox { Width = 86 };
        sizeUnitCombo.Items.Add(new ComboBoxItem { Tag = "B", Content = l10n.GetString("FilesSizeUnitBytes") });
        sizeUnitCombo.Items.Add(new ComboBoxItem { Tag = "MB", Content = l10n.GetString("FilesSizeUnitMb") });
        sizeUnitCombo.Items.Add(new ComboBoxItem { Tag = "GB", Content = l10n.GetString("FilesSizeUnitGb") });
        sizeUnitCombo.SelectedIndex = 1;

        var modFromPicker = new CalendarDatePicker { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = l10n.GetString("FilesAdvSearchDateFromPlaceholder") };
        var modToPicker = new CalendarDatePicker { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = l10n.GetString("FilesAdvSearchDateToPlaceholder") };

        var (searchOptsCard, searchOptsHost) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("FilesAdvSearchOptionsSectionTitle"));
        var recursiveToggle = SettingsFormBuilder.AddToggleRow(searchOptsHost, l10n.GetString("FilesAdvSearchRecursiveCheck"), isChecked: true);
        var contentToggle = SettingsFormBuilder.AddToggleRow(searchOptsHost, l10n.GetString("FilesAdvSearchContentCheck"), isChecked: false);
        SettingsFormBuilder.FinalizeRows(searchOptsHost);

        root.Children.Add(BuildLabeledField(l10n.GetString("FilesAdvSearchKeywordLabel"), keywordBox));
        root.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesAdvSearchExtensionLabel"), extensionBox),
            BuildLabeledField(l10n.GetString("FilesAdvSearchTypeLabel"), fileTypeCombo)));
        root.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesAdvSearchOwnerLabel"), ownerBox),
            BuildLabeledField(l10n.GetString("FilesAdvSearchGroupLabel"), groupBox)));

        var sizeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(minSizeBox, 0);
        Grid.SetColumn(maxSizeBox, 1);
        Grid.SetColumn(sizeUnitCombo, 2);
        sizeRow.Children.Add(minSizeBox);
        sizeRow.Children.Add(maxSizeBox);
        sizeRow.Children.Add(sizeUnitCombo);
        root.Children.Add(BuildLabeledField(l10n.GetString("FilesAdvSearchSizeRangeLabel"), sizeRow));

        root.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesAdvSearchModifiedFromLabel"), modFromPicker),
            BuildLabeledField(l10n.GetString("FilesAdvSearchModifiedToLabel"), modToPicker)));
        root.Children.Add(searchOptsCard);

        FileSearchQuery? builtQuery = null;
        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("FilesAdvancedSearchTitle"),
            root,
            width: 560,
            height: 520,
            primaryLabel: l10n.GetString("FilesAdvSearchStartButton"),
            onPrimary: () =>
            {
                var pattern = (keywordBox.Text ?? string.Empty).Trim();
                var ext = NormalizeOptionalText(extensionBox.Text)?.TrimStart('.');
                var fileType = (fileTypeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
                var unitMultiplier = ((sizeUnitCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString()) switch
                {
                    "B" => 1L,
                    "GB" => 1024L * 1024L * 1024L,
                    _ => 1024L * 1024L,
                };

                var minSize = ParseOptionalSize(minSizeBox.Text, unitMultiplier);
                var maxSize = ParseOptionalSize(maxSizeBox.Text, unitMultiplier);
                long? modFrom = modFromPicker.SelectedDate is { } dFrom
                    ? new DateTimeOffset(dFrom.Date, TimeZoneInfo.Local.GetUtcOffset(dFrom.Date)).ToUnixTimeSeconds()
                    : null;
                long? modTo = modToPicker.SelectedDate is { } dTo
                    ? new DateTimeOffset(dTo.Date.AddDays(1).AddSeconds(-1), TimeZoneInfo.Local.GetUtcOffset(dTo.Date)).ToUnixTimeSeconds()
                    : null;

                builtQuery = new FileSearchQuery(
                    FolderPaths: ResolveSearchScopeFolders(),
                    Pattern: pattern,
                    Recursive: recursiveToggle.IsChecked != false,
                    FileType: fileType,
                    SearchContent: contentToggle.IsChecked == true,
                    Extension: ext,
                    SizeFrom: minSize,
                    SizeTo: maxSize,
                    Owner: NormalizeOptionalText(ownerBox.Text),
                    Group: NormalizeOptionalText(groupBox.Text),
                    ModifiedTimeFrom: modFrom,
                    ModifiedTimeTo: modTo);
                return Task.FromResult(true);
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (ok && builtQuery is not null)
        {
            SearchBox.Text = builtQuery.Pattern;
            await ExecuteServerSearchAsync(builtQuery);
        }
    }

    // ==================== 2. 创建与编辑分享链接对话框 ====================

    private async void ShareSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedItems;
        if (_workspace is null || ResolveHostWindow() is not { } owner || selected.Count == 0)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var singleFolder = selected.Count == 1 && selected[0].IsDirectory;
        var root = new StackPanel { Spacing = 10 };

        var passwordBox = CreateInputBox(l10n.GetString("FilesSharePasswordPlaceholder"), isPassword: true);
        var expiryPicker = new CalendarDatePicker
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = l10n.GetString("FilesShareExpiryPlaceholder"),
        };
        var maxViewsBox = CreateInputBox(l10n.GetString("FilesShareMaxViewsPlaceholder"));
        var (shareOptsCard, shareOptsHost) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("FilesShareOptionsSectionTitle"));
        shareOptsCard.IsVisible = singleFolder;
        var fileRequestToggle = SettingsFormBuilder.AddToggleRow(shareOptsHost, l10n.GetString("FilesShareEnableUploadCheck"), isChecked: false);
        SettingsFormBuilder.FinalizeRows(shareOptsHost);

        var requestInfoBox = CreateInputBox(l10n.GetString("FilesShareRequestInfoPlaceholder"));
        var requestInfoField = BuildLabeledField(l10n.GetString("FilesShareRequestInfoLabel"), requestInfoBox);
        requestInfoField.IsVisible = false;
        fileRequestToggle.IsCheckedChanged += (_, _) => requestInfoField.IsVisible = fileRequestToggle.IsChecked == true;

        var errorText = CreateDialogErrorText();

        root.Children.Add(new TextBlock
        {
            Text = selected.Count == 1
                ? selected[0].Name
                : l10n.Format("FilesSelectedCount", selected.Count),
            FontWeight = FontWeight.SemiBold,
            FontSize = 13.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        root.Children.Add(BuildLabeledField(l10n.GetString("FilesSharePasswordLabel"), passwordBox));
        root.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesShareExpiryLabel"), expiryPicker),
            BuildLabeledField(l10n.GetString("FilesShareMaxViewsLabel"), maxViewsBox)));
        root.Children.Add(shareOptsCard);
        root.Children.Add(requestInfoField);
        root.Children.Add(errorText);

        FileShareLinkItem? createdLink = null;
        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("FilesShareCreateDialogTitle"),
            root,
            width: 500,
            height: 410,
            primaryLabel: l10n.GetString("FilesShareCreateAction"),
            onPrimary: async () =>
            {
                errorText.IsVisible = false;
                int? expireTimes = null;
                if (!string.IsNullOrWhiteSpace(maxViewsBox.Text))
                {
                    if (!int.TryParse(maxViewsBox.Text.Trim(), out var parsedViews) || parsedViews < 0)
                    {
                        ShowDialogError(errorText, l10n.GetString("FilesShareInvalidMaxViews"));
                        return false;
                    }

                    expireTimes = parsedViews;
                }

                var dateExpired = expiryPicker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                var enableUpload = singleFolder && fileRequestToggle.IsChecked == true;
                var options = new CreateShareLinkOptions(
                    Paths: selected.Select(static i => i.Path).ToArray(),
                    Password: NormalizeOptionalText(passwordBox.Text),
                    DateExpired: dateExpired,
                    ExpireTimes: expireTimes,
                    EnableUpload: enableUpload,
                    IsFileRequest: enableUpload,
                    RequestInfo: enableUpload ? NormalizeOptionalText(requestInfoBox.Text) : null);

                try
                {
                    createdLink = await AppRuntimeServices.Current.FileRepository.CreateShareLinkAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        options);
                    if (createdLink is null || string.IsNullOrWhiteSpace(createdLink.Url))
                    {
                        ShowDialogError(errorText, l10n.GetString("ErrorInvalidResponse"));
                        return false;
                    }

                    return true;
                }
                catch (Exception ex)
                {
                    ShowDialogError(errorText, l10n.GetErrorMessage(ex));
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (ok && createdLink is not null)
        {
            await DialogHelper.ShowInfoWithCopyAsync(
                owner,
                l10n.GetString("FilesShareCreatedDialogTitle"),
                l10n.GetString("FilesShareCreatedDialogHint"),
                createdLink.Url,
                l10n.GetString("FilesShareCopyUrlButton"));
        }
    }

    private async Task ShowEditShareLinkDialogAsync(FileShareLinkItem link)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };

        var pwdModeCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        pwdModeCombo.Items.Add(new ComboBoxItem { Tag = "Keep", Content = l10n.GetString("FilesSharePasswordKeep") });
        pwdModeCombo.Items.Add(new ComboBoxItem { Tag = "Replace", Content = l10n.GetString("FilesSharePasswordReplace") });
        pwdModeCombo.Items.Add(new ComboBoxItem { Tag = "Clear", Content = l10n.GetString("FilesSharePasswordClear") });
        pwdModeCombo.SelectedIndex = 0;

        var newPwdBox = CreateInputBox(l10n.GetString("FilesSharePasswordPlaceholder"), isPassword: true);
        newPwdBox.IsVisible = false;
        pwdModeCombo.SelectionChanged += (_, _) =>
        {
            newPwdBox.IsVisible = (pwdModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "Replace";
        };

        var expiryPicker = new CalendarDatePicker
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = l10n.GetString("FilesShareExpiryPlaceholder"),
        };
        if (DateTime.TryParse(link.DateExpired, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            expiryPicker.SelectedDate = parsedDate;
        }

        var (editShareOptsCard, editShareOptsHost) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("FilesShareOptionsSectionTitle"));
        var clearExpiryToggle = SettingsFormBuilder.AddToggleRow(editShareOptsHost, l10n.GetString("FilesShareClearExpiryCheck"), isChecked: false);
        SettingsFormBuilder.FinalizeRows(editShareOptsHost);
        var maxViewsBox = CreateInputBox(
            l10n.GetString("FilesShareMaxViewsPlaceholder"),
            link.ExpireTimes > 0 ? link.ExpireTimes.ToString(CultureInfo.InvariantCulture) : string.Empty);
        var errorText = CreateDialogErrorText();

        root.Children.Add(new TextBlock { Text = link.Name, FontSize = 13.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        root.Children.Add(BuildLabeledField(l10n.GetString("FilesSharePasswordLabel"), pwdModeCombo));
        root.Children.Add(newPwdBox);
        root.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesShareExpiryLabel"), expiryPicker),
            BuildLabeledField(l10n.GetString("FilesShareMaxViewsLabel"), maxViewsBox)));
        root.Children.Add(editShareOptsCard);
        root.Children.Add(errorText);

        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("FilesShareEditDialogTitle"),
            root,
            width: 500,
            height: 410,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                errorText.IsVisible = false;
                var pwdIntent = ((pwdModeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString()) switch
                {
                    "Replace" => SharePasswordIntent.Replace,
                    "Clear" => SharePasswordIntent.Clear,
                    _ => SharePasswordIntent.Keep,
                };
                if (pwdIntent == SharePasswordIntent.Replace && string.IsNullOrWhiteSpace(newPwdBox.Text))
                {
                    ShowDialogError(errorText, l10n.GetString("FilesSharePasswordRequired"));
                    return false;
                }

                int? expireTimes = null;
                if (!string.IsNullOrWhiteSpace(maxViewsBox.Text))
                {
                    if (!int.TryParse(maxViewsBox.Text.Trim(), out var v) || v < 0)
                    {
                        ShowDialogError(errorText, l10n.GetString("FilesShareInvalidMaxViews"));
                        return false;
                    }

                    expireTimes = v;
                }

                var dateIntent = clearExpiryToggle.IsChecked == true
                    ? ShareDateIntent.Clear
                    : expiryPicker.SelectedDate.HasValue ? ShareDateIntent.Set : ShareDateIntent.Keep;

                var request = new UpdateShareLinkRequest(
                    LinkId: link.Id,
                    PasswordIntent: pwdIntent,
                    Password: pwdIntent == SharePasswordIntent.Replace ? newPwdBox.Text : null,
                    DateExpiredIntent: dateIntent,
                    DateExpired: dateIntent == ShareDateIntent.Set ? expiryPicker.SelectedDate!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
                    ExpireTimes: expireTimes,
                    IsFileRequest: link.IsFileRequest);

                try
                {
                    await AppRuntimeServices.Current.FileRepository.UpdateShareLinkAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        request);
                    return true;
                }
                catch (Exception ex)
                {
                    ShowDialogError(errorText, l10n.GetErrorMessage(ex));
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (ok)
        {
            ShowToastInfo(l10n.GetString("FilesShareUpdatedToast"), ToastKind.Success);
            await LoadShareLinksSectionAsync();
        }
    }

    // ==================== 3. 压缩归档对话框 ====================

    private async void CompressSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        var selected = SelectedItems;
        if (_workspace is null || ResolveHostWindow() is not { } owner || selected.Count == 0 || _controller.CurrentPath == "/")
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };

        var defaultBaseName = selected.Count == 1
            ? Path.GetFileNameWithoutExtension(selected[0].Name)
            : selected[0].Name;
        if (string.IsNullOrWhiteSpace(defaultBaseName))
        {
            defaultBaseName = selected[0].Name;
        }

        var nameBox = CreateInputBox(l10n.GetString("FilesCompressNamePlaceholder"), $"{defaultBaseName}.zip");
        var formatCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        formatCombo.Items.Add(new ComboBoxItem { Tag = "zip", Content = "ZIP (.zip)" });
        formatCombo.Items.Add(new ComboBoxItem { Tag = "7z", Content = "7-Zip (.7z)" });
        formatCombo.SelectedIndex = 0;

        formatCombo.SelectionChanged += (_, _) =>
        {
            var fmt = (formatCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "zip";
            var current = (nameBox.Text ?? string.Empty).Trim();
            if (current.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || current.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
            {
                nameBox.Text = $"{Path.GetFileNameWithoutExtension(current)}.{fmt}";
            }
        };

        var levelCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        levelCombo.Items.Add(new ComboBoxItem { Tag = "store", Content = l10n.GetString("FilesCompressLevelStore") });
        levelCombo.Items.Add(new ComboBoxItem { Tag = "fastest", Content = l10n.GetString("FilesCompressLevelFastest") });
        levelCombo.Items.Add(new ComboBoxItem { Tag = "moderate", Content = l10n.GetString("FilesCompressLevelModerate") });
        levelCombo.Items.Add(new ComboBoxItem { Tag = "best", Content = l10n.GetString("FilesCompressLevelBest") });
        levelCombo.SelectedIndex = 2;

        var passwordBox = CreateInputBox(l10n.GetString("FilesCompressPasswordPlaceholder"), isPassword: true);
        var errorText = CreateDialogErrorText();

        root.Children.Add(BuildLabeledField(l10n.GetString("FilesCompressNameLabel"), nameBox));
        root.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesCompressFormatLabel"), formatCombo),
            BuildLabeledField(l10n.GetString("FilesCompressLevelLabel"), levelCombo)));
        root.Children.Add(BuildLabeledField(l10n.GetString("FilesCompressPasswordLabel"), passwordBox));
        root.Children.Add(errorText);

        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("FilesCompressDialogTitle"),
            root,
            width: 480,
            height: 360,
            primaryLabel: l10n.GetString("FilesCompressStartButton"),
            onPrimary: async () =>
            {
                errorText.IsVisible = false;
                var fileName = (nameBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(fileName))
                {
                    ShowDialogError(errorText, l10n.GetString("FilesCompressNameRequired"));
                    return false;
                }

                var format = (formatCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "zip";
                if (!fileName.EndsWith($".{format}", StringComparison.OrdinalIgnoreCase))
                {
                    fileName = $"{fileName}.{format}";
                }

                var level = (levelCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "moderate";
                var destPath = $"{_controller.CurrentPath.TrimEnd('/')}/{fileName}";
                var options = new CompressOptions(
                    SourcePaths: selected.Select(static i => i.Path).ToArray(),
                    DestinationArchivePath: destPath,
                    Format: format,
                    Level: level,
                    Mode: "add",
                    Password: NormalizeOptionalText(passwordBox.Text));

                try
                {
                    await AppRuntimeServices.Current.FileRepository.CompressAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        options);
                    return true;
                }
                catch (Exception ex)
                {
                    ShowDialogError(errorText, l10n.GetErrorMessage(ex));
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (ok)
        {
            ShowToastInfo(l10n.GetString("ToastCompressCompleted"), ToastKind.Success);
            await LoadPathAsync(_controller.CurrentPath, pushHistory: false);
        }
    }

    // ==================== 4. 归档包内浏览与选择性解压对话框 ====================

    private async Task ShowExtractArchiveDialogAsync(FileItem archiveItem)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };

        var destBox = CreateInputBox(
            l10n.GetString("FilesExtractDestinationPlaceholder"),
            FileBrowserController.GetParentPath(archiveItem.Path));
        var passwordBox = CreateInputBox(l10n.GetString("FilesExtractPasswordPlaceholder"), isPassword: true);
        var loadEntriesBtn = new Button
        {
            Classes = { "mac-secondary" },
            Content = l10n.GetString("FilesExtractLoadEntriesButton"),
            VerticalAlignment = VerticalAlignment.Bottom,
        };

        var pwdRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(passwordBox, 0);
        Grid.SetColumn(loadEntriesBtn, 1);
        pwdRow.Children.Add(passwordBox);
        pwdRow.Children.Add(loadEntriesBtn);

        var (extractOptsCard, extractOptsHost) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("FilesExtractOptionsSectionTitle"));
        var keepDirToggle = SettingsFormBuilder.AddToggleRow(extractOptsHost, l10n.GetString("FilesExtractKeepDirCheck"), isChecked: true);
        var createSubfolderToggle = SettingsFormBuilder.AddToggleRow(extractOptsHost, l10n.GetString("FilesExtractCreateSubfolderCheck"), isChecked: true);
        var overwriteToggle = SettingsFormBuilder.AddToggleRow(extractOptsHost, l10n.GetString("FilesExtractOverwriteCheck"), isChecked: false);
        SettingsFormBuilder.FinalizeRows(extractOptsHost);

        var entriesPanel = new StackPanel { Spacing = 4 };
        var entriesStatusText = new TextBlock
        {
            Text = l10n.GetString("FilesLoadingText"),
            FontSize = 12,
            Foreground = FileThemeBrushHelper.Resolve("LanStashSecondaryTextBrush"),
        };
        var entryCheckBoxes = new List<(ArchiveEntryItem Entry, CheckBox Box)>();

        var selectAllBtn = new Button { Classes = { "mac-ghost" }, Content = l10n.GetString("FilesSelectAllButton") };
        var selectNoneBtn = new Button { Classes = { "mac-ghost" }, Content = l10n.GetString("FilesSelectNoneButton") };
        selectAllBtn.Click += (_, _) => { foreach (var (_, cb) in entryCheckBoxes) cb.IsChecked = true; };
        selectNoneBtn.Click += (_, _) => { foreach (var (_, cb) in entryCheckBoxes) cb.IsChecked = false; };

        var entriesScroll = new Border
        {
            Classes = { "mac-subtle-card" },
            Height = 160,
            Padding = new Thickness(8),
            Child = new ScrollViewer
            {
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                Content = entriesPanel,
            },
        };

        var errorText = CreateDialogErrorText();

        async Task ReloadEntriesAsync()
        {
            entriesPanel.Children.Clear();
            entryCheckBoxes.Clear();
            entriesStatusText.Text = l10n.GetString("FilesLoadingText");
            entriesPanel.Children.Add(entriesStatusText);
            errorText.IsVisible = false;

            try
            {
                var entries = await AppRuntimeServices.Current.FileRepository.ListArchiveEntriesAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session,
                    archiveItem.Path,
                    NormalizeOptionalText(passwordBox.Text));
                entriesPanel.Children.Clear();
                if (entries.Count == 0)
                {
                    entriesStatusText.Text = l10n.GetString("FilesExtractNoEntriesHint");
                    entriesPanel.Children.Add(entriesStatusText);
                    return;
                }

                foreach (var entry in entries)
                {
                    var label = entry.IsDirectory
                        ? $"{entry.Path}/"
                        : $"{entry.Path} ({DisplayFormatters.FormatBytes(entry.Size)})";
                    var cb = new CheckBox
                    {
                        Content = label,
                        IsChecked = true,
                        FontSize = 12,
                    };
                    entryCheckBoxes.Add((entry, cb));
                    entriesPanel.Children.Add(cb);
                }
            }
            catch (Exception ex)
            {
                entriesPanel.Children.Clear();
                entriesStatusText.Text = l10n.GetErrorMessage(ex);
                entriesPanel.Children.Add(entriesStatusText);
            }
        }

        loadEntriesBtn.Click += async (_, _) => await ReloadEntriesAsync();

        root.Children.Add(new TextBlock { Text = archiveItem.Name, FontSize = 13.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        root.Children.Add(BuildLabeledField(l10n.GetString("FilesExtractDestinationLabel"), destBox));
        root.Children.Add(BuildLabeledField(l10n.GetString("FilesExtractPasswordLabel"), pwdRow));
        root.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children =
            {
                new TextBlock { Text = l10n.GetString("FilesExtractEntriesHeader"), FontSize = 12, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                selectAllBtn,
                selectNoneBtn,
            },
        });
        root.Children.Add(entriesScroll);
        root.Children.Add(extractOptsCard);
        root.Children.Add(errorText);

        _ = ReloadEntriesAsync();

        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("FilesExtractDialogTitle"),
            root,
            width: 580,
            height: 580,
            primaryLabel: l10n.GetString("FilesExtractStartButton"),
            onPrimary: async () =>
            {
                errorText.IsVisible = false;
                var dest = FileBrowserController.NormalizePath(destBox.Text ?? string.Empty);
                if (dest == "/")
                {
                    ShowDialogError(errorText, l10n.GetString("FilesExtractInvalidDestination"));
                    return false;
                }

                var overwrite = overwriteToggle.IsChecked == true;
                if (overwrite)
                {
                    var confirmedOverwrite = await DialogHelper.ShowConfirmAsync(
                        owner,
                        l10n.GetString("FilesExtractOverwriteConfirmTitle"),
                        l10n.GetString("FilesExtractOverwriteConfirmMessage"),
                        l10n.GetString("ActionConfirm"),
                        l10n.GetString("ActionCancel"),
                        isDestructive: true);
                    if (!confirmedOverwrite)
                    {
                        return false;
                    }
                }

                IReadOnlyList<int>? selectedIds = null;
                if (entryCheckBoxes.Count > 0)
                {
                    var checkedIds = entryCheckBoxes.Where(static x => x.Box.IsChecked == true).Select(static x => x.Entry.ItemId).ToArray();
                    if (checkedIds.Length == 0)
                    {
                        ShowDialogError(errorText, l10n.GetString("FilesExtractSelectAtLeastOne"));
                        return false;
                    }

                    if (checkedIds.Length < entryCheckBoxes.Count)
                    {
                        selectedIds = checkedIds;
                    }
                }

                var options = new ExtractArchiveOptions(
                    ArchivePath: archiveItem.Path,
                    DestinationFolderPath: dest,
                    Overwrite: overwrite,
                    KeepDir: keepDirToggle.IsChecked != false,
                    CreateSubfolder: createSubfolderToggle.IsChecked != false,
                    ItemIds: selectedIds,
                    Password: NormalizeOptionalText(passwordBox.Text));

                try
                {
                    await AppRuntimeServices.Current.FileRepository.ExtractArchiveAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        options);
                    return true;
                }
                catch (Exception ex)
                {
                    ShowDialogError(errorText, l10n.GetErrorMessage(ex));
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (ok)
        {
            ShowToastInfo(l10n.GetString("FilesExtractCompletedToast"), ToastKind.Success);
            await LoadPathAsync(_controller.CurrentPath, pushHistory: false);
        }
    }

    // ==================== 5. 属性、MD5 校验与 ACL/POSIX 权限编辑对话框 ====================

    private async Task ComputeAndShowMd5Async(FileItem item)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || item.IsDirectory)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        try
        {
            ShowToastInfo(l10n.GetString("FilesMd5ComputingToast"), ToastKind.Info);
            var md5 = await AppRuntimeServices.Current.FileRepository.ComputeFileMd5Async(
                _workspace.ActiveConnectionProfile,
                _workspace.Capabilities,
                _workspace.Session,
                item.Path);
            if (string.IsNullOrWhiteSpace(md5))
            {
                ShowToastInfo(l10n.GetString("ErrorInvalidResponse"), ToastKind.Error);
                return;
            }

            await DialogHelper.ShowInfoWithCopyAsync(
                owner,
                l10n.GetString("FilesMd5DialogTitle"),
                item.Name,
                md5,
                l10n.GetString("ActionCopy"));
        }
        catch (Exception ex)
        {
            ShowToastInfo(l10n.GetErrorMessage(ex), ToastKind.Error);
        }
    }

    private async void PropertiesSelectedButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || SelectedItems is not [var item])
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var tabs = new TabControl();

        // ---------- Tab 1：常规属性 + 目录大小统计 + MD5 校验 ----------
        var generalPanel = new StackPanel { Spacing = 10, Margin = new Thickness(0, 10, 0, 0) };
        var sizeValueText = new TextBlock
        {
            Text = item.IsDirectory ? l10n.GetString("FilesPropsClickToCompute") : DisplayFormatters.FormatBytes(item.Size),
            FontSize = 12.5,
        };

        var infoCard = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(12, 10) };
        var infoStack = new StackPanel { Spacing = 6 };
        infoStack.Children.Add(BuildInfoPair(l10n.GetString("FilesPropsNameLabel"), item.Name));
        infoStack.Children.Add(BuildInfoPair(l10n.GetString("FilesInspectorKindLabel"), FilePresentationItem.ResolveKindLabel(item)));
        infoStack.Children.Add(BuildInfoPair(l10n.GetString("FilesPropsPathLabel"), item.Path));
        if (!string.IsNullOrWhiteSpace(item.RealPath))
        {
            infoStack.Children.Add(BuildInfoPair(l10n.GetString("FilesPropsRealPathLabel"), item.RealPath));
        }

        infoStack.Children.Add(BuildInfoPair(l10n.GetString("FilesInspectorModifiedLabel"), DisplayFormatters.FormatUnixSeconds(item.Time?.ModifiedTime ?? 0)));
        infoStack.Children.Add(BuildInfoPair(l10n.GetString("FilesInspectorOwnerLabel"), string.IsNullOrWhiteSpace(item.Owner?.User) ? "—" : $"{item.Owner.User} ({item.Owner.Group})"));
        infoCard.Child = infoStack;
        generalPanel.Children.Add(infoCard);

        // 异步统计目录大小或 MD5 校验区域
        var toolCard = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(12, 10) };
        var toolStack = new StackPanel { Spacing = 8 };
        if (item.IsDirectory)
        {
            var computeSizeBtn = new Button { Classes = { "mac-secondary" }, Content = l10n.GetString("FilesPropsComputeDirSizeButton") };
            computeSizeBtn.Click += async (_, _) =>
            {
                computeSizeBtn.IsEnabled = false;
                sizeValueText.Text = l10n.GetString("FilesLoadingText");
                try
                {
                    var snap = await AppRuntimeServices.Current.FileRepository.ComputeDirectorySizeAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        [item.Path]);
                    sizeValueText.Text = l10n.Format(
                        "FilesPropsDirSizeSummary",
                        snap.DirectoryCount,
                        snap.FileCount,
                        DisplayFormatters.FormatBytes(snap.TotalSize));
                }
                catch (Exception ex)
                {
                    sizeValueText.Text = l10n.GetErrorMessage(ex);
                }
                finally
                {
                    computeSizeBtn.IsEnabled = true;
                }
            };
            toolStack.Children.Add(new TextBlock { Text = l10n.GetString("FilesInspectorSizeLabel"), FontWeight = FontWeight.SemiBold, FontSize = 12 });
            toolStack.Children.Add(sizeValueText);
            toolStack.Children.Add(computeSizeBtn);
        }
        else
        {
            var md5Box = new SelectableTextBlock
            {
                Text = l10n.GetString("FilesPropsClickToCompute"),
                FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            };
            var md5CopyBtn = new Button { Classes = { "mac-secondary" }, Content = l10n.GetString("ActionCopy"), IsEnabled = false };
            string? computedMd5 = null;
            md5CopyBtn.Click += async (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(computedMd5) && owner.Clipboard is { } cb)
                {
                    await cb.SetTextAsync(computedMd5);
                    md5CopyBtn.Content = l10n.GetString("ActionCopied");
                }
            };

            var md5Btn = new Button { Classes = { "mac-secondary" }, Content = l10n.GetString("FilesContextComputeMd5") };
            md5Btn.Click += async (_, _) =>
            {
                md5Btn.IsEnabled = false;
                md5Box.Text = l10n.GetString("FilesLoadingText");
                try
                {
                    computedMd5 = await AppRuntimeServices.Current.FileRepository.ComputeFileMd5Async(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        item.Path);
                    md5Box.Text = string.IsNullOrWhiteSpace(computedMd5) ? l10n.GetString("ErrorInvalidResponse") : computedMd5;
                    md5CopyBtn.IsEnabled = !string.IsNullOrWhiteSpace(computedMd5);
                }
                catch (Exception ex)
                {
                    md5Box.Text = l10n.GetErrorMessage(ex);
                }
                finally
                {
                    md5Btn.IsEnabled = true;
                }
            };

            toolStack.Children.Add(new TextBlock { Text = l10n.GetString("FilesMd5DialogTitle"), FontWeight = FontWeight.SemiBold, FontSize = 12 });
            toolStack.Children.Add(md5Box);
            toolStack.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { md5Btn, md5CopyBtn } });
        }

        toolCard.Child = toolStack;
        generalPanel.Children.Add(toolCard);

        tabs.Items.Add(new TabItem { Header = l10n.GetString("FilesPropsTabGeneral"), Content = generalPanel });

        // ---------- Tab 2：所有者与 ACL / POSIX 权限编辑 ----------
        var permPanel = new StackPanel { Spacing = 10, Margin = new Thickness(0, 10, 0, 0) };
        var permStatusText = new TextBlock { FontSize = 12, Foreground = FileThemeBrushHelper.Resolve("LanStashSecondaryTextBrush"), TextWrapping = TextWrapping.Wrap };
        var ownerInput = CreateInputBox(l10n.GetString("FilesPermOwnerPlaceholder"), item.Owner?.User ?? string.Empty);
        var groupInput = CreateInputBox(l10n.GetString("FilesPermGroupPlaceholder"), item.Owner?.Group ?? string.Empty);
        var posixInput = CreateInputBox(l10n.GetString("FilesPermPosixPlaceholder"), item.Permission is { PosixMode: > 0 } p ? p.PosixMode.ToString(CultureInfo.InvariantCulture) : "755");
        var recursivePermCheck = new CheckBox { Content = l10n.GetString("FilesPermRecursiveCheck"), IsVisible = item.IsDirectory };

        var aclRulesHost = new StackPanel { Spacing = 6 };
        var editableAclRows = new List<(TextBox PrincipalBox, ComboBox TypeCombo, ComboBox EffectCombo, CheckBox ReadBox, CheckBox WriteBox, CheckBox ExecBox, CheckBox DeleteBox)>();

        void AddAclRow(string principal = "", string ownerType = "user", string effect = "allow", bool r = true, bool w = false, bool x = true, bool d = false)
        {
            var rowBorder = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(8, 6) };
            var rowStack = new StackPanel { Spacing = 6 };

            var topGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 6 };
            var pBox = CreateInputBox(l10n.GetString("FilesPermPrincipalPlaceholder"), principal);
            pBox.MinHeight = 30;
            var tCombo = new ComboBox { Width = 86 };
            tCombo.Items.Add(new ComboBoxItem { Tag = "user", Content = l10n.GetString("FilesPermTypeUser") });
            tCombo.Items.Add(new ComboBoxItem { Tag = "group", Content = l10n.GetString("FilesPermTypeGroup") });
            tCombo.SelectedIndex = string.Equals(ownerType, "group", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

            var eCombo = new ComboBox { Width = 86 };
            eCombo.Items.Add(new ComboBoxItem { Tag = "allow", Content = l10n.GetString("FilesPermEffectAllow") });
            eCombo.Items.Add(new ComboBoxItem { Tag = "deny", Content = l10n.GetString("FilesPermEffectDeny") });
            eCombo.SelectedIndex = string.Equals(effect, "deny", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

            var removeBtn = new Button
            {
                Classes = { "mac-ghost" },
                Content = new PathIcon { Width = 11, Height = 11, Data = MacIcons.Parse(MacIcons.Close) },
                Width = 28,
                Height = 28,
                Padding = new Thickness(0),
            };
            ToolTip.SetTip(removeBtn, l10n.GetString("ActionDelete"));

            Grid.SetColumn(pBox, 0);
            Grid.SetColumn(tCombo, 1);
            Grid.SetColumn(eCombo, 2);
            Grid.SetColumn(removeBtn, 3);
            topGrid.Children.Add(pBox);
            topGrid.Children.Add(tCombo);
            topGrid.Children.Add(eCombo);
            topGrid.Children.Add(removeBtn);

            var rBox = new CheckBox { Content = l10n.GetString("FilesPermFlagRead"), IsChecked = r, FontSize = 12 };
            var wBox = new CheckBox { Content = l10n.GetString("FilesPermFlagWrite"), IsChecked = w, FontSize = 12 };
            var xBox = new CheckBox { Content = l10n.GetString("FilesPermFlagExecute"), IsChecked = x, FontSize = 12 };
            var dBox = new CheckBox { Content = l10n.GetString("FilesPermFlagDelete"), IsChecked = d, FontSize = 12 };

            var tuple = (pBox, tCombo, eCombo, rBox, wBox, xBox, dBox);
            editableAclRows.Add(tuple);
            removeBtn.Click += (_, _) =>
            {
                editableAclRows.Remove(tuple);
                aclRulesHost.Children.Remove(rowBorder);
            };

            rowStack.Children.Add(topGrid);
            rowStack.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { rBox, wBox, xBox, dBox } });
            rowBorder.Child = rowStack;
            aclRulesHost.Children.Add(rowBorder);
        }

        var addAclRuleBtn = new Button { Classes = { "mac-secondary" }, Content = l10n.GetString("FilesPermAddRuleButton") };
        addAclRuleBtn.Click += (_, _) => AddAclRow();

        var aclSection = new StackPanel { Spacing = 6, IsVisible = false };
        aclSection.Children.Add(new TextBlock { Text = l10n.GetString("FilesPermExplicitRulesHeader"), FontWeight = FontWeight.SemiBold, FontSize = 12 });
        aclSection.Children.Add(aclRulesHost);
        aclSection.Children.Add(addAclRuleBtn);

        var inheritedRulesText = new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Foreground = FileThemeBrushHelper.Resolve("LanStashMutedTextBrush") };
        var posixField = BuildLabeledField(l10n.GetString("FilesPermPosixLabel"), posixInput);
        posixField.IsVisible = false;

        var permErrorText = CreateDialogErrorText();
        FileAclSnapshot? loadedSnapshot = null;

        permPanel.Children.Add(permStatusText);
        permPanel.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesPermOwnerLabel"), ownerInput),
            BuildLabeledField(l10n.GetString("FilesPermGroupLabel"), groupInput)));
        permPanel.Children.Add(posixField);
        permPanel.Children.Add(aclSection);
        permPanel.Children.Add(inheritedRulesText);
        permPanel.Children.Add(recursivePermCheck);
        permPanel.Children.Add(permErrorText);

        var hasRealPath = !string.IsNullOrWhiteSpace(item.RealPath);
        if (!hasRealPath)
        {
            permStatusText.Text = l10n.GetString("FilesPermNoRealPathNotice");
        }
        else
        {
            permStatusText.Text = l10n.GetString("FilesLoadingText");
            _ = Task.Run(async () =>
            {
                try
                {
                    var snap = await AppRuntimeServices.Current.FileRepository.ReadPermissionsAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        item.RealPath!).ConfigureAwait(false);
                    Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                    {
                        loadedSnapshot = snap;
                        if (!string.IsNullOrWhiteSpace(snap.OwnerName))
                        {
                            ownerInput.Text = snap.OwnerName;
                        }

                        permStatusText.Text = l10n.GetString(snap.IsAcl ? "FilesPermModeAcl" : "FilesPermModePosix");
                        aclSection.IsVisible = snap.IsAcl;
                        posixField.IsVisible = !snap.IsAcl;

                        foreach (var entry in snap.Entries.Where(static e => !e.IsInherited))
                        {
                            AddAclRow(entry.OwnerName, entry.OwnerType, entry.PermissionType, entry.CanRead, entry.CanWrite, entry.CanExecute, entry.CanDelete);
                        }

                        var inheritedCount = snap.Entries.Count(static e => e.IsInherited);
                        inheritedRulesText.Text = inheritedCount > 0
                            ? l10n.Format("FilesPermInheritedCount", inheritedCount)
                            : string.Empty;
                    });
                }
                catch (Exception ex)
                {
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => permStatusText.Text = l10n.GetErrorMessage(ex));
                }
            });
        }

        tabs.Items.Add(new TabItem { Header = l10n.GetString("FilesPropsTabPermissions"), Content = permPanel });

        var saved = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("FilesPropertiesDialogTitle"),
            tabs,
            width: 580,
            height: 540,
            primaryLabel: hasRealPath ? l10n.GetString("FilesPermSaveButton") : null,
            onPrimary: hasRealPath
                ? async () =>
                {
                    permErrorText.IsVisible = false;
                    if (loadedSnapshot is null)
                    {
                        ShowDialogError(permErrorText, l10n.GetString("FilesPermWaitLoadNotice"));
                        return false;
                    }

                    var isAcl = loadedSnapshot.IsAcl;
                    var rules = isAcl
                        ? editableAclRows
                            .Where(static r => !string.IsNullOrWhiteSpace(r.PrincipalBox.Text))
                            .Select(static r => new FileAclRuleEdit(
                                OwnerName: r.PrincipalBox.Text!.Trim(),
                                OwnerType: (r.TypeCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "user",
                                PermissionType: (r.EffectCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "allow",
                                Rights: new FileAclRights(
                                    ReadData: r.ReadBox.IsChecked == true,
                                    ReadAttr: r.ReadBox.IsChecked == true,
                                    ReadExtAttr: r.ReadBox.IsChecked == true,
                                    ReadPerm: r.ReadBox.IsChecked == true,
                                    WriteData: r.WriteBox.IsChecked == true,
                                    AppendData: r.WriteBox.IsChecked == true,
                                    WriteAttr: r.WriteBox.IsChecked == true,
                                    WriteExtAttr: r.WriteBox.IsChecked == true,
                                    ExecuteFile: r.ExecBox.IsChecked == true,
                                    Delete: r.DeleteBox.IsChecked == true,
                                    DeleteSub: r.DeleteBox.IsChecked == true),
                                Inheritance: new FileAclInheritance()))
                            .ToArray()
                        : null;

                    var writeRequest = new FilePermissionWriteRequest(
                        RealPath: item.RealPath!,
                        VirtualPath: item.Path,
                        IsDirectory: item.IsDirectory,
                        IsAclMode: isAcl,
                        IsInherited: loadedSnapshot.IsInherited,
                        OwnerName: NormalizeOptionalText(ownerInput.Text),
                        OwnerType: "user",
                        GroupName: NormalizeOptionalText(groupInput.Text),
                        PosixMode: !isAcl ? NormalizeOptionalText(posixInput.Text) : null,
                        ExplicitRules: rules,
                        Recursive: item.IsDirectory && recursivePermCheck.IsChecked == true);

                    try
                    {
                        if (isAcl)
                        {
                            var selfCheck = await AppRuntimeServices.Current.FileRepository.CheckAclSelfDeniedAsync(
                                _workspace.ActiveConnectionProfile,
                                _workspace.Capabilities,
                                _workspace.Session,
                                writeRequest);
                            if (selfCheck.IsDenied)
                            {
                                // 与仓储硬拦截保持一致：禁止保存会阻断当前账号自身访问权限的 ACL 规则。
                                ShowDialogError(permErrorText, l10n.GetString("FilesPermSelfDeniedMessage"));
                                return false;
                            }
                        }

                        var confirmMsg = writeRequest.Recursive
                            ? l10n.Format("FilesPermSaveRecursiveConfirmMessage", item.Name)
                            : l10n.Format("FilesPermSaveConfirmMessage", item.Name);
                        var confirmed = await DialogHelper.ShowConfirmAsync(
                            owner,
                            l10n.GetString("FilesPermSaveConfirmTitle"),
                            confirmMsg,
                            l10n.GetString("FilesPermSaveButton"),
                            l10n.GetString("ActionCancel"),
                            isDestructive: writeRequest.Recursive);
                        if (!confirmed)
                        {
                            return false;
                        }

                        var permResult = await AppRuntimeServices.Current.FileRepository.SetFilePermissionsAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Capabilities,
                            _workspace.Session,
                            writeRequest);
                        if (permResult.Status != MutationResultStatus.ConfirmedSuccess)
                        {
                            ShowDialogError(permErrorText, FormatMutationFailure(permResult));
                            return false;
                        }

                        return true;
                    }
                    catch (Exception ex)
                    {
                        ShowDialogError(permErrorText, l10n.GetErrorMessage(ex));
                        return false;
                    }
                }
                : null,
            closeLabel: l10n.GetString("ActionClose"),
            isPrimaryDestructive: false);

        if (saved)
        {
            ShowToastInfo(l10n.GetString("FilesPermSavedToast"), ToastKind.Success);
            await LoadCurrentSectionAsync();
        }
    }

    // ==================== 6. 远程挂载 / ISO / VFS 创建对话框 ====================

    private async void MountRemoteDialogButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };

        var protocolCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        protocolCombo.Items.Add(new ComboBoxItem { Tag = "cifs", Content = "SMB / CIFS" });
        protocolCombo.Items.Add(new ComboBoxItem { Tag = "nfs", Content = "NFS" });
        protocolCombo.SelectedIndex = 0;

        var serverBox = CreateInputBox(l10n.GetString("FilesRemoteServerPlaceholder"));
        var remotePathBox = CreateInputBox(l10n.GetString("FilesRemotePathPlaceholder"));
        var mountPointBox = CreateInputBox(l10n.GetString("FilesRemoteMountPointPlaceholder"));
        var accountBox = CreateInputBox(l10n.GetString("FilesRemoteAccountPlaceholder"));
        var passwordBox = CreateInputBox(l10n.GetString("FilesRemotePasswordPlaceholder"), isPassword: true);
        var (mountOptsCard, mountOptsHost) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("FilesRemoteOptionsSectionTitle"));
        var autoMountToggle = SettingsFormBuilder.AddToggleRow(mountOptsHost, l10n.GetString("FilesRemoteAutoMountCheck"), isChecked: true);
        SettingsFormBuilder.FinalizeRows(mountOptsHost);
        var errorText = CreateDialogErrorText();

        root.Children.Add(BuildLabeledField(l10n.GetString("FilesRemoteProtocolLabel"), protocolCombo));
        root.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesRemoteServerLabel"), serverBox),
            BuildLabeledField(l10n.GetString("FilesRemotePathLabel"), remotePathBox)));
        root.Children.Add(BuildLabeledField(l10n.GetString("FilesRemoteMountPointLabel"), mountPointBox));
        root.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesRemoteAccountLabel"), accountBox),
            BuildLabeledField(l10n.GetString("FilesRemotePasswordLabel"), passwordBox)));
        root.Children.Add(mountOptsCard);
        root.Children.Add(errorText);

        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("FilesRemoteMountSmbNfsButton"),
            root,
            width: 520,
            height: 460,
            primaryLabel: l10n.GetString("FilesRemoteMountAction"),
            onPrimary: async () =>
            {
                errorText.IsVisible = false;
                var server = (serverBox.Text ?? string.Empty).Trim();
                var remotePath = (remotePathBox.Text ?? string.Empty).Trim();
                var mountPoint = FileBrowserController.NormalizePath(mountPointBox.Text ?? string.Empty);
                if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(remotePath) || mountPoint == "/")
                {
                    ShowDialogError(errorText, l10n.GetString("FilesRemoteRequiredFieldsError"));
                    return false;
                }

                var req = new RemoteMountRequest(
                    Protocol: (protocolCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "cifs",
                    Server: server,
                    RemotePath: remotePath,
                    MountPoint: mountPoint,
                    Account: NormalizeOptionalText(accountBox.Text),
                    Password: NormalizeOptionalText(passwordBox.Text),
                    AutoMount: autoMountToggle.IsChecked == true);

                try
                {
                    await AppRuntimeServices.Current.FileRepository.MountRemoteFolderAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        req);
                    return true;
                }
                catch (Exception ex)
                {
                    ShowDialogError(errorText, l10n.GetErrorMessage(ex));
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (ok)
        {
            ShowToastInfo(l10n.GetString("FilesRemoteMountedToast"), ToastKind.Success);
            await LoadRemoteLocationsSectionAsync();
        }
    }

    private async void MountIsoDialogButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };
        var isoPathBox = CreateInputBox(l10n.GetString("FilesRemoteIsoPathPlaceholder"));
        var mountPointBox = CreateInputBox(l10n.GetString("FilesRemoteMountPointPlaceholder"));
        var (isoOptsCard, isoOptsHost) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("FilesRemoteOptionsSectionTitle"));
        var autoMountToggle = SettingsFormBuilder.AddToggleRow(isoOptsHost, l10n.GetString("FilesRemoteAutoMountCheck"), isChecked: false);
        SettingsFormBuilder.FinalizeRows(isoOptsHost);
        var errorText = CreateDialogErrorText();

        root.Children.Add(BuildLabeledField(l10n.GetString("FilesRemoteIsoPathLabel"), isoPathBox));
        root.Children.Add(BuildLabeledField(l10n.GetString("FilesRemoteMountPointLabel"), mountPointBox));
        root.Children.Add(isoOptsCard);
        root.Children.Add(errorText);

        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("FilesRemoteMountIsoButton"),
            root,
            width: 500,
            height: 340,
            primaryLabel: l10n.GetString("FilesRemoteMountAction"),
            onPrimary: async () =>
            {
                errorText.IsVisible = false;
                var isoPath = FileBrowserController.NormalizePath(isoPathBox.Text ?? string.Empty);
                var mountPoint = FileBrowserController.NormalizePath(mountPointBox.Text ?? string.Empty);
                if (isoPath == "/" || mountPoint == "/")
                {
                    ShowDialogError(errorText, l10n.GetString("FilesRemoteRequiredFieldsError"));
                    return false;
                }

                try
                {
                    await AppRuntimeServices.Current.FileRepository.MountIsoAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        isoPath,
                        mountPoint,
                        autoMountToggle.IsChecked == true);
                    return true;
                }
                catch (Exception ex)
                {
                    ShowDialogError(errorText, l10n.GetErrorMessage(ex));
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (ok)
        {
            ShowToastInfo(l10n.GetString("FilesRemoteMountedToast"), ToastKind.Success);
            await LoadRemoteLocationsSectionAsync();
        }
    }

    private async void CreateVfsDialogButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var root = new StackPanel { Spacing = 10 };

        var protocolCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        protocolCombo.Items.Add(new ComboBoxItem { Tag = "sftp", Content = "SFTP" });
        protocolCombo.Items.Add(new ComboBoxItem { Tag = "ftp", Content = "FTP" });
        protocolCombo.Items.Add(new ComboBoxItem { Tag = "webdav", Content = "WebDAV" });
        protocolCombo.SelectedIndex = 0;

        var aliasBox = CreateInputBox(l10n.GetString("FilesRemoteVfsAliasPlaceholder"));
        var hostBox = CreateInputBox(l10n.GetString("FilesRemoteServerPlaceholder"));
        var portBox = CreateInputBox("22", "22");
        var accountBox = CreateInputBox(l10n.GetString("FilesRemoteAccountPlaceholder"));
        var passwordBox = CreateInputBox(l10n.GetString("FilesRemotePasswordPlaceholder"), isPassword: true);
        var errorText = CreateDialogErrorText();

        protocolCombo.SelectionChanged += (_, _) =>
        {
            portBox.Text = ((protocolCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString()) switch
            {
                "ftp" => "21",
                "webdav" => "443",
                _ => "22",
            };
        };

        root.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesRemoteProtocolLabel"), protocolCombo),
            BuildLabeledField(l10n.GetString("FilesRemoteVfsAliasLabel"), aliasBox)));
        root.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesRemoteServerLabel"), hostBox),
            BuildLabeledField(l10n.GetString("FilesRemotePortLabel"), portBox)));
        root.Children.Add(BuildTwoColRow(
            BuildLabeledField(l10n.GetString("FilesRemoteAccountLabel"), accountBox),
            BuildLabeledField(l10n.GetString("FilesRemotePasswordLabel"), passwordBox)));
        root.Children.Add(errorText);

        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("FilesRemoteAddVfsButton"),
            root,
            width: 520,
            height: 410,
            primaryLabel: l10n.GetString("ActionConfirm"),
            onPrimary: async () =>
            {
                errorText.IsVisible = false;
                var host = (hostBox.Text ?? string.Empty).Trim();
                var alias = (aliasBox.Text ?? string.Empty).Trim();
                var account = (accountBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(alias) || !int.TryParse(portBox.Text?.Trim(), out var port) || port is < 1 or > 65535)
                {
                    ShowDialogError(errorText, l10n.GetString("FilesRemoteRequiredFieldsError"));
                    return false;
                }

                var req = new VfsProfileCreateRequest(
                    Protocol: (protocolCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "sftp",
                    Hostname: host,
                    Port: port,
                    Alias: alias,
                    Account: account,
                    Password: NormalizeOptionalText(passwordBox.Text));

                try
                {
                    await AppRuntimeServices.Current.FileRepository.CreateVfsProfileAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        req);
                    return true;
                }
                catch (Exception ex)
                {
                    ShowDialogError(errorText, l10n.GetErrorMessage(ex));
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (ok)
        {
            ShowToastInfo(l10n.GetString("FilesRemoteVfsCreatedToast"), ToastKind.Success);
            await LoadRemoteLocationsSectionAsync();
        }
    }

    // ==================== 7. File Station 设置与传输限速规则对话框 ====================

    private async void FileSettingsButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner)
        {
            return;
        }

        var l10n = LocalizationService.Current;
        var tabs = new TabControl();

        // Tab 1: 常规设置（使用 SettingsFormBuilder 分组卡片 + ToggleSwitch.mac-toggle）
        var generalPanel = new StackPanel { Spacing = 10, Margin = new Thickness(0, 10, 0, 0) };
        var statusText = new TextBlock { Text = l10n.GetString("FilesLoadingText"), FontSize = 12, Foreground = FileThemeBrushHelper.Resolve("LanStashSecondaryTextBrush") };
        var (generalCard, generalHost) = SettingsFormBuilder.CreateSectionCard(
            l10n.GetString("FilesSettingsGeneralSectionTitle"),
            l10n.GetString("FilesSettingsLoadedHint"));
        var transferLogToggle = SettingsFormBuilder.AddToggleRow(generalHost, l10n.GetString("FilesSettingsTransferLogCheck"), isChecked: false);
        var unixPermToggle = SettingsFormBuilder.AddToggleRow(generalHost, l10n.GetString("FilesSettingsUnixPermCheck"), isChecked: false);
        var listUserGroupToggle = SettingsFormBuilder.AddToggleRow(generalHost, l10n.GetString("FilesSettingsShowUserGroupCheck"), isChecked: false);
        var customSharePageToggle = SettingsFormBuilder.AddToggleRow(generalHost, l10n.GetString("FilesSettingsCustomShareCheck"), isChecked: false);
        SettingsFormBuilder.FinalizeRows(generalHost);
        var settingsErrorText = CreateDialogErrorText();

        generalPanel.Children.Add(statusText);
        generalPanel.Children.Add(generalCard);
        generalPanel.Children.Add(settingsErrorText);

        tabs.Items.Add(new TabItem { Header = l10n.GetString("FilesSettingsTabGeneral"), Content = generalPanel });

        // Tab 2: 限速规则（严格区分 NotExist [继承] 与 Disabled [不限速]，绝不回写 NotExist）
        var bwPanel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 10, 0, 0) };
        var bwListHost = new StackPanel { Spacing = 6 };
        var bwStatusText = new TextBlock { Text = l10n.GetString("FilesLoadingText"), FontSize = 12, Foreground = FileThemeBrushHelper.Resolve("LanStashSecondaryTextBrush") };
        bwPanel.Children.Add(bwStatusText);
        bwPanel.Children.Add(bwListHost);

        tabs.Items.Add(new TabItem { Header = l10n.GetString("FilesSettingsTabBandwidth"), Content = bwPanel });

        FileStationSettingsSnapshot? initialSettings = null;
        _ = Task.Run(async () =>
        {
            var repo = AppRuntimeServices.Current.FileRepository;
            try
            {
                var snap = await repo.ReadSettingsAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session).ConfigureAwait(false);
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    initialSettings = snap;
                    transferLogToggle.IsChecked = snap.TransferLogEnable;
                    unixPermToggle.IsChecked = snap.UseUnixDefaultPerm;
                    listUserGroupToggle.IsChecked = snap.EnableListUserGroup;
                    customSharePageToggle.IsChecked = snap.EnableSharingCustomSetting;
                    statusText.IsVisible = false;
                });
            }
            catch (Exception ex)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => statusText.Text = l10n.GetErrorMessage(ex));
            }

            try
            {
                var rules = await repo.ListBandwidthRulesAsync(
                    _workspace.ActiveConnectionProfile,
                    _workspace.Capabilities,
                    _workspace.Session).ConfigureAwait(false);
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    bwListHost.Children.Clear();
                    bwStatusText.Text = rules.Count == 0
                        ? l10n.GetString("FilesSettingsNoBandwidthRules")
                        : l10n.Format("FilesSettingsBandwidthCount", rules.Count);

                    foreach (var rule in rules)
                    {
                        bwListHost.Children.Add(BuildBandwidthRuleCard(owner, rule, () =>
                            ShowToastInfo(l10n.GetString("FilesSettingsBandwidthSavedToast"), ToastKind.Success)));
                    }
                });
            }
            catch (Exception ex)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => bwStatusText.Text = l10n.GetErrorMessage(ex));
            }
        });

        var saved = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("FilesSettingsTitle"),
            tabs,
            width: 560,
            height: 490,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                settingsErrorText.IsVisible = false;
                if (initialSettings is null)
                {
                    return true;
                }

                var update = new FileStationSettingsUpdate(
                    TransferLogEnable: transferLogToggle.IsChecked != initialSettings.TransferLogEnable ? transferLogToggle.IsChecked == true : null,
                    UseUnixDefaultPerm: unixPermToggle.IsChecked != initialSettings.UseUnixDefaultPerm ? unixPermToggle.IsChecked == true : null,
                    EnableListUserGroup: listUserGroupToggle.IsChecked != initialSettings.EnableListUserGroup ? listUserGroupToggle.IsChecked == true : null,
                    EnableSharingCustomSetting: customSharePageToggle.IsChecked != initialSettings.EnableSharingCustomSetting ? customSharePageToggle.IsChecked == true : null);

                try
                {
                    await AppRuntimeServices.Current.FileRepository.UpdateFileStationSettingsAsync(
                        _workspace.ActiveConnectionProfile,
                        _workspace.Capabilities,
                        _workspace.Session,
                        update);
                    return true;
                }
                catch (Exception ex)
                {
                    ShowDialogError(settingsErrorText, l10n.GetErrorMessage(ex));
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionClose"));

        if (saved && initialSettings is not null)
        {
            ShowToastInfo(l10n.GetString("FilesSettingsSavedToast"), ToastKind.Success);
        }
    }

    private Border BuildBandwidthRuleCard(Window owner, BandwidthRuleItem rule, Action onSaved)
    {
        var l10n = LocalizationService.Current;
        var card = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(10, 8) };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };

        var policyLabel = rule.Policy switch
        {
            BandwidthPolicyKind.NotExist => l10n.GetString("FilesBandwidthPolicyInherited"),
            BandwidthPolicyKind.Disabled => l10n.GetString("FilesBandwidthPolicyUnlimited"),
            BandwidthPolicyKind.Enabled => l10n.GetString("FilesBandwidthPolicyEnabled"),
            BandwidthPolicyKind.Scheduled => l10n.GetString("FilesBandwidthPolicyScheduled"),
            _ => l10n.GetString("FilesBandwidthPolicyUnlimited"),
        };

        var info = new StackPanel { Spacing = 2 };
        info.Children.Add(new TextBlock { Text = $"{rule.Name} · {policyLabel}", FontSize = 12.5, FontWeight = FontWeight.SemiBold });
        info.Children.Add(new TextBlock
        {
            Text = l10n.Format("FilesBandwidthLimitSummary", rule.UploadLimit1, rule.DownloadLimit1),
            FontSize = 11.5,
            Foreground = FileThemeBrushHelper.Resolve("LanStashSecondaryTextBrush"),
        });

        var editBtn = new Button { Classes = { "mac-secondary" }, Content = l10n.GetString("FilesShareEditButton"), VerticalAlignment = VerticalAlignment.Center };
        editBtn.Click += async (_, _) =>
        {
            if (_workspace is null)
            {
                return;
            }

            var editRoot = new StackPanel { Spacing = 10 };
            var policyCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            policyCombo.Items.Add(new ComboBoxItem { Tag = "Disabled", Content = l10n.GetString("FilesBandwidthPolicyUnlimited") });
            policyCombo.Items.Add(new ComboBoxItem { Tag = "Enabled", Content = l10n.GetString("FilesBandwidthPolicyEnabled") });
            policyCombo.SelectedIndex = rule.Policy == BandwidthPolicyKind.Enabled ? 1 : 0;

            var ulBox = CreateInputBox("KB/s", rule.UploadLimit1.ToString(CultureInfo.InvariantCulture));
            var dlBox = CreateInputBox("KB/s", rule.DownloadLimit1.ToString(CultureInfo.InvariantCulture));
            var errText = CreateDialogErrorText();

            editRoot.Children.Add(BuildLabeledField(l10n.GetString("FilesBandwidthPolicyLabel"), policyCombo));
            editRoot.Children.Add(BuildTwoColRow(
                BuildLabeledField(l10n.GetString("FilesBandwidthUploadLabel"), ulBox),
                BuildLabeledField(l10n.GetString("FilesBandwidthDownloadLabel"), dlBox)));
            editRoot.Children.Add(errText);

            var ok = await DialogHelper.ShowCustomContentAsync(
                owner,
                l10n.Format("FilesBandwidthEditTitle", rule.Name),
                editRoot,
                width: 440,
                height: 320,
                primaryLabel: l10n.GetString("ActionSave"),
                onPrimary: async () =>
                {
                    errText.IsVisible = false;
                    if (!long.TryParse(ulBox.Text?.Trim(), out var ul) || ul < 0 ||
                        !long.TryParse(dlBox.Text?.Trim(), out var dl) || dl < 0)
                    {
                        ShowDialogError(errText, l10n.GetString("FilesBandwidthInvalidNumber"));
                        return false;
                    }

                    var targetPolicy = (policyCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "Enabled"
                        ? BandwidthPolicyKind.Enabled
                        : BandwidthPolicyKind.Disabled;

                    try
                    {
                        await AppRuntimeServices.Current.FileRepository.UpdateBandwidthRuleAsync(
                            _workspace.ActiveConnectionProfile,
                            _workspace.Capabilities,
                            _workspace.Session,
                            new BandwidthRuleUpdate(rule.Name, rule.OwnerType, targetPolicy, rule.SchedulePlan, ul, dl));
                        return true;
                    }
                    catch (Exception ex)
                    {
                        ShowDialogError(errText, l10n.GetErrorMessage(ex));
                        return false;
                    }
                },
                closeLabel: l10n.GetString("ActionCancel"));

            if (ok)
            {
                onSaved();
            }
        };

        Grid.SetColumn(info, 0);
        Grid.SetColumn(editBtn, 1);
        grid.Children.Add(info);
        grid.Children.Add(editBtn);
        card.Child = grid;
        return card;
    }

    // ==================== 弹窗表单排版辅助函数 ====================

    private static TextBox CreateInputBox(string placeholder, string initialValue = "", bool isPassword = false)
    {
        var box = new TextBox
        {
            Text = initialValue,
            PlaceholderText = placeholder,
        };
        box.Classes.Add("mac-input");
        if (isPassword)
        {
            box.PasswordChar = '●';
            box.Classes.Add("revealPasswordButton");
        }

        return box;
    }

    private static StackPanel BuildLabeledField(string label, Control field) =>
        new()
        {
            Spacing = 4,
            Children =
            {
                new TextBlock
                {
                    Text = label,
                    FontSize = 12,
                    FontWeight = FontWeight.Medium,
                    Foreground = FileThemeBrushHelper.Resolve("LanStashSecondaryTextBrush"),
                },
                field,
            },
        };

    private static Grid BuildTwoColRow(Control left, Control right)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 10 };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private static Grid BuildInfoPair(string label, string value)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*"), ColumnSpacing = 8 };
        var k = new TextBlock { Text = label, FontSize = 12, Foreground = FileThemeBrushHelper.Resolve("LanStashMutedTextBrush") };
        var v = new SelectableTextBlock { Text = value, FontSize = 12, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(k, 0);
        Grid.SetColumn(v, 1);
        grid.Children.Add(k);
        grid.Children.Add(v);
        return grid;
    }

    private static TextBlock CreateDialogErrorText() =>
        new()
        {
            IsVisible = false,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Foreground = FileThemeBrushHelper.Resolve("LanStashDangerBrush"),
        };

    private static void ShowDialogError(TextBlock target, string message)
    {
        target.Text = message;
        target.IsVisible = true;
    }

    private static string? NormalizeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static long? ParseOptionalSize(string? text, long multiplier)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var num) && num >= 0)
        {
            return (long)Math.Round(num * multiplier);
        }

        return null;
    }
}
