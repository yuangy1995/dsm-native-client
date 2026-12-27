using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using LanStash.App.Common;
using LanStash.App.Localization;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.NasAdmin;

namespace LanStash.App.Features.NasAdmin;

/// <summary>
/// NAS 管理 11 个系统配置读写页面：
/// ZRAM、文件服务、终端、网络与代理、以太网接口、硬件与电源、电源计划、远程访问、安全防护、区域与时间、动态 DNS。
/// 全部页面均采用 <see cref="SettingsFormBuilder"/> 全宽分组设置卡片 + 水平开关/紧凑数值控件 + 底部右对齐操作条，
/// 全部写操作均具备二次确认与防连点锁，全部界面文案通过 LocalizationService 本地化。
/// </summary>
public sealed partial class NasAdminView
{
    private sealed record AdminComboOption(string Value, string Label)
    {
        public override string ToString() => Label;
    }

    private string _powerScheduleFilter = "All";
    private List<NasPowerScheduleEntry> _powerScheduleDraft = [];
    private bool _powerScheduleEditable;

    private void ShowDynamicSettingsContent(params Control[] sections)
    {
        DynamicSettingsHost.Children.Clear();
        foreach (var section in sections)
        {
            DynamicSettingsHost.Children.Add(section);
        }

        HideAllPanels();
        DynamicSettingsScroll.IsVisible = true;
    }

    // ---- 4. 内存压缩 (ZRAM) ----

    private async Task LoadZramPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var zram = await repo.GetZramSettingsAsync(p, c, s);
        if (generation != _loadGeneration) return;

        var l10n = LocalizationService.Current;
        var (card, rows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminTabZram"));
        var enableToggle = SettingsFormBuilder.AddToggleRow(
            rows,
            l10n.GetString("AdminZramEnableLabel"),
            zram.Enabled ?? false);

        // DSM 未返回压缩算法时隐藏该行，不展示“未知”。
        if (zram.Algorithm != NasZramAlgorithm.Unknown)
        {
            var algoLabel = zram.Algorithm switch
            {
                NasZramAlgorithm.Lz4 => l10n.GetString("AdminZramAlgoLz4"),
                NasZramAlgorithm.Lzo => l10n.GetString("AdminZramAlgoLzo"),
                NasZramAlgorithm.Zstd => l10n.GetString("AdminZramAlgoZstd"),
                _ => string.Empty,
            };
            if (!string.IsNullOrEmpty(algoLabel))
            {
                SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminZramAlgorithmLabel"), algoLabel);
            }
        }

        if (zram.ConfiguredBytes is > 0)
        {
            SettingsFormBuilder.AddKvRow(
                rows,
                l10n.GetString("AdminZramSizeLabel"),
                DisplayFormatters.FormatBytes(zram.ConfiguredBytes.Value));
        }

        SettingsFormBuilder.FinalizeRows(rows);

        var saveBtn = CreateSaveButton("AdminZramSaveButton", async () =>
        {
            if (ResolveHostWindow() is not { } owner) return;
            var desired = enableToggle.IsChecked == true;
            var ok = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminSaveSettingsConfirmTitle"),
                l10n.GetString("AdminZramSaveConfirmMessage"),
                l10n.GetString("ActionSave"),
                l10n.GetString("ActionCancel"));
            if (!ok) return;

            await RunAdminMutationAsync(
                () => repo.SaveZramSettingsAsync(p, c, s, desired),
                "AdminSettingsSavedToast");
        });

        var sections = new List<Control> { card };
        if (zram.NeedsReboot == true)
        {
            var banner = new Border { Classes = { "mac-banner-warning" } };
            banner.Child = new TextBlock
            {
                Text = l10n.GetString("AdminZramRebootNotice"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            };
            sections.Add(banner);
        }

        sections.Add(SettingsFormBuilder.CreateActionBar(saveBtn));
        ShowDynamicSettingsContent(sections.ToArray());
    }

    // ---- 5. 文件服务 ----

    private async Task LoadFileServicesPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var fs = await repo.GetFileServicesSettingsAsync(p, c, s);
        if (generation != _loadGeneration) return;

        var l10n = LocalizationService.Current;
        var portUnit = l10n.GetString("AdminUnitPort");

        var (smbCard, smbRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminFileServSmbSection"));
        var smbToggle = SettingsFormBuilder.AddToggleRow(smbRows, l10n.GetString("AdminFileServEnableSmb"), fs.SmbEnabled ?? false);
        var workgroupBox = CreateInputBox(fs.SmbWorkgroup, l10n.GetString("AdminFileServWorkgroupPlaceholder"));
        SettingsFormBuilder.AddTextRow(smbRows, l10n.GetString("AdminFileServWorkgroupLabel"), workgroupBox);
        var nfsToggle = SettingsFormBuilder.AddToggleRow(smbRows, l10n.GetString("AdminFileServEnableNfs"), fs.NfsEnabled ?? false);
        SettingsFormBuilder.FinalizeRows(smbRows);

        void SyncSmbControls() => workgroupBox.IsEnabled = smbToggle.IsChecked == true;
        smbToggle.IsCheckedChanged += (_, _) => SyncSmbControls();
        SyncSmbControls();

        var (ftpCard, ftpRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminFileServFtpSection"));
        var ftpToggle = SettingsFormBuilder.AddToggleRow(ftpRows, l10n.GetString("AdminFileServEnableFtp"), fs.FtpEnabled ?? false);
        var ftpsToggle = SettingsFormBuilder.AddToggleRow(ftpRows, l10n.GetString("AdminFileServEnableFtps"), fs.FtpsEnabled ?? false);
        var ftpPortInput = SettingsFormBuilder.AddNumberRow(
            ftpRows, l10n.GetString("AdminFileServFtpPortLabel"), Math.Clamp(fs.FtpPort ?? 21, 1, 65535), 1m, 65535m, 1m, portUnit);
        var sftpToggle = SettingsFormBuilder.AddToggleRow(ftpRows, l10n.GetString("AdminFileServEnableSftp"), fs.SftpEnabled ?? false);
        var sftpPortInput = SettingsFormBuilder.AddNumberRow(
            ftpRows, l10n.GetString("AdminFileServSftpPortLabel"), Math.Clamp(fs.SftpPort ?? 22, 1, 65535), 1m, 65535m, 1m, portUnit);
        SettingsFormBuilder.FinalizeRows(ftpRows);

        void SyncFtpControls()
        {
            ftpPortInput.IsEnabled = ftpToggle.IsChecked == true || ftpsToggle.IsChecked == true;
            sftpPortInput.IsEnabled = sftpToggle.IsChecked == true;
        }

        ftpToggle.IsCheckedChanged += (_, _) => SyncFtpControls();
        ftpsToggle.IsCheckedChanged += (_, _) => SyncFtpControls();
        sftpToggle.IsCheckedChanged += (_, _) => SyncFtpControls();
        SyncFtpControls();

        var (discCard, discRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminFileServDiscoverySection"));
        var ssdpToggle = SettingsFormBuilder.AddToggleRow(discRows, l10n.GetString("AdminFileServEnableSsdp"), fs.SsdpEnabled ?? false);
        var bonjourToggle = SettingsFormBuilder.AddToggleRow(discRows, l10n.GetString("AdminFileServEnableBonjour"), fs.BonjourEnabled ?? false);
        var tmToggle = SettingsFormBuilder.AddToggleRow(discRows, l10n.GetString("AdminFileServEnableTimeMachine"), fs.TimeMachineEnabled ?? false);
        SettingsFormBuilder.FinalizeRows(discRows);

        var (webCard, webRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminFileServWebPortsSection"));
        var httpPortInput = SettingsFormBuilder.AddNumberRow(
            webRows, l10n.GetString("AdminFileServHttpPortLabel"), Math.Clamp(fs.DsmHttpPort ?? 5000, 1, 65535), 1m, 65535m, 1m, portUnit);
        var httpsPortInput = SettingsFormBuilder.AddNumberRow(
            webRows, l10n.GetString("AdminFileServHttpsPortLabel"), Math.Clamp(fs.DsmHttpsPort ?? 5001, 1, 65535), 1m, 65535m, 1m, portUnit);
        SettingsFormBuilder.FinalizeRows(webRows);

        var saveBtn = CreateSaveButton("AdminFileServSaveButton", async () =>
        {
            if (ResolveHostWindow() is not { } owner) return;
            var ok = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminSaveSettingsConfirmTitle"),
                l10n.GetString("AdminFileServSaveConfirmMessage"),
                l10n.GetString("ActionSave"),
                l10n.GetString("ActionCancel"));
            if (!ok) return;

            var update = new NasFileServicesUpdate(
                SmbEnabled: fs.SmbEnabled is not null ? smbToggle.IsChecked == true : null,
                SmbWorkgroup: fs.SmbEnabled is not null ? (workgroupBox.Text ?? string.Empty).Trim() : null,
                NfsEnabled: fs.NfsEnabled is not null ? nfsToggle.IsChecked == true : null,
                FtpEnabled: fs.FtpEnabled is not null ? ftpToggle.IsChecked == true : null,
                FtpsEnabled: fs.FtpsEnabled is not null ? ftpsToggle.IsChecked == true : null,
                FtpPort: fs.FtpPort is not null ? (int)(ftpPortInput.Value ?? 21) : null,
                SftpEnabled: fs.SftpEnabled is not null ? sftpToggle.IsChecked == true : null,
                SftpPort: fs.SftpPort is not null ? (int)(sftpPortInput.Value ?? 22) : null,
                SsdpEnabled: fs.SsdpEnabled is not null ? ssdpToggle.IsChecked == true : null,
                BonjourEnabled: fs.BonjourEnabled is not null ? bonjourToggle.IsChecked == true : null,
                TimeMachineEnabled: fs.TimeMachineEnabled is not null ? tmToggle.IsChecked == true : null,
                DsmHttpPort: fs.DsmHttpPort is not null ? (int)(httpPortInput.Value ?? 5000) : null,
                DsmHttpsPort: fs.DsmHttpsPort is not null ? (int)(httpsPortInput.Value ?? 5001) : null);

            await RunAdminMutationAsync(() => repo.SaveFileServicesSettingsAsync(p, c, s, update), "AdminSettingsSavedToast");
        });

        ShowDynamicSettingsContent(smbCard, ftpCard, discCard, webCard, SettingsFormBuilder.CreateActionBar(saveBtn));
    }

    // ---- 6. 终端机 (SSH / Telnet) ----

    private async Task LoadTerminalPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var term = await repo.GetTerminalSettingsAsync(p, c, s);
        if (generation != _loadGeneration) return;

        var l10n = LocalizationService.Current;
        var (card, rows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("NasAdminTabTerminal.Content"));
        var sshToggle = SettingsFormBuilder.AddToggleRow(rows, l10n.GetString("AdminTerminalEnableSsh"), term.SshEnabled);
        var sshPortInput = SettingsFormBuilder.AddNumberRow(
            rows,
            l10n.GetString("AdminTerminalSshPortLabel"),
            Math.Clamp(term.SshPort > 0 ? term.SshPort : 22, 1, 65535),
            1m,
            65535m,
            1m,
            l10n.GetString("AdminUnitPort"));
        var telnetToggle = SettingsFormBuilder.AddToggleRow(rows, l10n.GetString("AdminTerminalEnableTelnet"), term.TelnetEnabled);
        SettingsFormBuilder.FinalizeRows(rows);

        void SyncSshControls() => sshPortInput.IsEnabled = sshToggle.IsChecked == true;
        sshToggle.IsCheckedChanged += (_, _) => SyncSshControls();
        SyncSshControls();

        var saveBtn = CreateSaveButton("AdminTerminalSaveButton", async () =>
        {
            if (ResolveHostWindow() is not { } owner) return;
            var ok = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminSaveSettingsConfirmTitle"),
                l10n.GetString("AdminTerminalSaveConfirmMessage"),
                l10n.GetString("ActionSave"),
                l10n.GetString("ActionCancel"));
            if (!ok) return;

            var desired = new NasTerminalSettings(
                SshEnabled: sshToggle.IsChecked == true,
                SshPort: (int)(sshPortInput.Value ?? 22),
                TelnetEnabled: telnetToggle.IsChecked == true);
            await RunAdminMutationAsync(() => repo.SaveTerminalSettingsAsync(p, c, s, desired), "AdminSettingsSavedToast");
        });

        ShowDynamicSettingsContent(card, SettingsFormBuilder.CreateActionBar(saveBtn));
    }

    // ---- 7. 网络与代理 ----

    private async Task LoadNetworkProxyPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var net = await repo.GetNetworkSettingsAsync(p, c, s);
        if (generation != _loadGeneration) return;

        var l10n = LocalizationService.Current;
        var portUnit = l10n.GetString("AdminUnitPort");

        var (baseCard, baseRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminNetworkBasicSection"));
        SettingsFormBuilder.AddKvRow(baseRows, l10n.GetString("AdminNetworkHostnameLabel"), string.IsNullOrWhiteSpace(net.ServerName) ? "—" : net.ServerName);
        SettingsFormBuilder.AddKvRow(baseRows, l10n.GetString("AdminNetworkGatewayLabel"), string.IsNullOrWhiteSpace(net.Gateway) ? "—" : net.Gateway);
        SettingsFormBuilder.AddKvRow(baseRows, l10n.GetString("AdminNetworkDnsPrimaryLabel"), string.IsNullOrWhiteSpace(net.DnsPrimary) ? "—" : net.DnsPrimary);
        SettingsFormBuilder.AddKvRow(baseRows, l10n.GetString("AdminNetworkDnsSecondaryLabel"), string.IsNullOrWhiteSpace(net.DnsSecondary) ? "—" : net.DnsSecondary);
        SettingsFormBuilder.FinalizeRows(baseRows);

        var (proxyCard, proxyRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminNetworkProxySection"));
        var proxyToggle = SettingsFormBuilder.AddToggleRow(proxyRows, l10n.GetString("AdminNetworkProxyEnable"), net.ProxyEnabled);
        var httpHostBox = CreateInputBox(net.HttpProxyHost, l10n.GetString("AdminNetworkProxyHostPlaceholder"));
        SettingsFormBuilder.AddTextRow(proxyRows, l10n.GetString("AdminNetworkHttpProxyHostLabel"), httpHostBox, inputWidth: 280);
        var httpPortInput = SettingsFormBuilder.AddNumberRow(
            proxyRows, l10n.GetString("AdminNetworkHttpProxyPortLabel"), net.HttpProxyPort is > 0 ? Math.Clamp(net.HttpProxyPort.Value, 0, 65535) : 0, 0m, 65535m, 1m, portUnit);
        var httpsHostBox = CreateInputBox(net.HttpsProxyHost, l10n.GetString("AdminNetworkProxyHostPlaceholder"));
        SettingsFormBuilder.AddTextRow(proxyRows, l10n.GetString("AdminNetworkHttpsProxyHostLabel"), httpsHostBox, inputWidth: 280);
        var httpsPortInput = SettingsFormBuilder.AddNumberRow(
            proxyRows, l10n.GetString("AdminNetworkHttpsProxyPortLabel"), net.HttpsProxyPort is > 0 ? Math.Clamp(net.HttpsProxyPort.Value, 0, 65535) : 0, 0m, 65535m, 1m, portUnit);
        var authToggle = SettingsFormBuilder.AddToggleRow(proxyRows, l10n.GetString("AdminNetworkProxyAuthEnable"), net.ProxyAuthEnabled);
        var userBox = CreateInputBox(net.ProxyUsername, l10n.GetString("AdminFieldUsername"));
        SettingsFormBuilder.AddTextRow(proxyRows, l10n.GetString("AdminFieldUsername"), userBox, inputWidth: 240);
        var pwdBox = CreatePasswordBox(l10n.GetString("AdminPasswordLeaveBlankPlaceholder"));
        SettingsFormBuilder.AddTextRow(proxyRows, l10n.GetString("AdminFieldPassword"), pwdBox, inputWidth: 240);
        var bypassToggle = SettingsFormBuilder.AddToggleRow(proxyRows, l10n.GetString("AdminNetworkProxyBypassLocal"), net.BypassLocal);
        SettingsFormBuilder.FinalizeRows(proxyRows);

        void SyncProxyControls()
        {
            var on = proxyToggle.IsChecked == true;
            httpHostBox.IsEnabled = on;
            httpPortInput.IsEnabled = on;
            httpsHostBox.IsEnabled = on;
            httpsPortInput.IsEnabled = on;
            authToggle.IsEnabled = on;
            bypassToggle.IsEnabled = on;
            var authOn = on && authToggle.IsChecked == true;
            userBox.IsEnabled = authOn;
            pwdBox.IsEnabled = authOn;
        }

        proxyToggle.IsCheckedChanged += (_, _) => SyncProxyControls();
        authToggle.IsCheckedChanged += (_, _) => SyncProxyControls();
        SyncProxyControls();

        var saveBtn = CreateSaveButton("AdminNetworkProxySaveButton", async () =>
        {
            if (ResolveHostWindow() is not { } owner) return;
            var ok = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminSaveSettingsConfirmTitle"),
                l10n.GetString("AdminNetworkProxySaveConfirmMessage"),
                l10n.GetString("ActionSave"),
                l10n.GetString("ActionCancel"));
            if (!ok) return;

            var httpPortVal = (int)(httpPortInput.Value ?? 0);
            var httpsPortVal = (int)(httpsPortInput.Value ?? 0);
            var desired = new NasProxyUpdate(
                ProxyEnabled: proxyToggle.IsChecked == true,
                HttpProxyHost: (httpHostBox.Text ?? string.Empty).Trim(),
                HttpProxyPort: httpPortVal > 0 ? httpPortVal : null,
                HttpsProxyHost: (httpsHostBox.Text ?? string.Empty).Trim(),
                HttpsProxyPort: httpsPortVal > 0 ? httpsPortVal : null,
                ProxyAuthEnabled: authToggle.IsChecked == true,
                ProxyUsername: string.IsNullOrWhiteSpace(userBox.Text) ? null : userBox.Text.Trim(),
                ProxyPassword: string.IsNullOrEmpty(pwdBox.Text) ? null : pwdBox.Text,
                BypassLocal: bypassToggle.IsChecked == true);

            await RunAdminMutationAsync(() => repo.SaveNetworkProxySettingsAsync(p, c, s, desired), "AdminSettingsSavedToast");
        });

        ShowDynamicSettingsContent(baseCard, proxyCard, SettingsFormBuilder.CreateActionBar(saveBtn));
    }

    // ---- 8. 以太网接口（兼容 eth* 与 ovs_eth*） ----

    private async Task LoadInterfacesPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var interfaces = await repo.ListEthernetInterfacesAsync(p, c, s);
        if (generation != _loadGeneration) return;

        if (interfaces.Count == 0)
        {
            ShowEmpty();
            return;
        }

        var l10n = LocalizationService.Current;
        var controls = new List<Control>();

        foreach (var iface in interfaces)
        {
            var accessory = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                VerticalAlignment = VerticalAlignment.Center,
            };
            accessory.Children.Add(CreateStatusBadge(
                l10n.GetString(iface.DhcpEnabled ? "AdminInterfaceModeDhcp" : "AdminInterfaceModeStatic"),
                "admin-badge-neutral"));
            accessory.Children.Add(CreateStatusBadge(
                LocalizeHealthStatus(iface.Status),
                ResolveHealthBadgeClass(iface.Status)));

            var editBtn = new Button
            {
                Content = l10n.GetString("AdminActionEdit"),
                IsEnabled = NasEthernetSettingsRules.SafeId(iface.Id),
            };
            editBtn.Classes.Add("mac-secondary");
            var captured = iface;
            editBtn.Click += (_, _) => _ = ShowEditInterfaceModalAsync(repo, p, c, s, captured);
            accessory.Children.Add(editBtn);

            var (card, rows) = SettingsFormBuilder.CreateSectionCard(iface.Id, headerAccessory: accessory);
            SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInterfaceIpLabel"), string.IsNullOrWhiteSpace(iface.IpAddress) ? "—" : iface.IpAddress);
            SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInterfaceMaskLabel"), string.IsNullOrWhiteSpace(iface.SubnetMask) ? "—" : iface.SubnetMask);
            SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminNetworkGatewayLabel"), string.IsNullOrWhiteSpace(iface.Gateway) ? "—" : iface.Gateway);
            SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInterfaceMacLabel"), string.IsNullOrWhiteSpace(iface.MacAddress) ? "—" : iface.MacAddress);
            if (iface.SpeedMbps > 0)
            {
                SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInterfaceSpeedLabel"), l10n.Format("AdminInterfaceSpeedMbpsFormat", iface.SpeedMbps));
            }

            if (iface.Mtu is > 0)
            {
                SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminInterfaceMtuLabel"), iface.Mtu.Value.ToString(CultureInfo.InvariantCulture));
            }

            SettingsFormBuilder.FinalizeRows(rows);
            controls.Add(card);
        }

        ShowDynamicSettingsContent(controls.ToArray());
    }

    private async Task ShowEditInterfaceModalAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, NasEthernetInterface iface)
    {
        if (ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;

        var warnBanner = new Border { Classes = { "mac-banner-warning" } };
        warnBanner.Child = new TextBlock
        {
            Text = l10n.GetString("AdminInterfaceSafetyWarning"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
        };

        var (netCard, netRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminInterfaceModalNetworkSection"));
        var dhcpToggle = SettingsFormBuilder.AddToggleRow(netRows, l10n.GetString("AdminInterfaceUseDhcp"), iface.DhcpEnabled);
        var defaultGwToggle = SettingsFormBuilder.AddToggleRow(netRows, l10n.GetString("AdminInterfaceDefaultGateway"), iface.IsDefaultGateway ?? false);
        var ipBox = CreateInputBox(iface.IpAddress ?? string.Empty, l10n.GetString("AdminInterfaceIpPlaceholder"));
        var maskBox = CreateInputBox(iface.SubnetMask ?? "255.255.255.0", l10n.GetString("AdminInterfaceMaskPlaceholder"));
        var gwBox = CreateInputBox(iface.Gateway ?? string.Empty, l10n.GetString("AdminInterfaceGatewayPlaceholder"));
        var dnsBox = CreateInputBox(iface.Dns ?? string.Empty, l10n.GetString("AdminInterfaceDnsPlaceholder"));
        SettingsFormBuilder.AddTextRow(netRows, l10n.GetString("AdminInterfaceIpLabel"), ipBox, inputWidth: 230);
        SettingsFormBuilder.AddTextRow(netRows, l10n.GetString("AdminInterfaceMaskLabel"), maskBox, inputWidth: 230);
        SettingsFormBuilder.AddTextRow(netRows, l10n.GetString("AdminNetworkGatewayLabel"), gwBox, inputWidth: 230);
        SettingsFormBuilder.AddTextRow(netRows, l10n.GetString("AdminInterfaceDnsLabel"), dnsBox, inputWidth: 230);
        SettingsFormBuilder.FinalizeRows(netRows);

        var (vlanCard, vlanRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminInterfaceModalVlanSection"));
        var mtuInput = SettingsFormBuilder.AddNumberRow(vlanRows, l10n.GetString("AdminInterfaceMtuLabel"), Math.Clamp(iface.Mtu ?? 1500, 576, 9000), 576m, 9000m, 1m);
        var vlanToggle = SettingsFormBuilder.AddToggleRow(vlanRows, l10n.GetString("AdminInterfaceEnableVlan"), iface.VlanEnabled ?? false);
        var vlanInput = SettingsFormBuilder.AddNumberRow(vlanRows, l10n.GetString("AdminInterfaceVlanIdLabel"), Math.Clamp(iface.VlanId ?? 1, 1, 4094), 1m, 4094m, 1m);
        SettingsFormBuilder.FinalizeRows(vlanRows);

        void SyncStaticEnabled()
        {
            var isStatic = dhcpToggle.IsChecked != true;
            ipBox.IsEnabled = isStatic;
            maskBox.IsEnabled = isStatic;
            gwBox.IsEnabled = isStatic;
            dnsBox.IsEnabled = isStatic;
            vlanInput.IsEnabled = vlanToggle.IsChecked == true;
        }

        dhcpToggle.IsCheckedChanged += (_, _) => SyncStaticEnabled();
        vlanToggle.IsCheckedChanged += (_, _) => SyncStaticEnabled();
        SyncStaticEnabled();

        var errText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        var form = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 8, 8) };
        form.Children.Add(warnBanner);
        form.Children.Add(netCard);
        form.Children.Add(vlanCard);
        form.Children.Add(errText);

        var saved = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.Format("AdminInterfaceEditModalTitle", iface.Id),
            form,
            width: 560,
            height: 600,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                var candidate = new NasEthernetInterface(
                    Id: iface.Id,
                    IpAddress: (ipBox.Text ?? string.Empty).Trim(),
                    SubnetMask: (maskBox.Text ?? string.Empty).Trim(),
                    Gateway: (gwBox.Text ?? string.Empty).Trim(),
                    MacAddress: iface.MacAddress,
                    SpeedMbps: iface.SpeedMbps,
                    DhcpEnabled: dhcpToggle.IsChecked == true,
                    IsDefaultGateway: defaultGwToggle.IsChecked == true,
                    Mtu: (int)(mtuInput.Value ?? 1500),
                    VlanEnabled: vlanToggle.IsChecked == true,
                    VlanId: vlanToggle.IsChecked == true ? (int)(vlanInput.Value ?? 1) : null,
                    Dns: (dnsBox.Text ?? string.Empty).Trim(),
                    Status: iface.Status);

                if (!NasEthernetSettingsRules.IsValid(candidate))
                {
                    errText.Text = l10n.GetString("AdminInterfaceValidationError");
                    errText.IsVisible = true;
                    return false;
                }

                var confirm = await DialogHelper.ShowConfirmAsync(
                    owner,
                    l10n.GetString("AdminInterfaceConfirmTitle"),
                    l10n.Format("AdminInterfaceConfirmMessage", iface.Id),
                    l10n.GetString("ActionSave"),
                    l10n.GetString("ActionCancel"),
                    isDestructive: true);
                if (!confirm) return false;

                errText.IsVisible = false;
                try
                {
                    var res = await repo.SaveEthernetInterfaceAsync(p, c, s, candidate);
                    ReportAdminMutationResult(res, "AdminSettingsSavedToast");
                    return res.Status is MutationResultStatus.ConfirmedSuccess or MutationResultStatus.SubmittedButUnverified;
                }
                catch (Exception ex)
                {
                    errText.Text = l10n.GetErrorMessage(ex);
                    errText.IsVisible = true;
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (saved)
        {
            await LoadActivePaneAsync();
        }
    }

    // ---- 9. 硬件与电源 ----

    private async Task LoadHardwarePageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var hw = await repo.GetHardwarePowerSettingsAsync(p, c, s);
        if (generation != _loadGeneration) return;

        var l10n = LocalizationService.Current;
        var minUnit = l10n.GetString("AdminUnitMinutes");
        var secUnit = l10n.GetString("AdminUnitSeconds");

        var (generalCard, generalRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminHardwareGeneralSection"));
        var beepFanToggle = SettingsFormBuilder.AddToggleRow(generalRows, l10n.GetString("AdminHardwareBeepFanFail"), hw.BeepOnFanFail ?? false);
        var beepVolToggle = SettingsFormBuilder.AddToggleRow(generalRows, l10n.GetString("AdminHardwareBeepVolumeCrash"), hw.BeepOnVolumeCrash ?? false);
        var fanOptions = new List<AdminComboOption>
        {
            new("1", l10n.GetString("AdminHardwareFanFull")),
            new("2", l10n.GetString("AdminHardwareFanCool")),
            new("3", l10n.GetString("AdminHardwareFanQuiet")),
        };
        var fanCombo = new ComboBox
        {
            ItemsSource = fanOptions,
            SelectedIndex = Math.Clamp((hw.FanSpeedMode ?? 2) - 1, 0, 2),
        };
        SettingsFormBuilder.AddComboRow(generalRows, l10n.GetString("AdminHardwareFanSpeedLabel"), fanCombo);
        var ledInput = SettingsFormBuilder.AddNumberRow(
            generalRows,
            l10n.GetString("AdminHardwareLedBrightnessLabel"),
            Math.Clamp(hw.LedBrightness ?? 4, 0, 4),
            0m,
            4m,
            1m,
            l10n.GetString("AdminHardwareLedLevelUnit"));
        var powerRecToggle = SettingsFormBuilder.AddToggleRow(generalRows, l10n.GetString("AdminHardwarePowerRecovery"), hw.PowerRecoveryEnabled ?? false);
        SettingsFormBuilder.FinalizeRows(generalRows);

        var (hibCard, hibRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminHardwareHibernationSection"));
        var hdIdleInput = SettingsFormBuilder.AddNumberRow(
            hibRows,
            l10n.GetString("AdminHardwareHdIdleTitle"),
            Math.Clamp(hw.InternalHdIdleMinutes ?? 0, 0, 300),
            0m,
            300m,
            5m,
            minUnit,
            l10n.GetString("AdminHardwareHdIdleDesc"));
        var usbIdleInput = SettingsFormBuilder.AddNumberRow(
            hibRows,
            l10n.GetString("AdminHardwareUsbIdleTitle"),
            Math.Clamp(hw.UsbIdleMinutes ?? 0, 0, 300),
            0m,
            300m,
            5m,
            minUnit,
            l10n.GetString("AdminHardwareHdIdleDesc"));
        var sataDeepToggle = SettingsFormBuilder.AddToggleRow(hibRows, l10n.GetString("AdminHardwareSataDeepSleep"), hw.SataDeepSleep ?? false);
        var eunitDeepToggle = SettingsFormBuilder.AddToggleRow(hibRows, l10n.GetString("AdminHardwareEunitDeepSleep"), hw.EunitDeepSleep ?? false);
        var hibLogToggle = SettingsFormBuilder.AddToggleRow(hibRows, l10n.GetString("AdminHardwareHibernationLog"), hw.EnableHibernationLog ?? false);
        var ignoreNbToggle = SettingsFormBuilder.AddToggleRow(hibRows, l10n.GetString("AdminHardwareIgnoreNetbios"), hw.IgnoreNetbiosBroadcast ?? false);
        var autoOffToggle = SettingsFormBuilder.AddToggleRow(hibRows, l10n.GetString("AdminHardwareAutoPoweroff"), hw.AutoPoweroffEnabled ?? false);
        SettingsFormBuilder.FinalizeRows(hibRows);

        var (upsCard, upsRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminHardwareUpsSection"));
        var upsToggle = SettingsFormBuilder.AddToggleRow(upsRows, l10n.GetString("AdminHardwareUpsEnable"), hw.UpsEnabled ?? false);
        var upsDelayInput = SettingsFormBuilder.AddNumberRow(
            upsRows,
            l10n.GetString("AdminHardwareUpsDelayTitle"),
            Math.Clamp(hw.UpsDelaySeconds ?? 0, 0, 3600),
            0m,
            3600m,
            30m,
            secUnit);

        void SyncUpsControls() => upsDelayInput.IsEnabled = upsToggle.IsChecked == true;
        upsToggle.IsCheckedChanged += (_, _) => SyncUpsControls();
        SyncUpsControls();

        // UPS 未启用或未接入电池时展示“未连接”，避免误显示 0% 电量。
        var upsConnected = hw.UpsEnabled == true &&
                           (hw.UpsBatteryCharge is > 0 || hw.UpsRuntimeSeconds is > 0);
        if (upsConnected && hw.UpsBatteryCharge is { } charge)
        {
            SettingsFormBuilder.AddKvRow(upsRows, l10n.GetString("AdminHardwareUpsBatteryLabel"), $"{charge}%");
        }
        else
        {
            SettingsFormBuilder.AddKvRow(upsRows, l10n.GetString("AdminHardwareUpsBatteryLabel"), l10n.GetString("AdminHardwareUpsNotConnected"));
        }

        if (upsConnected && hw.UpsRuntimeSeconds is > 0)
        {
            SettingsFormBuilder.AddKvRow(upsRows, l10n.GetString("AdminHardwareUpsRuntimeLabel"), DisplayFormatters.FormatDuration(hw.UpsRuntimeSeconds));
        }

        SettingsFormBuilder.FinalizeRows(upsRows);

        var saveBtn = CreateSaveButton("AdminHardwareSaveButton", async () =>
        {
            if (ResolveHostWindow() is not { } owner) return;
            var ok = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminSaveSettingsConfirmTitle"),
                l10n.GetString("AdminHardwareSaveConfirmMessage"),
                l10n.GetString("ActionSave"),
                l10n.GetString("ActionCancel"));
            if (!ok) return;

            var fanModeVal = fanCombo.SelectedIndex + 1;
            var update = new NasHardwarePowerUpdate(
                BeepOnFanFail: hw.BeepOnFanFail is not null ? beepFanToggle.IsChecked == true : null,
                BeepOnVolumeCrash: hw.BeepOnVolumeCrash is not null ? beepVolToggle.IsChecked == true : null,
                FanSpeedMode: hw.FanSpeedMode is not null ? fanModeVal : null,
                InternalHdIdleMinutes: hw.InternalHdIdleMinutes is not null ? (int)(hdIdleInput.Value ?? 0) : null,
                UsbIdleMinutes: hw.UsbIdleMinutes is not null ? (int)(usbIdleInput.Value ?? 0) : null,
                SataDeepSleep: hw.SataDeepSleep is not null ? sataDeepToggle.IsChecked == true : null,
                EunitDeepSleep: hw.EunitDeepSleep is not null ? eunitDeepToggle.IsChecked == true : null,
                EnableHibernationLog: hw.EnableHibernationLog is not null ? hibLogToggle.IsChecked == true : null,
                IgnoreNetbiosBroadcast: hw.IgnoreNetbiosBroadcast is not null ? ignoreNbToggle.IsChecked == true : null,
                AutoPoweroffEnabled: hw.AutoPoweroffEnabled is not null ? autoOffToggle.IsChecked == true : null,
                LedBrightness: hw.LedBrightness is not null ? (int)(ledInput.Value ?? 4) : null,
                PowerRecoveryEnabled: hw.PowerRecoveryEnabled is not null ? powerRecToggle.IsChecked == true : null,
                UpsEnabled: hw.UpsEnabled is not null ? upsToggle.IsChecked == true : null,
                UpsMode: hw.UpsMode,
                UpsDelaySeconds: hw.UpsDelaySeconds is not null ? (int)(upsDelayInput.Value ?? 0) : null);

            await RunAdminMutationAsync(() => repo.SaveHardwarePowerSettingsAsync(p, c, s, update), "AdminSettingsSavedToast");
        });

        ShowDynamicSettingsContent(generalCard, hibCard, upsCard, SettingsFormBuilder.CreateActionBar(saveBtn));
    }

    // ---- 10. 电源计划 ----

    private async Task LoadPowerSchedulePageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var snapshot = await repo.GetPowerScheduleAsync(p, c, s);
        if (generation != _loadGeneration) return;

        _powerScheduleDraft = snapshot.Entries.ToList();
        _powerScheduleEditable = snapshot.Editable;
        RenderPowerScheduleView(repo, p, c, s);
    }

    private void RenderPowerScheduleView(INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s)
    {
        var l10n = LocalizationService.Current;
        var controls = new List<Control>();

        // 筛选胶囊居左、操作按钮居右，全宽拉伸分离，不再拥挤粘贴。
        var toolbar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var filterPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var (tag, key) in new[] { ("All", "AdminFilterAll"), ("Enabled", "AdminStatusEnabled"), ("Disabled", "AdminStatusDisabled") })
        {
            var pill = new Button { Content = l10n.GetString(key) };
            pill.Classes.Add("mac-pill");
            pill.Classes.Set("active", _powerScheduleFilter == tag);
            var capturedTag = tag;
            pill.Click += (_, _) =>
            {
                _powerScheduleFilter = capturedTag;
                RenderPowerScheduleView(repo, p, c, s);
            };
            filterPanel.Children.Add(pill);
        }

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var addBtn = new Button { Content = l10n.GetString("AdminPowerScheduleAddButton"), IsEnabled = _powerScheduleEditable };
        addBtn.Classes.Add("mac-secondary");
        addBtn.Click += (_, _) => _ = ShowPowerScheduleEntryModalAsync(repo, p, c, s, existing: null);

        var saveBtn = new Button { Content = l10n.GetString("ActionSave"), IsEnabled = _powerScheduleEditable };
        saveBtn.Classes.Add("mac-primary");
        saveBtn.Click += async (_, _) =>
        {
            if (ResolveHostWindow() is not { } owner) return;
            var ok = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminSaveSettingsConfirmTitle"),
                l10n.GetString("AdminPowerScheduleSaveConfirmMessage"),
                l10n.GetString("ActionSave"),
                l10n.GetString("ActionCancel"));
            if (!ok) return;

            await RunAdminMutationAsync(() => repo.SavePowerScheduleAsync(p, c, s, _powerScheduleDraft), "AdminSettingsSavedToast");
        };

        actions.Children.Add(addBtn);
        Grid.SetColumn(filterPanel, 0);
        Grid.SetColumn(actions, 1);
        toolbar.Children.Add(filterPanel);
        toolbar.Children.Add(actions);
        controls.Add(toolbar);

        if (!_powerScheduleEditable)
        {
            var notice = new Border { Classes = { "mac-banner-info" } };
            notice.Child = new TextBlock { Text = l10n.GetString("AdminPowerScheduleReadOnlyNotice"), FontSize = 12, TextWrapping = TextWrapping.Wrap };
            controls.Add(notice);
        }

        var filtered = _powerScheduleDraft.Where(e => _powerScheduleFilter switch
        {
            "Enabled" => e.Enabled,
            "Disabled" => !e.Enabled,
            _ => true,
        }).ToList();

        var (listCard, listRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminPowerScheduleRulesSection"));
        if (filtered.Count == 0)
        {
            var emptyText = new TextBlock
            {
                Text = l10n.GetString(_powerScheduleDraft.Count == 0 ? "AdminPowerScheduleEmpty" : "AdminFilteredEmptyState"),
                FontSize = 13,
            };
            emptyText.Classes.Add("mac-muted");
            var emptyRow = new Border { Child = emptyText, HorizontalAlignment = HorizontalAlignment.Stretch };
            emptyRow.Classes.Add("mac-settings-row");
            listRows.Children.Add(emptyRow);
        }
        else
        {
            foreach (var entry in filtered)
            {
                var actionText = l10n.GetString(entry.Action == NasPowerScheduleAction.Startup ? "AdminPowerActionStartup" : "AdminPowerActionShutdown");
                var timeText = $"{entry.Hour:D2}:{entry.Minute:D2}";
                var daysText = entry.Weekdays.Count == 7
                    ? l10n.GetString("AdminWeekdayEveryDay")
                    : string.Join(", ", entry.Weekdays.Select(FormatWeekday));

                var rowBtns = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                rowBtns.Children.Add(CreateStatusBadge(
                    l10n.GetString(entry.Enabled ? "AdminStatusEnabled" : "AdminStatusDisabled"),
                    entry.Enabled ? "admin-badge-success" : "admin-badge-neutral"));

                var captured = entry;
                var editBtn = new Button { Content = l10n.GetString("AdminActionEdit"), IsEnabled = _powerScheduleEditable };
                editBtn.Classes.Add("mac-secondary");
                editBtn.Click += (_, _) => _ = ShowPowerScheduleEntryModalAsync(repo, p, c, s, captured);

                var delBtn = new Button { Content = l10n.GetString("ActionDeleteButton.Content"), IsEnabled = _powerScheduleEditable };
                delBtn.Classes.Add("mac-danger");
                delBtn.Click += (_, _) =>
                {
                    _powerScheduleDraft.Remove(captured);
                    RenderPowerScheduleView(repo, p, c, s);
                };

                rowBtns.Children.Add(editBtn);
                rowBtns.Children.Add(delBtn);
                SettingsFormBuilder.AddCustomRow(listRows, $"{actionText}  ·  {timeText}", rowBtns, daysText);
            }
        }

        SettingsFormBuilder.FinalizeRows(listRows);
        controls.Add(listCard);
        controls.Add(SettingsFormBuilder.CreateActionBar(saveBtn));

        ShowDynamicSettingsContent(controls.ToArray());
    }

    private async Task ShowPowerScheduleEntryModalAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, NasPowerScheduleEntry? existing)
    {
        if (ResolveHostWindow() is not { } owner) return;
        var l10n = LocalizationService.Current;

        var actionOptions = new List<AdminComboOption>
        {
            new("Startup", l10n.GetString("AdminPowerActionStartup")),
            new("Shutdown", l10n.GetString("AdminPowerActionShutdown")),
        };
        var actionCombo = new ComboBox
        {
            ItemsSource = actionOptions,
            SelectedIndex = existing?.Action == NasPowerScheduleAction.Shutdown ? 1 : 0,
        };

        var dayChecks = new List<(DayOfWeek Day, CheckBox Check)>();
        var daysPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var chk = new CheckBox
            {
                Content = FormatWeekday(day),
                Margin = new Thickness(0, 0, 10, 4),
                IsChecked = existing is null || existing.Weekdays.Contains(day),
            };
            dayChecks.Add((day, chk));
            daysPanel.Children.Add(chk);
        }

        var (card, rows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminPowerScheduleRulesSection"));
        SettingsFormBuilder.AddComboRow(rows, l10n.GetString("AdminPowerScheduleActionLabel"), actionCombo);
        var enabledToggle = SettingsFormBuilder.AddToggleRow(rows, l10n.GetString("AdminStatusEnabled"), existing?.Enabled ?? true);
        var hourInput = SettingsFormBuilder.AddNumberRow(rows, l10n.GetString("AdminFieldHour"), existing?.Hour ?? 8, 0m, 23m, 1m, l10n.GetString("AdminUnitHour"));
        var minuteInput = SettingsFormBuilder.AddNumberRow(rows, l10n.GetString("AdminFieldMinute"), existing?.Minute ?? 0, 0m, 59m, 5m, l10n.GetString("AdminUnitMinutes"));
        SettingsFormBuilder.AddCustomRow(rows, l10n.GetString("AdminPowerScheduleWeekdaysLabel"), daysPanel);
        SettingsFormBuilder.FinalizeRows(rows);

        var form = new StackPanel { Spacing = 10, Margin = new Thickness(0, 0, 8, 8) };
        form.Children.Add(card);

        var accepted = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString(existing is null ? "AdminPowerScheduleAddModalTitle" : "AdminPowerScheduleEditModalTitle"),
            form,
            width: 520,
            height: 440,
            primaryLabel: l10n.GetString("ActionConfirm"),
            onPrimary: () =>
            {
                var selectedDays = dayChecks.Where(x => x.Check.IsChecked == true).Select(x => x.Day).ToArray();
                if (selectedDays.Length == 0) return Task.FromResult(false);

                var updatedEntry = new NasPowerScheduleEntry(
                    Id: existing?.Id ?? $"rule-{Guid.NewGuid():N}",
                    Action: actionCombo.SelectedIndex == 1 ? NasPowerScheduleAction.Shutdown : NasPowerScheduleAction.Startup,
                    Enabled: enabledToggle.IsChecked == true,
                    Hour: (int)(hourInput.Value ?? 0),
                    Minute: (int)(minuteInput.Value ?? 0),
                    Weekdays: selectedDays);

                if (existing is not null)
                {
                    var idx = _powerScheduleDraft.IndexOf(existing);
                    if (idx >= 0) _powerScheduleDraft[idx] = updatedEntry;
                }
                else
                {
                    _powerScheduleDraft.Add(updatedEntry);
                }

                return Task.FromResult(true);
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (accepted)
        {
            RenderPowerScheduleView(repo, p, c, s);
        }
    }

    // ---- 11. 远程访问 (QuickConnect / UPnP) ----

    private async Task LoadRemoteAccessPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var ra = await repo.GetRemoteAccessSettingsAsync(p, c, s);
        if (generation != _loadGeneration) return;

        var l10n = LocalizationService.Current;
        var (card, rows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminTabRemoteAccess"));
        var qcToggle = SettingsFormBuilder.AddToggleRow(rows, l10n.GetString("AdminRemoteEnableQuickConnect"), ra.QuickConnectEnabled ?? false);
        SettingsFormBuilder.AddKvRow(
            rows,
            l10n.GetString("AdminRemoteQuickConnectIdLabel"),
            string.IsNullOrWhiteSpace(ra.QuickConnectId) ? "—" : ra.QuickConnectId);
        var aliasBox = CreateInputBox(ra.ServerAlias, l10n.GetString("AdminRemoteAliasPlaceholder"));
        SettingsFormBuilder.AddTextRow(rows, l10n.GetString("AdminRemoteAliasLabel"), aliasBox);
        var relayToggle = SettingsFormBuilder.AddToggleRow(rows, l10n.GetString("AdminRemoteEnableRelay"), ra.RelayEnabled ?? false);
        var upnpToggle = SettingsFormBuilder.AddToggleRow(rows, l10n.GetString("AdminRemoteEnableUpnp"), ra.UpnpEnabled ?? false);
        SettingsFormBuilder.FinalizeRows(rows);

        var saveBtn = CreateSaveButton("AdminRemoteAccessSaveButton", async () =>
        {
            if (ResolveHostWindow() is not { } owner) return;
            var ok = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminSaveSettingsConfirmTitle"),
                l10n.GetString("AdminRemoteSaveConfirmMessage"),
                l10n.GetString("ActionSave"),
                l10n.GetString("ActionCancel"));
            if (!ok) return;

            var update = new NasRemoteAccessUpdate(
                QuickConnectEnabled: ra.QuickConnectEnabled is not null ? qcToggle.IsChecked == true : null,
                ServerAlias: ra.QuickConnectEnabled is not null ? (aliasBox.Text ?? string.Empty).Trim() : null,
                RelayEnabled: ra.RelayEnabled is not null ? relayToggle.IsChecked == true : null,
                UpnpEnabled: ra.UpnpEnabled is not null ? upnpToggle.IsChecked == true : null);

            await RunAdminMutationAsync(() => repo.SaveRemoteAccessSettingsAsync(p, c, s, update), "AdminSettingsSavedToast");
        });

        ShowDynamicSettingsContent(card, SettingsFormBuilder.CreateActionBar(saveBtn));
    }

    // ---- 12. 安全防护 (自动封锁 / DoS / 防火墙) ----

    private async Task LoadSecurityPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var sec = await repo.GetSecuritySettingsAsync(p, c, s);
        if (generation != _loadGeneration) return;

        var l10n = LocalizationService.Current;

        var (abCard, abRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminSecurityAutoBlockSection"));
        var abToggle = SettingsFormBuilder.AddToggleRow(abRows, l10n.GetString("AdminSecurityAutoBlockEnable"), sec.AutoBlockEnabled ?? false);
        var attemptsInput = SettingsFormBuilder.AddNumberRow(
            abRows, l10n.GetString("AdminSecurityAttemptsLabel"), Math.Clamp(sec.AutoBlockAttempts ?? 10, 1, 999), 1m, 999m, 1m, l10n.GetString("AdminUnitTimes"));
        var withinInput = SettingsFormBuilder.AddNumberRow(
            abRows, l10n.GetString("AdminSecurityWithinTitle"), Math.Clamp(sec.AutoBlockWithinMinutes ?? 5, 1, 1440), 1m, 1440m, 1m, l10n.GetString("AdminUnitMinutes"));
        var expToggle = SettingsFormBuilder.AddToggleRow(abRows, l10n.GetString("AdminSecurityAutoBlockExpireEnable"), sec.AutoBlockExpirationEnabled ?? false);
        var expDaysInput = SettingsFormBuilder.AddNumberRow(
            abRows, l10n.GetString("AdminSecurityExpireDaysTitle"), Math.Clamp(sec.AutoBlockExpireDays ?? 1, 1, 3650), 1m, 3650m, 1m, l10n.GetString("AdminUnitDays"));
        SettingsFormBuilder.FinalizeRows(abRows);

        void SyncAutoBlockControls()
        {
            var abOn = abToggle.IsChecked == true;
            attemptsInput.IsEnabled = abOn;
            withinInput.IsEnabled = abOn;
            expToggle.IsEnabled = abOn;
            expDaysInput.IsEnabled = abOn && expToggle.IsChecked == true;
        }

        abToggle.IsCheckedChanged += (_, _) => SyncAutoBlockControls();
        expToggle.IsCheckedChanged += (_, _) => SyncAutoBlockControls();
        SyncAutoBlockControls();

        var (dosCard, dosRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminSecurityDosSection"));
        var dosToggles = new List<(string Adapter, ToggleSwitch Toggle)>();
        if (sec.DosAdapters.Count == 0)
        {
            var none = new TextBlock { Text = l10n.GetString("NasAdminEmptyState"), FontSize = 12 };
            none.Classes.Add("mac-muted");
            var emptyRow = new Border { Child = none, HorizontalAlignment = HorizontalAlignment.Stretch };
            emptyRow.Classes.Add("mac-settings-row");
            dosRows.Children.Add(emptyRow);
        }
        else
        {
            foreach (var adapter in sec.DosAdapters)
            {
                var tgl = SettingsFormBuilder.AddToggleRow(
                    dosRows,
                    l10n.Format("AdminSecurityDosAdapterFormat", adapter.Adapter),
                    adapter.Enabled);
                dosToggles.Add((adapter.Adapter, tgl));
            }
        }

        SettingsFormBuilder.FinalizeRows(dosRows);

        var (fwCard, fwRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminSecurityFirewallSection"));
        var fwToggle = SettingsFormBuilder.AddToggleRow(fwRows, l10n.GetString("AdminSecurityFirewallEnable"), sec.FirewallEnabled ?? false);
        var fwProfileBox = CreateInputBox(sec.FirewallProfileName, l10n.GetString("AdminSecurityFirewallProfilePlaceholder"));
        SettingsFormBuilder.AddTextRow(fwRows, l10n.GetString("AdminSecurityFirewallProfileLabel"), fwProfileBox);
        var portCheckToggle = SettingsFormBuilder.AddToggleRow(fwRows, l10n.GetString("AdminSecurityPortCheckEnable"), sec.PortCheckEnabled ?? false);
        SettingsFormBuilder.FinalizeRows(fwRows);

        void SyncFwControls() => fwProfileBox.IsEnabled = fwToggle.IsChecked == true;
        fwToggle.IsCheckedChanged += (_, _) => SyncFwControls();
        SyncFwControls();

        var saveBtn = CreateSaveButton("AdminSecuritySaveButton", async () =>
        {
            if (ResolveHostWindow() is not { } owner) return;
            var ok = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminSaveSettingsConfirmTitle"),
                l10n.GetString("AdminSecuritySaveConfirmMessage"),
                l10n.GetString("ActionSave"),
                l10n.GetString("ActionCancel"),
                isDestructive: true);
            if (!ok) return;

            var dosList = dosToggles.Count > 0
                ? dosToggles.Select(x => new NasDosAdapterSetting(x.Adapter, x.Toggle.IsChecked == true)).ToArray()
                : null;
            var update = new NasSecurityUpdate(
                AutoBlockEnabled: sec.AutoBlockEnabled is not null ? abToggle.IsChecked == true : null,
                AutoBlockAttempts: sec.AutoBlockAttempts is not null ? (int)(attemptsInput.Value ?? 10) : null,
                AutoBlockWithinMinutes: sec.AutoBlockWithinMinutes is not null ? (int)(withinInput.Value ?? 5) : null,
                AutoBlockExpirationEnabled: sec.AutoBlockExpirationEnabled is not null ? expToggle.IsChecked == true : null,
                AutoBlockExpireDays: sec.AutoBlockExpireDays is not null ? (int)(expDaysInput.Value ?? 1) : null,
                DosAdapters: dosList,
                FirewallEnabled: sec.FirewallEnabled is not null ? fwToggle.IsChecked == true : null,
                FirewallProfileName: sec.FirewallEnabled is not null ? (fwProfileBox.Text ?? string.Empty).Trim() : null,
                PortCheckEnabled: sec.PortCheckEnabled is not null ? portCheckToggle.IsChecked == true : null);

            await RunAdminMutationAsync(() => repo.SaveSecuritySettingsAsync(p, c, s, update), "AdminSettingsSavedToast");
        });

        ShowDynamicSettingsContent(abCard, dosCard, fwCard, SettingsFormBuilder.CreateActionBar(saveBtn));
    }

    // ---- 13. 区域与时间 (NTP / 时区 / 立即同步) ----

    private async Task LoadRegionTimePageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var region = await repo.GetRegionTimeSettingsAsync(p, c, s);
        IReadOnlyList<NasTimezoneOption> zones;
        try
        {
            zones = await repo.ListTimezonesAsync(p, c, s);
        }
        catch
        {
            zones = [];
        }

        if (generation != _loadGeneration) return;

        var l10n = LocalizationService.Current;
        var (card, rows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminTabRegion"));

        var formattedTime = NasTimeFormatRules.FormatDsmDateTime(region.CurrentTimeText, region.Timestamp);
        if (!string.IsNullOrWhiteSpace(formattedTime))
        {
            SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminRegionCurrentTimeLabel"), formattedTime);
        }

        var ntpToggle = SettingsFormBuilder.AddToggleRow(rows, l10n.GetString("AdminRegionEnableNtp"), region.NtpEnabled);
        var serverBox = CreateInputBox(region.NtpServer, l10n.GetString("AdminRegionNtpServerPlaceholder"));
        SettingsFormBuilder.AddTextRow(rows, l10n.GetString("AdminRegionNtpServerLabel"), serverBox, inputWidth: 280);

        void SyncNtpControls() => serverBox.IsEnabled = ntpToggle.IsChecked == true;
        ntpToggle.IsCheckedChanged += (_, _) => SyncNtpControls();
        SyncNtpControls();

        ComboBox? tzCombo = null;
        TextBox? tzTextBox = null;
        if (zones.Count > 0)
        {
            var opts = zones.Select(z =>
            {
                var display = (z.Display ?? string.Empty).Trim();
                var offsetFormatted = NasTimeFormatRules.FormatTimezoneOffset(z.Offset);
                var hasEmbeddedOffset = display.Contains("GMT", StringComparison.OrdinalIgnoreCase) ||
                                        display.Contains("UTC", StringComparison.OrdinalIgnoreCase);
                var label = string.IsNullOrWhiteSpace(offsetFormatted) || hasEmbeddedOffset
                    ? display
                    : $"{display} ({offsetFormatted})";
                return new AdminComboOption(z.Value, label);
            }).ToList();
            var idx = opts.FindIndex(o => string.Equals(o.Value, region.Timezone, StringComparison.OrdinalIgnoreCase));
            var selectedIdx = idx >= 0 ? idx : 0;
            tzCombo = new ComboBox
            {
                ItemsSource = opts,
                SelectedIndex = selectedIdx,
                MinWidth = 340,
                MaxWidth = 480,
                ItemTemplate = new FuncDataTemplate<AdminComboOption>((opt, _) => new TextBlock
                {
                    Text = opt?.Label ?? string.Empty,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                }),
            };
            ToolTip.SetTip(tzCombo, opts[selectedIdx].Label);
            tzCombo.SelectionChanged += (_, _) =>
            {
                if (tzCombo.SelectedItem is AdminComboOption selected)
                {
                    ToolTip.SetTip(tzCombo, selected.Label);
                }
            };
            SettingsFormBuilder.AddComboRow(rows, l10n.GetString("AdminRegionTimezoneLabel"), tzCombo);
        }
        else
        {
            tzTextBox = CreateInputBox(region.Timezone, l10n.GetString("AdminRegionTimezonePlaceholder"));
            SettingsFormBuilder.AddTextRow(rows, l10n.GetString("AdminRegionTimezoneLabel"), tzTextBox, inputWidth: 280);
        }

        SettingsFormBuilder.FinalizeRows(rows);

        var syncNowBtn = new Button { Content = l10n.GetString("AdminRegionSyncNowButton") };
        syncNowBtn.Classes.Add("mac-secondary");
        AutomationProperties.SetAutomationId(syncNowBtn, "AdminRegionSyncNowButton");
        syncNowBtn.Click += async (_, _) =>
        {
            if (ResolveHostWindow() is not { } owner) return;
            var ok = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminRegionSyncConfirmTitle"),
                l10n.GetString("AdminRegionSyncConfirmMessage"),
                l10n.GetString("AdminRegionSyncNowButton"),
                l10n.GetString("ActionCancel"));
            if (!ok) return;

            await RunAdminMutationAsync(() => repo.SyncNtpNowAsync(p, c, s, (serverBox.Text ?? string.Empty).Trim()), "AdminRegionSyncSuccessToast");
        };

        var saveBtn = CreateSaveButton("AdminRegionSaveButton", async () =>
        {
            if (ResolveHostWindow() is not { } owner) return;
            var ok = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminSaveSettingsConfirmTitle"),
                l10n.GetString("AdminRegionSaveConfirmMessage"),
                l10n.GetString("ActionSave"),
                l10n.GetString("ActionCancel"));
            if (!ok) return;

            var chosenTz = tzCombo is not null
                ? (tzCombo.SelectedItem as AdminComboOption)?.Value ?? region.Timezone
                : (tzTextBox?.Text ?? string.Empty).Trim();
            var update = new NasRegionTimeUpdate(
                NtpEnabled: ntpToggle.IsChecked == true,
                NtpServer: (serverBox.Text ?? string.Empty).Trim(),
                Timezone: chosenTz);
            await RunAdminMutationAsync(() => repo.SaveRegionTimeSettingsAsync(p, c, s, update), "AdminSettingsSavedToast");
        });

        ShowDynamicSettingsContent(card, SettingsFormBuilder.CreateActionBar(syncNowBtn, saveBtn));
    }

    // ---- 14. 动态 DNS (DDNS + macOS 1.0.20 DdnsStatusKind 本地化状态徽章) ----

    private async Task LoadDdnsPageAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, int generation)
    {
        var records = await repo.ListDdnsRecordDetailsAsync(p, c, s);
        if (generation != _loadGeneration) return;

        var l10n = LocalizationService.Current;
        var controls = new List<Control>();

        var topBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        var hintBlock = new TextBlock
        {
            Text = l10n.GetString("AdminDdnsHeaderHint"),
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        hintBlock.Classes.Add("mac-muted");

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var updateIpBtn = new Button { Content = l10n.GetString("AdminDdnsUpdateIpNowButton") };
        updateIpBtn.Classes.Add("mac-secondary");
        updateIpBtn.Click += async (_, _) =>
        {
            if (ResolveHostWindow() is not { } owner) return;
            var ok = await DialogHelper.ShowConfirmAsync(
                owner,
                l10n.GetString("AdminDdnsUpdateIpConfirmTitle"),
                l10n.GetString("AdminDdnsUpdateIpConfirmMessage"),
                l10n.GetString("ActionConfirm"),
                l10n.GetString("ActionCancel"));
            if (!ok) return;

            await RunAdminMutationAsync(() => repo.UpdateDdnsIpNowAsync(p, c, s), "AdminDdnsIpUpdatedToast");
        };

        var addBtn = new Button { Content = l10n.GetString("AdminDdnsAddButton") };
        addBtn.Classes.Add("mac-primary");
        addBtn.Click += (_, _) => _ = ShowDdnsUpsertModalAsync(repo, p, c, s, existing: null);

        actions.Children.Add(updateIpBtn);
        actions.Children.Add(addBtn);
        Grid.SetColumn(hintBlock, 0);
        Grid.SetColumn(actions, 1);
        topBar.Children.Add(hintBlock);
        topBar.Children.Add(actions);
        controls.Add(topBar);

        if (records.Count == 0)
        {
            var (emptyCard, emptyRows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("NasAdminTabDdns.Content"));
            var empty = new TextBlock { Text = l10n.GetString("AdminDdnsEmptyState"), FontSize = 13 };
            empty.Classes.Add("mac-muted");
            var row = new Border { Child = empty, HorizontalAlignment = HorizontalAlignment.Stretch };
            row.Classes.Add("mac-settings-row");
            emptyRows.Children.Add(row);
            SettingsFormBuilder.FinalizeRows(emptyRows);
            controls.Add(emptyCard);
        }
        else
        {
            foreach (var rec in records)
            {
                var rowActions = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                rowActions.Children.Add(CreateDdnsStatusBadge(rec.StatusKind));

                var captured = rec;
                var editBtn = new Button { Content = l10n.GetString("AdminActionEdit") };
                editBtn.Classes.Add("mac-secondary");
                editBtn.Click += (_, _) => _ = ShowDdnsUpsertModalAsync(repo, p, c, s, captured);

                var delBtn = new Button { Content = l10n.GetString("ActionDeleteButton.Content") };
                delBtn.Classes.Add("mac-danger");
                delBtn.Click += async (_, _) =>
                {
                    if (ResolveHostWindow() is not { } owner) return;
                    var ok = await DialogHelper.ShowConfirmAsync(
                        owner,
                        l10n.GetString("AdminDdnsDeleteConfirmTitle"),
                        l10n.Format("AdminDdnsDeleteConfirmMessage", captured.Hostname),
                        l10n.GetString("ActionDelete"),
                        l10n.GetString("ActionCancel"),
                        isDestructive: true);
                    if (!ok) return;

                    await RunAdminMutationAsync(() => repo.DeleteDdnsRecordAsync(p, c, s, captured.ProviderId), "AdminDdnsDeletedToast");
                };

                rowActions.Children.Add(editBtn);
                rowActions.Children.Add(delBtn);

                var (card, rows) = SettingsFormBuilder.CreateSectionCard(rec.Hostname, headerAccessory: rowActions);
                SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminDdnsProviderLabel"), string.IsNullOrWhiteSpace(rec.ProviderId) ? "—" : rec.ProviderId);
                SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminDdnsExternalIpLabel"), string.IsNullOrWhiteSpace(rec.ExternalIp) ? "—" : rec.ExternalIp);
                if (!string.IsNullOrWhiteSpace(rec.LastUpdated))
                {
                    SettingsFormBuilder.AddKvRow(rows, l10n.GetString("AdminDdnsLastUpdatedLabel"), NasTimeFormatRules.FormatDsmDateTime(rec.LastUpdated));
                }

                SettingsFormBuilder.FinalizeRows(rows);
                controls.Add(card);
            }
        }

        ShowDynamicSettingsContent(controls.ToArray());
    }

    private static Control CreateDdnsStatusBadge(DdnsStatusKind kind)
    {
        var l10n = LocalizationService.Current;
        var (textKey, badgeClass) = kind switch
        {
            DdnsStatusKind.Normal => ("AdminDdnsStatusNormal", "admin-badge-success"),
            DdnsStatusKind.Updating => ("AdminDdnsStatusUpdating", "admin-badge-accent"),
            DdnsStatusKind.Disabled => ("AdminStatusDisabled", "admin-badge-neutral"),
            DdnsStatusKind.AuthError => ("AdminDdnsStatusAuthError", "admin-badge-danger"),
            DdnsStatusKind.NetworkError => ("AdminDdnsStatusNetworkError", "admin-badge-warning"),
            DdnsStatusKind.HostnameError => ("AdminDdnsStatusHostnameError", "admin-badge-danger"),
            DdnsStatusKind.Error => ("AdminDdnsStatusError", "admin-badge-danger"),
            _ => ("AdminUnknownValue", "admin-badge-neutral"),
        };

        var border = new Border { VerticalAlignment = VerticalAlignment.Center };
        border.Classes.Add(badgeClass);
        border.Child = new TextBlock { Text = l10n.GetString(textKey) };
        return border;
    }

    private async Task ShowDdnsUpsertModalAsync(
        INasAdminRepository repo, NasProfile p, CapabilitySet c, AuthSession s, NasDdnsRecord? existing)
    {
        if (ResolveHostWindow() is not { } owner || _isMutating) return;
        var l10n = LocalizationService.Current;

        IReadOnlyList<NasDdnsProvider> providers;
        try
        {
            providers = await repo.ListDdnsProvidersAsync(p, c, s);
        }
        catch
        {
            providers = [];
        }

        var (card, rows) = SettingsFormBuilder.CreateSectionCard(l10n.GetString("AdminDdnsModalAccountSection"));

        ComboBox? providerCombo = null;
        TextBox? providerBox = null;
        if (providers.Count > 0)
        {
            var opts = providers.Select(pr => new AdminComboOption(pr.Id, pr.Name)).ToList();
            var idx = existing is not null ? opts.FindIndex(o => string.Equals(o.Value, existing.ProviderId, StringComparison.OrdinalIgnoreCase)) : 0;
            providerCombo = new ComboBox
            {
                ItemsSource = opts,
                SelectedIndex = idx >= 0 ? idx : 0,
                IsEnabled = existing is null,
            };
            SettingsFormBuilder.AddComboRow(rows, l10n.GetString("AdminDdnsProviderLabel"), providerCombo);
        }
        else
        {
            providerBox = CreateInputBox(existing?.ProviderId ?? string.Empty, l10n.GetString("AdminDdnsProviderPlaceholder"));
            providerBox.IsEnabled = existing is null;
            SettingsFormBuilder.AddTextRow(rows, l10n.GetString("AdminDdnsProviderLabel"), providerBox, inputWidth: 240);
        }

        var hostBox = CreateInputBox(existing?.Hostname ?? string.Empty, l10n.GetString("AdminDdnsHostnamePlaceholder"));
        var userBox = CreateInputBox(existing?.Username ?? string.Empty, l10n.GetString("AdminFieldUsername"));
        // 严禁回显已保存的 DDNS 密码；编辑时留空表示保持原密码不变。
        var pwdBox = CreatePasswordBox(l10n.GetString(existing is null ? "AdminFieldPassword" : "AdminPasswordLeaveBlankPlaceholder"));
        SettingsFormBuilder.AddTextRow(rows, l10n.GetString("AdminDdnsHostnameLabel"), hostBox, inputWidth: 240);
        SettingsFormBuilder.AddTextRow(rows, l10n.GetString("AdminFieldUsername"), userBox, inputWidth: 240);
        SettingsFormBuilder.AddTextRow(rows, l10n.GetString("AdminFieldPassword"), pwdBox, inputWidth: 240);

        var enableToggle = SettingsFormBuilder.AddToggleRow(rows, l10n.GetString("AdminStatusEnabled"), existing?.Enabled ?? true);
        var heartbeatToggle = SettingsFormBuilder.AddToggleRow(rows, l10n.GetString("AdminDdnsEnableHeartbeat"), existing?.Heartbeat ?? false);
        SettingsFormBuilder.FinalizeRows(rows);

        var testStatusText = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, IsVisible = false };

        NasDdnsUpsertRequest BuildRequest()
        {
            var providerId = providerCombo is not null
                ? (providerCombo.SelectedItem as AdminComboOption)?.Value ?? string.Empty
                : (providerBox?.Text ?? string.Empty).Trim();
            return new NasDdnsUpsertRequest(
                ProviderId: providerId,
                Hostname: (hostBox.Text ?? string.Empty).Trim(),
                Username: (userBox.Text ?? string.Empty).Trim(),
                Password: string.IsNullOrEmpty(pwdBox.Text) ? null : pwdBox.Text,
                Enabled: enableToggle.IsChecked == true,
                Heartbeat: heartbeatToggle.IsChecked == true,
                ExistingRecordId: existing?.ProviderId);
        }

        var testBtn = new Button { Content = l10n.GetString("AdminDdnsTestButton"), HorizontalAlignment = HorizontalAlignment.Right };
        testBtn.Classes.Add("mac-secondary");
        testBtn.Click += async (_, _) =>
        {
            var req = BuildRequest();
            if (string.IsNullOrWhiteSpace(req.ProviderId) || string.IsNullOrWhiteSpace(req.Hostname))
            {
                testStatusText.Text = l10n.GetString("AdminDdnsRequiredFieldsError");
                testStatusText.IsVisible = true;
                return;
            }

            testBtn.IsEnabled = false;
            try
            {
                var res = await repo.TestDdnsRecordAsync(p, c, s, req);
                testStatusText.Text = res.Status == MutationResultStatus.ConfirmedSuccess
                    ? l10n.GetString("AdminDdnsTestSuccess")
                    : l10n.GetString("AdminDdnsTestFailed");
                testStatusText.IsVisible = true;
            }
            catch (Exception ex)
            {
                testStatusText.Text = l10n.GetErrorMessage(ex);
                testStatusText.IsVisible = true;
            }
            finally
            {
                testBtn.IsEnabled = true;
            }
        };

        var form = new StackPanel { Spacing = 12, Margin = new Thickness(0, 0, 8, 8) };
        form.Children.Add(card);
        form.Children.Add(SettingsFormBuilder.CreateActionBar(testBtn));
        form.Children.Add(testStatusText);

        var isEdit = existing is not null;
        var saved = await DialogHelper.ShowCustomContentAsync(
            owner,
            l10n.GetString(isEdit ? "AdminDdnsEditModalTitle" : "AdminDdnsAddModalTitle"),
            form,
            width: 540,
            height: 540,
            primaryLabel: l10n.GetString("ActionSave"),
            onPrimary: async () =>
            {
                var req = BuildRequest();
                if (string.IsNullOrWhiteSpace(req.ProviderId) || string.IsNullOrWhiteSpace(req.Hostname))
                {
                    testStatusText.Text = l10n.GetString("AdminDdnsRequiredFieldsError");
                    testStatusText.IsVisible = true;
                    return false;
                }

                var ok = await DialogHelper.ShowConfirmAsync(
                    owner,
                    l10n.GetString("AdminSaveSettingsConfirmTitle"),
                    l10n.Format("AdminDdnsSaveConfirmMessage", req.Hostname),
                    l10n.GetString("ActionSave"),
                    l10n.GetString("ActionCancel"));
                if (!ok) return false;

                try
                {
                    var res = isEdit
                        ? await repo.UpdateDdnsRecordAsync(p, c, s, req)
                        : await repo.CreateDdnsRecordAsync(p, c, s, req);
                    ReportAdminMutationResult(res, "AdminSettingsSavedToast");
                    return res.Status is MutationResultStatus.ConfirmedSuccess or MutationResultStatus.SubmittedButUnverified;
                }
                catch (Exception ex)
                {
                    testStatusText.Text = l10n.GetErrorMessage(ex);
                    testStatusText.IsVisible = true;
                    return false;
                }
            },
            closeLabel: l10n.GetString("ActionCancel"));

        if (saved)
        {
            await LoadActivePaneAsync();
        }
    }

    // ---- 通用控件辅助方法 ----

    private static TextBox CreateInputBox(string value, string placeholder)
    {
        var box = new TextBox { Text = value, PlaceholderText = placeholder };
        box.Classes.Add("mac-input");
        return box;
    }

    private static TextBox CreatePasswordBox(string placeholder)
    {
        var box = new TextBox { PlaceholderText = placeholder, PasswordChar = '●' };
        box.Classes.Add("mac-input");
        box.Classes.Add("revealPasswordButton");
        return box;
    }

    private static Button CreateSaveButton(string automationId, Func<Task> onSave)
    {
        var btn = new Button
        {
            Content = LocalizationService.Current.GetString("ActionSave"),
        };
        btn.Classes.Add("mac-primary");
        AutomationProperties.SetAutomationId(btn, automationId);
        btn.Click += async (_, _) => await onSave();
        return btn;
    }

    private static string FormatWeekday(DayOfWeek day) => LocalizationService.Current.GetString(day switch
    {
        DayOfWeek.Sunday => "AdminWeekdaySun",
        DayOfWeek.Monday => "AdminWeekdayMon",
        DayOfWeek.Tuesday => "AdminWeekdayTue",
        DayOfWeek.Wednesday => "AdminWeekdayWed",
        DayOfWeek.Thursday => "AdminWeekdayThu",
        DayOfWeek.Friday => "AdminWeekdayFri",
        _ => "AdminWeekdaySat",
    });
}
