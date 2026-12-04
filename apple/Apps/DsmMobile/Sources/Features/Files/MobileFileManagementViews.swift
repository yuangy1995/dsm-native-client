import CoreImage
import CoreImage.CIFilterBuiltins
import DsmCore
import DsmFileFeature
import DsmLocalization
import SwiftUI
import UIKit

// MARK: - 分享链接卡片与二维码预览弹窗（单文件分享页与全局分享列表共用）

struct MobileShareLinkCard: View {
    let link: FileShareLink
    var showPathHeader: Bool = false
    let onCopy: () -> Void
    let onShowQRCode: () -> Void
    let onEdit: () -> Void
    let onDelete: () -> Void

    @Environment(\.lsPalette) private var palette

    var body: some View {
        VStack(alignment: .leading, spacing: 10) {
            if showPathHeader {
                VStack(alignment: .leading, spacing: 2) {
                    Text(link.name)
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(.primary)
                        .lineLimit(1)
                    Text(link.path)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .lineLimit(1)
                        .truncationMode(.middle)
                }
            }
            Text(link.url)
                .font(.footnote.monospaced())
                .foregroundStyle(palette.accent)
                .lineLimit(2)
                .textSelection(.enabled)
            HStack(spacing: 12) {
                if link.hasPassword {
                    Label(L10n.string("ios.files.share.password.protected"), systemImage: "lock.fill")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
                if let expires = link.expiresAt {
                    Label(L10n.string("ios.files.share.expires-on", expires), systemImage: "calendar")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                } else {
                    Label(L10n.string("ios.files.share.no-expiry"), systemImage: "infinity")
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }
            HStack(spacing: 8) {
                Button(action: onCopy) {
                    Label(L10n.string("ios.files.share.copy-link"), systemImage: "doc.on.doc")
                        .font(.caption.weight(.medium))
                        .foregroundStyle(.primary)
                        .frame(maxWidth: .infinity, minHeight: 36)
                        .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                }
                .buttonStyle(.plain)

                Button(action: onShowQRCode) {
                    Image(systemName: "qrcode")
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(.primary)
                        .frame(width: 38, height: 36)
                        .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.files.share.qr.action"))

                ShareLink(item: link.url) {
                    Image(systemName: "square.and.arrow.up")
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(palette.accent)
                        .frame(width: 38, height: 36)
                        .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.files.share.system-share"))

                Button(action: onEdit) {
                    Image(systemName: "pencil")
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(.primary)
                        .frame(width: 38, height: 36)
                        .background(palette.fill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.files.action.edit"))

                Button(role: .destructive, action: onDelete) {
                    Image(systemName: "trash")
                        .font(.subheadline.weight(.semibold))
                        .foregroundStyle(palette.danger)
                        .frame(width: 38, height: 36)
                        .background(palette.dangerFill, in: RoundedRectangle(cornerRadius: 10, style: .continuous))
                }
                .buttonStyle(.plain)
                .accessibilityLabel(L10n.string("ios.files.share.cancel.confirm"))
            }
        }
        .padding(14)
        .lsCard()
    }
}

struct MobileShareLinkQRCodeDialog: View {
    let link: FileShareLink
    let onCopy: () -> Void

    @Environment(\.lsDialogDismiss) private var dismissDialog
    @Environment(\.lsPalette) private var palette

    var body: some View {
        LSDialogCard(
            title: L10n.string("ios.files.share.qr.title"),
            message: link.name
        ) {
            VStack(spacing: 12) {
                if let qrImage = Self.generateQRCode(from: link.url) {
                    Image(uiImage: qrImage)
                        .interpolation(.none)
                        .resizable()
                        .scaledToFit()
                        .frame(width: 200, height: 200)
                        .padding(14)
                        .background(Color.white, in: RoundedRectangle(cornerRadius: 14, style: .continuous))
                        .overlay(
                            RoundedRectangle(cornerRadius: 14, style: .continuous)
                                .strokeBorder(palette.stroke, lineWidth: 1)
                        )
                }
                Text(link.url)
                    .font(.caption.monospaced())
                    .foregroundStyle(.secondary)
                    .lineLimit(2)
                    .multilineTextAlignment(.center)
                    .textSelection(.enabled)
            }
        } actions: {
            Button {
                onCopy()
                dismissDialog()
            } label: {
                Label(L10n.string("ios.files.share.copy-link"), systemImage: "doc.on.doc")
            }
            .buttonStyle(LSPrimaryButtonStyle())

            ShareLink(item: link.url) {
                Label(L10n.string("ios.files.share.system-share"), systemImage: "square.and.arrow.up")
                    .font(.body.weight(.medium))
                    .foregroundStyle(.primary)
                    .frame(maxWidth: .infinity, minHeight: LSMetrics.rowHeight)
                    .background(palette.fill, in: RoundedRectangle(cornerRadius: LSMetrics.fieldRadius + 2, style: .continuous))
            }
            .buttonStyle(.plain)

            Button {
                dismissDialog()
            } label: {
                Text(L10n.string("ios.files.action.close"))
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }

    static func generateQRCode(from text: String) -> UIImage? {
        guard let data = text.data(using: .utf8) else { return nil }
        let filter = CIFilter.qrCodeGenerator()
        filter.setValue(data, forKey: "inputMessage")
        filter.setValue("M", forKey: "inputCorrectionLevel")
        guard let output = filter.outputImage else { return nil }
        let scaled = output.transformed(by: CGAffineTransform(scaleX: 10, y: 10))
        let context = CIContext()
        guard let cgImage = context.createCGImage(scaled, from: scaled.extent) else { return nil }
        return UIImage(cgImage: cgImage)
    }
}

// MARK: - 分享链接管理页

struct MobileFileShareLinksView: View {
    let context: MobileWorkspaceContext
    let item: FileItem

    @Environment(\.lsPalette) private var palette
    @State private var links: [FileShareLink] = []
    @State private var isLoading = true
    @State private var errorMessage: String?

    @State private var isCreatePresented = false
    @State private var createPassword = ""
    @State private var createHasExpiry = false
    @State private var createExpiryDate = Calendar.current.date(byAdding: .day, value: 7, to: Date()) ?? Date()
    @State private var isSubmitting = false

    @State private var editingLink: FileShareLink?
    @State private var editPassword = ""
    @State private var editRemovePassword = false
    @State private var editHasExpiry = false
    @State private var editExpiryDate = Calendar.current.date(byAdding: .day, value: 7, to: Date()) ?? Date()
    @State private var deletingLink: FileShareLink?
    @State private var qrCodeLink: FileShareLink?

    var body: some View {
        Group {
            if isLoading {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let errorMessage {
                LSEmptyState(
                    systemImage: "link.badge.plus",
                    title: L10n.string("ios.files.share.load-failed"),
                    message: errorMessage
                ) {
                    Button(L10n.string("ios.files.action.retry")) {
                        Task { await loadLinks() }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                }
            } else if links.isEmpty {
                LSEmptyState(
                    systemImage: "link",
                    title: L10n.string("ios.files.share.empty.title"),
                    message: L10n.string("ios.files.share.empty.message")
                ) {
                    Button(L10n.string("ios.files.share.create")) {
                        prepareCreate()
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                }
            } else {
                ScrollView {
                    VStack(spacing: 12) {
                        ForEach(links) { link in
                            shareLinkCard(link)
                        }
                    }
                    .padding(LSMetrics.pagePadding)
                }
            }
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.files.share.title"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            ToolbarItem(placement: .topBarTrailing) {
                Button {
                    prepareCreate()
                } label: {
                    Image(systemName: "plus")
                }
                .accessibilityLabel(L10n.string("ios.files.share.create"))
            }
        }
        .task { await loadLinks() }
        .lsDialog(isPresented: $isCreatePresented) {
            LSDialogCard(
                systemImage: "link.badge.plus",
                title: L10n.string("ios.files.share.create"),
                message: item.name
            ) {
                VStack(spacing: 12) {
                    LSDialogTextField(
                        placeholder: L10n.string("ios.files.share.password.placeholder"),
                        text: $createPassword,
                        isSecure: true
                    )
                    Toggle(L10n.string("ios.files.share.expiry.toggle"), isOn: $createHasExpiry)
                        .tint(palette.accent)
                    if createHasExpiry {
                        DatePicker(
                            L10n.string("ios.files.share.expiry.date"),
                            selection: $createExpiryDate,
                            in: Date()...,
                            displayedComponents: .date
                        )
                    }
                }
            } actions: {
                Button {
                    Task { await createLink() }
                } label: {
                    Text(L10n.string("ios.files.share.create"))
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(isSubmitting)

                Button {
                    isCreatePresented = false
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $editingLink) { link in
            LSDialogCard(
                systemImage: "pencil",
                title: L10n.string("ios.files.share.edit.title")
            ) {
                VStack(spacing: 12) {
                    if link.hasPassword {
                        Toggle(L10n.string("ios.files.share.password.remove"), isOn: $editRemovePassword)
                            .tint(palette.accent)
                    }
                    if !editRemovePassword {
                        LSDialogTextField(
                            placeholder: L10n.string("ios.files.share.password.new-placeholder"),
                            text: $editPassword,
                            isSecure: true
                        )
                    }
                    Toggle(L10n.string("ios.files.share.expiry.toggle"), isOn: $editHasExpiry)
                        .tint(palette.accent)
                    if editHasExpiry {
                        DatePicker(
                            L10n.string("ios.files.share.expiry.date"),
                            selection: $editExpiryDate,
                            in: Date()...,
                            displayedComponents: .date
                        )
                    }
                }
            } actions: {
                Button {
                    Task { await saveEdit(link) }
                } label: {
                    Text(L10n.string("ios.files.action.save-changes"))
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(isSubmitting)

                Button {
                    editingLink = nil
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $deletingLink) { link in
            LSDialogCard(
                systemImage: "link.badge.minus",
                tint: palette.danger,
                title: L10n.string("ios.files.share.cancel.title"),
                message: L10n.string("ios.files.share.cancel.message")
            ) {
                Button(role: .destructive) {
                    deletingLink = nil
                    Task { await cancelLink(link) }
                } label: {
                    Text(L10n.string("ios.files.share.cancel.confirm"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button {
                    deletingLink = nil
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
        .lsDialog(item: $qrCodeLink) { link in
            MobileShareLinkQRCodeDialog(link: link) {
                UIPasteboard.general.string = link.url
                context.toasts.show(L10n.string("ios.files.share.toast.copied"))
            }
        }
    }

    private func shareLinkCard(_ link: FileShareLink) -> some View {
        MobileShareLinkCard(
            link: link,
            showPathHeader: false,
            onCopy: {
                UIPasteboard.general.string = link.url
                context.toasts.show(L10n.string("ios.files.share.toast.copied"))
            },
            onShowQRCode: { qrCodeLink = link },
            onEdit: { prepareEdit(link) },
            onDelete: { deletingLink = link }
        )
    }

    private func loadLinks() async {
        isLoading = true
        errorMessage = nil
        defer { isLoading = false }
        do {
            let all = try await context.files.listShareLinks()
            links = all.filter { $0.path == item.path }
        } catch {
            errorMessage = MobileFilesModel.userMessage(for: error)
        }
    }

    private func prepareCreate() {
        createPassword = ""
        createHasExpiry = false
        createExpiryDate = Calendar.current.date(byAdding: .day, value: 7, to: Date()) ?? Date()
        isCreatePresented = true
    }

    private func createLink() async {
        isSubmitting = true
        defer { isSubmitting = false }
        do {
            let expiry = createHasExpiry ? try calendarDate(from: createExpiryDate) : nil
            let request = try FileShareLinkCreateRequest(
                target: item,
                password: createPassword.isEmpty ? nil : createPassword,
                expiresOn: expiry
            )
            let outcome = try await context.files.createShareLinkResult(request)
            if outcome.result.status == .confirmedSuccess, let created = outcome.confirmedLink {
                isCreatePresented = false
                UIPasteboard.general.string = created.url
                await loadLinks()
                context.toasts.show(L10n.string("ios.files.share.toast.created"))
            } else {
                context.toasts.show(L10n.string("ios.files.share.error.create"), kind: .error)
            }
        } catch {
            context.toasts.show(MobileFilesModel.userMessage(for: error), kind: .error)
        }
    }

    private func prepareEdit(_ link: FileShareLink) {
        editPassword = ""
        editRemovePassword = false
        editHasExpiry = link.expiresAt != nil
        editExpiryDate = Calendar.current.date(byAdding: .day, value: 7, to: Date()) ?? Date()
        editingLink = link
    }

    private func saveEdit(_ link: FileShareLink) async {
        isSubmitting = true
        defer { isSubmitting = false }
        do {
            let passwordChange: FileShareLinkPasswordChange
            if editRemovePassword {
                passwordChange = .remove
            } else if !editPassword.isEmpty {
                passwordChange = .set(editPassword)
            } else {
                passwordChange = .keep
            }
            let expiry = editHasExpiry ? try calendarDate(from: editExpiryDate) : nil
            let request = try FileShareLinkEditRequest(
                baseline: link,
                password: passwordChange,
                availableOn: nil,
                expiresOn: expiry,
                keepsAvailableDate: true,
                keepsExpirationDate: false
            )
            let outcome = try await context.files.editShareLink(request)
            if outcome.result.status == .confirmedSuccess {
                editingLink = nil
                await loadLinks()
                context.toasts.show(L10n.string("ios.files.share.toast.updated"))
            } else {
                context.toasts.show(L10n.string("ios.files.share.error.update"), kind: .error)
            }
        } catch {
            context.toasts.show(MobileFilesModel.userMessage(for: error), kind: .error)
        }
    }

    private func cancelLink(_ link: FileShareLink) async {
        do {
            let result = try await context.files.deleteShareLinkResult(link)
            if result.status == .confirmedSuccess {
                links.removeAll { $0.id == link.id }
                context.toasts.show(L10n.string("ios.files.share.toast.cancelled"))
            } else {
                context.toasts.show(L10n.string("ios.files.share.error.cancel"), kind: .error)
            }
        } catch {
            context.toasts.show(MobileFilesModel.userMessage(for: error), kind: .error)
        }
    }

    static func calendarDate(from date: Date) throws -> FileShareLinkCalendarDate {
        let components = Calendar(identifier: .gregorian).dateComponents([.year, .month, .day], from: date)
        return try FileShareLinkCalendarDate(
            year: components.year ?? 2026,
            month: components.month ?? 1,
            day: components.day ?? 1
        )
    }

    private func calendarDate(from date: Date) throws -> FileShareLinkCalendarDate {
        try Self.calendarDate(from: date)
    }
}

// MARK: - 压缩包浏览与选择性解压页

struct MobileFileArchiveBrowserView: View {
    let context: MobileWorkspaceContext
    let item: FileItem
    let onExtracted: () -> Void

    @Environment(\.dismiss) private var dismiss
    @Environment(\.lsPalette) private var palette
    @State private var browser: FileArchiveBrowserModel
    @State private var isExtracting = false

    init(context: MobileWorkspaceContext, item: FileItem, onExtracted: @escaping () -> Void) {
        self.context = context
        self.item = item
        self.onExtracted = onExtracted
        let parent = MobileFilesHelpers.parentPath(of: item.path)
        _browser = State(initialValue: FileArchiveBrowserModel(item: item, destination: parent, repository: context.files))
    }

    var body: some View {
        VStack(spacing: 0) {
            ScrollView {
                VStack(spacing: 16) {
                    LSFormSection(title: L10n.string("ios.files.archive.options")) {
                        LSToggleRow(
                            systemImage: "square.stack.3d.up",
                            label: L10n.string("ios.files.archive.extract-all"),
                            isOn: $browser.extractAll
                        )
                        LSToggleRow(
                            systemImage: "folder.badge.plus",
                            label: L10n.string("ios.files.archive.create-subfolder"),
                            isOn: $browser.createSubfolder
                        )
                        LSToggleRow(
                            systemImage: "arrow.triangle.2.circlepath",
                            label: L10n.string("ios.files.archive.overwrite"),
                            isOn: $browser.overwrite
                        )
                        LSTextFieldRow(
                            systemImage: "key",
                            label: L10n.string("ios.files.archive.password"),
                            text: $browser.password,
                            placeholder: L10n.string("ios.files.archive.password.placeholder"),
                            kind: .secure
                        ) {
                            Task { await browser.reload() }
                        }
                    }

                    VStack(alignment: .leading, spacing: 10) {
                        HStack {
                            Text(browser.currentFolder)
                                .font(.footnote.weight(.semibold))
                                .foregroundStyle(.secondary)
                                .lineLimit(1)
                            Spacer()
                            if !browser.parents.isEmpty {
                                Button(L10n.string("ios.files.archive.up")) {
                                    Task { await browser.back() }
                                }
                                .font(.footnote.weight(.semibold))
                                .foregroundStyle(palette.accent)
                            }
                        }
                        .padding(.horizontal, 6)

                        if browser.isLoading && browser.items.isEmpty {
                            ProgressView()
                                .frame(maxWidth: .infinity, minHeight: 120)
                                .lsCard()
                        } else if let error = browser.error {
                            VStack(spacing: 10) {
                                Text(error)
                                    .font(.subheadline)
                                    .foregroundStyle(palette.danger)
                                    .multilineTextAlignment(.center)
                                Button(L10n.string("ios.files.action.retry")) {
                                    Task { await browser.reload() }
                                }
                                .buttonStyle(LSSecondaryButtonStyle())
                            }
                            .padding(16)
                            .lsCard()
                        } else if browser.items.isEmpty {
                            Text(L10n.string("ios.files.archive.empty"))
                                .font(.subheadline)
                                .foregroundStyle(.secondary)
                                .frame(maxWidth: .infinity, minHeight: 100)
                                .lsCard()
                        } else {
                            VStack(spacing: 0) {
                                ForEach(Array(browser.items.enumerated()), id: \.element.id) { index, entry in
                                    archiveEntryRow(entry)
                                    if index < browser.items.count - 1 {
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
                .padding(LSMetrics.pagePadding)
            }

            VStack(spacing: 6) {
                Button {
                    Task { await performExtract() }
                } label: {
                    if isExtracting {
                        ProgressView().tint(.white)
                    } else {
                        Text(
                            browser.extractAll
                                ? L10n.string("ios.files.archive.extract-all.action")
                                : L10n.string("ios.files.archive.extract-selected.action", browser.selected.count)
                        )
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(!browser.canExtract || isExtracting)
            }
            .padding(LSMetrics.pagePadding)
            .background(palette.surface)
            .overlay(alignment: .top) {
                Rectangle().fill(palette.separator).frame(height: 1)
            }
        }
        .lsPageBackground()
        .navigationTitle(item.name)
        .navigationBarTitleDisplayMode(.inline)
        .task { await browser.reload() }
    }

    private func archiveEntryRow(_ entry: ArchiveItem) -> some View {
        let isSelected = browser.selected[entry.id] != nil
        return HStack(spacing: 12) {
            if !browser.extractAll {
                Button {
                    if isSelected {
                        browser.selected[entry.id] = nil
                    } else if MobileFilesHelpers.isSafeArchiveExtractPath(entry.path) {
                        browser.selected[entry.id] = entry
                    } else {
                        context.toasts.show(L10n.string("ios.files.archive.unsafe-path"), kind: .error)
                    }
                } label: {
                    Image(systemName: isSelected ? "checkmark.circle.fill" : "circle")
                        .font(.system(size: 20))
                        .foregroundStyle(isSelected ? palette.accent : .secondary)
                }
                .buttonStyle(.plain)
            }
            Image(systemName: entry.isDirectory ? "folder.fill" : "doc.fill")
                .foregroundStyle(entry.isDirectory ? palette.accent : .secondary)
                .frame(width: 24)
            VStack(alignment: .leading, spacing: 2) {
                Text(entry.name)
                    .font(.body)
                    .lineLimit(1)
                if let size = entry.sizeBytes, !entry.isDirectory {
                    Text(MobileFilesHelpers.formatBytes(size))
                        .font(.caption)
                        .foregroundStyle(.secondary)
                }
            }
            Spacer()
            if entry.isDirectory {
                Image(systemName: "chevron.right")
                    .font(.footnote.weight(.semibold))
                    .foregroundStyle(.tertiary)
            }
        }
        .padding(.horizontal, 14)
        .frame(minHeight: LSMetrics.rowHeight)
        .contentShape(Rectangle())
        .onTapGesture {
            if entry.isDirectory {
                Task { await browser.enter(entry) }
            } else if !browser.extractAll {
                if isSelected {
                    browser.selected[entry.id] = nil
                } else if MobileFilesHelpers.isSafeArchiveExtractPath(entry.path) {
                    browser.selected[entry.id] = entry
                } else {
                    context.toasts.show(L10n.string("ios.files.archive.unsafe-path"), kind: .error)
                }
            }
        }
    }

    private func performExtract() async {
        isExtracting = true
        defer { isExtracting = false }
        do {
            let (request, _) = try await browser.prepare()
            try await context.files.extract(request) { _, _ in }
            onExtracted()
            context.toasts.show(L10n.string("ios.files.archive.toast.extracted"))
            dismiss()
        } catch {
            context.toasts.show(MobileFilesModel.userMessage(for: error), kind: .error)
        }
    }
}

// MARK: - 文件权限查看与编辑页

struct MobileFilePermissionsView: View {
    let context: MobileWorkspaceContext
    let item: FileItem

    @Environment(\.lsPalette) private var palette
    @State private var snapshot: FilePermissionSnapshot?
    @State private var isLoading = true
    @State private var errorMessage: String?
    @State private var posixDigits: [Int] = [7, 5, 5]
    @State private var applyRecursively = false
    @State private var isConfirmSavePresented = false
    @State private var isSaving = false

    var body: some View {
        Group {
            if isLoading {
                ProgressView()
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else if let errorMessage {
                LSEmptyState(
                    systemImage: "lock.shield",
                    title: L10n.string("ios.files.permissions.load-failed"),
                    message: errorMessage
                ) {
                    Button(L10n.string("ios.files.action.retry")) {
                        Task { await loadPermissions() }
                    }
                    .buttonStyle(LSPrimaryButtonStyle())
                }
            } else if let snapshot {
                ScrollView {
                    VStack(spacing: 18) {
                        LSFormSection(
                            title: L10n.string("ios.files.permissions.summary"),
                            footer: snapshot.canChangePermissions
                                ? nil
                                : L10n.string("ios.files.permissions.readonly-hint")
                        ) {
                            LSValueRow(
                                systemImage: "doc",
                                label: L10n.string("ios.files.details.name"),
                                value: snapshot.target.name,
                                showsChevron: false
                            )
                            LSValueRow(
                                systemImage: "person",
                                label: L10n.string("ios.files.permissions.owner"),
                                value: snapshot.owner?.name ?? snapshot.target.owner ?? "-",
                                showsChevron: false
                            )
                            LSValueRow(
                                systemImage: "shield.lefthalf.filled",
                                label: L10n.string("ios.files.permissions.mode"),
                                value: L10n.string(snapshot.isACL ? "ios.files.permissions.mode.advanced" : "ios.files.permissions.mode.basic"),
                                showsChevron: false
                            )
                        }

                        if snapshot.isACL {
                            aclSection(snapshot)
                        } else {
                            posixSection(snapshot)
                        }
                    }
                    .padding(LSMetrics.pagePadding)
                }
            }
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.files.permissions.title"))
        .navigationBarTitleDisplayMode(.inline)
        .toolbar {
            if let snapshot, !snapshot.isACL, snapshot.canChangePermissions {
                ToolbarItem(placement: .topBarTrailing) {
                    Button(L10n.string("ios.files.action.save-changes")) {
                        isConfirmSavePresented = true
                    }
                    .disabled(isSaving)
                }
            }
        }
        .task { await loadPermissions() }
        .lsDialog(isPresented: $isConfirmSavePresented) {
            LSDialogCard(
                systemImage: "lock.shield",
                title: L10n.string("ios.files.permissions.confirm.title"),
                message: L10n.string("ios.files.permissions.confirm.message")
            ) {
                Button {
                    isConfirmSavePresented = false
                    Task { await savePosixChanges() }
                } label: {
                    Text(L10n.string("ios.files.action.save-changes"))
                }
                .buttonStyle(LSPrimaryButtonStyle())

                Button {
                    isConfirmSavePresented = false
                } label: {
                    Text(L10n.string("ios.common.cancel"))
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
    }

    @ViewBuilder
    private func aclSection(_ snapshot: FilePermissionSnapshot) -> some View {
        LSFormSection(
            title: L10n.string("ios.files.permissions.rules"),
            footer: snapshot.isInherited ? L10n.string("ios.files.permissions.inherited-hint") : nil
        ) {
            if snapshot.rules.isEmpty {
                LSValueRow(
                    systemImage: "info.circle",
                    label: L10n.string("ios.files.permissions.no-rules"),
                    showsChevron: false
                )
            } else {
                ForEach(Array(snapshot.rules.enumerated()), id: \.offset) { _, rule in
                    HStack(spacing: 12) {
                        Image(systemName: rule.effect == .allow ? "checkmark.shield" : "xmark.shield")
                            .foregroundStyle(rule.effect == .allow ? palette.success : palette.danger)
                            .frame(width: 24)
                        VStack(alignment: .leading, spacing: 3) {
                            Text(rule.ownerName)
                                .font(.body)
                            Text(aclSummary(for: rule))
                                .font(.caption)
                                .foregroundStyle(.secondary)
                        }
                        Spacer()
                        if rule.level > 0 {
                            Text(L10n.string("ios.files.permissions.inherited-badge"))
                                .font(.caption2.weight(.medium))
                                .foregroundStyle(.secondary)
                                .padding(.horizontal, 8)
                                .padding(.vertical, 3)
                                .background(palette.fill, in: Capsule())
                        }
                    }
                    .padding(.horizontal, 16)
                    .padding(.vertical, 10)
                }
            }
        }
    }

    @ViewBuilder
    private func posixSection(_ snapshot: FilePermissionSnapshot) -> some View {
        let editable = snapshot.canChangePermissions
        LSFormSection(title: L10n.string("ios.files.permissions.owner-access")) {
            posixBitRow(label: L10n.string("ios.files.permissions.read"), groupIndex: 0, bit: 4, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.write"), groupIndex: 0, bit: 2, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.execute"), groupIndex: 0, bit: 1, editable: editable)
        }
        LSFormSection(title: L10n.string("ios.files.permissions.group-access")) {
            posixBitRow(label: L10n.string("ios.files.permissions.read"), groupIndex: 1, bit: 4, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.write"), groupIndex: 1, bit: 2, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.execute"), groupIndex: 1, bit: 1, editable: editable)
        }
        LSFormSection(title: L10n.string("ios.files.permissions.others-access")) {
            posixBitRow(label: L10n.string("ios.files.permissions.read"), groupIndex: 2, bit: 4, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.write"), groupIndex: 2, bit: 2, editable: editable)
            posixBitRow(label: L10n.string("ios.files.permissions.execute"), groupIndex: 2, bit: 1, editable: editable)
        }
        if editable && snapshot.target.isDirectory {
            LSFormSection {
                LSToggleRow(
                    systemImage: "folder.fill.badge.gearshape",
                    label: L10n.string("ios.files.permissions.apply-subfolders"),
                    isOn: $applyRecursively
                )
            }
        }
    }

    private func posixBitRow(label: String, groupIndex: Int, bit: Int, editable: Bool) -> some View {
        let isOn = Binding<Bool>(
            get: { (posixDigits[groupIndex] & bit) != 0 },
            set: { enabled in
                guard editable else { return }
                if enabled {
                    posixDigits[groupIndex] |= bit
                } else {
                    posixDigits[groupIndex] &= ~bit
                }
            }
        )
        return LSToggleRow(systemImage: "checkmark.circle", label: label, isOn: isOn)
            .disabled(!editable)
    }

    private func aclSummary(for rule: FileACLRule) -> String {
        var labels: [String] = []
        if rule.rights.contains(.readData) || rule.rights.contains(.readAttributes) {
            labels.append(L10n.string("ios.files.permissions.read"))
        }
        if rule.rights.contains(.writeData) || rule.rights.contains(.append) || rule.rights.contains(.delete) {
            labels.append(L10n.string("ios.files.permissions.write"))
        }
        if rule.rights.contains(.changePermissions) || rule.rights.contains(.takeOwnership) {
            labels.append(L10n.string("ios.files.permissions.manage"))
        }
        let effect = L10n.string(rule.effect == .allow ? "ios.files.permissions.allow" : "ios.files.permissions.deny")
        return labels.isEmpty ? effect : "\(effect) · \(labels.joined(separator: " / "))"
    }

    private func loadPermissions() async {
        isLoading = true
        errorMessage = nil
        defer { isLoading = false }
        do {
            let loaded = try await context.files.loadFilePermissions(item)
            snapshot = loaded
            if let mode = loaded.posixMode, mode.count == 3 {
                posixDigits = mode.compactMap { Int(String($0)) }
                if posixDigits.count != 3 { posixDigits = [7, 5, 5] }
            }
        } catch {
            errorMessage = MobileFilesModel.userMessage(for: error)
        }
    }

    private func savePosixChanges() async {
        guard let snapshot, !snapshot.isACL else { return }
        isSaving = true
        defer { isSaving = false }
        let modeString = posixDigits.map(String.init).joined()
        let change = FilePermissionChange(
            baseline: snapshot,
            posixMode: modeString,
            recursive: applyRecursively && snapshot.target.isDirectory,
            confirmedScope: true,
            confirmedOwner: true,
            confirmedAccessRemoval: true
        )
        do {
            let result = try await context.files.changeFilePermissions(change)
            if result.status == .confirmedSuccess {
                await loadPermissions()
                context.toasts.show(L10n.string("ios.files.permissions.toast.saved"))
            } else {
                context.toasts.show(L10n.string("ios.files.permissions.error.save"), kind: .error)
            }
        } catch {
            context.toasts.show(MobileFilesModel.userMessage(for: error), kind: .error)
        }
    }
}
