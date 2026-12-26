import AVFoundation
import DsmCore
import Foundation
import XCTest
@testable import DsmMobile

private final class StubRangeURLProtocol: URLProtocol, @unchecked Sendable {
    nonisolated(unsafe) static var handler: ((URLRequest) -> (HTTPURLResponse, Data))?

    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }

    override func startLoading() {
        guard let handler = Self.handler else {
            client?.urlProtocol(self, didFailWithError: URLError(.unknown))
            return
        }
        let (response, data) = handler(request)
        client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: data)
        client?.urlProtocolDidFinishLoading(self)
    }

    override func stopLoading() {}
}

final class MobileMediaPlayerTests: XCTestCase {
    override func tearDown() {
        StubRangeURLProtocol.handler = nil
        super.tearDown()
    }

    func test支持未知总长度且无ETag的Photos视频206分片流() async throws {
        let url = URL(string: "https://nas.example.com:5001/webapi/entry.cgi?api=SYNO.Foto.Streaming")!
        let bytes = Data([0x00, 0x00, 0x00, 0x18, 0x66, 0x74, 0x79, 0x70])
        StubRangeURLProtocol.handler = { _ in
            let response = HTTPURLResponse(
                url: url,
                statusCode: 206,
                httpVersion: "HTTP/1.1",
                headerFields: [
                    "Content-Type": "video/quicktime",
                    "Content-Range": "bytes 0-7/1024",
                    "Content-Length": "8"
                ]
            )!
            return (response, bytes)
        }
        let source = MediaStreamSource(
            request: URLRequest(url: url),
            fileExtension: "mov",
            expectedContentLength: nil,
            expectedHost: "nas.example.com",
            pinnedCertificateSHA256: nil
        )
        let reader = MobileSecureRangeReader(protocolClasses: [StubRangeURLProtocol.self])
        let payload = try await reader.read(source: source, offset: 0, maximumLength: 8)
        XCTAssertEqual(payload.data, bytes)
        XCTAssertEqual(payload.totalLength, 1024)
        XCTAssertTrue(payload.supportsByteRange)
        XCTAssertNil(payload.strongETag)
    }

    func test支持实况照片首包返回200但拒绝非零偏移返回200() async throws {
        let url = URL(string: "https://nas.example.com:5001/webapi/entry.cgi?api=SYNO.Foto.Download")!
        let bytes = Data(repeating: 0x2A, count: 64)
        StubRangeURLProtocol.handler = { _ in
            let response = HTTPURLResponse(
                url: url,
                statusCode: 200,
                httpVersion: "HTTP/1.1",
                headerFields: [
                    "Content-Type": "video/quicktime",
                    "Content-Length": "64"
                ]
            )!
            return (response, bytes)
        }
        let source = MediaStreamSource(
            request: URLRequest(url: url),
            fileExtension: "mov",
            expectedContentLength: nil,
            expectedHost: "nas.example.com",
            pinnedCertificateSHA256: nil
        )
        let reader = MobileSecureRangeReader(protocolClasses: [StubRangeURLProtocol.self])
        let first = try await reader.read(source: source, offset: 0, maximumLength: 16)
        XCTAssertEqual(first.data.count, 16)
        XCTAssertEqual(first.totalLength, 64)
        XCTAssertFalse(first.supportsByteRange)

        do {
            _ = try await reader.read(source: source, offset: 16, maximumLength: 16)
            XCTFail("offset > 0 时返回 200 OK 必须拒绝")
        } catch {
            // 预期抛出错误
        }
    }

    func test拒绝将JSON错误响应当作视频流() async {
        let url = URL(string: "https://nas.example.com:5001/webapi/entry.cgi?api=SYNO.Foto.Streaming")!
        StubRangeURLProtocol.handler = { _ in
            let body = Data(#"{"success":false,"error":{"code":119}}"#.utf8)
            let response = HTTPURLResponse(
                url: url,
                statusCode: 200,
                httpVersion: "HTTP/1.1",
                headerFields: [
                    "Content-Type": "application/json; charset=utf-8",
                    "Content-Length": "\(body.count)"
                ]
            )!
            return (response, body)
        }
        let source = MediaStreamSource(
            request: URLRequest(url: url),
            fileExtension: "mov",
            expectedContentLength: nil,
            expectedHost: "nas.example.com",
            pinnedCertificateSHA256: nil
        )
        let reader = MobileSecureRangeReader(protocolClasses: [StubRangeURLProtocol.self])
        do {
            _ = try await reader.read(source: source, offset: 0, maximumLength: 64)
            XCTFail("JSON 响应必须被拦截")
        } catch {
            // 预期拦截
        }
    }

    @MainActor
    func test播放倍速档位与速率持久化() {
        XCTAssertEqual(MobileMediaPlaybackSpeed.presets, [0.5, 0.75, 1.0, 1.25, 1.5, 2.0])
        XCTAssertEqual(MobileMediaPlaybackSpeed.label(for: 0.5), "0.5×")
        XCTAssertEqual(MobileMediaPlaybackSpeed.label(for: 0.75), "0.75×")
        XCTAssertEqual(MobileMediaPlaybackSpeed.label(for: 1.0), "1.0×")
        XCTAssertEqual(MobileMediaPlaybackSpeed.label(for: 1.25), "1.25×")
        XCTAssertEqual(MobileMediaPlaybackSpeed.label(for: 1.5), "1.5×")
        XCTAssertEqual(MobileMediaPlaybackSpeed.label(for: 2.0), "2.0×")
        XCTAssertEqual(MobileMediaPlaybackSpeed.clamped(0.1), 0.5)
        XCTAssertEqual(MobileMediaPlaybackSpeed.clamped(3.5), 2.0)
        XCTAssertEqual(MobileMediaPlaybackSpeed.clamped(.nan), 1.0)

        let model = MobileMediaPlaybackModel()
        XCTAssertEqual(model.playbackRate, 1.0)
        model.setPlaybackRate(1.5)
        XCTAssertEqual(model.playbackRate, 1.5)
        // 切换清晰度关闭旧流时应保持用户已选倍速不变。
        model.close(preservingResumeState: true)
        XCTAssertEqual(model.playbackRate, 1.5)
        model.close(preservingResumeState: false)
        XCTAssertEqual(model.playbackRate, 1.5)
    }

    func test清晰度标签映射与默认选中逻辑() {
        XCTAssertEqual(MobileMediaQualityLabel.localizationKey(for: "original"), "ios.media.quality.original")
        XCTAssertEqual(MobileMediaQualityLabel.localizationKey(for: "orig_h264"), "ios.media.quality.orig-h264")
        XCTAssertEqual(MobileMediaQualityLabel.localizationKey(for: "high"), "ios.media.quality.high")
        XCTAssertEqual(MobileMediaQualityLabel.localizationKey(for: "medium"), "ios.media.quality.medium")
        XCTAssertEqual(MobileMediaQualityLabel.localizationKey(for: "low"), "ios.media.quality.low")
        XCTAssertEqual(MobileMediaQualityLabel.localizationKey(for: "mobile"), "ios.media.quality.mobile")
        XCTAssertEqual(MobileMediaQualityLabel.localizationKey(for: "unknown"), "ios.media.quality.original")

        let base = URL(string: "https://nas.example.com:5001/webapi/entry.cgi")!
        let original = SynologyPhotoVideoQualityOption(
            qualityKey: "original",
            source: MediaStreamSource(
                request: URLRequest(url: base.appending(queryItems: [URLQueryItem(name: "q", value: "original")])),
                fileExtension: "mp4",
                expectedContentLength: nil,
                expectedHost: "nas.example.com",
                pinnedCertificateSHA256: nil
            )
        )
        let high = SynologyPhotoVideoQualityOption(
            qualityKey: "high",
            source: MediaStreamSource(
                request: URLRequest(url: base.appending(queryItems: [URLQueryItem(name: "q", value: "high")])),
                fileExtension: "mov",
                expectedContentLength: nil,
                expectedHost: "nas.example.com",
                pinnedCertificateSHA256: nil
            )
        )
        let options = [original, high]
        XCTAssertEqual(MobileMediaQualityLabel.resolvedSelection(from: options, selectedID: nil), original)
        XCTAssertEqual(MobileMediaQualityLabel.resolvedSelection(from: options, selectedID: "high"), high)
        XCTAssertEqual(MobileMediaQualityLabel.resolvedSelection(from: options, selectedID: "missing"), original)
    }

    @MainActor
    func test切换清晰度保留播放进度与边界钳制() {
        let model = MobileMediaPlaybackModel()
        model.configurePlayback(isPlaying: true, onFinished: nil, onFailure: nil)
        model.setPlaybackRate(1.25)
        model.captureStateForSourceSwitch(explicitTime: CMTime(seconds: 42.5, preferredTimescale: 600))

        XCTAssertNotNil(model.pendingResumeTime)
        XCTAssertEqual(CMTimeGetSeconds(model.pendingResumeTime ?? .zero), 42.5, accuracy: 0.01)
        XCTAssertEqual(model.shouldResumePlayingAfterSwitch, true)

        // 保留进度关闭旧流后，待续播时间戳与倍速保持有效。
        model.close(preservingResumeState: true)
        XCTAssertEqual(CMTimeGetSeconds(model.pendingResumeTime ?? .zero), 42.5, accuracy: 0.01)
        XCTAssertEqual(model.playbackRate, 1.25)

        // 校验越界、零值与非法时间钳制逻辑。
        let clampedWithin = MobileMediaPlaybackModel.clampedResumeTime(CMTime(seconds: 120, preferredTimescale: 600), duration: 60)
        XCTAssertEqual(CMTimeGetSeconds(clampedWithin ?? .zero), 59.9, accuracy: 0.01)
        XCTAssertNil(MobileMediaPlaybackModel.clampedResumeTime(.zero, duration: 60))
        XCTAssertNil(MobileMediaPlaybackModel.clampedResumeTime(.indefinite, duration: 60))

        // 完全关闭后清理待续播状态。
        model.close(preservingResumeState: false)
        XCTAssertNil(model.pendingResumeTime)
        XCTAssertNil(model.shouldResumePlayingAfterSwitch)
    }
}
