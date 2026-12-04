import DsmCore
import DsmLocalization
import SwiftUI

/// 设备管理 — 概览页：健康摘要、实时性能指标、活跃连接列表与安全电源控制（无进程强杀、无 DSM 在线补丁更新）。
struct MobileNasOverviewView: View {
    let store: MobileNasAdminStore

    @State private var pendingPowerAction: PowerActionConfirmation?
    @State private var disconnectTarget: NasConnection?
    @Environment(\.lsPalette) private var palette

    var body: some View {
        Group {
            if store.overviewLoading && store.overview == nil {
                MobileNasLoadingState(message: L10n.string("ios.nas.overview.loading"))
            } else if let error = store.overviewError, store.overview == nil {
                LSEmptyState(
                    systemImage: "exclamationmark.triangle",
                    title: L10n.string("ios.nas.overview.error.title"),
                    message: error
                ) {
                    Button(L10n.string("ios.nas.retry")) {
                        Task { await store.loadOverview(silent: false) }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 180)
                }
            } else {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 18) {
                        if let overview = store.overview {
                            healthSummaryCard(overview)
                        }
                        if let perf = store.performance {
                            performanceSection(perf)
                        }
                        if store.totalStorageBytes > 0 {
                            storageShortcutCard
                        }
                        connectionsSection
                        powerControlSection
                    }
                    .padding(LSMetrics.pagePadding)
                }
                .refreshable {
                    await store.loadOverview(silent: false)
                }
            }
        }
        .lsDialog(item: $pendingPowerAction) { item in
            powerConfirmDialog(for: item.action)
        }
        .lsDialog(item: $disconnectTarget) { conn in
            DisconnectConnectionConfirmDialog(connection: conn) {
                Task { await store.disconnectConnection(conn) }
            }
        }
    }

    // MARK: - 健康摘要卡

    private func healthSummaryCard(_ overview: NasSystemOverview) -> some View {
        let level: MobileStorageHealthLevel = overview.hasTemperatureWarning ? .warning : .healthy
        let badgeText = L10n.string(
            overview.hasTemperatureWarning
                ? "ios.nas.overview.health.warning"
                : "ios.nas.overview.health.normal"
        )
        return VStack(alignment: .leading, spacing: 14) {
            HStack(alignment: .top, spacing: 12) {
                Image(systemName: "server.rack")
                    .font(.system(size: 22, weight: .semibold))
                    .foregroundStyle(palette.accent)
                    .frame(width: 44, height: 44)
                    .background(palette.accent.opacity(0.12), in: RoundedRectangle(cornerRadius: 12, style: .continuous))

                VStack(alignment: .leading, spacing: 4) {
                    Text(overview.serverName)
                        .font(.headline)
                        .lineLimit(1)
                    HStack(spacing: 6) {
                        if let model = overview.model, !model.isEmpty {
                            Text(model)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                        if let version = overview.version, !version.isEmpty {
                            Text("·")
                                .font(.caption)
                                .foregroundStyle(.tertiary)
                            Text(version)
                                .font(.caption)
                                .foregroundStyle(.secondary)
                                .lineLimit(1)
                        }
                    }
                }
                Spacer(minLength: 8)
                MobileNasStatusBadge(title: badgeText, level: level)
            }

            Rectangle().fill(palette.separator).frame(height: 1)

            LazyVGrid(columns: [GridItem(.flexible()), GridItem(.flexible())], alignment: .leading, spacing: 12) {
                overviewFact(
                    label: L10n.string("ios.nas.overview.uptime"),
                    value: MobileNasMetricFormatter.uptime(overview.uptimeSeconds)
                )
                overviewFact(
                    label: L10n.string("ios.nas.overview.temperature"),
                    value: MobileNasMetricFormatter.temperature(overview.temperatureCelsius)
                )
                if let memoryBytes = overview.memoryBytes {
                    overviewFact(
                        label: L10n.string("ios.nas.overview.memory-total"),
                        value: MobileNasMetricFormatter.bytes(memoryBytes)
                    )
                }
                if let cpu = overview.cpuModel, !cpu.isEmpty {
                    let coreText = overview.cpuCoreCount.map { L10n.string("ios.nas.overview.cpu-cores", $0) }
                    overviewFact(
                        label: L10n.string("ios.nas.overview.processor"),
                        value: coreText.map { "\(cpu) · \($0)" } ?? cpu
                    )
                }
            }
        }
        .padding(16)
        .lsCard()
    }

    private func overviewFact(label: String, value: String) -> some View {
        VStack(alignment: .leading, spacing: 3) {
            Text(label)
                .font(.caption)
                .foregroundStyle(.secondary)
            Text(value)
                .font(.subheadline.weight(.medium))
                .lineLimit(1)
        }
    }

    // MARK: - 实时性能指标

    private func performanceSection(_ perf: NasPerformanceSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            MobileNasSectionTitle(title: L10n.string("ios.nas.overview.metrics.title"))
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 12), GridItem(.flexible(), spacing: 12)], spacing: 12) {
                metricCard(
                    icon: "cpu",
                    title: L10n.string("ios.nas.overview.metric.cpu"),
                    value: MobileNasMetricFormatter.percent(perf.cpuUsage),
                    fraction: perf.cpuUsage / 100.0
                )
                metricCard(
                    icon: "memorychip",
                    title: L10n.string("ios.nas.overview.metric.memory"),
                    value: MobileNasMetricFormatter.percent(perf.memoryUsage),
                    fraction: perf.memoryUsage / 100.0
                )
                networkCard(perf)
                diskMetricCard(perf)
            }
        }
    }

    private func metricCard(icon: String, title: String, value: String, fraction: Double) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack {
                Image(systemName: icon)
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundStyle(palette.accent)
                Text(title)
                    .font(.caption.weight(.medium))
                    .foregroundStyle(.secondary)
                Spacer()
            }
            Text(value)
                .font(.title2.weight(.bold).monospacedDigit())
            MobileNasSoftProgressBar(fraction: fraction)
        }
        .padding(14)
        .lsCard()
    }

    private func networkCard(_ perf: NasPerformanceSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Image(systemName: "network")
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundStyle(palette.accent)
                Text(L10n.string("ios.nas.overview.metric.network"))
                    .font(.caption.weight(.medium))
                    .foregroundStyle(.secondary)
                Spacer()
            }
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 4) {
                    Image(systemName: "arrow.down")
                        .font(.caption2.weight(.bold))
                        .foregroundStyle(palette.success)
                    Text(MobileNasMetricFormatter.speed(perf.networkReceivedBytesPerSecond))
                        .font(.subheadline.weight(.semibold).monospacedDigit())
                        .lineLimit(1)
                }
                HStack(spacing: 4) {
                    Image(systemName: "arrow.up")
                        .font(.caption2.weight(.bold))
                        .foregroundStyle(palette.accent)
                    Text(MobileNasMetricFormatter.speed(perf.networkSentBytesPerSecond))
                        .font(.subheadline.weight(.semibold).monospacedDigit())
                        .lineLimit(1)
                }
            }
        }
        .padding(14)
        .lsCard()
    }

    private func diskMetricCard(_ perf: NasPerformanceSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Image(systemName: "internaldrive")
                    .font(.system(size: 14, weight: .semibold))
                    .foregroundStyle(palette.accent)
                Text(L10n.string("ios.nas.overview.metric.disk-io"))
                    .font(.caption.weight(.medium))
                    .foregroundStyle(.secondary)
                Spacer()
            }
            VStack(alignment: .leading, spacing: 4) {
                HStack(spacing: 4) {
                    Text(L10n.string("ios.nas.overview.metric.read"))
                        .font(.caption2.weight(.semibold))
                        .foregroundStyle(palette.accent)
                    Text(MobileNasMetricFormatter.speed(perf.diskReadBytesPerSecond))
                        .font(.subheadline.weight(.semibold).monospacedDigit())
                        .lineLimit(1)
                }
                HStack(spacing: 4) {
                    Text(L10n.string("ios.nas.overview.metric.write"))
                        .font(.caption2.weight(.semibold))
                        .foregroundStyle(.secondary)
                    Text(MobileNasMetricFormatter.speed(perf.diskWriteBytesPerSecond))
                        .font(.subheadline.weight(.semibold).monospacedDigit())
                        .lineLimit(1)
                }
            }
        }
        .padding(14)
        .lsCard()
    }

    // MARK: - 存储容量快捷卡

    private var storageShortcutCard: some View {
        let total = store.totalStorageBytes
        let used = min(store.usedStorageBytes, total)
        let fraction = total > 0 ? Double(used) / Double(total) : 0

        return Button {
            Task { await store.switchTab(.storage) }
        } label: {
            VStack(alignment: .leading, spacing: 10) {
                HStack(spacing: 8) {
                    Image(systemName: "externaldrive.fill")
                        .font(.system(size: 14, weight: .semibold))
                        .foregroundStyle(palette.accent)
                    Text(L10n.string("ios.nas.overview.storage-shortcut.title"))
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(.primary)
                    Spacer(minLength: 8)
                    Text("\(MobileNasMetricFormatter.bytes(used)) / \(MobileNasMetricFormatter.bytes(total))")
                        .font(.caption.monospacedDigit())
                        .foregroundStyle(.secondary)
                    Image(systemName: "chevron.right")
                        .font(.caption2.weight(.semibold))
                        .foregroundStyle(.tertiary)
                }
                MobileNasSoftProgressBar(fraction: fraction)
            }
            .padding(14)
            .lsCard()
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier("nas.overview.storage-shortcut")
    }

    // MARK: - 活跃连接

    private var connectionsSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            MobileNasSectionTitle(
                title: L10n.string("ios.nas.overview.connections.title"),
                trailing: L10n.string("ios.nas.count.items", store.connections.count)
            )
            if store.connections.isEmpty {
                Text(L10n.string("ios.nas.overview.connections.empty"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(16)
                    .lsCard()
            } else {
                VStack(spacing: 0) {
                    let visible = Array(store.connections.prefix(20))
                    ForEach(Array(visible.enumerated()), id: \.element.id) { index, conn in
                        connectionRow(conn)
                        if index < visible.count - 1 {
                            Rectangle().fill(palette.separator).frame(height: 1).padding(.leading, 16)
                        }
                    }
                }
                .lsCard()
            }
        }
    }

    private func connectionRow(_ conn: NasConnection) -> some View {
        HStack(spacing: 12) {
            Image(systemName: conn.isCurrentConnection ? "iphone.radiowaves.left.and.right" : "person.crop.circle")
                .font(.system(size: 18, weight: .medium))
                .foregroundStyle(conn.isCurrentConnection ? palette.accent : .secondary)
                .frame(width: 28)

            VStack(alignment: .leading, spacing: 3) {
                HStack(spacing: 6) {
                    Text(conn.account)
                        .font(.subheadline.weight(.semibold))
                        .lineLimit(1)
                    if conn.isCurrentConnection {
                        Text(L10n.string("ios.nas.overview.connections.current"))
                            .font(.caption2.weight(.semibold))
                            .foregroundStyle(palette.accent)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(palette.accent.opacity(0.12), in: Capsule())
                    }
                }
                HStack(spacing: 6) {
                    if let proto = conn.type ?? conn.protocolName, !proto.isEmpty {
                        Text(proto)
                    }
                    if let source = conn.source, !source.isEmpty {
                        Text("·")
                        Text(source)
                    }
                }
                .font(.caption)
                .foregroundStyle(.secondary)
                .lineLimit(1)
            }

            Spacer(minLength: 8)
            if let date = conn.connectedAt {
                Text(MobileNasMetricFormatter.dateTime(date))
                    .font(.caption2)
                    .foregroundStyle(.secondary)
            }
            if store.disconnectingConnectionIDs.contains(conn.id) {
                ProgressView()
                    .controlSize(.small)
                    .frame(width: 30, height: 30)
            } else if !conn.isCurrentConnection && conn.canDisconnect {
                Button {
                    disconnectTarget = conn
                } label: {
                    Image(systemName: "link.badge.minus")
                        .font(.system(size: 15, weight: .semibold))
                        .foregroundStyle(palette.danger)
                        .frame(width: 32, height: 32)
                        .background(palette.dangerFill, in: Circle())
                }
                .buttonStyle(.plain)
                .disabled(!store.disconnectingConnectionIDs.isEmpty)
                .accessibilityLabel(L10n.string("ios.nas.overview.connections.disconnect"))
                .accessibilityIdentifier("nas.overview.connection.disconnect.\(conn.id)")
            }
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
    }

    // MARK: - 安全电源控制

    private var powerControlSection: some View {
        VStack(alignment: .leading, spacing: 10) {
            MobileNasSectionTitle(title: L10n.string("ios.nas.power.section"))
            HStack(spacing: 12) {
                Button {
                    pendingPowerAction = PowerActionConfirmation(action: .reboot)
                } label: {
                    HStack(spacing: 8) {
                        Image(systemName: "arrow.clockwise")
                        Text(L10n.string("ios.nas.power.reboot"))
                    }
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(palette.danger)
                    .frame(maxWidth: .infinity, minHeight: 46)
                    .background(palette.dangerFill, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                }
                .buttonStyle(.plain)
                .disabled(store.isSubmittingPowerAction)
                .accessibilityIdentifier("nas.power.reboot")

                Button {
                    pendingPowerAction = PowerActionConfirmation(action: .shutdown)
                } label: {
                    HStack(spacing: 8) {
                        Image(systemName: "power")
                        Text(L10n.string("ios.nas.power.shutdown"))
                    }
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(palette.danger)
                    .frame(maxWidth: .infinity, minHeight: 46)
                    .background(palette.dangerFill, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
                }
                .buttonStyle(.plain)
                .disabled(store.isSubmittingPowerAction)
                .accessibilityIdentifier("nas.power.shutdown")
            }
            .padding(14)
            .lsCard()
        }
    }

    private func powerConfirmDialog(for action: NasPowerAction) -> some View {
        let isReboot = action == .reboot
        return PowerConfirmDialogBody(
            isReboot: isReboot,
            serverName: store.overview?.serverName ?? store.context.profile.displayName,
            onConfirm: {
                Task { await store.performPowerAction(action) }
            }
        )
    }
}

private struct PowerActionConfirmation: Identifiable {
    let action: NasPowerAction
    var id: String { action.rawValue }
}

private struct PowerConfirmDialogBody: View {
    let isReboot: Bool
    let serverName: String
    let onConfirm: () -> Void

    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    var body: some View {
        LSDialogCard(
            systemImage: isReboot ? "arrow.clockwise" : "power",
            tint: palette.danger,
            title: L10n.string(isReboot ? "ios.nas.power.reboot.confirm.title" : "ios.nas.power.shutdown.confirm.title"),
            message: L10n.string(
                isReboot ? "ios.nas.power.reboot.confirm.message" : "ios.nas.power.shutdown.confirm.message",
                serverName
            )
        ) {
            Button(L10n.string(isReboot ? "ios.nas.power.reboot.confirm.action" : "ios.nas.power.shutdown.confirm.action"), role: .destructive) {
                dismiss()
                onConfirm()
            }
            .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

            Button(L10n.string("ios.common.cancel")) {
                dismiss()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}

private struct DisconnectConnectionConfirmDialog: View {
    let connection: NasConnection
    let onConfirm: () -> Void

    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    var body: some View {
        LSDialogCard(
            systemImage: "link.badge.minus",
            tint: palette.danger,
            title: L10n.string("ios.nas.overview.connections.disconnect.confirm.title"),
            message: L10n.string("ios.nas.overview.connections.disconnect.confirm.message", connection.account)
        ) {
            Button(L10n.string("ios.nas.overview.connections.disconnect"), role: .destructive) {
                dismiss()
                onConfirm()
            }
            .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

            Button(L10n.string("ios.common.cancel")) {
                dismiss()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}
