import AppKit
import DsmCore
import DsmLocalization
import ImageIO
import UniformTypeIdentifiers
import XCTest
@testable import DsmMacExecutable

@MainActor
final class PhotoMediaPresentationTests: XCTestCase {
    func test媒体标识按套件类型区分照片视频实况与动态照片() {
        let language = AppLanguageStore.shared.selection
        defer { AppLanguageStore.shared.selection = language }
        for locale in [AppLanguageSelection.simplifiedChinese, .english] {
            AppLanguageStore.shared.selection = locale
            for (type, key, symbol) in [
                ("photo", "photos.mediaType.photo", "photo.fill"),
                ("photo360", "photos.mediaType.photo", "photo.fill"),
                ("video", "photos.mediaType.video", "video.fill"),
                ("video360", "photos.mediaType.video", "video.fill"),
                ("video_360", "photos.mediaType.video", "video.fill"),
                ("live", "photos.mediaType.live", "livephoto"),
                ("motion_photo", "photos.mediaType.motion", "livephoto"),
                ("burst", "photos.mediaType.burst", "square.stack.3d.up.fill"),
                ("future-format", "photos.mediaType.other", "doc")
            ] {
                // 扩展名固定，避免靠文件名把实况照片或未知格式误判为静态图片。
                let photo = SynologyPhoto(id: .init(profileID: UUID(), space: .personal, unitID: 1),
                    filename: "Synthetic.jpg", sizeBytes: 1, takenAt: .distantPast, indexedAt: .distantPast,
                    folderID: 1, mediaType: type)
                let media = PhotoMediaPresentation(photo: photo)
                XCTAssertEqual(media.symbol, symbol)
                XCTAssertEqual(media.title, L10n.string(key))
                XCTAssertNotEqual(media.title, key)
                XCTAssertEqual(media.showsGridBadge, type != "photo")
            }
        }
    }

    func test视频时长格式化仅输出数字不含类型文字() {
        var shortVideo = SynologyPhoto(
            id: .init(profileID: UUID(), space: .personal, unitID: 10),
            filename: "IMG_5609.MOV", sizeBytes: 1024, takenAt: .distantPast, indexedAt: .distantPast,
            folderID: 1, mediaType: "video"
        )
        shortVideo.duration = 27
        XCTAssertEqual(PhotoMediaPresentation(photo: shortVideo).formattedDuration, "0:27")

        var longVideo = shortVideo
        longVideo.duration = 3725
        XCTAssertEqual(PhotoMediaPresentation(photo: longVideo).formattedDuration, "1:02:05")

        var stillPhoto = SynologyPhoto(
            id: .init(profileID: UUID(), space: .personal, unitID: 11),
            filename: "IMG_6326.HEIC", sizeBytes: 1024, takenAt: .distantPast, indexedAt: .distantPast,
            folderID: 1, mediaType: "photo"
        )
        stillPhoto.duration = 12
        XCTAssertFalse(PhotoMediaPresentation(photo: stillPhoto).showsGridBadge)
        XCTAssertNil(PhotoMediaPresentation(photo: stillPhoto).formattedDuration)
    }

    func test文件模块HEIC缩略图在NAS不支持时通过本机解码生成并清理临时文件() async throws {
        let heicData = try makeSyntheticHEICData()
        let repository = OfficeEditingTestRepository()
        await repository.replaceRemote(heicData, changeTime: false)

        let profile = try NasProfile(
            id: repository.profileID,
            displayName: "Synthetic NAS",
            host: "example.invalid",
            port: 5001,
            usernameHint: "synthetic-user"
        )
        let model = WorkspaceModel(profile: profile, repository: repository)
        defer { model.cancelAllWork() }

        let heicItem = FileItem(
            profileID: repository.profileID,
            name: "IMG_6326.HEIC",
            path: "/photos/IMG_6326.HEIC",
            kind: .file,
            sizeBytes: Int64(heicData.count),
            fileExtension: "heic"
        )
        XCTAssertEqual(PreviewKind.classify(heicItem), .image)

        let thumbnail = await model.thumbnailData(for: heicItem)
        let thumbnailData = try XCTUnwrap(thumbnail)
        XCTAssertTrue(WorkspaceModel.canDecodeImage(thumbnailData))
        XCTAssertNotNil(DecodedImage(from: thumbnailData))

        if let downloadedURL = await repository.downloadDestination {
            XCTAssertFalse(FileManager.default.fileExists(atPath: downloadedURL.path))
        }

        // 超出本机兜底大小上限的文件不触发无限制原图下载
        let oversizedHEIC = FileItem(
            profileID: repository.profileID,
            name: "Huge.HEIC",
            path: "/photos/Huge.HEIC",
            kind: .file,
            sizeBytes: 128 * 1_024 * 1_024,
            fileExtension: "heic"
        )
        let oversizedThumbnail = await model.thumbnailData(for: oversizedHEIC)
        XCTAssertNil(oversizedThumbnail)
    }

    private func makeSyntheticHEICData() throws -> Data {
        let width = 120
        let height = 90
        let context = try XCTUnwrap(CGContext(
            data: nil,
            width: width,
            height: height,
            bitsPerComponent: 8,
            bytesPerRow: 0,
            space: CGColorSpaceCreateDeviceRGB(),
            bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue
        ))
        context.setFillColor(NSColor.systemTeal.cgColor)
        context.fill(CGRect(x: 0, y: 0, width: width, height: height))
        let cgImage = try XCTUnwrap(context.makeImage())

        let data = NSMutableData()
        let destination = try XCTUnwrap(
            CGImageDestinationCreateWithData(data as CFMutableData, UTType.heic.identifier as CFString, 1, nil)
        )
        CGImageDestinationAddImage(destination, cgImage, nil)
        XCTAssertTrue(CGImageDestinationFinalize(destination))
        return data as Data
    }
}
