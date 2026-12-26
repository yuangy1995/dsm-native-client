import DsmCore
import DsmLocalization
import SwiftUI

/// 设备管理 — 存储页：总览容量卡、存储池（含已分配进度条与本地化 RAID/健康状态）、存储空间、硬盘列表与居中详情弹窗（S.M.A.R.T 检测）、只读外接存储。
struct MobileNasStorageView: View {
    let store: MobileNasAdminStore
    var onOpenStorageAnalysis: (() -> Void)? = nil

    @State private var selectedDisk: NasDisk?
    @Environment(\.lsPalette) private var palette

    var body: some View {
        Group {
            if store.storageLoading && store.storage == nil {
                MobileNasLoadingState(message: L10n.string("ios.nas.storage.loading"))
            } else if let error = store.storageError, store.storage == nil {
                LSEmptyState(
                    systemImage: "externaldrive.badge.exclamationmark",
                    title: L10n.string("ios.nas.storage.error.title"),
                    message: error
                ) {
                    Button(L10n.string("ios.nas.retry")) {
                        Task { await store.loadStorage(silent: false) }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .frame(maxWidth: 180)
                }
            } else if let snapshot = store.storage {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 18) {
                        summaryCapacityCard(snapshot)
                        if let onOpenStorageAnalysis {
                            storageAnalysisEntryCard(action: onOpenStorageAnalysis)
                        }
                        if !snapshot.pools.isEmpty {
                            poolsSection(snapshot.pools)
                        }
                        if !snapshot.volumes.isEmpty {
                            volumesSection(snapshot.volumes)
                        }
                        disksSection(snapshot.disks)
                        if let external = store.externalStorage, !external.devices.isEmpty {
                            externalStorageSection(external.devices)
                        }
                    }
                    .padding(LSMetrics.pagePadding)
                }
                .refreshable {
                    await store.loadStorage(silent: false)
                }
            } else {
                LSEmptyState(
                    systemImage: "internaldrive",
                    title: L10n.string("ios.nas.storage.empty.title"),
                    message: L10n.string("ios.nas.storage.empty.message")
                )
            }
        }
        .lsDialog(item: $selectedDisk) { disk in
            MobileNasDiskDetailDialog(store: store, disk: disk)
        }
    }

    // MARK: - 总览容量卡

    private func summaryCapacityCard(_ snapshot: NasStorageSnapshot) -> some View {
        let total = store.totalStorageBytes
        let used = min(store.usedStorageBytes, total)
        let available = max(0, total - used)
        let fraction = total > 0 ? Double(used) / Double(total) : 0
        let health = MobileStorageStatusMapper.health(for: snapshot.overallStatus)

        return VStack(alignment: .leading, spacing: 14) {
            HStack {
                VStack(alignment: .leading, spacing: 3) {
                    Text(L10n.string("ios.nas.storage.summary.title"))
                        .font(.headline)
                    Text(L10n.string("ios.nas.storage.summary.counts", snapshot.pools.count, snapshot.volumes.count, snapshot.disks.count))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                MobileNasStatusBadge(title: health.title, level: health.level)
            }

            HStack(alignment: .firstTextBaseline) {
                Text(MobileNasMetricFormatter.bytes(used))
                    .font(.title2.weight(.bold).monospacedDigit())
                Text(L10n.string("ios.nas.storage.of-total", MobileNasMetricFormatter.bytes(total)))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                Spacer()
                Text(MobileNasMetricFormatter.percent(fraction * 100))
                    .font(.subheadline.weight(.semibold).monospacedDigit())
                    .foregroundStyle(.secondary)
            }

            MobileNasSoftProgressBar(fraction: fraction)

            HStack {
                storageSummaryPill(label: L10n.string("ios.nas.storage.used"), value: MobileNasMetricFormatter.bytes(used))
                Spacer()
                storageSummaryPill(label: L10n.string("ios.nas.storage.available"), value: MobileNasMetricFormatter.bytes(available))
                Spacer()
                storageSummaryPill(label: L10n.string("ios.nas.storage.total"), value: MobileNasMetricFormatter.bytes(total))
            }
        }
        .padding(16)
        .lsCard()
    }

    private func storageSummaryPill(label: String, value: String) -> some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(label)
                .font(.caption2)
                .foregroundStyle(.secondary)
            Text(value)
                .font(.caption.weight(.semibold).monospacedDigit())
        }
    }

    private func storageAnalysisEntryCard(action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 12) {
                Image(systemName: "chart.pie.fill")
                    .font(.system(size: 18, weight: .semibold))
                    .foregroundStyle(palette.accent)
                    .frame(width: 38, height: 38)
                    .background(palette.accent.opacity(0.12), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                VStack(alignment: .leading, spacing: 3) {
                    Text(L10n.string("ios.nas.storage.analysis.title"))
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(.primary)
                    Text(L10n.string("ios.nas.storage.analysis.entry.subtitle"))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(2)
                }
                Spacer(minLength: 8)
                Image(systemName: "chevron.right")
                    .font(.footnote.weight(.semibold))
                    .foregroundStyle(.tertiary)
            }
            .padding(14)
            .lsCard()
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .accessibilityIdentifier("nas.storage.analysis.open")
    }

    // MARK: - 存储池

    private func poolsSection(_ pools: [NasStoragePool]) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            MobileNasSectionTitle(
                title: L10n.string("ios.nas.storage.pools.title"),
                trailing: L10n.string("ios.nas.count.items", pools.count)
            )
            ForEach(pools) { pool in
                poolCard(pool)
            }
        }
    }

    private func poolCard(_ pool: NasStoragePool) -> some View {
        let health = MobileStorageStatusMapper.health(for: pool.status)
        let raidLabel = MobileStorageStatusMapper.localizedRaidMode(pool.raidType)
        let total = pool.totalBytes ?? 0
        let used = min(pool.usedBytes ?? 0, total)
        let fraction = total > 0 ? Double(used) / Double(total) : 0

        return VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                Text(MobileStorageStatusMapper.localizedPoolName(pool.name.isEmpty ? pool.id : pool.name))
                    .font(.subheadline.weight(.semibold))
                    .lineLimit(1)
                Text(raidLabel)
                    .font(.caption2.weight(.semibold))
                    .foregroundStyle(palette.accent)
                    .padding(.horizontal, 8)
                    .padding(.vertical, 3)
                    .background(palette.accent.opacity(0.10), in: Capsule())
                Spacer()
                MobileNasStatusBadge(title: health.title, level: health.level)
            }

            if total > 0 {
                MobileNasSoftProgressBar(fraction: fraction)
                HStack {
                    Text(L10n.string("ios.nas.storage.pool.allocated", MobileNasMetricFormatter.bytes(used), MobileNasMetricFormatter.bytes(total)))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Spacer()
                    Text(MobileNasMetricFormatter.percent(fraction * 100))
                        .font(.caption.weight(.medium).monospacedDigit())
                        .foregroundStyle(.secondary)
                }
            }

            HStack(spacing: 12) {
                if !pool.diskIDs.isEmpty {
                    Label(L10n.string("ios.nas.storage.pool.disks", pool.diskIDs.count), systemImage: "internaldrive")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                if pool.isScrubbing {
                    Label(L10n.string("ios.nas.storage.pool.scrubbing"), systemImage: "sparkles")
                        .font(.caption)
                        .foregroundStyle(palette.accent)
                }
            }
        }
        .padding(14)
        .lsCard()
    }

    // MARK: - 存储空间

    private func volumesSection(_ volumes: [NasVolume]) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            MobileNasSectionTitle(
                title: L10n.string("ios.nas.storage.volumes.title"),
                trailing: L10n.string("ios.nas.count.items", volumes.count)
            )
            ForEach(volumes) { volume in
                volumeCard(volume)
            }
        }
    }

    private func volumeCard(_ volume: NasVolume) -> some View {
        let health = MobileStorageStatusMapper.health(for: volume.status)
        let total = volume.totalBytes ?? 0
        let used = min(volume.usedBytes ?? 0, total)
        let fraction = total > 0 ? Double(used) / Double(total) : 0

        return VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 8) {
                Text(MobileStorageStatusMapper.localizedVolumeName(volume.name.isEmpty ? volume.id : volume.name))
                    .font(.subheadline.weight(.semibold))
                    .lineLimit(1)
                if let fs = volume.fileSystem, !fs.isEmpty {
                    Text(fs.uppercased())
                        .font(.caption2.weight(.medium))
                        .foregroundStyle(.secondary)
                        .padding(.horizontal, 7)
                        .padding(.vertical, 2)
                        .background(palette.fill, in: Capsule())
                }
                if volume.isEncrypted {
                    Image(systemName: "lock.fill")
                        .font(.caption2)
                        .foregroundStyle(.secondary)
                }
                Spacer()
                MobileNasStatusBadge(title: health.title, level: health.level)
            }

            if total > 0 {
                MobileNasSoftProgressBar(fraction: fraction)
                HStack {
                    Text(L10n.string("ios.nas.storage.volume.usage", MobileNasMetricFormatter.bytes(used), MobileNasMetricFormatter.bytes(total)))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Spacer()
                    Text(MobileNasMetricFormatter.percent(fraction * 100))
                        .font(.caption.weight(.medium).monospacedDigit())
                        .foregroundStyle(.secondary)
                }
            }
        }
        .padding(14)
        .lsCard()
    }

    // MARK: - 硬盘列表

    private func disksSection(_ disks: [NasDisk]) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            MobileNasSectionTitle(
                title: L10n.string("ios.nas.storage.disks.title"),
                trailing: L10n.string("ios.nas.count.items", disks.count)
            )
            if disks.isEmpty {
                Text(L10n.string("ios.nas.storage.disks.empty"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(16)
                    .lsCard()
            } else {
                VStack(spacing: 0) {
                    ForEach(Array(disks.enumerated()), id: \.element.id) { index, disk in
                        Button {
                            selectedDisk = disk
                        } label: {
                            diskRow(disk)
                        }
                        .buttonStyle(.plain)
                        .accessibilityIdentifier("nas.storage.disk.\(disk.id)")
                        if index < disks.count - 1 {
                            Rectangle().fill(palette.separator).frame(height: 1).padding(.leading, 56)
                        }
                    }
                }
                .lsCard()
            }
        }
    }

    private func diskRow(_ disk: NasDisk) -> some View {
        let health = MobileStorageStatusMapper.health(for: disk.status)
        let displayName = MobileStorageStatusMapper.localizedDriveName(disk.name)
        let typeLabel = L10n.string(disk.isSSD ? "ios.nas.storage.disk.type.ssd" : "ios.nas.storage.disk.type.hdd")
        let interfaceLabel = disk.type?.trimmingCharacters(in: .whitespacesAndNewlines).uppercased()
        return HStack(spacing: 12) {
            Image(systemName: disk.isSSD ? "memorychip" : "internaldrive")
                .font(.system(size: 18, weight: .medium))
                .foregroundStyle(palette.accent)
                .frame(width: 32, height: 32)
                .background(palette.accent.opacity(0.10), in: RoundedRectangle(cornerRadius: 8, style: .continuous))

            VStack(alignment: .leading, spacing: 5) {
                HStack(spacing: 6) {
                    Text(displayName)
                        .font(.subheadline.weight(.semibold))
                        .lineLimit(1)
                    Text(typeLabel)
                        .font(.caption2.weight(.semibold))
                        .foregroundStyle(.secondary)
                        .padding(.horizontal, 6)
                        .padding(.vertical, 2)
                        .background(palette.fill, in: Capsule())
                    if let interfaceLabel, !interfaceLabel.isEmpty {
                        Text(interfaceLabel)
                            .font(.caption2.weight(.medium))
                            .foregroundStyle(.secondary)
                            .padding(.horizontal, 6)
                            .padding(.vertical, 2)
                            .background(palette.fill, in: Capsule())
                    }
                }

                HStack(spacing: 6) {
                    if let model = disk.model, !model.isEmpty {
                        Text(model)
                    }
                    if let total = disk.totalBytes {
                        if let model = disk.model, !model.isEmpty {
                            Text("·")
                        }
                        Text(MobileNasMetricFormatter.bytes(total))
                    }
                }
                .font(.caption)
                .foregroundStyle(.secondary)
                .lineLimit(1)

                HStack(spacing: 6) {
                    if let temp = disk.temperatureCelsius, temp.isFinite {
                        let tempTint = temperatureColor(for: temp)
                        Text(MobileNasMetricFormatter.temperature(temp))
                            .font(.caption2.weight(.semibold).monospacedDigit())
                            .foregroundStyle(tempTint)
                            .padding(.horizontal, 7)
                            .padding(.vertical, 2)
                            .background(tempTint.opacity(0.12), in: Capsule())
                    }
                    if let bad = disk.badSectorCount, bad > 0 {
                        Text(L10n.string("ios.nas.storage.disk.bad-sectors-count", bad))
                            .font(.caption2.weight(.semibold))
                            .foregroundStyle(palette.danger)
                            .padding(.horizontal, 7)
                            .padding(.vertical, 2)
                            .background(palette.dangerFill, in: Capsule())
                    }
                }
            }

            Spacer(minLength: 8)
            MobileNasStatusBadge(title: health.title, level: health.level)
            Image(systemName: "chevron.right")
                .font(.caption.weight(.semibold))
                .foregroundStyle(.tertiary)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 12)
        .contentShape(Rectangle())
    }

    private func temperatureColor(for celsius: Double) -> Color {
        if celsius >= 55 { return palette.danger }
        if celsius >= 45 { return Color(red: 0.90, green: 0.56, blue: 0.14) }
        return palette.success
    }

    // MARK: - 外接存储（只读，绝不提供弹出按钮）

    private func externalStorageSection(_ devices: [NasExternalStorageDevice]) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            MobileNasSectionTitle(
                title: L10n.string("ios.nas.storage.external.title"),
                trailing: L10n.string("ios.nas.count.items", devices.count)
            )
            VStack(spacing: 0) {
                ForEach(Array(devices.enumerated()), id: \.element.id) { index, device in
                    HStack(spacing: 12) {
                        Image(systemName: "externaldrive.connected.to.line.below")
                            .font(.system(size: 17, weight: .medium))
                            .foregroundStyle(palette.accent)
                            .frame(width: 30)
                        VStack(alignment: .leading, spacing: 3) {
                            Text(device.displayName ?? MobileStorageStatusMapper.externalConnectionLabel(for: device.connection))
                                .font(.subheadline.weight(.semibold))
                                .lineLimit(1)
                            HStack(spacing: 6) {
                                Text(MobileStorageStatusMapper.externalConnectionLabel(for: device.connection))
                                if let capacity = device.capacityBytes {
                                    Text("·")
                                    Text(MobileNasMetricFormatter.bytes(capacity))
                                }
                            }
                            .font(.caption)
                            .foregroundStyle(.secondary)
                        }
                        Spacer()
                        let level: MobileStorageHealthLevel = device.status == .ready ? .healthy : (device.status == .busy ? .working : .warning)
                        MobileNasStatusBadge(
                            title: L10n.string(MobileStorageStatusMapper.externalStatusTitleKey(for: device.status)),
                            level: level
                        )
                    }
                    .padding(.horizontal, 14)
                    .padding(.vertical, 12)
                    if index < devices.count - 1 {
                        Rectangle().fill(palette.separator).frame(height: 1).padding(.leading, 54)
                    }
                }
            }
            .lsCard()
        }
    }
}

// MARK: - 居中硬盘详情与 S.M.A.R.T 检测卡片弹窗

private struct MobileNasDiskDetailDialog: View {
    let store: MobileNasAdminStore
    let disk: NasDisk

    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    private var testStatus: NasDiskTestStatus? { store.diskTestStatuses[disk.id] }
    private var isLoadingStatus: Bool { store.loadingDiskTestIDs.contains(disk.id) }
    private var isBusy: Bool { store.busyDiskTestIDs.contains(disk.id) }

    var body: some View {
        let health = MobileStorageStatusMapper.health(for: disk.status)
        let smart = MobileStorageStatusMapper.smartStatus(for: disk.smartStatus)

        LSDialogCard(
            systemImage: disk.isSSD ? "memorychip" : "internaldrive",
            title: MobileStorageStatusMapper.localizedDriveName(disk.name),
            message: disk.model
        ) {
            ScrollView {
                VStack(alignment: .leading, spacing: 10) {
                    detailRow(L10n.string("ios.nas.storage.disk.health"), value: health.title)
                    detailRow(L10n.string("ios.nas.storage.disk.smart"), value: smart.title)
                    if let vendor = disk.vendor?.trimmingCharacters(in: .whitespacesAndNewlines), !vendor.isEmpty {
                        detailRow(L10n.string("ios.nas.storage.disk.vendor"), value: vendor)
                    }
                    detailRow(L10n.string("ios.nas.storage.disk.capacity"), value: MobileNasMetricFormatter.bytes(disk.totalBytes))
                    detailRow(L10n.string("ios.nas.storage.disk.temperature"), value: MobileNasMetricFormatter.temperature(disk.temperatureCelsius))
                    if let interfaceType = disk.type?.trimmingCharacters(in: .whitespacesAndNewlines), !interfaceType.isEmpty {
                        detailRow(L10n.string("ios.nas.storage.disk.interface"), value: interfaceType.uppercased())
                    }
                    if let location = disk.location, !location.isEmpty {
                        detailRow(L10n.string("ios.nas.storage.disk.slot"), value: location)
                    }
                    if let usedBy = disk.usedBy?.trimmingCharacters(in: .whitespacesAndNewlines), !usedBy.isEmpty {
                        detailRow(L10n.string("ios.nas.storage.disk.usage"), value: MobileStorageStatusMapper.localizedDiskUsedBy(usedBy))
                    }
                    if let serial = disk.serialNumber?.trimmingCharacters(in: .whitespacesAndNewlines), !serial.isEmpty {
                        detailRow(L10n.string("ios.nas.storage.disk.serial"), value: serial)
                    }
                    if let firmware = disk.firmwareVersion?.trimmingCharacters(in: .whitespacesAndNewlines), !firmware.isEmpty {
                        detailRow(L10n.string("ios.nas.storage.disk.firmware"), value: firmware)
                    }
                    if let bad = disk.badSectorCount {
                        detailRow(L10n.string("ios.nas.storage.disk.bad-sectors"), value: String(bad))
                    }
                    if let life = disk.estimatedLifePercent {
                        detailRow(L10n.string("ios.nas.storage.disk.life"), value: "\(life)%")
                    }

                    if disk.supportsSmartTest {
                        Rectangle().fill(palette.separator).frame(height: 1).padding(.vertical, 2)
                        smartTestSection
                    }
                }
            }
            .frame(maxHeight: 320)
        } actions: {
            if disk.supportsSmartTest {
                if testStatus?.isRunning == true {
                    Button(L10n.string("ios.nas.storage.smart.stop"), role: .destructive) {
                        Task { await store.stopDiskTest(for: disk) }
                    }
                    .buttonStyle(LSPrimaryButtonStyle(role: .destructive))
                    .disabled(isBusy)
                } else {
                    HStack(spacing: 10) {
                        Button(L10n.string("ios.nas.storage.smart.quick")) {
                            Task { await store.startDiskTest(for: disk, type: .quick) }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .disabled(isBusy || testStatus?.isBusyWithOtherTest == true)

                        Button(L10n.string("ios.nas.storage.smart.extended")) {
                            Task { await store.startDiskTest(for: disk, type: .extended) }
                        }
                        .buttonStyle(LSSecondaryButtonStyle())
                        .disabled(isBusy || testStatus?.isBusyWithOtherTest == true)
                    }
                }
            }
            Button(L10n.string("ios.nas.close")) {
                dismiss()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
        .task {
            await store.loadDiskTestStatus(for: disk)
        }
        .onDisappear {
            store.stopDiskTestPolling(for: disk.id)
        }
    }

    private func detailRow(_ label: String, value: String) -> some View {
        HStack {
            Text(label)
                .font(.caption)
                .foregroundStyle(.secondary)
            Spacer(minLength: 12)
            Text(value)
                .font(.subheadline.weight(.medium))
                .multilineTextAlignment(.trailing)
                .lineLimit(1)
        }
    }

    @ViewBuilder
    private var smartTestSection: some View {
        if isLoadingStatus && testStatus == nil {
            HStack(spacing: 8) {
                ProgressView().controlSize(.small)
                Text(L10n.string("ios.nas.storage.smart.loading"))
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        } else if let status = testStatus {
            VStack(alignment: .leading, spacing: 6) {
                if status.isRunning {
                    HStack(spacing: 8) {
                        ProgressView().controlSize(.small)
                        let typeTitle = L10n.string(
                            status.runningType == .extended
                                ? "ios.nas.storage.smart.running.extended"
                                : "ios.nas.storage.smart.running.quick"
                        )
                        Text(typeTitle)
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(palette.accent)
                        Spacer()
                        if let progress = status.progressDescription, !progress.isEmpty {
                            Text(progress)
                                .font(.caption.monospacedDigit())
                                .foregroundStyle(.secondary)
                        }
                    }
                } else if status.isBusyWithOtherTest {
                    Text(L10n.string("ios.nas.storage.smart.busy-other"))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                } else {
                    if let quick = status.lastQuickTest, !quick.isEmpty {
                        detailRow(L10n.string("ios.nas.storage.smart.last-quick"), value: quick)
                    }
                    if let extended = status.lastExtendedTest, !extended.isEmpty {
                        detailRow(L10n.string("ios.nas.storage.smart.last-extended"), value: extended)
                    }
                }
            }
        }
    }
}
