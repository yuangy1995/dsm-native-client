using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Features.Files;

namespace LanStash.App.Features.Downloads;

/// <summary>
/// 可视化 NAS 文件夹选择器弹窗（复用 File Station 仓储浏览真实共享文件夹及子目录）：
/// 供新建下载任务、编辑保存位置与 Download Station 默认保存目录共用，用户无需手填裸路径。
/// </summary>
internal static class NasFolderPickerDialog
{
    /// <summary>
    /// 打开可视化 NAS 文件夹浏览选择器，返回适配 Download Station 的保存目录路径（不含前导斜杠，如 "downloads/movies"）。
    /// </summary>
    public static async Task<string?> PickFolderAsync(
        Window owner,
        ConnectedWorkspaceContext workspace,
        string? initialDestination = null)
    {
        var l10n = LocalizationService.Current;
        var currentPath = NormalizeInitialPath(initialDestination);
        string? selectedPath = currentPath == "/" ? null : currentPath;

        var root = new StackPanel { Spacing = 10 };

        // 顶部导航条：返回上级 + 当前路径显示 + 刷新
        var navRow = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
        };

        var upBtn = new Button
        {
            Classes = { "mac-icon-btn" },
            IsEnabled = false,
            Content = new PathIcon { Width = 14, Height = 14, Data = MacIcons.Parse(MacIcons.Up) },
        };
        ToolTip.SetTip(upBtn, l10n.GetString("FilesUpButton.Content"));
        AutomationProperties.SetName(upBtn, l10n.GetString("FilesUpButton.Content"));
        AutomationProperties.SetAutomationId(upBtn, "NasFolderPickerUpButton");

        var pathBox = new Border
        {
            Classes = { "mac-code-box" },
            VerticalAlignment = VerticalAlignment.Center,
        };
        var pathText = new TextBlock
        {
            Text = currentPath,
            FontSize = 12.5,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        pathBox.Child = pathText;

        var refreshBtn = new Button
        {
            Classes = { "mac-icon-btn" },
            Content = new PathIcon { Width = 13, Height = 13, Data = MacIcons.Parse(MacIcons.Refresh) },
        };
        ToolTip.SetTip(refreshBtn, l10n.GetString("FilesRefreshButton.Content"));
        AutomationProperties.SetName(refreshBtn, l10n.GetString("FilesRefreshButton.Content"));
        AutomationProperties.SetAutomationId(refreshBtn, "NasFolderPickerRefreshButton");

        Grid.SetColumn(upBtn, 0);
        Grid.SetColumn(pathBox, 1);
        Grid.SetColumn(refreshBtn, 2);
        navRow.Children.Add(upBtn);
        navRow.Children.Add(pathBox);
        navRow.Children.Add(refreshBtn);
        root.Children.Add(navRow);

        var selectedSummary = new TextBlock
        {
            Classes = { "mac-muted" },
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        root.Children.Add(selectedSummary);

        var loadingBar = new ProgressBar { IsIndeterminate = true, Height = 4, IsVisible = false };
        root.Children.Add(loadingBar);

        var errorBanner = new Border { Classes = { "mac-banner-danger" }, IsVisible = false };
        var errorText = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        errorBanner.Child = errorText;
        root.Children.Add(errorBanner);

        var emptyText = new TextBlock
        {
            Text = l10n.GetString("DownloadFolderPickerEmpty"),
            Classes = { "mac-muted" },
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 24, 0, 0),
            IsVisible = false,
        };
        root.Children.Add(emptyText);

        var listHost = new StackPanel { Spacing = 4 };
        var scroll = new ScrollViewer
        {
            Height = 290,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = listHost,
        };
        root.Children.Add(scroll);

        void UpdatePathHeader()
        {
            pathText.Text = currentPath;
            upBtn.IsEnabled = currentPath != "/";
            selectedSummary.Text = string.IsNullOrEmpty(selectedPath)
                ? l10n.GetString("DownloadFolderPickerSelectHint")
                : l10n.Format("DownloadFolderPickerSelectedSummary", FormatDownloadDestination(selectedPath));
        }

        async Task LoadDirectoryAsync(string targetPath)
        {
            loadingBar.IsVisible = true;
            errorBanner.IsVisible = false;
            emptyText.IsVisible = false;
            listHost.Children.Clear();

            var normalized = string.IsNullOrWhiteSpace(targetPath) ? "/" : targetPath;
            try
            {
                FileListPage page;
                if (normalized == "/")
                {
                    page = await AppRuntimeServices.Current.FileRepository.ListSharesAsync(
                        workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session);
                }
                else
                {
                    page = await AppRuntimeServices.Current.FileRepository.ListFolderAsync(
                        workspace.ActiveConnectionProfile, workspace.Capabilities, workspace.Session,
                        normalized, fileType: "dir");
                }

                currentPath = normalized;
                if (currentPath != "/")
                {
                    selectedPath = currentPath;
                }

                UpdatePathHeader();

                var dirs = page.Items
                    .Where(static f => f.IsDirectory && !string.Equals(f.Name, "#recycle", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(static f => f.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToArray();

                if (dirs.Length == 0)
                {
                    emptyText.IsVisible = true;
                    return;
                }

                foreach (var dir in dirs)
                {
                    var capturedDir = dir;
                    var rowGrid = new Grid
                    {
                        ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                        ColumnSpacing = 6,
                    };

                    var selectBtn = new Button
                    {
                        Classes = { "sidebar-nav" },
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Left,
                        Padding = new Thickness(10, 7),
                    };
                    if (string.Equals(selectedPath, capturedDir.Path, StringComparison.OrdinalIgnoreCase))
                    {
                        selectBtn.Classes.Add("active");
                    }

                    var labelStack = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
                    labelStack.Children.Add(new PathIcon
                    {
                        Width = 15,
                        Height = 15,
                        Data = MacIcons.Parse(MacIcons.Folder),
                    });
                    labelStack.Children.Add(new TextBlock
                    {
                        Text = capturedDir.Name,
                        FontSize = 13,
                        VerticalAlignment = VerticalAlignment.Center,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    });
                    selectBtn.Content = labelStack;

                    selectBtn.Click += (_, _) =>
                    {
                        selectedPath = capturedDir.Path;
                        errorBanner.IsVisible = false;
                        UpdatePathHeader();
                        foreach (var child in listHost.Children.OfType<Grid>())
                        {
                            if (child.Children.FirstOrDefault() is Button b)
                            {
                                b.Classes.Set("active", ReferenceEquals(b, selectBtn));
                            }
                        }
                    };
                    selectBtn.DoubleTapped += (_, _) => _ = LoadDirectoryAsync(capturedDir.Path);

                    var openBtn = new Button
                    {
                        Classes = { "mac-ghost" },
                        Width = 28,
                        Height = 28,
                        Padding = new Thickness(0),
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Content = new PathIcon { Width = 12, Height = 12, Data = MacIcons.Parse(MacIcons.ChevronRight) },
                    };
                    ToolTip.SetTip(openBtn, l10n.GetString("DownloadFolderPickerOpenSubfolderTooltip"));
                    AutomationProperties.SetName(openBtn, l10n.GetString("DownloadFolderPickerOpenSubfolderTooltip"));
                    openBtn.Click += (_, _) => _ = LoadDirectoryAsync(capturedDir.Path);

                    Grid.SetColumn(selectBtn, 0);
                    Grid.SetColumn(openBtn, 1);
                    rowGrid.Children.Add(selectBtn);
                    rowGrid.Children.Add(openBtn);
                    listHost.Children.Add(rowGrid);
                }
            }
            catch (Exception ex)
            {
                if (normalized != "/")
                {
                    // 初始目录不存在或无权访问时自动回退共享根目录
                    await LoadDirectoryAsync("/");
                    return;
                }

                errorText.Text = l10n.GetErrorMessage(ex);
                errorBanner.IsVisible = true;
            }
            finally
            {
                loadingBar.IsVisible = false;
            }
        }

        upBtn.Click += (_, _) =>
        {
            if (currentPath == "/")
            {
                return;
            }

            var parent = GetParentPath(currentPath);
            _ = LoadDirectoryAsync(parent);
        };

        refreshBtn.Click += (_, _) => _ = LoadDirectoryAsync(currentPath);

        UpdatePathHeader();
        _ = LoadDirectoryAsync(currentPath);

        var confirmed = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("DownloadFolderPickerTitle"),
            root,
            width: 520,
            height: 500,
            primaryLabel: l10n.GetString("DownloadFolderPickerConfirmButton"),
            onPrimary: () =>
            {
                if (string.IsNullOrWhiteSpace(selectedPath) || selectedPath == "/")
                {
                    errorText.Text = l10n.GetString("DownloadFolderPickerMustSelectShare");
                    errorBanner.IsVisible = true;
                    return Task.FromResult(false);
                }

                return Task.FromResult(true);
            });

        return confirmed && !string.IsNullOrWhiteSpace(selectedPath)
            ? FormatDownloadDestination(selectedPath)
            : null;
    }

    private static string NormalizeInitialPath(string? destination)
    {
        var trimmed = (destination ?? string.Empty).Trim().Replace('\\', '/');
        if (string.IsNullOrEmpty(trimmed) || trimmed == "/")
        {
            return "/";
        }

        return "/" + trimmed.Trim('/');
    }

    private static string FormatDownloadDestination(string nasPath) =>
        nasPath.Trim().Replace('\\', '/').Trim('/');

    private static string GetParentPath(string path)
    {
        var trimmed = path.TrimEnd('/');
        var lastSlash = trimmed.LastIndexOf('/');
        return lastSlash <= 0 ? "/" : trimmed[..lastSlash];
    }
}
