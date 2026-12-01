import DsmCore
import DsmLocalization
import SwiftUI

struct NasSystemUpdateView: View {
    let model: NasSystemUpdateModel
    @Environment(\.dismiss) private var dismiss
    @State private var confirmsInstallation = false
    @State private var showsPreCheckSheet = false

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            HStack {
                Label(L10n.string("system-update.title"), systemImage: "arrow.triangle.2.circlepath")
                    .font(.title2.bold())
                Spacer()
                Button(L10n.string("system-update.close")) { dismiss() }.keyboardShortcut(.cancelAction)
            }
            if let current = model.info?.currentVersion {
                LabeledContent(L10n.string("system-update.current-version"), value: current)
            }
            if let target = model.plan?.version ?? model.info?.latestVersion {
                LabeledContent(L10n.string("system-update.target-version"), value: target)
            }
            Divider()
            Label(title, systemImage: model.phase == .completed || model.phase == .current ? "checkmark.circle" : "arrow.triangle.2.circlepath")
                .font(.headline).accessibilityIdentifier("system-update.phase")
            if model.shouldPoll || model.isBusy {
                if let percent = model.percent {
                    ProgressView(value: percent, total: 100) { Text(L10n.string("system-update.progress", Int(percent))) }
                } else { ProgressView().controlSize(.small) }
            }
            if model.phase == .reconnecting {
                Text(L10n.string("system-update.reconnecting-detail")).foregroundStyle(.secondary)
            } else if model.phase == .installing {
                Text(L10n.string("system-update.installing-detail")).foregroundStyle(.secondary)
            } else if model.phase == .ready && !model.canInstall {
                Text(L10n.string("system-update.use-dsm")).foregroundStyle(.secondary)
            }
            if let blocked = model.preCheckBlockedMessage, !blocked.isEmpty {
                VStack(alignment: .leading, spacing: 8) {
                    Label(L10n.string("system-update.precheck.blocked"), systemImage: "exclamationmark.triangle.fill")
                        .font(.callout.weight(.semibold))
                        .foregroundStyle(.orange)
                    ScrollView {
                        Text(blocked)
                            .font(.callout)
                            .foregroundStyle(.primary)
                            .textSelection(.enabled)
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .frame(maxHeight: 160)
                }
                .padding(12)
                .background(.orange.opacity(0.1), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 10, style: .continuous).strokeBorder(.orange.opacity(0.32), lineWidth: 1))
                .accessibilityIdentifier("system-update.precheck.blockedMessage")
            }
            if let error = model.errorMessage {
                Text(error).foregroundStyle(.secondary).textSelection(.enabled)
            }
            if let notes = model.info?.releaseNotes, !notes.isEmpty, !model.installationSubmitted {
                ScrollView { Text(notes).textSelection(.enabled).frame(maxWidth: .infinity, alignment: .leading) }
                    .frame(maxHeight: 140)
            }
            HStack {
                Button(L10n.string("system-update.refresh")) { Task { await model.refresh() } }
                Spacer()
                if model.phase == .available {
                    Button(L10n.string("system-update.download")) { Task { await model.download() } }.buttonStyle(.borderedProminent)
                }
                if model.phase == .ready && model.canInstall && !model.installationSubmitted {
                    Button(L10n.string("system-update.install")) {
                        Task {
                            let ready = await model.prepareInstallation()
                            guard ready, let plan = model.plan else { return }
                            if plan.preCheckNotice != nil || plan.eulaContent != nil {
                                showsPreCheckSheet = true
                            } else {
                                confirmsInstallation = true
                            }
                        }
                    }.buttonStyle(.borderedProminent)
                }
            }.disabled(model.isBusy)
        }
        .padding(24).frame(width: 520).fixedSize(horizontal: false, vertical: true)
        .task { await model.refresh() }
        .task(id: model.shouldPoll) { if model.shouldPoll { await model.monitor() } }
        .confirmationDialog(L10n.string("system-update.confirm-title"), isPresented: $confirmsInstallation, titleVisibility: .visible) {
            Button(L10n.string("system-update.install"), role: .destructive) { Task { await model.install() } }
            Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel) {}
        } message: { Text(L10n.string("system-update.confirm-detail", model.plan?.version ?? "")) }
        .sheet(isPresented: $showsPreCheckSheet) {
            if let plan = model.plan {
                NasSystemUpdatePreCheckConfirmSheet(plan: plan) {
                    showsPreCheckSheet = false
                    Task { await model.install() }
                } onCancel: {
                    showsPreCheckSheet = false
                }
            }
        }
    }

    private var title: String {
        switch model.phase {
        case .unchecked: L10n.string("system-update.phase.checking")
        case .current: L10n.string("system-update.phase.current")
        case .available: L10n.string("system-update.phase.available")
        case .downloading: L10n.string("system-update.phase.downloading")
        case .ready: L10n.string("system-update.phase.ready")
        case .installing: L10n.string("system-update.phase.installing")
        case .reconnecting: L10n.string("system-update.phase.reconnecting")
        case .completed: L10n.string("system-update.phase.completed")
        case .attention: L10n.string("system-update.phase.attention")
        }
    }
}

private struct NasSystemUpdatePreCheckConfirmSheet: View {
    let plan: NasSystemUpdatePlan
    let onConfirm: () -> Void
    let onCancel: () -> Void
    @State private var agreedEula = false
    @State private var acknowledgedNotice = false

    private var canProceed: Bool {
        (plan.eulaContent == nil || agreedEula) && acknowledgedNotice
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 16) {
            HStack {
                Label(L10n.string("system-update.precheck.title"), systemImage: "exclamationmark.triangle.fill")
                    .font(.title3.bold())
                    .foregroundStyle(.orange)
                Spacer()
            }

            Text(L10n.string("system-update.confirm-detail", plan.version))
                .font(.callout)
                .foregroundStyle(.secondary)

            if let notice = plan.preCheckNotice {
                VStack(alignment: .leading, spacing: 6) {
                    if let leading = notice.leadingNote, !leading.isEmpty {
                        Text(leading).font(.callout.weight(.semibold))
                    }
                    ScrollView {
                        Text(notice.message)
                            .font(.callout)
                            .textSelection(.enabled)
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .frame(maxHeight: 160)
                }
                .padding(12)
                .background(.secondary.opacity(0.1), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
            }

            if let eula = plan.eulaContent, !eula.isEmpty {
                VStack(alignment: .leading, spacing: 6) {
                    Text(L10n.string("system-update.precheck.eula-title"))
                        .font(.callout.weight(.semibold))
                    ScrollView {
                        Text(eula)
                            .font(.caption)
                            .textSelection(.enabled)
                            .frame(maxWidth: .infinity, alignment: .leading)
                    }
                    .frame(maxHeight: 140)
                    Toggle(L10n.string("system-update.precheck.eula-agree"), isOn: $agreedEula)
                }
                .padding(12)
                .background(.secondary.opacity(0.08), in: RoundedRectangle(cornerRadius: 10, style: .continuous))
            }

            Toggle(L10n.string("system-update.precheck.acknowledge"), isOn: $acknowledgedNotice)

            HStack {
                Button(L10n.string("ui.2cd0f3be8738a86c"), role: .cancel, action: onCancel)
                    .keyboardShortcut(.cancelAction)
                Spacer()
                Button(L10n.string("system-update.install"), role: .destructive, action: onConfirm)
                    .buttonStyle(.borderedProminent)
                    .disabled(!canProceed)
            }
        }
        .padding(24)
        .frame(width: 540)
    }
}
