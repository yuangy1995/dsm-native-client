import DsmCore
import DsmLocalization
import SwiftUI

/// 设备管理 — 系统日志页：拉取充足条数（上限 500），支持时间筛选（全部/今天/7 天/30 天）、严重级别筛选（全部/错误/警告/信息）与按需搜索。
struct MobileNasLogsView: View {
    let store: MobileNasAdminStore

    @State private var showTimePopover = false
    @Environment(\.lsPalette) private var palette

    var body: some View {
        VStack(spacing: 0) {
            filtersHeader
            mainBody
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        }
    }

    // MARK: - 紧凑时间下拉与带实时计数的严重级别筛选栏

    private var filtersHeader: some View {
        let counts = store.logSeverityCounts
        let visibleCount = store.filteredLogs.count
        return VStack(spacing: 8) {
            HStack(spacing: 10) {
                Button {
                    showTimePopover = true
                } label: {
                    HStack(spacing: 6) {
                        Image(systemName: "clock")
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(palette.accent)
                        Text(L10n.string(store.logTimeRange.titleKey))
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(.primary)
                        Image(systemName: "chevron.down")
                            .font(.caption2.weight(.semibold))
                            .foregroundStyle(.secondary)
                    }
                    .padding(.horizontal, 12)
                    .frame(minHeight: 32)
                    .background(palette.surface, in: Capsule())
                    .overlay(Capsule().strokeBorder(palette.stroke, lineWidth: 1))
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.nas.logs.time.select"))
                .accessibilityIdentifier("nas.logs.time.picker")
                .lsPopover(isPresented: $showTimePopover, arrowEdge: .top) {
                    VStack(alignment: .leading, spacing: 0) {
                        ForEach(MobileNasLogTimeRange.allCases) { range in
                            LSMenuRow(
                                title: L10n.string(range.titleKey),
                                systemImage: "clock",
                                isSelected: store.logTimeRange == range
                            ) {
                                store.logTimeRange = range
                                showTimePopover = false
                            }
                        }
                    }
                }

                Spacer(minLength: 8)

                Text(L10n.string("ios.nas.logs.showing-count", visibleCount, store.logEntries.count))
                    .font(.caption.monospacedDigit())
                    .foregroundStyle(.secondary)
            }
            .padding(.horizontal, LSMetrics.pagePadding)

            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 8) {
                    ForEach(MobileNasLogSeverity.allCases) { level in
                        let selected = store.logSeverity == level
                        let tint = severityTint(level)
                        let levelCount = counts.count(for: level)
                        Button {
                            store.logSeverity = level
                        } label: {
                            HStack(spacing: 5) {
                                if level != .all {
                                    Circle()
                                        .fill(selected ? Color.white : tint)
                                        .frame(width: 6, height: 6)
                                }
                                Text(L10n.string("ios.nas.logs.count-badge", L10n.string(level.titleKey), levelCount))
                                    .monospacedDigit()
                            }
                            .font(.caption.weight(selected ? .semibold : .medium))
                            .foregroundStyle(selected ? .white : .secondary)
                            .padding(.horizontal, 12)
                            .padding(.vertical, 6)
                            .background(selected ? tint : palette.surface, in: Capsule())
                            .overlay(Capsule().strokeBorder(selected ? .clear : palette.stroke, lineWidth: 1))
                        }
                        .buttonStyle(.plain)
                        .accessibilityAddTraits(selected ? .isSelected : [])
                        .accessibilityIdentifier("nas.logs.level.\(level.rawValue)")
                    }
                }
                .padding(.horizontal, LSMetrics.pagePadding)
            }
        }
        .padding(.vertical, 10)
    }

    @ViewBuilder
    private var mainBody: some View {
        if store.logsLoading && store.logEntries.isEmpty {
            MobileNasLoadingState(message: L10n.string("ios.nas.logs.loading"))
        } else if let error = store.logsError, store.logEntries.isEmpty {
            LSEmptyState(
                systemImage: "doc.text.magnifyingglass",
                title: L10n.string("ios.nas.logs.error.title"),
                message: error
            ) {
                Button(L10n.string("ios.nas.retry")) {
                    Task { await store.loadLogs(silent: false) }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .frame(maxWidth: 180)
            }
        } else {
            let entries = store.filteredLogs
            if entries.isEmpty {
                let hasFilter = store.logTimeRange != .all
                    || store.logSeverity != .all
                    || !store.logSearchQuery.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
                LSEmptyState(
                    systemImage: "doc.text",
                    title: L10n.string(hasFilter ? "ios.nas.logs.filtered-empty.title" : "ios.nas.logs.empty.title"),
                    message: L10n.string(hasFilter ? "ios.nas.logs.filtered-empty.message" : "ios.nas.logs.empty.message")
                ) {
                    if hasFilter {
                        Button(L10n.string("ios.nas.filter.reset")) {
                            store.logTimeRange = .all
                            store.logSeverity = .all
                            store.logSearchQuery = ""
                        }
                        .buttonStyle(LSSecondaryButtonStyle())
                        .frame(maxWidth: 180)
                    }
                }
            } else {
                ScrollView {
                    LazyVStack(alignment: .leading, spacing: 10) {
                        MobileNasSectionTitle(
                            title: L10n.string("ios.nas.logs.section"),
                            trailing: L10n.string("ios.nas.logs.showing-count", entries.count, store.logEntries.count)
                        )
                        VStack(spacing: 0) {
                            ForEach(Array(entries.enumerated()), id: \.element.id) { index, entry in
                                logRow(entry)
                                if index < entries.count - 1 {
                                    Rectangle().fill(palette.separator).frame(height: 1).padding(.leading, 14)
                                }
                            }
                        }
                        .lsCard()
                    }
                    .padding(.horizontal, LSMetrics.pagePadding)
                    .padding(.bottom, LSMetrics.pagePadding)
                }
                .refreshable {
                    await store.loadLogs(silent: false)
                }
            }
        }
    }

    private func logRow(_ entry: NasLogEntry) -> some View {
        let severity = MobileNasLogFilter.classifyLevel(entry.level)
        let tint = severityTint(severity)
        return VStack(alignment: .leading, spacing: 6) {
            HStack(spacing: 8) {
                Text(L10n.string(severity.titleKey))
                    .font(.caption2.weight(.semibold))
                    .foregroundStyle(tint)
                    .padding(.horizontal, 7)
                    .padding(.vertical, 2)
                    .background(tint.opacity(0.12), in: Capsule())

                if let account = entry.account, !account.isEmpty {
                    Text(account)
                        .font(.caption.weight(.medium))
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                }

                Spacer(minLength: 6)

                if let date = entry.date {
                    Text(MobileNasMetricFormatter.dateTime(date))
                        .font(.caption2)
                        .foregroundStyle(.secondary)
                }
            }

            // 服务器日志正文保持原文不改写。
            Text(entry.message)
                .font(.subheadline)
                .foregroundStyle(.primary)
                .fixedSize(horizontal: false, vertical: true)

            if let source = entry.source?.trimmingCharacters(in: .whitespacesAndNewlines), !source.isEmpty {
                Text(source)
                    .font(.caption2)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
            }
        }
        .padding(.horizontal, 14)
        .padding(.vertical, 12)
    }

    private func severityTint(_ severity: MobileNasLogSeverity) -> Color {
        switch severity {
        case .all: palette.accent
        case .error: palette.danger
        case .warning: Color(red: 0.90, green: 0.56, blue: 0.14)
        case .info: palette.accent
        }
    }
}
