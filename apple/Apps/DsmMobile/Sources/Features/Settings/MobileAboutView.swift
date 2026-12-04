import DsmLocalization
import SwiftUI

/// 关于与版本信息全屏子页面：干净的品牌头部、版本与内部版本号，以及通俗的隐私和本机存储说明。
struct MobileAboutView: View {
    @Environment(\.lsPalette) private var palette

    static var shortVersion: String {
        (Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String) ?? "1.0"
    }

    static var buildVersion: String {
        (Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String) ?? "1"
    }

    var body: some View {
        ScrollView {
            VStack(spacing: 24) {
                brandHeader

                LSFormSection(title: L10n.string("ios.settings.about.section.version")) {
                    LSValueRow(
                        systemImage: "tag",
                        label: L10n.string("ios.settings.about.version"),
                        value: Self.shortVersion,
                        showsChevron: false
                    )
                    LSValueRow(
                        systemImage: "number",
                        label: L10n.string("ios.settings.about.build"),
                        value: Self.buildVersion,
                        showsChevron: false
                    )
                }

                LSFormSection(title: L10n.string("ios.settings.about.section.privacy")) {
                    assuranceRow(
                        systemImage: "network",
                        title: L10n.string("ios.settings.about.privacy.direct.title"),
                        detail: L10n.string("ios.settings.about.privacy.direct.detail")
                    )
                    assuranceRow(
                        systemImage: "lock.shield",
                        title: L10n.string("ios.settings.about.privacy.local.title"),
                        detail: L10n.string("ios.settings.about.privacy.local.detail")
                    )
                    assuranceRow(
                        systemImage: "internaldrive",
                        title: L10n.string("ios.settings.about.privacy.cache.title"),
                        detail: L10n.string("ios.settings.about.privacy.cache.detail")
                    )
                }
            }
            .padding(LSMetrics.pagePadding)
            .frame(maxWidth: 640)
            .frame(maxWidth: .infinity)
        }
        .lsPageBackground()
        .navigationTitle(L10n.string("ios.settings.about"))
        .navigationBarTitleDisplayMode(.inline)
    }

    private var brandHeader: some View {
        VStack(spacing: 12) {
            Image("BrandLogo")
                .resizable()
                .scaledToFit()
                .frame(width: 72, height: 72)
                .clipShape(RoundedRectangle(cornerRadius: 18, style: .continuous))
                .overlay(
                    RoundedRectangle(cornerRadius: 18, style: .continuous)
                        .strokeBorder(palette.stroke, lineWidth: 1)
                )
            Text(L10n.string("ios.settings.about.app_name"))
                .font(.title3.weight(.bold))
            Text(L10n.string("ios.settings.about.tagline"))
                .font(.subheadline)
                .foregroundStyle(.secondary)
                .multilineTextAlignment(.center)
        }
        .padding(.vertical, 24)
        .padding(.horizontal, 20)
        .frame(maxWidth: .infinity)
        .lsCard()
    }

    private func assuranceRow(systemImage: String, title: String, detail: String) -> some View {
        HStack(alignment: .top, spacing: 12) {
            Image(systemName: systemImage)
                .font(.system(size: 17, weight: .medium))
                .foregroundStyle(palette.accent)
                .frame(width: 24)
                .padding(.top, 2)
            VStack(alignment: .leading, spacing: 4) {
                Text(title)
                    .font(.body.weight(.medium))
                    .foregroundStyle(.primary)
                Text(detail)
                    .font(.footnote)
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }
            Spacer(minLength: 0)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 12)
    }
}
