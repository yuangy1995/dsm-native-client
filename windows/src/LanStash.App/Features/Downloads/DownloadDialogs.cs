using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Downloads;

namespace LanStash.App.Features.Downloads;

/// <summary>
/// Download Station 模态弹窗集合：
/// - 新建下载任务（URL/磁力多行链接 或 .torrent/.nzb 文件上传 + 可视化 NAS 目录选择 + 内存级认证/解压密码）；
/// - BT 搜索（引擎模块、关键词、排序与一键创建下载）；
/// - RSS 订阅管理（站点列表、手动刷新、源条目浏览与一键创建下载）；
/// - Download Station 全局与计划设置（多协议限速、eMule/自动解压/计划开关、可视化默认目录）。
/// </summary>
internal static class DownloadDialogs
{
    /// <summary>升级版新建下载任务弹窗。</summary>
    public static async Task<bool> ShowCreateDownloadDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        string? prefilledUri = null,
        string? defaultDestination = null)
    {
        var l10n = LocalizationService.Current;
        var isFileMode = false;
        string? selectedLocalFilePath = null;
        string? selectedFileName = null;
        byte[]? selectedFileBytes = null;

        var root = new StackPanel { Spacing = 12 };

        // 模式切换胶囊：链接/磁力 vs 种子/NZB 文件
        var tabRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        var uriTabBtn = new Button
        {
            Classes = { "mac-pill-tab", "active" },
            Content = l10n.GetString("DownloadCreateTabUri"),
        };
        AutomationProperties.SetAutomationId(uriTabBtn, "DownloadCreateTabUri");

        var fileTabBtn = new Button
        {
            Classes = { "mac-pill-tab" },
            Content = l10n.GetString("DownloadCreateTabFile"),
        };
        AutomationProperties.SetAutomationId(fileTabBtn, "DownloadCreateTabFile");

        tabRow.Children.Add(uriTabBtn);
        tabRow.Children.Add(fileTabBtn);
        root.Children.Add(tabRow);

        // 选项卡 1：多行 URL / Magnet 输入
        var uriPanel = new StackPanel { Spacing = 6 };
        uriPanel.Children.Add(new TextBlock
        {
            Text = l10n.GetString("DownloadCreateUriLabel"),
            Classes = { "mac-section-header" },
        });
        var uriBox = new TextBox
        {
            Classes = { "mac-input" },
            Text = prefilledUri ?? string.Empty,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 104,
            PlaceholderText = l10n.GetString("DownloadCreateUriMultilinePlaceholder"),
        };
        AutomationProperties.SetAutomationId(uriBox, "DownloadCreateUriInput");
        uriPanel.Children.Add(uriBox);
        root.Children.Add(uriPanel);

        // 选项卡 2：.torrent / .nzb 文件选择
        var filePanel = new StackPanel { Spacing = 8, IsVisible = false };
        filePanel.Children.Add(new TextBlock
        {
            Text = l10n.GetString("DownloadCreateFileLabel"),
            Classes = { "mac-section-header" },
        });
        var fileRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var selectedFileText = new TextBox
        {
            Classes = { "mac-input" },
            IsReadOnly = true,
            PlaceholderText = l10n.GetString("DownloadCreateFilePlaceholder"),
        };
        var browseFileBtn = new Button
        {
            Classes = { "mac-secondary" },
            Content = l10n.GetString("DownloadCreateBrowseFileButton"),
        };
        AutomationProperties.SetAutomationId(browseFileBtn, "DownloadCreateBrowseFileButton");
        Grid.SetColumn(selectedFileText, 0);
        Grid.SetColumn(browseFileBtn, 1);
        fileRow.Children.Add(selectedFileText);
        fileRow.Children.Add(browseFileBtn);
        filePanel.Children.Add(fileRow);
        root.Children.Add(filePanel);

        // 保存目录 + 可视化 NAS 文件夹选择器
        var destSection = new StackPanel { Spacing = 6 };
        destSection.Children.Add(new TextBlock
        {
            Text = l10n.GetString("DownloadDestinationLabel"),
            Classes = { "mac-section-header" },
        });
        var destRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var destBox = new TextBox
        {
            Classes = { "mac-input" },
            Text = defaultDestination ?? string.Empty,
            PlaceholderText = l10n.GetString("DownloadsDestPlaceholder"),
        };
        AutomationProperties.SetAutomationId(destBox, "DownloadCreateDestInput");
        var browseDestBtn = new Button
        {
            Classes = { "mac-secondary" },
            Content = l10n.GetString("DownloadBrowseNasFolderButton"),
        };
        AutomationProperties.SetAutomationId(browseDestBtn, "DownloadCreateBrowseDestButton");
        Grid.SetColumn(destBox, 0);
        Grid.SetColumn(browseDestBtn, 1);
        destRow.Children.Add(destBox);
        destRow.Children.Add(browseDestBtn);
        destSection.Children.Add(destRow);
        root.Children.Add(destSection);

        // 可展开的高级认证 / 解压密码（仅内存提交）
        var authExpander = new Expander
        {
            Header = l10n.GetString("DownloadCreateAdvancedHeader"),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsExpanded = false,
        };
        var authPanel = new StackPanel { Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        var userBox = new TextBox
        {
            Classes = { "mac-input" },
            PlaceholderText = l10n.GetString("DownloadAuthUsernamePlaceholder"),
        };
        var passBox = new TextBox
        {
            Classes = { "mac-input", "revealPasswordButton" },
            PasswordChar = '●',
            PlaceholderText = l10n.GetString("DownloadAuthPasswordPlaceholder"),
        };
        var unzipPassBox = new TextBox
        {
            Classes = { "mac-input", "revealPasswordButton" },
            PasswordChar = '●',
            PlaceholderText = l10n.GetString("DownloadUnzipPasswordPlaceholder"),
        };
        authPanel.Children.Add(userBox);
        authPanel.Children.Add(passBox);
        authPanel.Children.Add(unzipPassBox);
        authPanel.Children.Add(new TextBlock
        {
            Text = l10n.GetString("DownloadPasswordMemoryOnlyHint"),
            Classes = { "mac-muted" },
            TextWrapping = TextWrapping.Wrap,
        });
        authExpander.Content = authPanel;
        root.Children.Add(authExpander);

        var errorBanner = new Border { Classes = { "mac-banner-danger" }, IsVisible = false };
        var errorText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        errorBanner.Child = errorText;
        root.Children.Add(errorBanner);

        uriTabBtn.Click += (_, _) =>
        {
            isFileMode = false;
            uriTabBtn.Classes.Set("active", true);
            fileTabBtn.Classes.Set("active", false);
            uriPanel.IsVisible = true;
            filePanel.IsVisible = false;
            errorBanner.IsVisible = false;
        };

        fileTabBtn.Click += (_, _) =>
        {
            isFileMode = true;
            uriTabBtn.Classes.Set("active", false);
            fileTabBtn.Classes.Set("active", true);
            uriPanel.IsVisible = false;
            filePanel.IsVisible = true;
            errorBanner.IsVisible = false;
        };

        browseFileBtn.Click += async (_, _) =>
        {
            var picked = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                AllowMultiple = false,
                Title = l10n.GetString("DownloadCreateFilePickerTitle"),
                FileTypeFilter =
                [
                    new FilePickerFileType(l10n.GetString("DownloadCreateFileTypeLabel"))
                    {
                        Patterns = ["*.torrent", "*.nzb", "*.txt"],
                    },
                    FilePickerFileTypes.All,
                ],
            });

            var file = picked.FirstOrDefault();
            var localPath = file?.TryGetLocalPath();
            if (file is null || string.IsNullOrWhiteSpace(localPath) || !File.Exists(localPath))
            {
                return;
            }

            try
            {
                selectedLocalFilePath = localPath;
                selectedFileName = file.Name;
                selectedFileBytes = await File.ReadAllBytesAsync(localPath);
                selectedFileText.Text = $"{selectedFileName} ({DisplayFormatters.FormatBytes(selectedFileBytes.Length)})";
                errorBanner.IsVisible = false;
            }
            catch (Exception ex)
            {
                errorText.Text = l10n.GetErrorMessage(ex);
                errorBanner.IsVisible = true;
            }
        };

        browseDestBtn.Click += async (_, _) =>
        {
            var picked = await NasFolderPickerDialog.PickFolderAsync(owner, workspace, destBox.Text);
            if (!string.IsNullOrWhiteSpace(picked))
            {
                destBox.Text = picked;
            }
        };

        return await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("DownloadsCreateDialogTitle"),
            root,
            width: 560,
            height: 520,
            primaryLabel: l10n.GetString("DownloadCreateSubmitButton"),
            onPrimary: async () =>
            {
                errorBanner.IsVisible = false;
                var destination = string.IsNullOrWhiteSpace(destBox.Text) ? null : destBox.Text.Trim();
                var repo = AppRuntimeServices.Current.DownloadRepository;

                try
                {
                    if (!isFileMode)
                    {
                        var uris = (uriBox.Text ?? string.Empty)
                            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                            .Where(static s => s.Length > 0)
                            .ToArray();

                        if (uris.Length == 0)
                        {
                            errorText.Text = l10n.GetString("DownloadCreateUriRequired");
                            errorBanner.IsVisible = true;
                            return false;
                        }

                        foreach (var uri in uris)
                        {
                            await repo.CreateTaskByUriAsync(
                                workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                                uri, destination);
                        }

                        AppRuntimeServices.Current.ShowToast(
                            l10n.Format("DownloadToastCreatedCount", uris.Length),
                            ToastKind.Success);
                        return true;
                    }
                    else
                    {
                        if (string.IsNullOrEmpty(selectedLocalFilePath) ||
                            string.IsNullOrEmpty(selectedFileName) ||
                            selectedFileBytes is null ||
                            selectedFileBytes.Length == 0)
                        {
                            errorText.Text = l10n.GetString("DownloadCreateFileRequired");
                            errorBanner.IsVisible = true;
                            return false;
                        }

                        var username = string.IsNullOrEmpty(userBox.Text) ? null : userBox.Text;
                        var password = string.IsNullOrEmpty(passBox.Text) ? null : passBox.Text;
                        var unzipPassword = string.IsNullOrEmpty(unzipPassBox.Text) ? null : unzipPassBox.Text;

                        var result = await repo.CreateTaskFromFileAsync(
                            workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                            selectedFileName, selectedFileBytes, destination,
                            username, password, unzipPassword);

                        if (result.Status == MutationResultStatus.ConfirmedFailure)
                        {
                            errorText.Text = l10n.GetString("ErrorInvalidRequest");
                            errorBanner.IsVisible = true;
                            return false;
                        }

                        AppRuntimeServices.Current.ShowToast(
                            l10n.Format("DownloadToastCreatedFromFile", selectedFileName),
                            ToastKind.Success);
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    errorText.Text = l10n.GetErrorMessage(ex);
                    errorBanner.IsVisible = true;
                    return false;
                }
            });
    }

    /// <summary>BT 搜索弹窗（选择搜索模块、排序并一键创建下载任务）。</summary>
    public static async Task<bool> ShowBtSearchDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        string? defaultDestination)
    {
        var l10n = LocalizationService.Current;
        var createdAny = false;

        var root = new StackPanel { Spacing = 12 };

        // 搜索栏
        var queryRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 8,
        };
        var keywordBox = new TextBox
        {
            Classes = { "mac-search" },
            PlaceholderText = l10n.GetString("DownloadBtSearchKeywordPlaceholder"),
        };
        AutomationProperties.SetAutomationId(keywordBox, "DownloadBtSearchKeywordInput");
        var searchBtn = new Button
        {
            Classes = { "mac-primary" },
            Content = l10n.GetString("DownloadBtSearchAction"),
        };
        AutomationProperties.SetAutomationId(searchBtn, "DownloadBtSearchExecuteButton");
        Grid.SetColumn(keywordBox, 0);
        Grid.SetColumn(searchBtn, 1);
        queryRow.Children.Add(keywordBox);
        queryRow.Children.Add(searchBtn);
        root.Children.Add(queryRow);

        // 模块与排序筛选行
        var filterRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,160"),
            ColumnSpacing = 8,
        };
        var moduleLabel = new TextBlock
        {
            Text = l10n.GetString("DownloadBtSearchModuleLabel"),
            Classes = { "mac-muted" },
            VerticalAlignment = VerticalAlignment.Center,
        };
        var moduleCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var moduleIds = new List<string> { "enabled" };
        moduleCombo.Items.Add(l10n.GetString("DownloadBtSearchAllEnabledModules"));
        moduleCombo.SelectedIndex = 0;

        var sortLabel = new TextBlock
        {
            Text = l10n.GetString("DownloadBtSearchSortLabel"),
            Classes = { "mac-muted" },
            VerticalAlignment = VerticalAlignment.Center,
        };
        var sortCombo = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        string[] sortValues = ["seeds", "leechs", "size", "title"];
        sortCombo.Items.Add(l10n.GetString("DownloadBtSortSeeds"));
        sortCombo.Items.Add(l10n.GetString("DownloadBtSortPeers"));
        sortCombo.Items.Add(l10n.GetString("DownloadColSize"));
        sortCombo.Items.Add(l10n.GetString("DownloadColName"));
        sortCombo.SelectedIndex = 0;

        Grid.SetColumn(moduleLabel, 0);
        Grid.SetColumn(moduleCombo, 1);
        Grid.SetColumn(sortLabel, 2);
        Grid.SetColumn(sortCombo, 3);
        filterRow.Children.Add(moduleLabel);
        filterRow.Children.Add(moduleCombo);
        filterRow.Children.Add(sortLabel);
        filterRow.Children.Add(sortCombo);
        root.Children.Add(filterRow);

        var loadingBar = new ProgressBar { IsIndeterminate = true, Height = 4, IsVisible = false };
        root.Children.Add(loadingBar);

        var statusText = new TextBlock
        {
            Text = l10n.GetString("DownloadBtSearchIdleHint"),
            Classes = { "mac-muted" },
            TextWrapping = TextWrapping.Wrap,
        };
        root.Children.Add(statusText);

        var resultsPanel = new StackPanel { Spacing = 6 };
        root.Children.Add(resultsPanel);

        // 异步拉取可用搜索插件模块
        _ = LoadModulesAsync();

        async Task LoadModulesAsync()
        {
            try
            {
                var modules = await AppRuntimeServices.Current.DownloadRepository.ListBtSearchModulesAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session);
                foreach (var mod in modules.Where(static m => m.Enabled))
                {
                    moduleIds.Add(mod.Id);
                    moduleCombo.Items.Add(mod.Title);
                }
            }
            catch
            {
                // 模块列表不可用时保持默认 "enabled" 全部已启用引擎。
            }
        }

        async Task RunSearchAsync()
        {
            var kw = (keywordBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(kw))
            {
                statusText.Text = l10n.GetString("DownloadBtSearchIdleHint");
                statusText.IsVisible = true;
                return;
            }

            loadingBar.IsVisible = true;
            searchBtn.IsEnabled = false;
            statusText.IsVisible = false;
            resultsPanel.Children.Clear();

            var moduleId = moduleCombo.SelectedIndex >= 0 && moduleCombo.SelectedIndex < moduleIds.Count
                ? moduleIds[moduleCombo.SelectedIndex]
                : "enabled";
            var sortBy = sortCombo.SelectedIndex >= 0 && sortCombo.SelectedIndex < sortValues.Length
                ? sortValues[sortCombo.SelectedIndex]
                : "seeds";
            var sortDir = sortBy == "title" ? "asc" : "desc";

            try
            {
                var items = await AppRuntimeServices.Current.DownloadRepository.SearchBtAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                    kw, module: moduleId, offset: 0, limit: 100, sortBy: sortBy, sortDirection: sortDir);

                if (items.Count == 0)
                {
                    statusText.Text = l10n.GetString("DownloadBtSearchEmpty");
                    statusText.IsVisible = true;
                    return;
                }

                statusText.Text = l10n.Format("DownloadBtSearchResultCount", items.Count);
                statusText.IsVisible = true;

                foreach (var item in items)
                {
                    var captured = item;
                    var card = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(12, 9) };
                    var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };

                    var info = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
                    info.Children.Add(new TextBlock
                    {
                        Text = captured.Title,
                        FontWeight = FontWeight.SemiBold,
                        FontSize = 13,
                        TextWrapping = TextWrapping.Wrap,
                    });
                    info.Children.Add(new TextBlock
                    {
                        Text = l10n.Format(
                            "DownloadBtSearchMetaLine",
                            DisplayFormatters.FormatBytes(captured.SizeBytes),
                            captured.Seeds,
                            captured.Leechs),
                        Classes = { "mac-muted" },
                    });

                    var dlBtn = new Button
                    {
                        Classes = { "mac-primary" },
                        Content = l10n.GetString("DownloadQuickAddButton"),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    dlBtn.Click += async (_, _) =>
                    {
                        dlBtn.IsEnabled = false;
                        try
                        {
                            await AppRuntimeServices.Current.DownloadRepository.CreateTaskByUriAsync(
                                workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                                captured.DownloadUri, defaultDestination);
                            createdAny = true;
                            dlBtn.Content = l10n.GetString("DownloadQuickAddedButton");
                            AppRuntimeServices.Current.ShowToast(
                                l10n.Format("DownloadToastCreatedFromSearch", captured.Title),
                                ToastKind.Success);
                        }
                        catch (Exception ex)
                        {
                            AppRuntimeServices.Current.ShowToast(l10n.GetErrorMessage(ex), ToastKind.Error);
                            dlBtn.IsEnabled = true;
                        }
                    };

                    Grid.SetColumn(info, 0);
                    Grid.SetColumn(dlBtn, 1);
                    grid.Children.Add(info);
                    grid.Children.Add(dlBtn);
                    card.Child = grid;
                    resultsPanel.Children.Add(card);
                }
            }
            catch (Exception ex)
            {
                statusText.Text = l10n.GetErrorMessage(ex);
                statusText.IsVisible = true;
            }
            finally
            {
                loadingBar.IsVisible = false;
                searchBtn.IsEnabled = true;
            }
        }

        searchBtn.Click += (_, _) => _ = RunSearchAsync();
        keywordBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                _ = RunSearchAsync();
            }
        };

        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("DownloadBtSearchTitle"),
            root,
            width: 680,
            height: 580,
            closeLabel: l10n.GetString("ActionClose"));

        return createdAny;
    }

    /// <summary>RSS 订阅站点与条目浏览弹窗（支持刷新站点及一键添加下载）。</summary>
    public static async Task<bool> ShowRssFeedsDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        string? defaultDestination)
    {
        var l10n = LocalizationService.Current;
        var createdAny = false;
        DownloadRssSiteItem? selectedSite = null;

        var layout = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("220,*"),
            ColumnSpacing = 12,
            MinHeight = 420,
        };

        // 左侧站点列表
        var leftPanel = new StackPanel { Spacing = 8 };
        var leftHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        leftHeader.Children.Add(new TextBlock
        {
            Text = l10n.GetString("DownloadRssSitesHeader"),
            Classes = { "mac-section-header" },
            VerticalAlignment = VerticalAlignment.Center,
        });
        var reloadSitesBtn = new Button
        {
            Classes = { "mac-icon-btn" },
            Content = new PathIcon { Width = 12, Height = 12, Data = MacIcons.Parse(MacIcons.Refresh) },
        };
        ToolTip.SetTip(reloadSitesBtn, l10n.GetString("FilesRefreshButton.Content"));
        AutomationProperties.SetName(reloadSitesBtn, l10n.GetString("FilesRefreshButton.Content"));
        Grid.SetColumn(reloadSitesBtn, 1);
        leftHeader.Children.Add(reloadSitesBtn);
        leftPanel.Children.Add(leftHeader);

        var sitesLoading = new ProgressBar { IsIndeterminate = true, Height = 3, IsVisible = false };
        var sitesStatus = new TextBlock { Classes = { "mac-muted" }, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var sitesHost = new StackPanel { Spacing = 4 };
        leftPanel.Children.Add(sitesLoading);
        leftPanel.Children.Add(sitesStatus);
        leftPanel.Children.Add(sitesHost);

        // 右侧订阅条目列表
        var rightPanel = new StackPanel { Spacing = 8 };
        var rightHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var activeSiteTitle = new TextBlock
        {
            Text = l10n.GetString("DownloadRssSelectSiteHint"),
            FontWeight = FontWeight.SemiBold,
            FontSize = 13.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        var refreshSiteBtn = new Button
        {
            Classes = { "mac-secondary" },
            Content = l10n.GetString("DownloadRssRefreshSiteButton"),
            IsEnabled = false,
        };
        Grid.SetColumn(activeSiteTitle, 0);
        Grid.SetColumn(refreshSiteBtn, 1);
        rightHeader.Children.Add(activeSiteTitle);
        rightHeader.Children.Add(refreshSiteBtn);
        rightPanel.Children.Add(rightHeader);

        var feedsLoading = new ProgressBar { IsIndeterminate = true, Height = 3, IsVisible = false };
        var feedsStatus = new TextBlock { Classes = { "mac-muted" }, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var feedsHost = new StackPanel { Spacing = 6 };
        rightPanel.Children.Add(feedsLoading);
        rightPanel.Children.Add(feedsStatus);
        rightPanel.Children.Add(feedsHost);

        Grid.SetColumn(leftPanel, 0);
        Grid.SetColumn(rightPanel, 1);
        layout.Children.Add(leftPanel);
        layout.Children.Add(rightPanel);

        async Task LoadFeedsAsync(DownloadRssSiteItem site)
        {
            selectedSite = site;
            activeSiteTitle.Text = site.Title;
            refreshSiteBtn.IsEnabled = true;
            feedsLoading.IsVisible = true;
            feedsStatus.IsVisible = false;
            feedsHost.Children.Clear();

            try
            {
                var feeds = await AppRuntimeServices.Current.DownloadRepository.ListRssFeedsAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session, site.Id);

                if (feeds.Count == 0)
                {
                    feedsStatus.Text = l10n.GetString("DownloadRssFeedsEmpty");
                    feedsStatus.IsVisible = true;
                    return;
                }

                foreach (var feed in feeds)
                {
                    var captured = feed;
                    var card = new Border { Classes = { "mac-subtle-card" }, Padding = new Thickness(10, 8) };
                    var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 10 };

                    var info = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                    info.Children.Add(new TextBlock
                    {
                        Text = captured.Title,
                        FontWeight = FontWeight.SemiBold,
                        FontSize = 12.5,
                        TextWrapping = TextWrapping.Wrap,
                    });

                    var metaParts = new List<string>();
                    if (captured.SizeBytes > 0)
                    {
                        metaParts.Add(DisplayFormatters.FormatBytes(captured.SizeBytes));
                    }

                    if (!string.IsNullOrWhiteSpace(captured.PublishedAt))
                    {
                        metaParts.Add(captured.PublishedAt);
                    }

                    if (metaParts.Count > 0)
                    {
                        info.Children.Add(new TextBlock { Text = string.Join(" · ", metaParts), Classes = { "mac-muted" } });
                    }

                    var dlBtn = new Button
                    {
                        Classes = { "mac-primary" },
                        Content = l10n.GetString("DownloadQuickAddButton"),
                        VerticalAlignment = VerticalAlignment.Center,
                        IsEnabled = !string.IsNullOrWhiteSpace(captured.DownloadUri),
                    };
                    dlBtn.Click += async (_, _) =>
                    {
                        dlBtn.IsEnabled = false;
                        try
                        {
                            await AppRuntimeServices.Current.DownloadRepository.CreateTaskFromRssFeedAsync(
                                workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                                captured, defaultDestination);
                            createdAny = true;
                            dlBtn.Content = l10n.GetString("DownloadQuickAddedButton");
                            AppRuntimeServices.Current.ShowToast(
                                l10n.Format("DownloadToastCreatedFromSearch", captured.Title),
                                ToastKind.Success);
                        }
                        catch (Exception ex)
                        {
                            AppRuntimeServices.Current.ShowToast(l10n.GetErrorMessage(ex), ToastKind.Error);
                            dlBtn.IsEnabled = true;
                        }
                    };

                    Grid.SetColumn(info, 0);
                    Grid.SetColumn(dlBtn, 1);
                    row.Children.Add(info);
                    row.Children.Add(dlBtn);
                    card.Child = row;
                    feedsHost.Children.Add(card);
                }
            }
            catch (Exception ex)
            {
                feedsStatus.Text = l10n.GetErrorMessage(ex);
                feedsStatus.IsVisible = true;
            }
            finally
            {
                feedsLoading.IsVisible = false;
            }
        }

        async Task LoadSitesAsync()
        {
            sitesLoading.IsVisible = true;
            sitesStatus.IsVisible = false;
            sitesHost.Children.Clear();

            try
            {
                var sites = await AppRuntimeServices.Current.DownloadRepository.ListRssSitesAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session);

                if (sites.Count == 0)
                {
                    sitesStatus.Text = l10n.GetString("DownloadRssSitesEmpty");
                    sitesStatus.IsVisible = true;
                    return;
                }

                foreach (var site in sites)
                {
                    var captured = site;
                    var btn = new Button
                    {
                        Classes = { "sidebar-nav" },
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Padding = new Thickness(9, 7),
                    };
                    if (selectedSite?.Id == captured.Id)
                    {
                        btn.Classes.Add("active");
                    }

                    var stack = new StackPanel { Spacing = 1 };
                    stack.Children.Add(new TextBlock
                    {
                        Text = captured.Title,
                        FontWeight = FontWeight.SemiBold,
                        FontSize = 12.5,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    });
                    if (captured.IsUpdating)
                    {
                        stack.Children.Add(new TextBlock
                        {
                            Text = l10n.GetString("DownloadRssUpdatingTag"),
                            Classes = { "mac-muted" },
                        });
                    }

                    btn.Content = stack;
                    btn.Click += (_, _) =>
                    {
                        foreach (var b in sitesHost.Children.OfType<Button>())
                        {
                            b.Classes.Set("active", ReferenceEquals(b, btn));
                        }

                        _ = LoadFeedsAsync(captured);
                    };
                    sitesHost.Children.Add(btn);
                }

                if (selectedSite is null && sites.Count > 0)
                {
                    if (sitesHost.Children.OfType<Button>().FirstOrDefault() is { } firstBtn)
                    {
                        firstBtn.Classes.Set("active", true);
                    }

                    await LoadFeedsAsync(sites[0]);
                }
            }
            catch (Exception ex)
            {
                sitesStatus.Text = l10n.GetErrorMessage(ex);
                sitesStatus.IsVisible = true;
            }
            finally
            {
                sitesLoading.IsVisible = false;
            }
        }

        reloadSitesBtn.Click += (_, _) => _ = LoadSitesAsync();
        refreshSiteBtn.Click += async (_, _) =>
        {
            if (selectedSite is null)
            {
                return;
            }

            refreshSiteBtn.IsEnabled = false;
            try
            {
                await AppRuntimeServices.Current.DownloadRepository.RefreshRssSiteAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session, selectedSite.Id);
                AppRuntimeServices.Current.ShowToast(l10n.GetString("DownloadRssRefreshedToast"), ToastKind.Success);
                await LoadFeedsAsync(selectedSite);
            }
            catch (Exception ex)
            {
                AppRuntimeServices.Current.ShowToast(l10n.GetErrorMessage(ex), ToastKind.Error);
            }
            finally
            {
                refreshSiteBtn.IsEnabled = true;
            }
        };

        _ = LoadSitesAsync();

        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("DownloadRssDialogTitle"),
            layout,
            width: 740,
            height: 560,
            closeLabel: l10n.GetString("ActionClose"));

        return createdAny;
    }

    /// <summary>Download Station 全局与计划设置弹窗（含可视化默认目录选择）。</summary>
    public static async Task<DownloadSettingsSnapshot?> ShowSettingsDialogAsync(
        Window owner,
        ConnectedWorkspaceContext workspace)
    {
        var l10n = LocalizationService.Current;
        DownloadSettingsSnapshot? initial = null;
        DownloadSettingsSnapshot? savedSnapshot = null;

        var supportsDestinationWrite =
            workspace.Capabilities.TryFind("SYNO.DownloadStation.Info", out var infoCap) &&
            infoCap.MaxVersion >= 2;
        var supportsSchedule = workspace.Capabilities.TryFind("SYNO.DownloadStation.Schedule", out _);

        var root = new StackPanel { Spacing = 12 };
        var loadingBar = new ProgressBar { IsIndeterminate = true, Height = 4 };
        var errorBanner = new Border { Classes = { "mac-banner-danger" }, IsVisible = false };
        var errorText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        errorBanner.Child = errorText;

        var form = new StackPanel { Spacing = 12, IsVisible = false };

        // 卡片 1：默认保存位置
        var destRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var destBox = new TextBox
        {
            Classes = { "mac-input" },
            IsEnabled = supportsDestinationWrite,
            PlaceholderText = l10n.GetString("DownloadsDestPlaceholder"),
        };
        var browseDestBtn = new Button
        {
            Classes = { "mac-secondary" },
            IsEnabled = supportsDestinationWrite,
            Content = l10n.GetString("DownloadBrowseNasFolderButton"),
        };
        Grid.SetColumn(destBox, 0);
        Grid.SetColumn(browseDestBtn, 1);
        destRow.Children.Add(destBox);
        destRow.Children.Add(browseDestBtn);

        var (destCard, destHost) = SettingsFormBuilder.CreateSectionCard(
            l10n.GetString("DownloadSettingsDefaultDestLabel"),
            supportsDestinationWrite ? null : l10n.GetString("DownloadSettingsDestReadOnlyHint"));
        SettingsFormBuilder.AddCustomRow(destHost, l10n.GetString("DownloadDetailFieldDestination"), destRow);
        SettingsFormBuilder.FinalizeRows(destHost);
        form.Children.Add(destCard);

        // 卡片 2：速率限制（KB/s，0 表示不限制；使用 SettingsFormBuilder 统一紧凑数字输入 + 单位标签）
        var unitKbs = l10n.GetString("DownloadUnitKbs");
        var (speedsCard, speedsHost) = SettingsFormBuilder.CreateSectionCard(
            l10n.GetString("DownloadSettingsSpeedLimitsHeader"),
            l10n.GetString("DownloadSettingsZeroUnlimitedHint"));

        var btDlNum = SettingsFormBuilder.AddNumberRow(speedsHost, l10n.GetString("DownloadSettingsBtMaxDlLabel"), 0m, 0m, 1_000_000m, 100m, unitKbs);
        var btUlNum = SettingsFormBuilder.AddNumberRow(speedsHost, l10n.GetString("DownloadSettingsBtMaxUlLabel"), 0m, 0m, 1_000_000m, 100m, unitKbs);
        var httpDlNum = SettingsFormBuilder.AddNumberRow(speedsHost, l10n.GetString("DownloadSettingsHttpMaxDlLabel"), 0m, 0m, 1_000_000m, 100m, unitKbs);
        var ftpDlNum = SettingsFormBuilder.AddNumberRow(speedsHost, l10n.GetString("DownloadSettingsFtpMaxDlLabel"), 0m, 0m, 1_000_000m, 100m, unitKbs);
        var nzbDlNum = SettingsFormBuilder.AddNumberRow(speedsHost, l10n.GetString("DownloadSettingsNzbMaxDlLabel"), 0m, 0m, 1_000_000m, 100m, unitKbs);
        var emuleDlNum = SettingsFormBuilder.AddNumberRow(speedsHost, l10n.GetString("DownloadSettingsEmuleMaxDlLabel"), 0m, 0m, 1_000_000m, 100m, unitKbs);
        var emuleUlNum = SettingsFormBuilder.AddNumberRow(speedsHost, l10n.GetString("DownloadSettingsEmuleMaxUlLabel"), 0m, 0m, 1_000_000m, 100m, unitKbs);
        SettingsFormBuilder.FinalizeRows(speedsHost);
        form.Children.Add(speedsCard);

        // 卡片 3：功能开关（ToggleSwitch.mac-toggle）
        var (featuresCard, featuresHost) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("DownloadSettingsFeaturesHeader"));
        var emuleToggle = SettingsFormBuilder.AddToggleRow(featuresHost, l10n.GetString("DownloadSettingsEnableEmule"), isChecked: false);
        var unzipToggle = SettingsFormBuilder.AddToggleRow(featuresHost, l10n.GetString("DownloadSettingsEnableAutoUnzip"), isChecked: false);
        var scheduleToggle = SettingsFormBuilder.AddToggleRow(featuresHost, l10n.GetString("DownloadSettingsEnableSchedule"), isChecked: false, isEnabled: supportsSchedule);
        SettingsFormBuilder.FinalizeRows(featuresHost);
        form.Children.Add(featuresCard);

        root.Children.Add(loadingBar);
        root.Children.Add(errorBanner);
        root.Children.Add(form);

        browseDestBtn.Click += async (_, _) =>
        {
            var picked = await NasFolderPickerDialog.PickFolderAsync(owner, workspace, destBox.Text);
            if (!string.IsNullOrWhiteSpace(picked))
            {
                destBox.Text = picked;
            }
        };

        async Task LoadSettingsAsync()
        {
            try
            {
                initial = await AppRuntimeServices.Current.DownloadRepository.ReadSettingsAsync(
                    workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session);
                destBox.Text = initial.DefaultDestination;
                btDlNum.Value = Math.Max(0, initial.BtMaxDownloadKb);
                btUlNum.Value = Math.Max(0, initial.BtMaxUploadKb);
                emuleToggle.IsChecked = initial.EmuleEnabled;
                unzipToggle.IsChecked = initial.UnzipServiceEnabled;
                scheduleToggle.IsChecked = initial.ScheduleEnabled;
                form.IsVisible = true;
            }
            catch (Exception ex)
            {
                errorText.Text = l10n.GetErrorMessage(ex);
                errorBanner.IsVisible = true;
            }
            finally
            {
                loadingBar.IsVisible = false;
            }
        }

        _ = LoadSettingsAsync();

        var ok = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("DownloadSettingsDialogTitle"),
            root,
            width: 600,
            height: 620,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                if (initial is null)
                {
                    return false;
                }

                errorBanner.IsVisible = false;
                var btDl = (int)Math.Max(0, btDlNum.Value ?? 0);
                var btUl = (int)Math.Max(0, btUlNum.Value ?? 0);
                var httpDl = (int)Math.Max(0, httpDlNum.Value ?? 0);
                var ftpDl = (int)Math.Max(0, ftpDlNum.Value ?? 0);
                var nzbDl = (int)Math.Max(0, nzbDlNum.Value ?? 0);
                var emuleDl = (int)Math.Max(0, emuleDlNum.Value ?? 0);
                var emuleUl = (int)Math.Max(0, emuleUlNum.Value ?? 0);
                var dest = (destBox.Text ?? string.Empty).Trim();

                var update = new DownloadSettingsUpdate(
                    BtMaxDownloadKb: btDl,
                    BtMaxUploadKb: btUl,
                    HttpMaxDownloadKb: httpDl > 0 ? httpDl : null,
                    FtpMaxDownloadKb: ftpDl > 0 ? ftpDl : null,
                    NzbMaxDownloadKb: nzbDl > 0 ? nzbDl : null,
                    EmuleMaxDownloadKb: emuleDl > 0 ? emuleDl : null,
                    EmuleMaxUploadKb: emuleUl > 0 ? emuleUl : null,
                    DefaultDestination: supportsDestinationWrite ? dest : null,
                    EmuleEnabled: emuleToggle.IsChecked == true,
                    UnzipServiceEnabled: unzipToggle.IsChecked == true,
                    ScheduleEnabled: supportsSchedule ? scheduleToggle.IsChecked == true : null);

                try
                {
                    await AppRuntimeServices.Current.DownloadRepository.UpdateSettingsAsync(
                        workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session, update);
                    savedSnapshot = await AppRuntimeServices.Current.DownloadRepository.ReadSettingsAsync(
                        workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session);
                    AppRuntimeServices.Current.ShowToast(l10n.GetString("DownloadSettingsSavedToast"), ToastKind.Success);
                    return true;
                }
                catch (Exception ex)
                {
                    errorText.Text = l10n.GetErrorMessage(ex);
                    errorBanner.IsVisible = true;
                    return false;
                }
            });

        return ok ? savedSnapshot : null;
    }
}
