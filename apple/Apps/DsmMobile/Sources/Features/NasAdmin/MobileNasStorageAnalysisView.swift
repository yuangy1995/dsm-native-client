import DsmCore
import DsmFileFeature
import DsmLocalization
import Foundation
import Observation
import SwiftUI

// MARK: - 主动空间分析状态管理

enum MobileStorageAnalysisScopeMode: String, CaseIterable, Identifiable, Equatable, Sendable {
    case allShares
    case selectedLocations

    var id: String { rawValue }

    var title: String {
        switch self {
        case .allShares: L10n.string("ios.nas.storage.analysis.scope.all")
        case .selectedLocations: L10n.string("ios.nas.storage.analysis.scope.custom")
        }
    }
}

enum MobileStorageAnalysisSection: String, CaseIterable, Identifiable, Equatable, Sendable {
    case directories
    case largeFiles
    case categories
    case duplicates
    case owners

    var id: String { rawValue }

    var title: String {
        switch self {
        case .directories: L10n.string("ios.nas.storage.analysis.section.directories")
        case .largeFiles: L10n.string("ios.nas.storage.analysis.section.large-files")
        case .categories: L10n.string("ios.nas.storage.analysis.section.categories")
        case .duplicates: L10n.string("ios.nas.storage.analysis.section.duplicates")
        case .owners: L10n.string("ios.nas.storage.analysis.section.owners")
        }
    }
}

@MainActor
@Observable
final class MobileStorageAnalysisStore {
    private let repositoryProvider: @MainActor @Sendable () -> any FileRepository

    var scopeMode: MobileStorageAnalysisScopeMode = .allShares
    var selectedTargets: [StorageAnalysisTarget] = []
    var selectedSection: MobileStorageAnalysisSection = .directories

    private(set) var snapshot: StorageAnalysisSnapshot?
    private(set) var progress: StorageAnalysisProgress?
    private(set) var isAnalyzing = false
    private(set) var errorMessage: String?

    @ObservationIgnored private var analysisTask: Task<Void, Never>?

    init(repositoryProvider: @escaping @MainActor @Sendable () -> any FileRepository) {
        self.repositoryProvider = repositoryProvider
    }

    var canStartAnalysis: Bool {
        guard !isAnalyzing else { return false }
        switch scopeMode {
        case .allShares:
            return true
        case .selectedLocations:
            return !selectedTargets.isEmpty
        }
    }

    var totalReclaimableDuplicateBytes: Int64 {
        snapshot?.duplicateGroups.reduce(Int64(0)) { $0 + $1.reclaimableBytes } ?? 0
    }

    var activeTargetsForScan: [StorageAnalysisTarget]? {
        switch scopeMode {
        case .allShares:
            return nil
        case .selectedLocations:
            return selectedTargets
        }
    }

    func toggleShareTarget(_ target: StorageAnalysisTarget) {
        if let index = selectedTargets.firstIndex(where: { $0.path == target.path }) {
            selectedTargets.remove(at: index)
        } else {
            selectedTargets.append(target)
        }
    }

    func setSingleFolderTarget(_ target: StorageAnalysisTarget) {
        scopeMode = .selectedLocations
        selectedTargets = [target]
    }

    func removeTarget(path: String) {
        selectedTargets.removeAll { $0.path == path }
    }

    func listAvailableShares() async throws -> [FileItem] {
        let repo = repositoryProvider()
        var shares: [FileItem] = []
        var offset = 0
        repeat {
            try Task.checkCancellation()
            let page = try await repo.listShares(offset: offset, limit: 200)
            shares.append(contentsOf: page.items.filter {
                guard !$0.isRecyclePath else { return false }
                guard let mountType = $0.mountPointType?.lowercased(), !mountType.isEmpty else { return true }
                return mountType == "normal"
            })
            offset += page.items.count
            if !page.hasMore || page.items.isEmpty { break }
        } while true
        return shares
    }

    func listSubfolders(at path: String) async throws -> [FileItem] {
        let repo = repositoryProvider()
        var folders: [FileItem] = []
        var offset = 0
        repeat {
            try Task.checkCancellation()
            let page = try await repo.listFolder(path: path, offset: offset, limit: 200)
            folders.append(contentsOf: page.items.filter { $0.isDirectory && !$0.isRecyclePath })
            offset += page.items.count
            if !page.hasMore || page.items.isEmpty { break }
        } while true
        return folders
    }

    func beginAnalysis() {
        guard canStartAnalysis else { return }
        let targets = activeTargetsForScan
        let engine = StorageAnalysisEngine(repository: repositoryProvider())
        errorMessage = nil
        isAnalyzing = true
        progress = StorageAnalysisProgress(
            title: L10n.string("ios.nas.storage.analysis.progress.preparing"),
            completed: 0,
            total: 0
        )
        analysisTask?.cancel()
        analysisTask = Task { [weak self] in
            guard let self else { return }
            do {
                let result = try await engine.analyze(targets: targets) { [weak self] current in
                    self?.progress = current
                }
                guard !Task.isCancelled else { return }
                self.snapshot = result
            } catch is CancellationError {
                self.errorMessage = nil
            } catch let error as AppError {
                self.errorMessage = error.safeUserMessage
            } catch {
                self.errorMessage = L10n.string("ios.nas.storage.analysis.error.failed")
            }
            self.isAnalyzing = false
            self.progress = nil
            self.analysisTask = nil
        }
    }

    func cancelAnalysis() {
        analysisTask?.cancel()
        analysisTask = nil
        isAnalyzing = false
        progress = nil
    }
}

// MARK: - 主动空间分析全屏子页

struct MobileNasStorageAnalysisView: View {
    let context: MobileWorkspaceContext

    @Environment(\.lsPalette) private var palette
    @State private var store: MobileStorageAnalysisStore
    @State private var isScopePickerPresented = false

    init(context: MobileWorkspaceContext) {
        self.context = context
        _store = State(initialValue: MobileStorageAnalysisStore { context.files })
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 18) {
                scopeControlCard

                if store.isAnalyzing {
                    scanningProgressCard
                }

                if let error = store.errorMessage {
                    errorBannerCard(error)
                }

                if let snapshot = store.snapshot {
                    if snapshot.scannedFileCount == 0 {
                        LSEmptyState(
                            systemImage: "folder.badge.questionmark",
                            title: L10n.string("ios.nas.storage.analysis.empty-result.title"),
                            message: L10n.string("ios.nas.storage.analysis.empty-result.message")
                        )
                        .frame(minHeight: 240)
                    } else {
                        reportSummarySection(snapshot)
                        logicalVsReclaimableNoteCard
                        sectionTabsBar
                        reportDetailContent(snapshot)
                    }
                } else if !store.isAnalyzing {
                    LSEmptyState(
                        systemImage: "chart.pie",
                        title: L10n.string("ios.nas.storage.analysis.idle.title"),
                        message: L10n.string("ios.nas.storage.analysis.idle.message")
                    ) {
                        Button(L10n.string("ios.nas.storage.analysis.action.start")) {
                            store.beginAnalysis()
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .disabled(!store.canStartAnalysis)
                        .frame(maxWidth: 220)
                    }
                    .frame(minHeight: 280)
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.nas.storage.analysis.title"))
        .navigationBarTitleDisplayMode(.inline)
        .navigationDestination(isPresented: $isScopePickerPresented) {
            MobileStorageScopePickerView(store: store)
        }
    }

    // MARK: - 扫描范围与触发控制卡

    private var scopeControlCard: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(L10n.string("ios.nas.storage.analysis.scope.title"))
                .font(.subheadline.weight(.semibold))

            Picker(L10n.string("ios.nas.storage.analysis.scope.title"), selection: $store.scopeMode) {
                ForEach(MobileStorageAnalysisScopeMode.allCases) { mode in
                    Text(mode.title).tag(mode)
                }
            }
            .pickerStyle(.segmented)
            .disabled(store.isAnalyzing)

            if store.scopeMode == .selectedLocations {
                VStack(alignment: .leading, spacing: 10) {
                    if store.selectedTargets.isEmpty {
                        Text(L10n.string("ios.nas.storage.analysis.scope.none-selected"))
                            .font(.footnote)
                            .foregroundStyle(.secondary)
                    } else {
                        VStack(spacing: 8) {
                            ForEach(store.selectedTargets) { target in
                                HStack(spacing: 10) {
                                    Image(systemName: "folder.fill")
                                        .foregroundStyle(palette.accent)
                                    VStack(alignment: .leading, spacing: 2) {
                                        Text(target.name)
                                            .font(.subheadline.weight(.medium))
                                            .lineLimit(1)
                                        Text(target.path)
                                            .font(.caption)
                                            .foregroundStyle(.secondary)
                                            .lineLimit(1)
                                            .truncationMode(.middle)
                                    }
                                    Spacer()
                                    if !store.isAnalyzing {
                                        Button {
                                            store.removeTarget(path: target.path)
                                        } label: {
                                            Image(systemName: "xmark.circle.fill")
                                                .foregroundStyle(.tertiary)
                                        }
                                        .buttonStyle(.plain)
                                        .accessibilityLabel(L10n.string("ios.nas.storage.analysis.scope.remove"))
                                    }
                                }
                                .padding(.horizontal, 12)
                                .padding(.vertical, 8)
                                .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                            }
                        }
                    }

                    Button {
                        isScopePickerPresented = true
                    } label: {
                        Label(
                            L10n.string(
                                store.selectedTargets.isEmpty
                                    ? "ios.nas.storage.analysis.scope.choose"
                                    : "ios.nas.storage.analysis.scope.change"
                            ),
                            systemImage: "folder.badge.plus"
                        )
                    }
                    .buttonStyle(LSSecondaryButtonStyle())
                    .disabled(store.isAnalyzing)
                }
            }

            if store.isAnalyzing {
                Button(role: .destructive) {
                    store.cancelAnalysis()
                } label: {
                    Label(L10n.string("ios.nas.storage.analysis.action.cancel"), systemImage: "stop.circle")
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))
            } else {
                Button {
                    store.beginAnalysis()
                } label: {
                    Label(
                        L10n.string(
                            store.snapshot == nil
                                ? "ios.nas.storage.analysis.action.start"
                                : "ios.nas.storage.analysis.action.rescan"
                        ),
                        systemImage: "play.fill"
                    )
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(!store.canStartAnalysis)
            }
        }
        .padding(16)
        .lsCard()
    }

    private var scanningProgressCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            HStack(spacing: 10) {
                ProgressView()
                    .controlSize(.small)
                Text(store.progress?.title ?? L10n.string("ios.nas.storage.analysis.progress.preparing"))
                    .font(.subheadline.weight(.semibold))
                    .lineLimit(2)
            }

            if let fraction = store.progress?.fraction {
                ProgressView(value: fraction)
                    .tint(palette.accent)
            } else {
                ProgressView()
                    .progressViewStyle(.linear)
                    .tint(palette.accent)
            }

            if let progress = store.progress, progress.total > 0 {
                HStack {
                    Text(L10n.string("ios.nas.storage.analysis.progress.can-cancel"))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                    Spacer()
                    Text("\(min(progress.completed + 1, progress.total)) / \(progress.total)")
                        .font(.caption.monospacedDigit())
                        .foregroundStyle(.secondary)
                }
            }
        }
        .padding(16)
        .lsCard()
    }

    private func errorBannerCard(_ message: String) -> some View {
        HStack(alignment: .top, spacing: 10) {
            Image(systemName: "exclamationmark.triangle.fill")
                .foregroundStyle(.orange)
                .padding(.top, 2)
            Text(message)
                .font(.footnote)
                .foregroundStyle(.primary)
            Spacer(minLength: 0)
        }
        .padding(14)
        .lsCard()
    }

    // MARK: - 统计总览与逻辑占用说明

    private func reportSummarySection(_ snapshot: StorageAnalysisSnapshot) -> some View {
        let columns = [GridItem(.flexible(), spacing: 12), GridItem(.flexible(), spacing: 12)]
        return VStack(alignment: .leading, spacing: 10) {
            HStack {
                Text(L10n.string("ios.nas.storage.analysis.summary.title"))
                    .font(.footnote.weight(.semibold))
                    .foregroundStyle(.secondary)
                Spacer()
                Text(snapshot.generatedAt.formatted(.dateTime.month().day().hour().minute().locale(L10n.locale)))
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
            .padding(.horizontal, 4)

            LazyVGrid(columns: columns, spacing: 12) {
                metricCard(
                    icon: "chart.pie.fill",
                    tint: palette.accent,
                    title: L10n.string("ios.nas.storage.analysis.metric.logical-size"),
                    value: MobileNasMetricFormatter.bytes(snapshot.scannedBytes),
                    detail: L10n.string("ios.nas.storage.analysis.metric.logical-size.detail")
                )
                metricCard(
                    icon: "square.on.square",
                    tint: .orange,
                    title: L10n.string("ios.nas.storage.analysis.metric.duplicate-savings"),
                    value: MobileNasMetricFormatter.bytes(store.totalReclaimableDuplicateBytes),
                    detail: L10n.string("ios.nas.storage.analysis.metric.duplicate-groups", snapshot.duplicateGroups.count)
                )
                metricCard(
                    icon: "doc.on.doc",
                    tint: .blue,
                    title: L10n.string("ios.nas.storage.analysis.metric.file-count"),
                    value: snapshot.scannedFileCount.formatted(.number.locale(L10n.locale)),
                    detail: L10n.string("ios.nas.storage.analysis.metric.excludes-recycle")
                )
                metricCard(
                    icon: "folder.fill",
                    tint: .teal,
                    title: L10n.string("ios.nas.storage.analysis.metric.locations"),
                    value: snapshot.shares.count.formatted(.number.locale(L10n.locale)),
                    detail: L10n.string("ios.nas.storage.analysis.metric.directories-count", snapshot.largeDirectories.count)
                )
            }
        }
    }

    private func metricCard(
        icon: String,
        tint: Color,
        title: String,
        value: String,
        detail: String
    ) -> some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 6) {
                Image(systemName: icon)
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(tint)
                Text(title)
                    .font(.caption.weight(.medium))
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
            Text(value)
                .font(.title3.weight(.bold).monospacedDigit())
                .lineLimit(1)
                .minimumScaleFactor(0.75)
            Text(detail)
                .font(.caption2)
                .foregroundStyle(.secondary)
                .lineLimit(2)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(14)
        .lsCard()
    }

    private var logicalVsReclaimableNoteCard: some View {
        HStack(alignment: .top, spacing: 10) {
            Image(systemName: "info.circle.fill")
                .foregroundStyle(palette.accent)
                .padding(.top, 2)
            VStack(alignment: .leading, spacing: 4) {
                Text(L10n.string("ios.nas.storage.analysis.space-note.title"))
                    .font(.footnote.weight(.semibold))
                Text(L10n.string("ios.nas.storage.analysis.space-note.body"))
                    .font(.caption)
                    .foregroundStyle(.secondary)
            }
        }
        .padding(14)
        .lsCard()
    }

    // MARK: - 分布明细标签与列表

    private var sectionTabsBar: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                ForEach(MobileStorageAnalysisSection.allCases) { section in
                    let isSelected = store.selectedSection == section
                    Button {
                        store.selectedSection = section
                    } label: {
                        Text(section.title)
                            .font(.footnote.weight(isSelected ? .semibold : .medium))
                            .foregroundStyle(isSelected ? palette.accent : .secondary)
                            .padding(.horizontal, 13)
                            .padding(.vertical, 7)
                            .background(
                                isSelected ? palette.accent.opacity(0.12) : palette.surface,
                                in: Capsule()
                            )
                            .overlay(
                                Capsule().strokeBorder(isSelected ? palette.accent.opacity(0.45) : palette.stroke, lineWidth: 1)
                            )
                    }
                    .buttonStyle(.plain)
                }
            }
        }
    }

    @ViewBuilder
    private func reportDetailContent(_ snapshot: StorageAnalysisSnapshot) -> some View {
        switch store.selectedSection {
        case .directories:
            directoriesBreakdown(snapshot)
        case .largeFiles:
            largeFilesList(snapshot.largeFiles)
        case .categories:
            usageBarsCard(
                title: L10n.string("ios.nas.storage.analysis.section.categories"),
                rows: snapshot.categories.map { ($0.name, nil, $0.usedBytes, $0.fileCount) }
            )
        case .duplicates:
            duplicatesList(snapshot)
        case .owners:
            usageBarsCard(
                title: L10n.string("ios.nas.storage.analysis.section.owners"),
                rows: snapshot.owners.map { ($0.name, nil, $0.usedBytes, $0.fileCount) }
            )
        }
    }

    @ViewBuilder
    private func directoriesBreakdown(_ snapshot: StorageAnalysisSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 14) {
            if !snapshot.shares.isEmpty {
                usageBarsCard(
                    title: L10n.string("ios.nas.storage.analysis.roots.title"),
                    rows: snapshot.shares.map { ($0.name, $0.path, $0.usedBytes, $0.fileCount) }
                )
            }
            if !snapshot.largeDirectories.isEmpty {
                usageBarsCard(
                    title: L10n.string("ios.nas.storage.analysis.subfolders.title"),
                    rows: snapshot.largeDirectories.prefix(50).map { ($0.name, $0.path, $0.usedBytes, $0.fileCount) }
                )
            }
        }
    }

    private func usageBarsCard(
        title: String,
        rows: [(name: String, subtitle: String?, bytes: Int64, count: Int)]
    ) -> some View {
        let maxBytes = max(rows.map(\.bytes).max() ?? 1, 1)
        return VStack(alignment: .leading, spacing: 10) {
            MobileNasSectionTitle(title: title, trailing: L10n.string("ios.nas.count.items", rows.count))
            if rows.isEmpty {
                Text(L10n.string("ios.nas.storage.analysis.section.empty"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(16)
                    .lsCard()
            } else {
                VStack(spacing: 0) {
                    ForEach(Array(rows.enumerated()), id: \.offset) { index, row in
                        VStack(alignment: .leading, spacing: 6) {
                            HStack(alignment: .firstTextBaseline, spacing: 8) {
                                Text(row.name)
                                    .font(.subheadline.weight(.semibold))
                                    .lineLimit(1)
                                Spacer(minLength: 8)
                                Text(MobileNasMetricFormatter.bytes(row.bytes))
                                    .font(.subheadline.weight(.semibold).monospacedDigit())
                            }
                            if let subtitle = row.subtitle, !subtitle.isEmpty {
                                Text(subtitle)
                                    .font(.caption2)
                                    .foregroundStyle(.secondary)
                                    .lineLimit(1)
                                    .truncationMode(.middle)
                            }
                            HStack(spacing: 10) {
                                MobileNasSoftProgressBar(
                                    fraction: Double(row.bytes) / Double(maxBytes),
                                    tint: palette.accent
                                )
                                Text(L10n.string("ios.nas.storage.analysis.file-count", row.count))
                                    .font(.caption2.monospacedDigit())
                                    .foregroundStyle(.secondary)
                                    .fixedSize()
                            }
                        }
                        .padding(.horizontal, 14)
                        .padding(.vertical, 12)

                        if index < rows.count - 1 {
                            Rectangle()
                                .fill(palette.separator)
                                .frame(height: 1)
                                .padding(.leading, 14)
                        }
                    }
                }
                .lsCard()
            }
        }
    }

    private func largeFilesList(_ files: [FileItem]) -> some View {
        VStack(alignment: .leading, spacing: 10) {
            MobileNasSectionTitle(
                title: L10n.string("ios.nas.storage.analysis.section.large-files"),
                trailing: L10n.string("ios.nas.count.items", files.count)
            )
            if files.isEmpty {
                Text(L10n.string("ios.nas.storage.analysis.section.empty"))
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(16)
                    .lsCard()
            } else {
                VStack(spacing: 0) {
                    ForEach(Array(files.prefix(100).enumerated()), id: \.element.id) { index, file in
                        HStack(spacing: 12) {
                            Image(systemName: MobileFilesHelpers.iconName(for: file))
                                .font(.system(size: 16, weight: .medium))
                                .foregroundStyle(.secondary)
                                .frame(width: 26)
                            VStack(alignment: .leading, spacing: 3) {
                                Text(file.name)
                                    .font(.subheadline.weight(.medium))
                                    .lineLimit(1)
                                Text(file.path)
                                    .font(.caption2)
                                    .foregroundStyle(.secondary)
                                    .lineLimit(1)
                                    .truncationMode(.middle)
                            }
                            Spacer(minLength: 8)
                            Text(MobileNasMetricFormatter.bytes(file.sizeBytes))
                                .font(.caption.weight(.semibold).monospacedDigit())
                        }
                        .padding(.horizontal, 14)
                        .padding(.vertical, 11)

                        if index < min(files.count, 100) - 1 {
                            Rectangle()
                                .fill(palette.separator)
                                .frame(height: 1)
                                .padding(.leading, 52)
                        }
                    }
                }
                .lsCard()
            }
        }
    }

    private func duplicatesList(_ snapshot: StorageAnalysisSnapshot) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            if snapshot.duplicateCheckUnavailable {
                infoNotice(L10n.string("ios.nas.storage.analysis.duplicates.unavailable"))
            } else if snapshot.duplicateCheckWasLimited {
                infoNotice(L10n.string("ios.nas.storage.analysis.duplicates.limited"))
            }

            if snapshot.duplicateGroups.isEmpty {
                LSEmptyState(
                    systemImage: "checkmark.circle",
                    title: L10n.string("ios.nas.storage.analysis.duplicates.empty.title"),
                    message: L10n.string("ios.nas.storage.analysis.duplicates.empty.message")
                )
                .frame(minHeight: 180)
            } else {
                ForEach(snapshot.duplicateGroups) { group in
                    VStack(alignment: .leading, spacing: 8) {
                        HStack {
                            Text(L10n.string("ios.nas.storage.analysis.duplicates.copies", group.files.count))
                                .font(.subheadline.weight(.semibold))
                            Spacer()
                            Text(L10n.string("ios.nas.storage.analysis.duplicates.reclaimable", MobileNasMetricFormatter.bytes(group.reclaimableBytes)))
                                .font(.caption.weight(.semibold))
                                .foregroundStyle(.orange)
                        }
                        ForEach(group.files) { file in
                            HStack(spacing: 8) {
                                Text(file.path)
                                    .font(.caption)
                                    .foregroundStyle(.secondary)
                                    .lineLimit(1)
                                    .truncationMode(.middle)
                                Spacer()
                                Text(MobileNasMetricFormatter.bytes(file.sizeBytes))
                                    .font(.caption2.monospacedDigit())
                                    .foregroundStyle(.secondary)
                            }
                        }
                    }
                    .padding(14)
                    .lsCard()
                }
            }
        }
    }

    private func infoNotice(_ message: String) -> some View {
        HStack(alignment: .top, spacing: 8) {
            Image(systemName: "info.circle")
                .foregroundStyle(.secondary)
                .padding(.top, 2)
            Text(message)
                .font(.caption)
                .foregroundStyle(.secondary)
            Spacer(minLength: 0)
        }
        .padding(12)
        .lsCard()
    }
}

// MARK: - 共享文件夹与子目录选择器

private struct MobileStorageScopePickerView: View {
    let store: MobileStorageAnalysisStore

    @Environment(\.dismiss) private var dismiss
    @Environment(\.lsPalette) private var palette
    @State private var currentPath: String?
    @State private var items: [FileItem] = []
    @State private var isLoading = true
    @State private var errorMessage: String?

    private var breadcrumbs: [MobileFilesBreadcrumb] {
        guard let currentPath else { return [] }
        return MobileFilesHelpers.breadcrumbs(for: currentPath)
    }

    var body: some View {
        VStack(spacing: 0) {
            if let currentPath {
                HStack(spacing: 8) {
                    Button {
                        let parent = MobileFilesHelpers.parentPath(of: currentPath)
                        self.currentPath = parent == "/" ? nil : parent
                    } label: {
                        Image(systemName: "arrow.up")
                            .font(.system(size: 12, weight: .semibold))
                            .foregroundStyle(palette.accent)
                            .frame(width: 26, height: 26)
                            .background(palette.surface, in: Circle())
                            .overlay(Circle().strokeBorder(palette.stroke, lineWidth: 1))
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel(L10n.string("ios.files.action.parent-folder"))

                    ScrollView(.horizontal, showsIndicators: false) {
                        HStack(spacing: 6) {
                            Button(L10n.string("ios.files.section.shares")) {
                                self.currentPath = nil
                            }
                            .font(.caption.weight(.medium))
                            .foregroundStyle(palette.accent)

                            ForEach(breadcrumbs) { crumb in
                                Image(systemName: "chevron.right")
                                    .font(.caption2)
                                    .foregroundStyle(.tertiary)
                                Button(crumb.title) {
                                    self.currentPath = crumb.path
                                }
                                .font(.caption.weight(crumb.path == currentPath ? .semibold : .medium))
                                .foregroundStyle(crumb.path == currentPath ? .primary : palette.accent)
                                .disabled(crumb.path == currentPath)
                            }
                        }
                    }
                }
                .padding(.horizontal, LSMetrics.pagePadding)
                .padding(.vertical, 10)
            }

            Group {
                if isLoading && items.isEmpty {
                    ProgressView()
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else if let errorMessage, items.isEmpty {
                    LSEmptyState(
                        systemImage: "folder.badge.questionmark",
                        title: L10n.string("ios.files.load-failed.title"),
                        message: errorMessage
                    ) {
                        Button(L10n.string("ios.files.action.retry")) {
                            Task { await loadCurrentLevel() }
                        }
                        .buttonStyle(LSPrimaryButtonStyle())
                        .frame(maxWidth: 180)
                    }
                } else if items.isEmpty {
                    LSEmptyState(
                        systemImage: "folder",
                        title: L10n.string("ios.nas.storage.analysis.picker.no-subfolders.title"),
                        message: L10n.string("ios.nas.storage.analysis.picker.no-subfolders.message")
                    )
                } else {
                    ScrollView {
                        VStack(spacing: 0) {
                            ForEach(Array(items.enumerated()), id: \.element.id) { index, folder in
                                folderRow(folder)
                                if index < items.count - 1 {
                                    Rectangle()
                                        .fill(palette.separator)
                                        .frame(height: 1)
                                        .padding(.leading, 52)
                                }
                            }
                        }
                        .lsCard()
                        .padding(LSMetrics.pagePadding)
                    }
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)

            if let currentPath {
                VStack(spacing: 8) {
                    Button {
                        let name = (currentPath as NSString).lastPathComponent
                        store.setSingleFolderTarget(StorageAnalysisTarget(name: name, path: currentPath))
                        dismiss()
                    } label: {
                        Text(L10n.string("ios.nas.storage.analysis.picker.select-this-folder", (currentPath as NSString).lastPathComponent))
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                }
                .padding(LSMetrics.pagePadding)
                .background(palette.surface)
                .overlay(alignment: .top) {
                    Rectangle().fill(palette.separator).frame(height: 1)
                }
            }
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.nas.storage.analysis.picker.title"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button(L10n.string("ios.files.selection.done")) {
                    dismiss()
                }
                .disabled(store.selectedTargets.isEmpty)
            }
        }
        .task(id: currentPath ?? "/") {
            await loadCurrentLevel()
        }
    }

    private func folderRow(_ folder: FileItem) -> some View {
        let target = StorageAnalysisTarget(name: folder.name, path: folder.path)
        let isSelected = store.selectedTargets.contains { $0.path == folder.path }
        return HStack(spacing: 12) {
            Button {
                store.scopeMode = .selectedLocations
                store.toggleShareTarget(target)
            } label: {
                Image(systemName: isSelected ? "checkmark.circle.fill" : "circle")
                    .font(.system(size: 21))
                    .foregroundStyle(isSelected ? palette.accent : .secondary)
                    .frame(width: 28, height: 28)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(L10n.string("ios.nas.storage.analysis.picker.toggle", folder.name))

            Button {
                currentPath = folder.path
            } label: {
                HStack(spacing: 10) {
                    Image(systemName: "folder.fill")
                        .foregroundStyle(palette.accent)
                    VStack(alignment: .leading, spacing: 2) {
                        Text(folder.name)
                            .font(.body)
                            .foregroundStyle(.primary)
                            .lineLimit(1)
                        Text(folder.path)
                            .font(.caption)
                            .foregroundStyle(.secondary)
                            .lineLimit(1)
                            .truncationMode(.middle)
                    }
                    Spacer(minLength: 8)
                    Image(systemName: "chevron.right")
                        .font(.footnote.weight(.semibold))
                        .foregroundStyle(.tertiary)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 11)
    }

    private func loadCurrentLevel() async {
        isLoading = true
        errorMessage = nil
        defer { isLoading = false }
        do {
            if let currentPath {
                items = try await store.listSubfolders(at: currentPath)
            } else {
                items = try await store.listAvailableShares()
            }
        } catch is CancellationError {
            return
        } catch {
            errorMessage = MobileFilesModel.userMessage(for: error)
        }
    }
}
