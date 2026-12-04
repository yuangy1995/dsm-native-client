import DsmCore
import DsmLocalization
import SwiftUI
import UIKit

/// 设备管理 — 套件中心页：
/// - 单行紧凑筛选（全部 / 已安装 / 可更新 / 运行中）
/// - 全局后台安装/升级进度卡片（切走页面或切 Tab 不丢进度）
/// - 居中套件详情弹窗（启动 / 停止 / 更新 / 安装 / 卸载二次确认）与非快速安装包选项/许可确认弹窗
struct MobileNasPackagesView: View {
    let store: MobileNasAdminStore

    @State private var selectedRow: MobileNasPackageRow?
    @State private var installConfirmTarget: MobileNasPackageRow?
    @State private var uninstallTarget: NasPackage?
    @State private var optionsOperationKey: MobilePackageOperationKey?
    @Environment(\.lsPalette) private var palette

    var body: some View {
        VStack(spacing: 0) {
            filterStrip
            mainBody
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
        .lsDialog(item: $selectedRow) { row in
            MobileNasPackageDetailDialog(
                store: store,
                row: row,
                onRequestInstallOrUpgrade: { target in
                    installConfirmTarget = target
                },
                onRequestUninstall: { pkg in
                    uninstallTarget = pkg
                },
                onRequestOptions: { key in
                    optionsOperationKey = key
                }
            )
        }
        .lsDialog(item: $installConfirmTarget) { row in
            PackageInstallConfirmDialog(row: row) {
                store.startInstallOrUpgrade(row: row)
            }
        }
        .lsDialog(item: $uninstallTarget) { pkg in
            PackageUninstallConfirmDialog(package: pkg) {
                Task { await store.controlPackage(pkg, action: .uninstall) }
            }
        }
        .lsDialog(item: $optionsOperationKey) { key in
            if let op = store.packageManager.operations[key], let config = op.pendingConfiguration {
                MobileNasPackageOptionsDialog(
                    operation: op,
                    configuration: config,
                    onSubmit: { volumeID, startAfter, accepted, values in
                        store.packageManager.submitOptions(
                            key: key,
                            volumeID: volumeID,
                            startAfterInstall: startAfter,
                            licenseAccepted: accepted,
                            values: values
                        )
                    },
                    onCancel: {
                        store.packageManager.cancelOperation(key: key)
                    }
                )
            }
        }
    }

    // MARK: - 紧凑筛选行

    private var filterStrip: some View {
        let updatableCount = store.allPackageRows.filter(\.isUpdateAvailable).count
        return ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                ForEach(MobileNasPackageFilter.allCases) { filter in
                    let selected = store.packageFilter == filter
                    let label: String = {
                        if filter == .updatable && updatableCount > 0 {
                            return L10n.string("ios.nas.packages.filter.updatable-count", updatableCount)
                        }
                        return L10n.string(filter.titleKey)
                    }()
                    Button {
                        store.packageFilter = filter
                    } label: {
                        Text(label)
                            .font(.caption.weight(selected ? .semibold : .medium))
                            .foregroundStyle(selected ? .white : .secondary)
                            .padding(.horizontal, 12)
                            .padding(.vertical, 6)
                            .background(
                                selected ? palette.accent : palette.surface,
                                in: Capsule()
                            )
                            .overlay(
                                Capsule().strokeBorder(selected ? .clear : palette.stroke, lineWidth: 1)
                            )
                    }
                    .buttonStyle(.plain)
                    .accessibilityAddTraits(selected ? .isSelected : [])
                    .accessibilityIdentifier("nas.packages.filter.\(filter.rawValue)")
                }
            }
            .padding(.horizontal, LSMetrics.pagePadding)
            .padding(.vertical, 10)
        }
    }

    @ViewBuilder
    private var mainBody: some View {
        let activeOps = store.activePackageOperations()
        if store.packagesLoading && store.installedPackages.isEmpty {
            MobileNasLoadingState(message: L10n.string("ios.nas.packages.loading"))
        } else if let error = store.packagesError, store.installedPackages.isEmpty {
            LSEmptyState(
                systemImage: "shippingbox",
                title: L10n.string("ios.nas.packages.error.title"),
                message: error
            ) {
                Button(L10n.string("ios.nas.retry")) {
                    Task { await store.loadPackages(silent: false) }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 180)
            }
        } else {
            let rows = store.filteredPackageRows
            if rows.isEmpty && activeOps.isEmpty {
                let isFiltered = store.packageFilter != .allSources || !store.packageSearchQuery.isEmpty
                LSEmptyState(
                    systemImage: "shippingbox",
                    title: L10n.string(isFiltered ? "ios.nas.packages.filtered-empty.title" : "ios.nas.packages.empty.title"),
                    message: L10n.string(isFiltered ? "ios.nas.packages.filtered-empty.message" : "ios.nas.packages.empty.message")
                ) {
                    if isFiltered {
                        Button(L10n.string("ios.nas.filter.reset")) {
                            store.packageFilter = .allSources
                            store.packageSearchQuery = ""
                        }
                        .buttonStyle(LSSecondaryButtonStyle())
                        .frame(maxWidth: 180)
                    }
                }
            } else {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 14) {
                        if !activeOps.isEmpty {
                            activeOperationsSection(activeOps)
                        }
                        if !rows.isEmpty {
                            VStack(spacing: 0) {
                                ForEach(Array(rows.enumerated()), id: \.element.id) { index, row in
                                    packageRowView(row)
                                    if index < rows.count - 1 {
                                        Rectangle().fill(palette.separator).frame(height: 1).padding(.leading, 68)
                                    }
                                }
                            }
                            .lsCard()
                        }
                    }
                    .padding(.horizontal, LSMetrics.pagePadding)
                    .padding(.bottom, LSMetrics.pagePadding)
                }
                .refreshable {
                    await store.loadPackages(silent: false)
                }
            }
        }
    }

    // MARK: - 后台进行中的安装/升级进度条

    private func activeOperationsSection(_ ops: [MobilePackageOperationState]) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            MobileNasSectionTitle(title: L10n.string("ios.nas.packages.ops.section"))
            ForEach(ops) { op in
                VStack(alignment: .leading, spacing: 10) {
                    HStack(spacing: 8) {
                        Text(op.packageName)
                            .font(.subheadline.weight(.semibold))
                            .lineLimit(1)
                        Spacer()
                        Text(L10n.string("ios.nas.packages.op.step", op.stepIndex, op.totalSteps))
                            .font(.caption.weight(.semibold).monospacedDigit())
                            .foregroundStyle(op.phase == .failed ? palette.danger : palette.accent)
                    }

                    Text(op.errorMessage ?? L10n.string(op.phase.titleKey))
                        .font(.caption)
                        .foregroundStyle(op.phase == .failed ? palette.danger : .secondary)

                    if op.isActive {
                        MobileNasSoftProgressBar(fraction: op.progress ?? 0.2, tint: palette.accent)
                    }

                    HStack(spacing: 10) {
                        if op.phase == .awaitingOptions {
                            Button(L10n.string("ios.nas.packages.op.configure")) {
                                optionsOperationKey = op.key
                            }
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(.white)
                            .padding(.horizontal, 12)
                            .padding(.vertical, 6)
                            .background(palette.accent, in: Capsule())
                        }
                        if op.phase == .downloading || op.phase == .awaitingOptions {
                            Button(L10n.string("ios.common.cancel")) {
                                store.packageManager.cancelOperation(key: op.key)
                            }
                            .font(.caption.weight(.medium))
                            .foregroundStyle(.secondary)
                            .padding(.horizontal, 12)
                            .padding(.vertical, 6)
                            .background(palette.fill, in: Capsule())
                        }
                        if !op.isActive {
                            Spacer()
                            Button(L10n.string("ios.nas.dismiss")) {
                                store.packageManager.dismissFinishedOperation(for: op.key)
                            }
                            .font(.caption.weight(.medium))
                            .foregroundStyle(.secondary)
                        }
                    }
                }
                .padding(14)
                .lsCard()
            }
        }
    }

    // MARK: - 套件行

    private func packageRowView(_ row: MobileNasPackageRow) -> some View {
        let operation = store.packageOperation(for: row.id)
        let isBusy = store.busyPackageIDs.contains(row.id) || operation?.isActive == true
        return HStack(spacing: 10) {
            Button {
                selectedRow = row
            } label: {
                HStack(spacing: 12) {
                    packageIcon(for: row)

                    VStack(alignment: .leading, spacing: 4) {
                        HStack(spacing: 6) {
                            Text(row.name)
                                .font(.subheadline.weight(.semibold))
                                .foregroundStyle(.primary)
                                .lineLimit(1)
                            if row.isUpdateAvailable {
                                Text(L10n.string("ios.nas.packages.badge.update"))
                                    .font(.caption2.weight(.semibold))
                                    .foregroundStyle(palette.accent)
                                    .padding(.horizontal, 7)
                                    .padding(.vertical, 2)
                                    .background(palette.accent.opacity(0.12), in: Capsule())
                            } else if row.catalog?.isOfficial == false {
                                Text(L10n.string("ios.nas.packages.badge.community"))
                                    .font(.caption2.weight(.medium))
                                    .foregroundStyle(.secondary)
                                    .padding(.horizontal, 7)
                                    .padding(.vertical, 2)
                                    .background(palette.fill, in: Capsule())
                            }
                        }

                        HStack(spacing: 6) {
                            if let installed = row.installed {
                                Circle()
                                    .fill(MobileNasMetricFormatter.isPackageRunning(installed) ? palette.success : Color.secondary.opacity(0.45))
                                    .frame(width: 7, height: 7)
                                Text(MobileNasMetricFormatter.packageStatusTitle(installed))
                                if let version = installed.version, !version.isEmpty {
                                    Text("·")
                                    Text(version)
                                }
                            } else if let target = row.targetVersion {
                                Text(L10n.string("ios.nas.packages.not-installed"))
                                Text("·")
                                Text(target)
                            }
                        }
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)

                        if let operation, operation.isActive {
                            HStack(spacing: 6) {
                                ProgressView().controlSize(.mini)
                                Text(L10n.string(operation.phase.titleKey))
                                    .font(.caption2.weight(.medium))
                                    .foregroundStyle(palette.accent)
                            }
                        }
                    }

                    Spacer(minLength: 4)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("nas.packages.row.\(row.id)")

            packageQuickAction(row: row, isBusy: isBusy)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 12)
    }

    @ViewBuilder
    private func packageQuickAction(row: MobileNasPackageRow, isBusy: Bool) -> some View {
        if isBusy {
            ProgressView()
                .controlSize(.small)
                .frame(minWidth: 44, minHeight: 30)
        } else if row.isUpdateAvailable, row.catalog != nil {
            Button {
                installConfirmTarget = row
            } label: {
                Text(L10n.string("ios.nas.packages.action.upgrade"))
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(.white)
                    .padding(.horizontal, 12)
                    .frame(minHeight: 30)
                    .background(palette.accent, in: Capsule())
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("nas.packages.quick.upgrade.\(row.id)")
        } else if !row.isInstalled, row.catalog != nil {
            Button {
                installConfirmTarget = row
            } label: {
                Text(L10n.string("ios.nas.packages.action.install"))
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(palette.accent)
                    .padding(.horizontal, 12)
                    .frame(minHeight: 30)
                    .background(palette.accent.opacity(0.12), in: Capsule())
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("nas.packages.quick.install.\(row.id)")
        } else if let installed = row.installed, installed.canStop {
            Button {
                Task { await store.controlPackage(installed, action: .stop) }
            } label: {
                Text(L10n.string("ios.nas.packages.action.stop"))
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(palette.danger)
                    .padding(.horizontal, 11)
                    .frame(minHeight: 30)
                    .background(palette.dangerFill, in: Capsule())
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("nas.packages.quick.stop.\(row.id)")
        } else if let installed = row.installed, installed.canStart {
            Button {
                Task { await store.controlPackage(installed, action: .start) }
            } label: {
                Text(L10n.string("ios.nas.packages.action.start"))
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(palette.accent)
                    .padding(.horizontal, 11)
                    .frame(minHeight: 30)
                    .background(palette.accent.opacity(0.12), in: Capsule())
            }
            .buttonStyle(.plain)
            .accessibilityIdentifier("nas.packages.quick.start.\(row.id)")
        } else {
            Image(systemName: "chevron.right")
                .font(.caption.weight(.semibold))
                .foregroundStyle(.tertiary)
        }
    }

    @ViewBuilder
    private func packageIcon(for row: MobileNasPackageRow) -> some View {
        if let data = row.installed?.iconData, let image = UIImage(data: data) {
            Image(uiImage: image)
                .resizable()
                .scaledToFit()
                .frame(width: 40, height: 40)
                .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
        } else {
            let isCommunity = row.catalog?.isOfficial == false
            let iconTint = isCommunity ? Color(red: 0.54, green: 0.36, blue: 0.90) : palette.accent
            Image(systemName: isCommunity ? "puzzlepiece.extension.fill" : "shippingbox.fill")
                .font(.system(size: 18, weight: .medium))
                .foregroundStyle(iconTint)
                .frame(width: 40, height: 40)
                .background(iconTint.opacity(0.12), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
        }
    }
}

extension MobilePackageOperationKey: Identifiable {
    var id: String { "\(profileID.uuidString):\(packageID)" }
}

// MARK: - 居中套件详情弹窗

private struct MobileNasPackageDetailDialog: View {
    let store: MobileNasAdminStore
    let row: MobileNasPackageRow
    let onRequestInstallOrUpgrade: (MobileNasPackageRow) -> Void
    let onRequestUninstall: (NasPackage) -> Void
    let onRequestOptions: (MobilePackageOperationKey) -> Void

    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    private var operation: MobilePackageOperationState? {
        store.packageOperation(for: row.id)
    }

    var body: some View {
        let installed = row.installed
        let isBusy = store.busyPackageIDs.contains(row.id) || operation?.isActive == true

        LSDialogCard(
            systemImage: "shippingbox.fill",
            title: row.name,
            message: row.summary.isEmpty ? nil : row.summary
        ) {
            VStack(alignment: .leading, spacing: 8) {
                if let installed {
                    infoLine(L10n.string("ios.nas.packages.detail.status"), MobileNasMetricFormatter.packageStatusTitle(installed))
                    if let version = installed.version {
                        infoLine(L10n.string("ios.nas.packages.detail.current-version"), version)
                    }
                } else {
                    infoLine(L10n.string("ios.nas.packages.detail.status"), L10n.string("ios.nas.packages.not-installed"))
                }
                if let target = row.targetVersion, target != installed?.version {
                    infoLine(L10n.string("ios.nas.packages.detail.available-version"), target)
                }
                if let publisher = row.catalog?.publisher, !publisher.isEmpty {
                    infoLine(L10n.string("ios.nas.packages.detail.publisher"), publisher)
                }

                if let operation, operation.isActive {
                    VStack(alignment: .leading, spacing: 6) {
                        HStack {
                            Text(L10n.string(operation.phase.titleKey))
                                .font(.caption.weight(.semibold))
                                .foregroundStyle(palette.accent)
                            Spacer()
                            Text(L10n.string("ios.nas.packages.op.step", operation.stepIndex, operation.totalSteps))
                                .font(.caption.monospacedDigit())
                                .foregroundStyle(.secondary)
                        }
                        MobileNasSoftProgressBar(fraction: operation.progress ?? 0.25)
                    }
                    .padding(.top, 4)
                }
            }
        } actions: {
            if let operation, operation.phase == .awaitingOptions {
                Button(L10n.string("ios.nas.packages.op.configure")) {
                    dismiss()
                    onRequestOptions(operation.key)
                }
                .buttonStyle(LSPrimaryButtonStyle())
            } else if row.isUpdateAvailable, row.catalog != nil {
                Button(L10n.string("ios.nas.packages.action.upgrade")) {
                    dismiss()
                    onRequestInstallOrUpgrade(row)
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(isBusy)
            } else if installed == nil, row.catalog != nil {
                Button(L10n.string("ios.nas.packages.action.install")) {
                    dismiss()
                    onRequestInstallOrUpgrade(row)
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(isBusy)
            }

            if let installed {
                if installed.canStart {
                    Button(L10n.string("ios.nas.packages.action.start")) {
                        dismiss()
                        Task { await store.controlPackage(installed, action: .start) }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                    .disabled(isBusy)
                }
                if installed.canStop {
                    Button(L10n.string("ios.nas.packages.action.stop")) {
                        dismiss()
                        Task { await store.controlPackage(installed, action: .stop) }
                    }
                    .buttonStyle(LSSecondaryButtonStyle())
                    .disabled(isBusy)
                }
                if installed.canUninstall {
                    Button(L10n.string("ios.nas.packages.action.uninstall"), role: .destructive) {
                        dismiss()
                        onRequestUninstall(installed)
                    }
                    .buttonStyle(LSPrimaryButtonStyle(role: .destructive))
                    .disabled(isBusy)
                }
            }

            Button(L10n.string("ios.nas.close")) {
                dismiss()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    private func infoLine(_ label: String, _ value: String) -> some View {
        HStack {
            Text(label)
                .font(.caption)
                .foregroundStyle(.secondary)
            Spacer(minLength: 12)
            Text(value)
                .font(.subheadline.weight(.medium))
                .lineLimit(1)
        }
    }
}

private struct PackageInstallConfirmDialog: View {
    let row: MobileNasPackageRow
    let onConfirm: () -> Void
    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    var body: some View {
        let isUpgrade = row.isInstalled
        let versionText = row.targetVersion ?? ""
        LSDialogCard(
            systemImage: isUpgrade ? "arrow.down.circle.fill" : "square.and.arrow.down.fill",
            tint: palette.accent,
            title: L10n.string(isUpgrade ? "ios.nas.packages.upgrade.confirm.title" : "ios.nas.packages.install.confirm.title"),
            message: L10n.string(
                isUpgrade ? "ios.nas.packages.upgrade.confirm.message" : "ios.nas.packages.install.confirm.message",
                row.name,
                versionText
            )
        ) {
            Button(L10n.string(isUpgrade ? "ios.nas.packages.action.upgrade" : "ios.nas.packages.action.install")) {
                dismiss()
                onConfirm()
            }
            .buttonStyle(LSPrimaryButtonStyle())

            Button(L10n.string("ios.common.cancel")) {
                dismiss()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}

private struct PackageUninstallConfirmDialog: View {
    let package: NasPackage
    let onConfirm: () -> Void
    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    var body: some View {
        LSDialogCard(
            systemImage: "trash",
            tint: palette.danger,
            title: L10n.string("ios.nas.packages.uninstall.confirm.title"),
            message: L10n.string("ios.nas.packages.uninstall.confirm.message", package.name)
        ) {
            Button(L10n.string("ios.nas.packages.action.uninstall"), role: .destructive) {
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

// MARK: - 非快速/第三方套件许可与选项居中弹窗

private struct MobileNasPackageOptionsDialog: View {
    let operation: MobilePackageOperationState
    let configuration: NasPackageInstallConfiguration
    let onSubmit: (String, Bool, Bool, [String: NasPackageOptionValue]) -> Void
    let onCancel: () -> Void

    @State private var selectedVolumeID: String
    @State private var startAfterInstall: Bool
    @State private var licenseAccepted = false
    @State private var fieldValues: [String: NasPackageOptionValue]

    @Environment(\.lsDialogDismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    init(
        operation: MobilePackageOperationState,
        configuration: NasPackageInstallConfiguration,
        onSubmit: @escaping (String, Bool, Bool, [String: NasPackageOptionValue]) -> Void,
        onCancel: @escaping () -> Void
    ) {
        self.operation = operation
        self.configuration = configuration
        self.onSubmit = onSubmit
        self.onCancel = onCancel
        _selectedVolumeID = State(initialValue: configuration.defaultVolumeID.isEmpty ? (configuration.volumes.first?.id ?? "") : configuration.defaultVolumeID)
        _startAfterInstall = State(initialValue: configuration.canStart)
        var defaults: [String: NasPackageOptionValue] = [:]
        for field in configuration.fields where field.kind != .description {
            defaults[field.id] = field.defaultValue
        }
        _fieldValues = State(initialValue: defaults)
    }

    private var canSubmit: Bool {
        let licenseOK = configuration.license == nil || licenseAccepted
        let volumeOK = configuration.volumes.isEmpty || !selectedVolumeID.isEmpty
        return licenseOK && volumeOK && configuration.accepts(fieldValues)
    }

    var body: some View {
        LSDialogCard(
            systemImage: "checklist",
            title: L10n.string("ios.nas.packages.options.title", operation.packageName),
            message: L10n.string("ios.nas.packages.options.subtitle", configuration.version)
        ) {
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    if !configuration.volumes.isEmpty {
                        VStack(alignment: .leading, spacing: 6) {
                            Text(L10n.string("ios.nas.packages.options.volume"))
                                .font(.caption.weight(.medium))
                                .foregroundStyle(.secondary)
                            ForEach(configuration.volumes) { vol in
                                Button {
                                    selectedVolumeID = vol.id
                                } label: {
                                    HStack {
                                        Text(vol.name).font(.subheadline)
                                        Spacer()
                                        if selectedVolumeID == vol.id {
                                            Image(systemName: "checkmark.circle.fill")
                                                .foregroundStyle(palette.accent)
                                        }
                                    }
                                    .padding(.horizontal, 12)
                                    .padding(.vertical, 8)
                                    .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                                }
                                .buttonStyle(.plain)
                            }
                        }
                    }

                    ForEach(configuration.fields) { field in
                        fieldRow(field)
                    }

                    if configuration.canStart {
                        Toggle(L10n.string("ios.nas.packages.options.start-after"), isOn: $startAfterInstall)
                            .font(.subheadline)
                            .tint(palette.accent)
                    }

                    if let license = configuration.license {
                        VStack(alignment: .leading, spacing: 8) {
                            Text(L10n.string("ios.nas.packages.options.license"))
                                .font(.caption.weight(.medium))
                                .foregroundStyle(.secondary)
                            ScrollView {
                                Text(license)
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                                    .frame(maxWidth: .infinity, alignment: .leading)
                            }
                            .frame(maxHeight: 110)
                            .padding(10)
                            .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))

                            Toggle(L10n.string("ios.nas.packages.options.license-agree"), isOn: $licenseAccepted)
                                .font(.subheadline)
                                .tint(palette.accent)
                        }
                    }
                }
            }
            .frame(maxHeight: 300)
        } actions: {
            Button(L10n.string("ios.nas.packages.options.continue")) {
                dismiss()
                onSubmit(selectedVolumeID, startAfterInstall, licenseAccepted, fieldValues)
            }
            .buttonStyle(LSPrimaryButtonStyle())
            .disabled(!canSubmit)

            Button(L10n.string("ios.common.cancel")) {
                dismiss()
                onCancel()
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    @ViewBuilder
    private func fieldRow(_ field: NasPackageInstallField) -> some View {
        switch field.kind {
        case .description:
            Text(field.label)
                .font(.caption)
                .foregroundStyle(.secondary)
        case .text, .password:
            VStack(alignment: .leading, spacing: 4) {
                Text(field.label)
                    .font(.caption.weight(.medium))
                    .foregroundStyle(.secondary)
                LSDialogTextField(
                    placeholder: field.label,
                    text: Binding(
                        get: {
                            if case .text(let s) = fieldValues[field.id] { return s }
                            return ""
                        },
                        set: { fieldValues[field.id] = .text($0) }
                    ),
                    isSecure: field.kind == .password
                )
            }
        case .toggle, .radio:
            Toggle(
                field.label,
                isOn: Binding(
                    get: {
                        if case .flag(let b) = fieldValues[field.id] { return b }
                        return false
                    },
                    set: { newValue in
                        if field.kind == .radio, let group = field.group, newValue {
                            for other in configuration.fields where other.group == group {
                                fieldValues[other.id] = .flag(other.id == field.id)
                            }
                        } else {
                            fieldValues[field.id] = .flag(newValue)
                        }
                    }
                )
            )
            .font(.subheadline)
            .tint(palette.accent)
        case .choice:
            VStack(alignment: .leading, spacing: 4) {
                Text(field.label)
                    .font(.caption.weight(.medium))
                    .foregroundStyle(.secondary)
                Picker(
                    field.label,
                    selection: Binding(
                        get: {
                            if case .text(let s) = fieldValues[field.id] { return s }
                            return field.choices.first?.id ?? ""
                        },
                        set: { fieldValues[field.id] = .text($0) }
                    )
                ) {
                    ForEach(field.choices) { choice in
                        Text(choice.name).tag(choice.id)
                    }
                }
                .pickerStyle(.menu)
            }
        }
    }
}
