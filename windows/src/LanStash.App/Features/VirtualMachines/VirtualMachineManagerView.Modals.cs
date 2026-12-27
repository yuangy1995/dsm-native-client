using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Domain.Common;
using LanStash.Domain.Features.VirtualMachines;

namespace LanStash.App.Features.VirtualMachines;

/// <summary>
/// VMM 各类交互弹窗：创建虚拟机向导、编辑基础设置（KiB->MiB）、隔离控制台会话说明、网络增改与映像导入。
/// </summary>
public sealed partial class VirtualMachineManagerView
{
    private sealed record PickerOption(string Id, string Label)
    {
        public override string ToString() => Label;
    }

    private async void CreateVmButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;
        var repo = AppRuntimeServices.Current.VirtualMachineRepository;
        var p = _workspace.ActiveConnectionProfile;
        var c = _workspace.Capabilities;
        var s = _workspace.Session;

        IReadOnlyList<VmStorageItem> storages;
        IReadOnlyList<VmNetworkItem> networks;
        IReadOnlyList<VmImageItem> images;
        try
        {
            storages = await repo.ListStoragesAsync(p, c, s);
            networks = await repo.ListNetworksAsync(p, c, s);
            images = await repo.ListImagesAsync(p, c, s);
        }
        catch (Exception ex)
        {
            NotifyUser(l10n.GetErrorMessage(ex), ToastKind.Error);
            return;
        }

        if (storages.Count == 0 || networks.Count == 0)
        {
            NotifyUser(l10n.GetString("VmmCreateMissingStorageOrNetwork"), ToastKind.Warning);
            return;
        }

        var nameBox = new TextBox { PlaceholderText = l10n.GetString("VmmCreateNamePlaceholder") };
        nameBox.Classes.Add("mac-input");
        AutomationProperties.SetAutomationId(nameBox, "VmmCreateNameBox");

        var descBox = new TextBox { PlaceholderText = l10n.GetString("VmmCreateDescPlaceholder") };
        descBox.Classes.Add("mac-input");

        var vcpuInput = new NumericUpDown { Minimum = 1, Maximum = 64, Value = 2, Increment = 1, FormatString = "0" };
        var vramInput = new NumericUpDown { Minimum = 256, Maximum = 131072, Value = 2048, Increment = 256, FormatString = "0" };
        var diskInput = new NumericUpDown { Minimum = 4096, Maximum = 4194304, Value = 32768, Increment = 1024, FormatString = "0" };

        var storageCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = storages.Select(st => new PickerOption(st.StorageId, $"{st.Name} ({DisplayFormatters.FormatBytes(st.SizeBytes)})")).ToList(),
            SelectedIndex = 0,
        };

        var networkCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = networks.Select(n => new PickerOption(n.NetworkId, n.Name)).ToList(),
            SelectedIndex = 0,
        };

        var isoOptions = new List<PickerOption> { new(string.Empty, l10n.GetString("VmmCreateNoIsoOption")) };
        isoOptions.AddRange(images
            .Where(static i => string.Equals(i.ImageType, "iso", StringComparison.OrdinalIgnoreCase))
            .Select(i => new PickerOption(i.ImageId, i.Name)));
        var isoCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = isoOptions,
            SelectedIndex = 0,
        };

        var (firmwareCard, firmwareHost) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("VmmCreateFirmwareSectionTitle"));
        var uefiToggle = SettingsFormBuilder.AddToggleRow(firmwareHost, l10n.GetString("VmmCreateUseUefiCheck"), isChecked: false);
        SettingsFormBuilder.FinalizeRows(firmwareHost);
        var errorText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldName"), nameBox));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldDescription"), descBox));
        form.Children.Add(CreateTwoColumnFields(
            l10n.GetString("VmmFieldVcpuCount"), vcpuInput,
            l10n.GetString("VmmFieldVramMiB"), vramInput));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldDiskSizeMiB"), diskInput));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldStorage"), storageCombo));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldNetwork"), networkCombo));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldIsoImage"), isoCombo));
        form.Children.Add(firmwareCard);
        form.Children.Add(errorText);

        var created = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("VmmCreateModalTitle"),
            form,
            width: 540,
            height: 580,
            primaryLabel: l10n.GetString("VmmActionCreateVm"),
            onPrimary: async () =>
            {
                var name = (nameBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(name))
                {
                    errorText.Text = l10n.GetString("VmmValidationNameRequired");
                    errorText.IsVisible = true;
                    return false;
                }

                var storageOpt = storageCombo.SelectedItem as PickerOption;
                var netOpt = networkCombo.SelectedItem as PickerOption;
                if (storageOpt is null || netOpt is null)
                {
                    errorText.Text = l10n.GetString("VmmCreateMissingStorageOrNetwork");
                    errorText.IsVisible = true;
                    return false;
                }

                var confirm = await DialogHelper.ShowConfirmAsync(
                    owner,
                    l10n.GetString("VmmCreateConfirmTitle"),
                    l10n.Format("VmmCreateConfirmMessage", name, (int)(vcpuInput.Value ?? 2), (long)(vramInput.Value ?? 2048)),
                    l10n.GetString("ActionConfirm"),
                    l10n.GetString("ActionCancel"));
                if (!confirm) return false;

                errorText.IsVisible = false;
                try
                {
                    var isoOpt = isoCombo.SelectedItem as PickerOption;
                    var request = new VirtualMachineCreateRequest(
                        Name: name,
                        Description: (descBox.Text ?? string.Empty).Trim(),
                        StorageId: storageOpt.Id,
                        VcpuNum: (int)(vcpuInput.Value ?? 2),
                        VramSizeMiB: (long)(vramInput.Value ?? 2048),
                        DiskSizeMiB: (long)(diskInput.Value ?? 32768),
                        NetworkId: netOpt.Id,
                        IsoImageId: string.IsNullOrEmpty(isoOpt?.Id) ? null : isoOpt.Id,
                        UseUefi: uefiToggle.IsChecked == true);

                    var (_, result) = await repo.CreateGuestAsync(p, c, s, request);
                    ReportMutationResult(result, "VmmCreatedSuccessToast");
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

    private async Task ShowEditVmModalAsync(VirtualMachineItem item)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;
        var repo = AppRuntimeServices.Current.VirtualMachineRepository;
        var p = _workspace.ActiveConnectionProfile;
        var c = _workspace.Capabilities;
        var s = _workspace.Session;

        VirtualMachineSettings current;
        try
        {
            current = await repo.GetGuestSettingsAsync(p, c, s, item.GuestId);
        }
        catch (Exception ex)
        {
            NotifyUser(l10n.GetErrorMessage(ex), ToastKind.Error);
            return;
        }

        var nameBox = new TextBox { Text = current.Name };
        nameBox.Classes.Add("mac-input");

        var descBox = new TextBox { Text = current.Description };
        descBox.Classes.Add("mac-input");

        var vcpuInput = new NumericUpDown { Minimum = 1, Maximum = 64, Value = Math.Max(1, current.VcpuNum), Increment = 1, FormatString = "0" };
        var weightInput = new NumericUpDown { Minimum = 1, Maximum = 100, Value = Math.Clamp(current.CpuWeight > 0 ? current.CpuWeight : 50, 1, 100), Increment = 1, FormatString = "0" };
        // get_setting 返回 KiB，领域模型已换算为 VramSizeMiB，写回 UpdateGuestSettingsAsync 严格按 MiB 提交。
        var vramMiB = Math.Max(256, current.VramSizeMiB > 0 ? current.VramSizeMiB : item.VramSizeMb);
        var vramInput = new NumericUpDown { Minimum = 256, Maximum = 131072, Value = vramMiB, Increment = 256, FormatString = "0" };

        var autorunOptions = new List<PickerOption>
        {
            new("0", l10n.GetString("VmmAutorunOff")),
            new("1", l10n.GetString("VmmAutorunLastState")),
            new("2", l10n.GetString("VmmAutorunAlways")),
        };
        var autorunCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = autorunOptions,
            SelectedIndex = Math.Clamp(current.Autorun, 0, 2),
        };

        var initialKb = string.Equals(current.KeyboardLayout, "Default", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : current.KeyboardLayout;
        var kbBox = new TextBox
        {
            Text = initialKb,
            PlaceholderText = l10n.GetString("VmmKeyboardDefault"),
        };
        kbBox.Classes.Add("mac-input");

        var errorText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldName"), nameBox));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldDescription"), descBox));
        form.Children.Add(CreateTwoColumnFields(
            l10n.GetString("VmmFieldVcpuCount"), vcpuInput,
            l10n.GetString("VmmFieldCpuWeight"), weightInput));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldVramMiB"), vramInput));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldAutorun"), autorunCombo));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldKeyboard"), kbBox));
        form.Children.Add(errorText);

        var updated = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.Format("VmmEditModalTitle", item.Name),
            form,
            width: 520,
            height: 520,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                var name = (nameBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(name))
                {
                    errorText.Text = l10n.GetString("VmmValidationNameRequired");
                    errorText.IsVisible = true;
                    return false;
                }

                var confirm = await DialogHelper.ShowConfirmAsync(
                    owner,
                    l10n.GetString("VmmEditConfirmTitle"),
                    l10n.Format("VmmEditConfirmMessage", name),
                    l10n.GetString("ActionSave"),
                    l10n.GetString("ActionCancel"));
                if (!confirm) return false;

                errorText.IsVisible = false;
                try
                {
                    var autorunIndex = Math.Clamp(autorunCombo.SelectedIndex, 0, 2);
                    var req = new VirtualMachineEditRequest(
                        GuestId: item.GuestId,
                        Name: name,
                        Description: (descBox.Text ?? string.Empty).Trim(),
                        Autorun: autorunIndex,
                        VcpuNum: (int)(vcpuInput.Value ?? current.VcpuNum),
                        CpuWeight: (int)(weightInput.Value ?? 50),
                        VramSizeMiB: (long)(vramInput.Value ?? vramMiB),
                        KeyboardLayout: string.IsNullOrWhiteSpace(kbBox.Text) ? "Default" : kbBox.Text.Trim());

                    var result = await repo.UpdateGuestSettingsAsync(p, c, s, req);
                    ReportMutationResult(result, "VmmEditSuccessToast");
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

        if (updated)
        {
            await LoadCurrentPaneAsync();
        }
    }

    private async Task ShowConsoleModalAsync(VirtualMachineItem item)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;

        VmmConsoleSession sessionInfo;
        try
        {
            sessionInfo = await AppRuntimeServices.Current.VirtualMachineRepository.GetConsoleSessionAsync(
                _workspace.ActiveConnectionProfile, _workspace.Capabilities, _workspace.Session, item.GuestId);
        }
        catch (AppErrorException ex) when (ex.SafeMessageKey == "ErrorVmConsoleRequiresRunning")
        {
            NotifyUser(l10n.GetString("VmmConsoleRequiresRunningError"), ToastKind.Warning);
            return;
        }
        catch (Exception ex)
        {
            NotifyUser(l10n.GetErrorMessage(ex), ToastKind.Error);
            return;
        }

        // 安全底线：严禁将 Cookie/SID/SynoToken 拼接到 URL 中；仅使用干净的同源 HTTPS noVNC 导航地址。
        var body = new StackPanel { Spacing = 10 };

        var noticeBanner = new Border { Classes = { "mac-banner-info" }, Padding = new Thickness(12, 8) };
        noticeBanner.Child = new TextBlock
        {
            Text = l10n.GetString("VmmConsoleIsolationNotice"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
        };
        body.Children.Add(noticeBanner);

        var (sessionCard, sessionHost) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("VmmConsoleSessionSectionTitle"));
        SettingsFormBuilder.AddKvRow(sessionHost, l10n.GetString("VmmFieldName"), sessionInfo.GuestName);
        SettingsFormBuilder.AddKvRow(
            sessionHost,
            l10n.GetString("VmmFieldKeyboard"),
            string.Equals(sessionInfo.KeyboardLayout, "Default", StringComparison.OrdinalIgnoreCase)
                ? l10n.GetString("VmmKeyboardDefault")
                : sessionInfo.KeyboardLayout);
        SettingsFormBuilder.AddKvRow(sessionHost, l10n.GetString("VmmConsoleOriginLabel"), sessionInfo.NavigationUri.GetLeftPart(UriPartial.Authority));
        SettingsFormBuilder.AddKvRow(sessionHost, l10n.GetString("VmmConsoleStatusLabel"), l10n.GetString("VmmConsoleSessionReady"));
        SettingsFormBuilder.AddKvRow(
            sessionHost,
            l10n.GetString("VmmConsoleSecurityPolicyLabel"),
            l10n.Format(
                "VmmConsoleSecurityLimitsSummary",
                VmmConsoleSecurityRules.MaxHtmlBytes / (1024 * 1024),
                VmmConsoleSecurityRules.MaxStaticAssetBytes / (1024 * 1024),
                VmmConsoleSecurityRules.MaxLocaleBytes / (1024 * 1024)));
        SettingsFormBuilder.FinalizeRows(sessionHost);
        body.Children.Add(sessionCard);

        var copyUrlBtn = new Button
        {
            Classes = { "mac-secondary" },
            MinHeight = 26,
            Padding = new Thickness(10, 3),
            FontSize = 12,
            Content = l10n.GetString("VmmConsoleCopyUrlButton"),
        };
        AutomationProperties.SetAutomationId(copyUrlBtn, "VmmConsoleCopyUrlButton");
        copyUrlBtn.Click += async (_, _) =>
        {
            if (owner.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(sessionInfo.NavigationUri.AbsoluteUri);
                NotifyUser(l10n.GetString("ActionCopied"), ToastKind.Success);
            }
        };

        var endpointHeader = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var endpointLabel = new TextBlock
        {
            Text = l10n.GetString("VmmConsoleEndpointLabel"),
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(endpointLabel, 0);
        Grid.SetColumn(copyUrlBtn, 1);
        endpointHeader.Children.Add(endpointLabel);
        endpointHeader.Children.Add(copyUrlBtn);

        var endpointBox = new Border { Classes = { "mac-code-box" }, Padding = new Thickness(10, 7) };
        endpointBox.Child = new SelectableTextBlock
        {
            Text = sessionInfo.NavigationUri.GetLeftPart(UriPartial.Path),
            FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
        };

        var endpointSection = new StackPanel { Spacing = 5 };
        endpointSection.Children.Add(endpointHeader);
        endpointSection.Children.Add(endpointBox);
        body.Children.Add(endpointSection);

        // 将主操作固定在弹窗底部操作栏，避免被内容滚动区域折叠遮挡；复制地址紧贴路径展示区，首屏全部可见。
        await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.Format("VmmConsoleModalTitle", item.Name),
            body,
            width: 600,
            height: 540,
            primaryLabel: l10n.GetString("VmmConsoleOpenInBrowserButton"),
            onPrimary: () =>
            {
                // 仅允许打开已校验的纯 HTTPS noVNC 导航 URL（不含 SID/Cookie/SynoToken 查询参数）。
                var cleanOrigin = new Uri(sessionInfo.NavigationUri.GetLeftPart(UriPartial.Authority));
                if (!VmmConsoleSecurityRules.IsSecureOrigin(cleanOrigin) ||
                    !VmmConsoleSecurityRules.AllowsNavigation(sessionInfo.NavigationUri, sessionInfo.NavigationUri))
                {
                    return Task.FromResult(false);
                }

                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = sessionInfo.NavigationUri.AbsoluteUri,
                        UseShellExecute = true,
                    });
                }
                catch
                {
                    NotifyUser(l10n.GetString("VmmConsoleOpenBrowserFailedToast"), ToastKind.Warning);
                }

                return Task.FromResult(false);
            },
            closeLabel: l10n.GetString("ActionClose"));
    }

    private void CreateNetworkButton_Click(object? sender, RoutedEventArgs e) =>
        _ = ShowUpsertNetworkModalAsync(existing: null);

    private async Task ShowUpsertNetworkModalAsync(VmNetworkItem? existing)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;
        var repo = AppRuntimeServices.Current.VirtualMachineRepository;
        var p = _workspace.ActiveConnectionProfile;
        var c = _workspace.Capabilities;
        var s = _workspace.Session;

        var nameBox = new TextBox
        {
            Text = existing?.Name ?? string.Empty,
            PlaceholderText = l10n.GetString("VmmNetworkNamePlaceholder"),
        };
        nameBox.Classes.Add("mac-input");

        var typeOptions = new List<PickerOption>
        {
            new("external", l10n.GetString("VmmNetworkTypeExternal")),
            new("private", l10n.GetString("VmmNetworkTypePrivate")),
        };
        var typeCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = typeOptions,
            SelectedIndex = string.Equals(existing?.Type, "private", StringComparison.OrdinalIgnoreCase) ? 1 : 0,
            IsEnabled = existing is null,
        };

        var vlanInput = new NumericUpDown
        {
            Minimum = 0,
            Maximum = 4094,
            Value = existing?.VlanId ?? 0,
            Increment = 1,
            FormatString = "0",
        };

        var errorText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldName"), nameBox));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldNetworkType"), typeCombo));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldVlanOptional"), vlanInput));
        form.Children.Add(errorText);

        var isEdit = existing is not null;
        var saved = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString(isEdit ? "VmmEditNetworkModalTitle" : "VmmCreateNetworkModalTitle"),
            form,
            width: 480,
            height: 360,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                var name = (nameBox.Text ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(name))
                {
                    errorText.Text = l10n.GetString("VmmValidationNameRequired");
                    errorText.IsVisible = true;
                    return false;
                }

                var confirm = await DialogHelper.ShowConfirmAsync(
                    owner,
                    l10n.GetString(isEdit ? "VmmEditNetworkConfirmTitle" : "VmmCreateNetworkConfirmTitle"),
                    l10n.Format(isEdit ? "VmmEditNetworkConfirmMessage" : "VmmCreateNetworkConfirmMessage", name),
                    l10n.GetString("ActionConfirm"),
                    l10n.GetString("ActionCancel"));
                if (!confirm) return false;

                errorText.IsVisible = false;
                try
                {
                    var selectedType = (typeCombo.SelectedItem as PickerOption)?.Id ?? "external";
                    var vlan = (int)(vlanInput.Value ?? 0);
                    var req = new VmNetworkUpsertRequest(
                        Name: name,
                        Type: selectedType,
                        NetworkId: existing?.NetworkId,
                        HostId: existing?.HostId,
                        VlanId: vlan > 0 ? vlan : null);

                    var result = isEdit
                        ? await repo.UpdateNetworkAsync(p, c, s, req)
                        : await repo.CreateNetworkAsync(p, c, s, req);
                    ReportMutationResult(result, isEdit ? "VmmNetworkUpdatedToast" : "VmmNetworkCreatedToast");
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

        if (saved)
        {
            await LoadCurrentPaneAsync();
        }
    }

    private async void ImportImageButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_workspace is null || ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;
        var repo = AppRuntimeServices.Current.VirtualMachineRepository;
        var p = _workspace.ActiveConnectionProfile;
        var c = _workspace.Capabilities;
        var s = _workspace.Session;

        IReadOnlyList<VmStorageItem> storages;
        try
        {
            storages = await repo.ListStoragesAsync(p, c, s);
        }
        catch (Exception ex)
        {
            NotifyUser(l10n.GetErrorMessage(ex), ToastKind.Error);
            return;
        }

        if (storages.Count == 0)
        {
            NotifyUser(l10n.GetString("VmmStoragesEmptyState"), ToastKind.Warning);
            return;
        }

        var nameBox = new TextBox { PlaceholderText = l10n.GetString("VmmImageNamePlaceholder") };
        nameBox.Classes.Add("mac-input");

        var typeOptions = new List<PickerOption>
        {
            new("iso", l10n.GetString("VmmImageTypeIso")),
            new("disk", l10n.GetString("VmmImageTypeDisk")),
        };
        var typeCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = typeOptions,
            SelectedIndex = 0,
        };

        var pathBox = new TextBox { PlaceholderText = l10n.GetString("VmmImageSourcePathPlaceholder") };
        pathBox.Classes.Add("mac-input");

        var storageCombo = new ComboBox
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = storages.Select(st => new PickerOption(st.StorageId, st.Name)).ToList(),
            SelectedIndex = 0,
        };

        var errorText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        var form = new StackPanel { Spacing = 10 };
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldName"), nameBox));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldImageType"), typeCombo));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldNasSourcePath"), pathBox));
        form.Children.Add(CreateFieldBlock(l10n.GetString("VmmFieldStorage"), storageCombo));
        form.Children.Add(errorText);

        var imported = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString("VmmImportImageModalTitle"),
            form,
            width: 520,
            height: 440,
            primaryLabel: l10n.GetString("VmmActionImportImage"),
            onPrimary: async () =>
            {
                var name = (nameBox.Text ?? string.Empty).Trim();
                var sourcePath = (pathBox.Text ?? string.Empty).Trim();
                var storageOpt = storageCombo.SelectedItem as PickerOption;
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(sourcePath) || storageOpt is null)
                {
                    errorText.Text = l10n.GetString("VmmImportImageFieldsRequired");
                    errorText.IsVisible = true;
                    return false;
                }

                var confirm = await DialogHelper.ShowConfirmAsync(
                    owner,
                    l10n.GetString("VmmImportImageConfirmTitle"),
                    l10n.Format("VmmImportImageConfirmMessage", name, sourcePath),
                    l10n.GetString("ActionConfirm"),
                    l10n.GetString("ActionCancel"));
                if (!confirm) return false;

                errorText.IsVisible = false;
                try
                {
                    var selectedType = (typeCombo.SelectedItem as PickerOption)?.Id ?? "iso";
                    var (_, result) = await repo.ImportImageAsync(
                        p, c, s,
                        new VmImageImportRequest(name, selectedType, sourcePath, [storageOpt.Id]));
                    ReportMutationResult(result, "VmmImageImportedToast");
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

        if (imported)
        {
            await LoadCurrentPaneAsync();
        }
    }

    private static StackPanel CreateFieldBlock(string label, Control input)
    {
        var block = new StackPanel { Spacing = 4 };
        block.Children.Add(new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeight.SemiBold });
        block.Children.Add(input);
        return block;
    }

    private static Grid CreateTwoColumnFields(string label1, Control input1, string label2, Control input2)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 12 };
        var left = CreateFieldBlock(label1, input1);
        var right = CreateFieldBlock(label2, input2);
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }
}
