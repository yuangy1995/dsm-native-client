using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Containers;

namespace LanStash.App.Features.Containers;

/// <summary>
/// Container Manager 各类功能弹窗：容器日志（支持搜索/自动刷新/复制）、容器详情、镜像搜索与精确标签拉取、创建网络。
/// </summary>
public sealed partial class ContainerManagerView
{
    private async Task ShowContainerLogsModalAsync(DockerContainerItem item)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner) return;

        var l10n = LocalizationService.Current;
        var allLogs = new List<DockerLogEntry>();
        var isLoading = false;

        var searchBox = new TextBox
        {
            PlaceholderText = l10n.GetString("ContainerLogsSearchPlaceholder"),
            Width = 240,
        };
        searchBox.Classes.Add("mac-search");
        AutomationProperties.SetAutomationId(searchBox, "ContainerLogsSearchBox");

        var autoRefreshToggle = new ToggleSwitch
        {
            Classes = { "mac-toggle" },
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAutomationId(autoRefreshToggle, "ContainerLogsAutoRefreshCheck");

        var autoRefreshWrap = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock
                {
                    Text = l10n.GetString("ContainerLogsAutoRefresh"),
                    FontSize = 12.5,
                    VerticalAlignment = VerticalAlignment.Center,
                },
                autoRefreshToggle,
            },
        };

        var refreshBtn = new Button
        {
            Content = l10n.GetString("FilesRefreshButton.Content"),
        };
        refreshBtn.Classes.Add("mac-secondary");
        AutomationProperties.SetAutomationId(refreshBtn, "ContainerLogsRefreshButton");

        var copyBtn = new Button
        {
            Content = l10n.GetString("ContainerLogsCopyButton"),
        };
        copyBtn.Classes.Add("mac-secondary");
        AutomationProperties.SetAutomationId(copyBtn, "ContainerLogsCopyButton");

        var loadingBar = new ProgressBar { IsIndeterminate = true, Height = 3, IsVisible = false };
        var statusText = new TextBlock
        {
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
        };

        var logOutputBox = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalContentAlignment = VerticalAlignment.Top,
            FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
            FontSize = 12,
            MinHeight = 320,
        };
        logOutputBox.Classes.Add("mac-input");
        AutomationProperties.SetAutomationId(logOutputBox, "ContainerLogsOutputBox");

        void RenderFilteredLogs()
        {
            var keyword = (searchBox.Text ?? string.Empty).Trim();
            var matched = string.IsNullOrEmpty(keyword)
                ? allLogs
                : allLogs.Where(l =>
                    l.Message.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    l.Time.Contains(keyword, StringComparison.OrdinalIgnoreCase)).ToList();

            if (allLogs.Count == 0)
            {
                logOutputBox.IsVisible = false;
                statusText.Text = l10n.GetString("ContainerLogsEmpty");
                statusText.IsVisible = true;
                return;
            }

            if (matched.Count == 0)
            {
                logOutputBox.IsVisible = false;
                statusText.Text = l10n.GetString("ContainerFilteredEmptyState");
                statusText.IsVisible = true;
                return;
            }

            statusText.IsVisible = false;
            logOutputBox.IsVisible = true;
            logOutputBox.Text = string.Join(
                Environment.NewLine,
                matched.Select(static l => string.IsNullOrWhiteSpace(l.Time)
                    ? l.Message
                    : $"[{l.Time}] {l.Message}"));
        }

        async Task ReloadLogsAsync()
        {
            if (isLoading) return;
            isLoading = true;
            loadingBar.IsVisible = true;
            refreshBtn.IsEnabled = false;
            try
            {
                var logs = await AppRuntimeServices.Current.ContainerRepository.GetContainerLogsAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.Id, limit: 300);
                allLogs.Clear();
                allLogs.AddRange(logs);
                RenderFilteredLogs();
            }
            catch (Exception ex)
            {
                logOutputBox.IsVisible = false;
                statusText.Text = l10n.GetErrorMessage(ex);
                statusText.IsVisible = true;
            }
            finally
            {
                isLoading = false;
                loadingBar.IsVisible = false;
                refreshBtn.IsEnabled = true;
            }
        }

        searchBox.TextChanged += (_, _) => RenderFilteredLogs();
        refreshBtn.Click += (_, _) => _ = ReloadLogsAsync();
        copyBtn.Click += async (_, _) =>
        {
            if (owner.Clipboard is { } clipboard && !string.IsNullOrEmpty(logOutputBox.Text))
            {
                await clipboard.SetTextAsync(logOutputBox.Text);
                NotifyUser(l10n.GetString("ActionCopied"), ToastKind.Success);
            }
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            if (autoRefreshToggle.IsChecked == true)
            {
                _ = ReloadLogsAsync();
            }
        };

        autoRefreshToggle.IsCheckedChanged += (_, _) =>
        {
            if (autoRefreshToggle.IsChecked == true) timer.Start();
            else timer.Stop();
        };

        var toolbar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 10,
        };
        Grid.SetColumn(searchBox, 0);
        toolbar.Children.Add(searchBox);

        var rightBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        rightBar.Children.Add(autoRefreshWrap);
        rightBar.Children.Add(refreshBtn);
        rightBar.Children.Add(copyBtn);
        Grid.SetColumn(rightBar, 2);
        toolbar.Children.Add(rightBar);

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(toolbar);
        root.Children.Add(loadingBar);
        root.Children.Add(statusText);
        root.Children.Add(logOutputBox);

        _ = ReloadLogsAsync();
        try
        {
            await DialogHelper.ShowCustomContentAsync(
                owner,
                l10n.Format("ContainerLogsModalTitle", item.Name),
                root,
                width: 720,
                height: 520,
                closeLabel: l10n.GetString("ActionClose"));
        }
        finally
        {
            timer.Stop();
        }
    }

    private async Task ShowContainerDetailsModalAsync(DockerContainerItem item)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;

        var content = new StackPanel { Spacing = 12 };
        var loading = new ProgressBar { IsIndeterminate = true, Width = 180, Height = 4, HorizontalAlignment = HorizontalAlignment.Center };
        var loadingText = new TextBlock
        {
            Text = l10n.GetString("ContainerLoadingState"),
            HorizontalAlignment = HorizontalAlignment.Center,
            FontSize = 12.5,
        };
        content.Children.Add(loading);
        content.Children.Add(loadingText);

        async Task LoadDetailsAsync()
        {
            try
            {
                var details = await AppRuntimeServices.Current.ContainerRepository.GetContainerDetailsAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.Id);

                content.Children.Clear();
                var unknown = l10n.GetString("ContainerUnknownValue");
                var summaryCard = CreateDetailSection(l10n.GetString("ContainerDetailsSummarySection"));
                AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldName"), details.Name);
                AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldImage"), details.Image);
                AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldStatus"), new ContainerRowItem(item).LocalizedState);
                if (!string.IsNullOrWhiteSpace(item.UpStatus))
                {
                    var localizedUp = ContainerStatusFormatter.FormatStatusText(item.UpStatus, l10n.GetString, l10n.Format);
                    AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldUptime"), localizedUp);
                }

                AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldManagedBy"),
                    l10n.GetString(details.IsPackageManaged ? "ContainerManagedByPackage" : "ContainerManagedByUser"));
                if (!string.IsNullOrWhiteSpace(details.ComposeProject))
                {
                    AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldComposeProject"), details.ComposeProject);
                }

                AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldRestartPolicy"),
                    LocalizeRestartPolicy(details.RestartPolicy, l10n, unknown));
                if (!string.IsNullOrWhiteSpace(details.NetworkMode))
                {
                    AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldNetworkMode"), details.NetworkMode);
                }

                if (!string.IsNullOrWhiteSpace(details.Command))
                {
                    AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldCommand"), details.Command);
                }

                if (FormatContainerStartedAt(item.StartedAt) is { Length: > 0 } formattedStarted)
                {
                    AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldStartedAt"), formattedStarted);
                }

                if (item.ExitCode is { } exitCode)
                {
                    AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldExitCode"), exitCode.ToString());
                }

                if (details.CpuPercent is { } cpu)
                {
                    AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldCpu"), $"{cpu:0.0}%");
                }

                if (details.MemoryBytes is { } mem)
                {
                    var memText = details.MemoryLimitBytes is > 0
                        ? $"{DisplayFormatters.FormatBytes(mem)} / {DisplayFormatters.FormatBytes(details.MemoryLimitBytes.Value)}"
                        : DisplayFormatters.FormatBytes(mem);
                    AddKeyValueRow(summaryCard, l10n.GetString("ContainerFieldMemory"), memText);
                }

                content.Children.Add(summaryCard);

                var portsSection = CreateDetailSection(l10n.GetString("ContainerDetailsPortsSection"));
                if (details.Ports.Count == 0)
                {
                    portsSection.Children.Add(CreateMutedLine(l10n.GetString("ContainerDetailsNone")));
                }
                else
                {
                    foreach (var port in details.Ports)
                    {
                        var hostPart = port.HostPort?.ToString() ?? l10n.GetString("ContainerPortAuto");
                        AddKeyValueRow(portsSection, port.Protocol.ToUpperInvariant(), $"{hostPart}  →  {port.ContainerPort}");
                    }
                }

                content.Children.Add(portsSection);

                var mountsSection = CreateDetailSection(l10n.GetString("ContainerDetailsMountsSection"));
                if (details.Mounts.Count == 0)
                {
                    mountsSection.Children.Add(CreateMutedLine(l10n.GetString("ContainerDetailsNone")));
                }
                else
                {
                    foreach (var mount in details.Mounts)
                    {
                        AddKeyValueRow(mountsSection, mount.AccessType, $"{mount.HostPath}  →  {mount.ContainerPath}");
                    }
                }

                content.Children.Add(mountsSection);

                var netSection = CreateDetailSection(l10n.GetString("ContainerDetailsNetworksSection"));
                if (details.Networks.Count == 0)
                {
                    netSection.Children.Add(CreateMutedLine(l10n.GetString("ContainerDetailsNone")));
                }
                else
                {
                    netSection.Children.Add(new SelectableTextBlock
                    {
                        Text = string.Join(", ", details.Networks),
                        TextWrapping = TextWrapping.Wrap,
                        FontSize = 12.5,
                    });
                }

                content.Children.Add(netSection);

                var envSection = CreateDetailSection(l10n.GetString("ContainerDetailsEnvSection"));
                if (details.Environment.Count == 0)
                {
                    envSection.Children.Add(CreateMutedLine(l10n.GetString("ContainerDetailsNone")));
                }
                else
                {
                    foreach (var env in details.Environment)
                    {
                        AddKeyValueRow(envSection, env.Key, env.Value);
                    }
                }

                content.Children.Add(envSection);
            }
            catch (Exception ex)
            {
                content.Children.Clear();
                content.Children.Add(new TextBlock
                {
                    Text = l10n.GetErrorMessage(ex),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13,
                });
            }
        }

        _ = LoadDetailsAsync();
        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.Format("ContainerDetailsModalTitle", item.Name),
            content,
            width: 660,
            height: 540,
            closeLabel: l10n.GetString("ActionClose"));
    }

    private async void PullImageButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;

        var searchResults = new ObservableCollection<DockerRegistrySearchItem>();
        var availableTags = new ObservableCollection<string>();

        var queryBox = new TextBox
        {
            PlaceholderText = l10n.GetString("ContainerPullSearchPlaceholder"),
        };
        queryBox.Classes.Add("mac-search");
        AutomationProperties.SetAutomationId(queryBox, "ContainerPullSearchBox");

        var searchBtn = new Button { Content = l10n.GetString("ContainerPullSearchButton") };
        searchBtn.Classes.Add("mac-secondary");
        AutomationProperties.SetAutomationId(searchBtn, "ContainerPullSearchButton");

        var resultsList = new ListBox
        {
            ItemsSource = searchResults,
            MaxHeight = 175,
            Background = Brushes.Transparent,
            ItemTemplate = new FuncDataTemplate<DockerRegistrySearchItem>((entry, _) =>
            {
                var panel = new StackPanel { Spacing = 2, Margin = new Thickness(4, 3) };
                if (entry is null) return panel;
                var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                header.Children.Add(new TextBlock { Text = entry.Name, FontWeight = FontWeight.SemiBold, FontSize = 13 });
                if (entry.IsOfficial)
                {
                    var badge = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1) };
                    badge.Classes.Add("mac-subtle-card");
                    badge.Child = new TextBlock { Text = l10n.GetString("ContainerOfficialBadge"), FontSize = 10.5, FontWeight = FontWeight.SemiBold };
                    header.Children.Add(badge);
                }

                var stars = new TextBlock { Text = l10n.Format("ContainerStarsFormat", entry.StarCount), FontSize = 11.5 };
                stars.Classes.Add("mac-muted");
                header.Children.Add(stars);
                panel.Children.Add(header);

                if (!string.IsNullOrWhiteSpace(entry.Description))
                {
                    var desc = new TextBlock
                    {
                        Text = entry.Description,
                        FontSize = 11.5,
                        TextTrimming = TextTrimming.CharacterEllipsis,
                    };
                    desc.Classes.Add("mac-muted");
                    panel.Children.Add(desc);
                }

                return panel;
            }),
        };
        AutomationProperties.SetAutomationId(resultsList, "ContainerPullResultsList");

        var repoBox = new TextBox
        {
            PlaceholderText = l10n.GetString("ContainerPullRepoPlaceholder"),
        };
        repoBox.Classes.Add("mac-input");
        AutomationProperties.SetAutomationId(repoBox, "ContainerPullRepoBox");

        var fetchTagsBtn = new Button { Content = l10n.GetString("ContainerPullFetchTagsButton") };
        fetchTagsBtn.Classes.Add("mac-secondary");
        AutomationProperties.SetAutomationId(fetchTagsBtn, "ContainerPullFetchTagsButton");

        var tagCombo = new ComboBox
        {
            ItemsSource = availableTags,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            PlaceholderText = l10n.GetString("ContainerPullSelectTagPlaceholder"),
        };
        AutomationProperties.SetAutomationId(tagCombo, "ContainerPullTagCombo");

        var progressBar = new ProgressBar { IsIndeterminate = true, Height = 4, IsVisible = false };
        var statusText = new TextBlock
        {
            Text = l10n.GetString("ContainerPullHint"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
        };

        async Task FetchTagsForRepoAsync(string repoName)
        {
            var trimmed = repoName.Trim();
            if (string.IsNullOrEmpty(trimmed)) return;

            availableTags.Clear();
            tagCombo.SelectedItem = null;
            progressBar.IsVisible = true;
            fetchTagsBtn.IsEnabled = false;
            statusText.Text = l10n.GetString("ContainerPullLoadingTags");
            try
            {
                var tags = await AppRuntimeServices.Current.ContainerRepository.ListRegistryTagsAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, trimmed);
                foreach (var t in tags) availableTags.Add(t);
                if (availableTags.Count > 0)
                {
                    tagCombo.SelectedIndex = 0;
                    statusText.Text = l10n.Format("ContainerPullTagsLoaded", availableTags.Count);
                }
                else
                {
                    statusText.Text = l10n.GetString("ContainerPullNoTagsFound");
                }
            }
            catch (Exception ex)
            {
                statusText.Text = l10n.GetErrorMessage(ex);
            }
            finally
            {
                progressBar.IsVisible = false;
                fetchTagsBtn.IsEnabled = true;
            }
        }

        searchBtn.Click += async (_, _) =>
        {
            var q = (queryBox.Text ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(q)) return;

            searchBtn.IsEnabled = false;
            progressBar.IsVisible = true;
            searchResults.Clear();
            statusText.Text = l10n.GetString("ContainerPullSearching");
            try
            {
                var items = await AppRuntimeServices.Current.ContainerRepository.SearchRegistryAsync(
                    _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, q);
                foreach (var item in items) searchResults.Add(item);
                statusText.Text = items.Count > 0
                    ? l10n.Format("ContainerPullSearchCount", items.Count)
                    : l10n.GetString("ContainerFilteredEmptyState");
            }
            catch (Exception ex)
            {
                statusText.Text = l10n.GetErrorMessage(ex);
            }
            finally
            {
                searchBtn.IsEnabled = true;
                progressBar.IsVisible = false;
            }
        };

        resultsList.SelectionChanged += (_, _) =>
        {
            if (resultsList.SelectedItem is DockerRegistrySearchItem selected)
            {
                repoBox.Text = selected.Name;
                _ = FetchTagsForRepoAsync(selected.Name);
            }
        };

        fetchTagsBtn.Click += (_, _) => _ = FetchTagsForRepoAsync(repoBox.Text ?? string.Empty);

        var searchRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(queryBox, 0);
        Grid.SetColumn(searchBtn, 1);
        searchRow.Children.Add(queryBox);
        searchRow.Children.Add(searchBtn);

        var repoRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(repoBox, 0);
        Grid.SetColumn(fetchTagsBtn, 1);
        repoRow.Children.Add(repoBox);
        repoRow.Children.Add(fetchTagsBtn);

        var root = new StackPanel { Spacing = 10 };
        root.Children.Add(new TextBlock { Text = l10n.GetString("ContainerPullStepSearch"), FontSize = 12, FontWeight = FontWeight.SemiBold });
        root.Children.Add(searchRow);
        root.Children.Add(resultsList);
        root.Children.Add(new TextBlock { Text = l10n.GetString("ContainerPullStepRepo"), FontSize = 12, FontWeight = FontWeight.SemiBold });
        root.Children.Add(repoRow);
        root.Children.Add(new TextBlock { Text = l10n.GetString("ContainerPullStepTag"), FontSize = 12, FontWeight = FontWeight.SemiBold });
        root.Children.Add(tagCombo);
        root.Children.Add(progressBar);
        root.Children.Add(statusText);

        var pulled = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ContainerPullModalTitle"),
            root,
            width: 620,
            height: 540,
            primaryLabel: l10n.GetString("ContainerActionPullImage"),
            onPrimary: async () =>
            {
                var repoName = (repoBox.Text ?? string.Empty).Trim();
                var selectedTag = tagCombo.SelectedItem as string;
                if (string.IsNullOrEmpty(repoName) || string.IsNullOrEmpty(selectedTag))
                {
                    statusText.Text = l10n.GetString("ContainerPullTagRequired");
                    return false;
                }

                progressBar.IsVisible = true;
                statusText.Text = l10n.Format("ContainerPullingProgress", repoName, selectedTag);
                try
                {
                    var result = await AppRuntimeServices.Current.ContainerRepository.PullImageAsync(
                        _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, repoName, selectedTag);

                    if (result.Status == MutationResultStatus.ConfirmedFailure)
                    {
                        statusText.Text = l10n.GetString("ContainerPullFailedError");
                        return false;
                    }

                    ReportMutationResult(result, "ContainerImagePulledToast");
                    return true;
                }
                catch (Exception ex)
                {
                    statusText.Text = l10n.GetErrorMessage(ex);
                    return false;
                }
                finally
                {
                    progressBar.IsVisible = false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (pulled)
        {
            await LoadCurrentPaneAsync();
        }
    }

    private async void CreateNetworkButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;

        var nameBox = new TextBox { PlaceholderText = l10n.GetString("ContainerNetNamePlaceholder") };
        nameBox.Classes.Add("mac-input");
        AutomationProperties.SetAutomationId(nameBox, "ContainerNetNameBox");

        var subnetBox = new TextBox { PlaceholderText = l10n.GetString("ContainerNetSubnetPlaceholder") };
        subnetBox.Classes.Add("mac-input");

        var gatewayBox = new TextBox { PlaceholderText = l10n.GetString("ContainerNetGatewayPlaceholder") };
        gatewayBox.Classes.Add("mac-input");

        var rangeBox = new TextBox { PlaceholderText = l10n.GetString("ContainerNetRangePlaceholder") };
        rangeBox.Classes.Add("mac-input");

        var (optionsCard, optionsHost) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("ContainerNetOptionsSectionTitle"));
        var disableMasqToggle = SettingsFormBuilder.AddToggleRow(optionsHost, l10n.GetString("ContainerNetDisableMasquerade"), isChecked: false);
        var ipv6Toggle = SettingsFormBuilder.AddToggleRow(optionsHost, l10n.GetString("ContainerNetEnableIpv6"), isChecked: false);
        SettingsFormBuilder.FinalizeRows(optionsHost);

        var ipv6Panel = new StackPanel { Spacing = 8, IsVisible = false };
        var ipv6SubnetBox = new TextBox { PlaceholderText = l10n.GetString("ContainerNetIpv6SubnetPlaceholder") };
        ipv6SubnetBox.Classes.Add("mac-input");
        var ipv6GatewayBox = new TextBox { PlaceholderText = l10n.GetString("ContainerNetIpv6GatewayPlaceholder") };
        ipv6GatewayBox.Classes.Add("mac-input");
        var ipv6RangeBox = new TextBox { PlaceholderText = l10n.GetString("ContainerNetIpv6RangePlaceholder") };
        ipv6RangeBox.Classes.Add("mac-input");
        ipv6Panel.Children.Add(ipv6SubnetBox);
        ipv6Panel.Children.Add(ipv6GatewayBox);
        ipv6Panel.Children.Add(ipv6RangeBox);

        ipv6Toggle.IsCheckedChanged += (_, _) => ipv6Panel.IsVisible = ipv6Toggle.IsChecked == true;

        var errorText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(CreateFieldBlock(l10n.GetString("ContainerFieldName"), nameBox));
        form.Children.Add(CreateFieldBlock(l10n.GetString("ContainerFieldSubnet"), subnetBox));
        form.Children.Add(CreateFieldBlock(l10n.GetString("ContainerFieldGateway"), gatewayBox));
        form.Children.Add(CreateFieldBlock(l10n.GetString("ContainerFieldIpRange"), rangeBox));
        form.Children.Add(optionsCard);
        form.Children.Add(ipv6Panel);
        form.Children.Add(errorText);

        var created = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("ContainerCreateNetworkModalTitle"),
            form,
            width: 520,
            height: 520,
            primaryLabel: l10n.GetString("ContainerActionCreateNetwork"),
            onPrimary: async () =>
            {
                var name = (nameBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(name))
                {
                    errorText.Text = l10n.GetString("ContainerNetNameRequired");
                    errorText.IsVisible = true;
                    return false;
                }

                var confirm = await DialogHelper.ShowConfirmAsync(
                    owner,
                    l10n.GetString("ContainerCreateNetworkConfirmTitle"),
                    l10n.Format("ContainerCreateNetworkConfirmMessage", name),
                    l10n.GetString("ActionConfirm"),
                    l10n.GetString("ActionCancel"));
                if (!confirm) return false;

                errorText.IsVisible = false;
                try
                {
                    var req = new DockerNetworkCreateRequest(
                        Name: name,
                        EnableIpv6: ipv6Toggle.IsChecked == true,
                        DisableMasquerade: disableMasqToggle.IsChecked == true,
                        Subnet: NullIfBlank(subnetBox.Text),
                        IpRange: NullIfBlank(rangeBox.Text),
                        Gateway: NullIfBlank(gatewayBox.Text),
                        Ipv6Subnet: ipv6Toggle.IsChecked == true ? NullIfBlank(ipv6SubnetBox.Text) : null,
                        Ipv6IpRange: ipv6Toggle.IsChecked == true ? NullIfBlank(ipv6RangeBox.Text) : null,
                        Ipv6Gateway: ipv6Toggle.IsChecked == true ? NullIfBlank(ipv6GatewayBox.Text) : null);

                    var result = await AppRuntimeServices.Current.ContainerRepository.CreateNetworkAsync(
                        _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, req);
                    ReportMutationResult(result, "ContainerNetworkCreatedToast");
                    return result.Status is MutationResultStatus.ConfirmedSuccess or MutationResultStatus.SubmittedButUnverified;
                }
                catch (Exception ex)
                {
                    errorText.Text = l10n.GetErrorMessage(ex);
                    errorText.IsVisible = true;
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (created)
        {
            await LoadCurrentPaneAsync();
        }
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? FormatContainerStartedAt(string? rawStartedAt)
    {
        if (string.IsNullOrWhiteSpace(rawStartedAt))
        {
            return null;
        }

        if (DateTimeOffset.TryParse(rawStartedAt.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dto))
        {
            if (dto.Year <= 1)
            {
                return null;
            }

            return dto.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.CurrentCulture);
        }

        return rawStartedAt.Trim();
    }

    private static string LocalizeRestartPolicy(string? rawPolicy, LocalizationService l10n, string fallback)
    {
        if (string.IsNullOrWhiteSpace(rawPolicy))
        {
            return fallback;
        }

        return rawPolicy.Trim().ToLowerInvariant() switch
        {
            "always" => l10n.GetString("ContainerRestartAlways"),
            "unless-stopped" or "unless_stopped" => l10n.GetString("ContainerRestartUnlessStopped"),
            "on-failure" or "on_failure" => l10n.GetString("ContainerRestartOnFailure"),
            "no" or "none" => l10n.GetString("ContainerRestartNo"),
            _ => rawPolicy.Trim(),
        };
    }

    private static StackPanel CreateDetailSection(string title)
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            FontWeight = FontWeight.SemiBold,
        });
        return panel;
    }

    private static void AddKeyValueRow(StackPanel section, string key, string value)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("150,*"),
            ColumnSpacing = 10,
        };
        var k = new TextBlock
        {
            Text = key,
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        k.Classes.Add("mac-muted");
        var v = new SelectableTextBlock
        {
            Text = value,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
        };
        Grid.SetColumn(k, 0);
        Grid.SetColumn(v, 1);
        grid.Children.Add(k);
        grid.Children.Add(v);
        section.Children.Add(grid);
    }

    private static TextBlock CreateMutedLine(string text)
    {
        var tb = new TextBlock { Text = text, FontSize = 12 };
        tb.Classes.Add("mac-muted");
        return tb;
    }

    private static StackPanel CreateFieldBlock(string label, Control input)
    {
        var block = new StackPanel { Spacing = 4 };
        block.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.SemiBold });
        block.Children.Add(input);
        return block;
    }
}
