import DsmCore
import DsmLocalization
import SwiftUI

// MARK: - 容器详情全屏子页

struct MobileContainerDetailView: View {
    let store: MobileContainersStore
    let initialContainer: ContainerInstance

    @State private var showDeleteDialog = false
    @Environment(\.dismiss) private var dismiss
    @Environment(\.lsPalette) private var palette

    private var container: ContainerInstance {
        store.containers.first(where: { $0.id == initialContainer.id }) ?? initialContainer
    }

    private var status: MobileContainerStatus {
        MobileContainerStatus(rawStatus: container.status)
    }

    private var eligibility: MobileContainerActionEligibility {
        store.eligibility(for: container)
    }

    private var isBusy: Bool {
        store.busyContainerIDs.contains(container.id)
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                LSFormSection(title: L10n.string("ios.containers.detail.overview")) {
                    LSValueRow(
                        systemImage: "shippingbox",
                        label: L10n.string("ios.containers.detail.name"),
                        value: container.name,
                        showsChevron: false
                    )
                    LSValueRow(
                        systemImage: "circle.fill",
                        label: L10n.string("ios.containers.detail.status"),
                        value: L10n.string(status.titleKey),
                        showsChevron: false
                    )
                    LSValueRow(
                        systemImage: "opticaldisc",
                        label: L10n.string("ios.containers.detail.image"),
                        value: container.image,
                        showsChevron: false
                    )
                    LSValueRow(
                        systemImage: "cpu",
                        label: L10n.string("ios.containers.detail.cpu"),
                        value: MobileContainerFormat.cpuPercent(container.cpuUsage),
                        showsChevron: false
                    )
                    LSValueRow(
                        systemImage: "memorychip",
                        label: L10n.string("ios.containers.detail.memory"),
                        value: MobileContainerFormat.memory(container.memoryBytes),
                        showsChevron: false
                    )
                }

                LSFormSection(
                    title: L10n.string("ios.containers.detail.actions"),
                    footer: eligibility.isManagedByPackage ? L10n.string("ios.containers.detail.managed-footer") : nil
                ) {
                    if eligibility.canStart {
                        Button {
                            Task { _ = await store.controlContainer(container, action: .start) }
                        } label: {
                            LSValueRow(systemImage: "play.circle", label: L10n.string("ios.containers.action.start"), showsChevron: false)
                        }
                        .buttonStyle(.plain)
                        .disabled(isBusy)
                    }
                    if eligibility.canStop {
                        Button {
                            Task { _ = await store.controlContainer(container, action: .stop) }
                        } label: {
                            LSValueRow(systemImage: "stop.circle", label: L10n.string("ios.containers.action.stop"), showsChevron: false)
                        }
                        .buttonStyle(.plain)
                        .disabled(isBusy)
                    }
                    if eligibility.canRestart {
                        Button {
                            Task { _ = await store.controlContainer(container, action: .restart) }
                        } label: {
                            LSValueRow(systemImage: "arrow.clockwise.circle", label: L10n.string("ios.containers.action.restart"), showsChevron: false)
                        }
                        .buttonStyle(.plain)
                        .disabled(isBusy)
                    }
                    if eligibility.canDelete {
                        Button {
                            showDeleteDialog = true
                        } label: {
                            LSValueRow(
                                systemImage: "trash",
                                label: L10n.string("ios.containers.action.delete"),
                                tint: palette.danger,
                                showsChevron: false
                            )
                        }
                        .buttonStyle(.plain)
                        .disabled(isBusy)
                    }
                }
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.containers.detail.title"))
        .navigationBarTitleDisplayMode(.inline)
        .lsDialog(isPresented: $showDeleteDialog) {
            LSDialogCard(
                systemImage: "trash",
                tint: palette.danger,
                title: L10n.string("ios.containers.delete.title"),
                message: L10n.string("ios.containers.delete.message", container.name)
            ) {
                Button(role: .destructive) {
                    showDeleteDialog = false
                    Task {
                        if await store.deleteContainer(container) {
                            dismiss()
                        }
                    }
                } label: {
                    Text(L10n.string("ios.containers.action.delete"))
                }
                .buttonStyle(LSPrimaryButtonStyle(role: .destructive))

                Button(L10n.string("ios.common.cancel")) {
                    showDeleteDialog = false
                }
                .buttonStyle(LSSecondaryButtonStyle())
            }
        }
    }
}

// MARK: - 映像搜索与拉取全屏子页

struct MobileContainerRegistryPullView: View {
    @Bindable var store: MobileContainersStore
    let onPullStarted: () -> Void

    @State private var manualRepository = ""
    @State private var manualTag = "latest"
    @State private var selectedImageForTag: ContainerRegistryImage?
    @State private var availableTags: [String] = []
    @State private var selectedTag = "latest"
    @State private var isLoadingTags = false
    @State private var showTagPopover = false

    @Environment(\.lsPalette) private var palette

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                searchBarCard
                manualPullSection
                registryResultsSection
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.containers.pull.title"))
        .navigationBarTitleDisplayMode(.inline)
        .lsDialog(item: $selectedImageForTag) { image in
            tagSelectionDialog(image)
        }
    }

    private var searchBarCard: some View {
        HStack(spacing: 10) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass")
                    .font(.subheadline)
                    .foregroundStyle(.secondary)
                TextField(L10n.string("ios.containers.registry.search.placeholder"), text: $store.registryQuery)
                    .textInputAutocapitalization(.never)
                    .autocorrectionDisabled()
                    .submitLabel(.search)
                    .onSubmit {
                        Task { await store.searchRegistry() }
                    }
                if !store.registryQuery.isEmpty {
                    Button {
                        store.registryQuery = ""
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .foregroundStyle(.tertiary)
                    }
                    .buttonStyle(.plain)
                }
            }
            .padding(.horizontal, 12)
            .frame(height: 44)
            .lsCard(radius: 12)

            Button {
                Task { await store.searchRegistry() }
            } label: {
                Text(L10n.string("ios.containers.registry.search.button"))
                    .font(.subheadline.weight(.semibold))
                    .foregroundStyle(.white)
                    .padding(.horizontal, 14)
                    .frame(height: 44)
                    .background(palette.accent, in: RoundedRectangle(cornerRadius: 12, style: .continuous))
            }
            .buttonStyle(.plain)
            .disabled(store.isSearchingRegistry)
        }
    }

    private var manualPullSection: some View {
        LSFormSection(
            title: L10n.string("ios.containers.pull.direct.section"),
            footer: L10n.string("ios.containers.pull.direct.footer")
        ) {
            LSTextFieldRow(
                systemImage: "opticaldisc",
                label: L10n.string("ios.containers.pull.repository.label"),
                text: $manualRepository,
                placeholder: "nginx"
            )
            LSTextFieldRow(
                systemImage: "tag",
                label: L10n.string("ios.containers.pull.tag.label"),
                text: $manualTag,
                placeholder: "latest"
            )
            Button {
                Task {
                    if await store.pullImage(repository: manualRepository, tag: manualTag) {
                        onPullStarted()
                    }
                }
            } label: {
                LSValueRow(
                    systemImage: "arrow.down.circle.fill",
                    label: L10n.string("ios.containers.pull.start"),
                    tint: palette.accent,
                    showsChevron: false
                )
            }
            .buttonStyle(.plain)
            .disabled(store.isStartingPull || manualRepository.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
        }
    }

    @ViewBuilder
    private var registryResultsSection: some View {
        if store.isSearchingRegistry {
            ProgressView()
                .padding(.top, 24)
        } else if !store.registryResults.isEmpty {
            VStack(alignment: .leading, spacing: 10) {
                Text(L10n.string("ios.containers.registry.results.title", store.registryResults.count))
                    .font(.footnote.weight(.semibold))
                    .foregroundStyle(.secondary)
                    .padding(.horizontal, 4)

                ForEach(store.registryResults) { image in
                    Button {
                        openTagPicker(for: image)
                    } label: {
                        HStack(alignment: .top, spacing: 12) {
                            VStack(alignment: .leading, spacing: 4) {
                                HStack(spacing: 6) {
                                    Text(image.name)
                                        .font(.subheadline.weight(.semibold))
                                        .foregroundStyle(.primary)
                                        .lineLimit(1)
                                    if image.isOfficial {
                                        Text(L10n.string("ios.containers.registry.official"))
                                            .font(.caption2.weight(.semibold))
                                            .foregroundStyle(palette.accent)
                                            .padding(.horizontal, 6)
                                            .padding(.vertical, 2)
                                            .background(palette.accent.opacity(0.12), in: Capsule())
                                    }
                                }
                                if let desc = image.description, !desc.isEmpty {
                                    Text(desc)
                                        .font(.caption)
                                        .foregroundStyle(.secondary)
                                        .lineLimit(2)
                                        .multilineTextAlignment(.leading)
                                }
                            }
                            Spacer(minLength: 8)
                            Image(systemName: "arrow.down.circle")
                                .font(.system(size: 20))
                                .foregroundStyle(palette.accent)
                        }
                        .padding(14)
                        .lsCard()
                    }
                    .buttonStyle(.plain)
                }
            }
        }
    }

    private func openTagPicker(for image: ContainerRegistryImage) {
        selectedTag = "latest"
        availableTags = []
        selectedImageForTag = image
        isLoadingTags = true
        Task {
            do {
                let tags = try await store.loadTags(repository: image.name)
                availableTags = tags
                if !tags.contains("latest"), let first = tags.first {
                    selectedTag = first
                }
            } catch {
                store.context.toasts.show(
                    MobileContainerFormat.userErrorMessage(error, fallbackKey: "ios.containers.pull.error.tags"),
                    kind: .error
                )
            }
            isLoadingTags = false
        }
    }

    private func tagSelectionDialog(_ image: ContainerRegistryImage) -> some View {
        LSDialogCard(
            systemImage: "arrow.down.circle",
            title: image.name,
            message: L10n.string("ios.containers.pull.choose-tag")
        ) {
            if isLoadingTags {
                ProgressView()
                    .padding(.vertical, 8)
            } else {
                VStack(spacing: 10) {
                    LSDialogTextField(placeholder: "latest", text: $selectedTag)
                    if !availableTags.isEmpty {
                        Button {
                            showTagPopover = true
                        } label: {
                            HStack {
                                Text(L10n.string("ios.containers.pull.available-tags"))
                                    .font(.subheadline)
                                    .foregroundStyle(.secondary)
                                Spacer()
                                Text(selectedTag)
                                    .font(.subheadline.weight(.semibold))
                                    .foregroundStyle(palette.accent)
                                Image(systemName: "chevron.down")
                                    .font(.caption)
                                    .foregroundStyle(palette.accent)
                            }
                            .padding(.horizontal, 12)
                            .frame(height: 40)
                            .background(palette.fill, in: RoundedRectangle(cornerRadius: LSMetrics.fieldRadius, style: .continuous))
                        }
                        .buttonStyle(.plain)
                        .lsPopover(isPresented: $showTagPopover, arrowEdge: .top) {
                            ScrollView {
                                VStack(alignment: .leading, spacing: 0) {
                                    ForEach(availableTags.prefix(40), id: \.self) { tag in
                                        LSMenuRow(title: tag, systemImage: "tag", isSelected: selectedTag == tag) {
                                            selectedTag = tag
                                            showTagPopover = false
                                        }
                                    }
                                }
                            }
                            .frame(maxHeight: 260)
                        }
                    }
                }
            }
        } actions: {
            Button {
                let repo = image.name
                let tag = selectedTag
                selectedImageForTag = nil
                Task {
                    if await store.pullImage(repository: repo, tag: tag) {
                        onPullStarted()
                    }
                }
            } label: {
                Text(L10n.string("ios.containers.pull.start"))
            }
            .buttonStyle(LSPrimaryButtonStyle())
            .disabled(isLoadingTags || selectedTag.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)

            Button(L10n.string("ios.common.cancel")) {
                selectedImageForTag = nil
            }
            .buttonStyle(LSSecondaryButtonStyle())
        }
    }
}

// MARK: - 新建容器网络全屏子页

struct MobileContainerCreateNetworkView: View {
    let store: MobileContainersStore
    let onCreated: () -> Void

    @State private var draft = ContainerNetworkCreation()
    @State private var isSubmitting = false

    var body: some View {
        ScrollView {
            VStack(spacing: 18) {
                LSFormSection(title: L10n.string("ios.containers.network.create.basic")) {
                    LSTextFieldRow(
                        systemImage: "network",
                        label: L10n.string("ios.containers.network.name.label"),
                        text: $draft.name,
                        placeholder: L10n.string("ios.containers.network.name.placeholder")
                    )
                    LSToggleRow(
                        systemImage: "shield.slash",
                        label: L10n.string("ios.containers.network.disable-masquerade"),
                        isOn: $draft.disableMasquerade
                    )
                }

                LSFormSection(title: L10n.string("ios.containers.network.ipv4.section")) {
                    LSToggleRow(
                        systemImage: "slider.horizontal.3",
                        label: L10n.string("ios.containers.network.manual-ipv4"),
                        isOn: $draft.usesManualIPv4
                    )
                    if draft.usesManualIPv4 {
                        LSTextFieldRow(
                            systemImage: "rectangle.3.group",
                            label: L10n.string("ios.containers.network.subnet.label"),
                            text: $draft.subnet,
                            placeholder: "172.20.0.0/16"
                        )
                        LSTextFieldRow(
                            systemImage: "arrow.triangle.branch",
                            label: L10n.string("ios.containers.network.gateway.label"),
                            text: $draft.gateway,
                            placeholder: "172.20.0.1"
                        )
                        LSTextFieldRow(
                            systemImage: "number",
                            label: L10n.string("ios.containers.network.ip-range.label"),
                            text: $draft.ipRange,
                            placeholder: L10n.string("ios.containers.network.optional")
                        )
                    }
                }

                LSFormSection(title: L10n.string("ios.containers.network.ipv6.section")) {
                    LSToggleRow(
                        systemImage: "globe",
                        label: L10n.string("ios.containers.network.enable-ipv6"),
                        isOn: $draft.isIPv6Enabled
                    )
                    if draft.isIPv6Enabled {
                        LSTextFieldRow(
                            systemImage: "rectangle.3.group",
                            label: L10n.string("ios.containers.network.subnet.label"),
                            text: $draft.ipv6Subnet,
                            placeholder: "fd00:1::/64"
                        )
                        LSTextFieldRow(
                            systemImage: "arrow.triangle.branch",
                            label: L10n.string("ios.containers.network.gateway.label"),
                            text: $draft.ipv6Gateway,
                            placeholder: "fd00:1::1"
                        )
                        LSTextFieldRow(
                            systemImage: "number",
                            label: L10n.string("ios.containers.network.ip-range.label"),
                            text: $draft.ipv6Range,
                            placeholder: L10n.string("ios.containers.network.optional")
                        )
                    }
                }

                Button {
                    Task { await submit() }
                } label: {
                    if isSubmitting {
                        ProgressView().tint(.white)
                    } else {
                        Text(L10n.string("ios.containers.network.create.submit"))
                    }
                }
                .buttonStyle(LSPrimaryButtonStyle())
                .disabled(isSubmitting || draft.validationIssue != nil)
            }
            .padding(LSMetrics.pagePadding)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.containers.network.create.title"))
        .navigationBarTitleDisplayMode(.inline)
    }

    private func submit() async {
        isSubmitting = true
        defer { isSubmitting = false }
        if await store.createNetwork(draft) {
            onCreated()
        }
    }
}
