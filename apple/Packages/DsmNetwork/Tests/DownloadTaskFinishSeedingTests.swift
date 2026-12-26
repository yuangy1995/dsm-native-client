import DsmCore
import Foundation
import XCTest
@testable import DsmNetwork

final class DownloadTaskFinishSeedingTests: XCTestCase {
    func test结束做种完整三步流程并回读确认为已完成() async throws {
        let transport = MockHTTPTransport(responses: [
            page(status: "seeding", downloaded: 4_096),
            response(#"{"task_id":"complete-job-1"}"#),
            response(#"{"finish":false}"#),
            response(#"{"finish":true,"success":true}"#),
            response(#"{}"#),
            page(status: "finished", downloaded: 4_096)
        ])
        let repo = try repository(transport)
        XCTAssertTrue(repo.supportsDownloadFinishSeeding)

        let outcome = try await repo.controlDownloadTaskResult(
            .init(task: seedingTask(downloaded: 4_096), action: .finish)
        )

        XCTAssertEqual(outcome.result.status, .confirmedSuccess)
        XCTAssertEqual(outcome.task?.status, "finished")

        let calls = await transport.recordedRequests()
        XCTAssertEqual(calls.map { Self.field("method", $0) }, ["list", "start", "status", "status", "stop", "list"])
        XCTAssertEqual(Self.field("api", calls[1]), DsmAPIName.downloadStation2TaskComplete)
        XCTAssertEqual(Self.field("version", calls[1]), "1")
        XCTAssertEqual(Self.field("id", calls[1]), #"["task-1"]"#)
        XCTAssertEqual(Self.field("api", calls[2]), DsmAPIName.downloadStation2TaskComplete)
        XCTAssertEqual(Self.field("task_id", calls[2]), #""complete-job-1""#)
        XCTAssertEqual(Self.field("api", calls[3]), DsmAPIName.downloadStation2TaskComplete)
        XCTAssertEqual(Self.field("task_id", calls[3]), #""complete-job-1""#)
        XCTAssertEqual(Self.field("api", calls[4]), DsmAPIName.downloadStation2TaskComplete)
        XCTAssertEqual(Self.field("task_id", calls[4]), #""complete-job-1""#)
    }

    func test轮询状态失败仍执行stop清理句柄() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(page(status: "seeding", downloaded: 4_096)),
            .response(response(#"{"task_id":"complete-job-2"}"#)),
            .urlError(.timedOut),
            .response(response(#"{}"#)),
            .response(page(status: "seeding", downloaded: 4_096))
        ])
        let repo = try repository(transport)

        let outcome = try await repo.controlDownloadTaskResult(
            .init(task: seedingTask(downloaded: 4_096), action: .finish)
        )

        XCTAssertEqual(outcome.result.status, .submittedButUnverified)
        let calls = await transport.recordedRequests()
        XCTAssertEqual(calls.map { Self.field("method", $0) }, ["list", "start", "status", "stop", "list"])
        XCTAssertEqual(Self.field("api", calls[3]), DsmAPIName.downloadStation2TaskComplete)
        XCTAssertEqual(Self.field("task_id", calls[3]), #""complete-job-2""#)
    }

    func test清理stop失败时不误报成功() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(page(status: "seeding", downloaded: 4_096)),
            .response(response(#"{"task_id":"complete-job-3"}"#)),
            .response(response(#"{"finish":true}"#)),
            .response(DsmHTTPResponse(data: Data(#"{"success":false,"error":{"code":100}}"#.utf8), statusCode: 200))
        ])
        let repo = try repository(transport)

        let outcome = try await repo.controlDownloadTaskResult(
            .init(task: seedingTask(downloaded: 4_096), action: .finish)
        )

        XCTAssertEqual(outcome.result.status, .submittedButUnverified)
        XCTAssertNotEqual(outcome.result.status, .confirmedSuccess)
        let calls = await transport.recordedRequests()
        XCTAssertEqual(calls.map { Self.field("method", $0) }, ["list", "start", "status", "stop"])
    }

    func test零字节或非做种状态在提交前拒绝且不发start() async throws {
        for (status, downloaded) in [("seeding", Int64(0)), ("downloading", Int64(4_096)), ("paused", Int64(4_096)), ("finished", Int64(4_096))] {
            let transport = MockHTTPTransport(responses: [
                page(status: status, downloaded: downloaded)
            ])
            let repo = try repository(transport)
            let outcome = try await repo.controlDownloadTaskResult(
                .init(task: .init(id: "task-1", title: "synthetic", status: status, sizeBytes: 4_096, downloadedBytes: downloaded), action: .finish)
            )
            XCTAssertEqual(outcome.result.status, .confirmedFailure)
            XCTAssertEqual(outcome.result.errorCategory, .conflict)
            XCTAssertFalse(outcome.result.submitted)
            let calls = await transport.recordedRequests()
            XCTAssertEqual(calls.map { Self.field("method", $0) }, ["list"])
        }
    }

    func test缺少TaskComplete能力返回unsupported且零请求() async throws {
        for caps in [
            CapabilitySet([
                DsmAPIName.downloadStationTask: .init(name: DsmAPIName.downloadStationTask, path: "entry.cgi", minVersion: 1, maxVersion: 3, requestFormat: .form, selectedVersion: 1)
            ]),
            CapabilitySet([
                DsmAPIName.downloadStationTask: .init(name: DsmAPIName.downloadStationTask, path: "entry.cgi", minVersion: 1, maxVersion: 3, requestFormat: .form, selectedVersion: 1),
                DsmAPIName.downloadStation2TaskComplete: .init(name: DsmAPIName.downloadStation2TaskComplete, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .form, selectedVersion: 1)
            ]),
            CapabilitySet([
                DsmAPIName.downloadStationTask: .init(name: DsmAPIName.downloadStationTask, path: "entry.cgi", minVersion: 1, maxVersion: 3, requestFormat: .form, selectedVersion: 1),
                DsmAPIName.downloadStation2TaskComplete: .init(name: DsmAPIName.downloadStation2TaskComplete, path: "entry.cgi", minVersion: 2, maxVersion: 2, requestFormat: .json, selectedVersion: 2)
            ])
        ] {
            let transport = MockHTTPTransport(responses: [])
            let repo = try DsmServiceManagementRepository(
                profile: NasProfile(displayName: "Synthetic", host: "nas.example.invalid", port: 5001),
                capabilities: caps,
                session: AuthSession(sid: "REDACTED_SESSION", synoToken: nil, did: nil, isPortalPort: false),
                transport: transport,
                downloadFinishPollingIntervalNanoseconds: 1_000
            )
            XCTAssertFalse(repo.supportsDownloadFinishSeeding)
            let outcome = try await repo.controlDownloadTaskResult(
                .init(task: seedingTask(downloaded: 4_096), action: .finish)
            )
            XCTAssertEqual(outcome.result.status, .unsupported)
            let calls = await transport.recordedRequests()
            XCTAssertTrue(calls.isEmpty)
        }
    }

    func test回读仍为做种状态返回未确认且二次调用只回读不重发start() async throws {
        let transport = MockHTTPTransport(responses: [
            page(status: "seeding", downloaded: 4_096),
            response(#"{"task_id":"complete-job-4"}"#),
            response(#"{"finish":true}"#),
            response(#"{}"#),
            page(status: "seeding", downloaded: 4_096),
            page(status: "finished", downloaded: 4_096)
        ])
        let repo = try repository(transport)
        let request = DownloadTaskControlRequest(task: seedingTask(downloaded: 4_096), action: .finish)

        let first = try await repo.controlDownloadTaskResult(request)
        XCTAssertEqual(first.result.status, .submittedButUnverified)

        let second = try await repo.controlDownloadTaskResult(request)
        XCTAssertEqual(second.result.status, .confirmedSuccess)
        XCTAssertEqual(second.task?.status, "finished")

        let calls = await transport.recordedRequests()
        XCTAssertEqual(calls.filter { Self.field("method", $0) == "start" }.count, 1)
    }

    func test轮询完成附带零错误码时正常成功() async throws {
        for statusPayload in [#"{"finish":true,"error":0}"#, #"{"finish":true,"error":{"code":0}}"#] {
            let transport = MockHTTPTransport(responses: [
                page(status: "seeding", downloaded: 4_096),
                response(#"{"task_id":"complete-job-zero"}"#),
                response(statusPayload),
                response(#"{}"#),
                page(status: "finished", downloaded: 4_096)
            ])
            let outcome = try await repository(transport).controlDownloadTaskResult(
                .init(task: seedingTask(downloaded: 4_096), action: .finish)
            )
            XCTAssertEqual(outcome.result.status, .confirmedSuccess)
            XCTAssertEqual(outcome.task?.status, "finished")
        }
    }

    func test批量结束做种接口执行完整流程并在stop失败时报错() async throws {
        let okTransport = MockHTTPTransport(responses: [
            page(status: "seeding", downloaded: 4_096),
            response(#"{"task_id":"batch-job-1"}"#),
            response(#"{"finish":true}"#),
            response(#"{}"#),
            page(status: "finished", downloaded: 4_096)
        ])
        try await repository(okTransport).controlDownloadTasks(ids: ["task-1"], action: .finish)

        let stopFailTransport = MockHTTPTransport(responses: [
            page(status: "seeding", downloaded: 4_096),
            response(#"{"task_id":"batch-job-2"}"#),
            response(#"{"finish":true}"#),
            DsmHTTPResponse(data: Data(#"{"success":false,"error":{"code":100}}"#.utf8), statusCode: 200)
        ])
        do {
            try await repository(stopFailTransport).controlDownloadTasks(ids: ["task-1"], action: .finish)
            XCTFail("stop 失败必须报错")
        } catch {}
    }

    private func repository(_ transport: MockHTTPTransport) throws -> DsmServiceManagementRepository {
        try DsmServiceManagementRepository(
            profile: NasProfile(displayName: "Synthetic", host: "nas.example.invalid", port: 5001),
            capabilities: CapabilitySet([
                DsmAPIName.downloadStationTask: .init(name: DsmAPIName.downloadStationTask, path: "entry.cgi", minVersion: 1, maxVersion: 3, requestFormat: .form, selectedVersion: 1),
                DsmAPIName.downloadStation2TaskComplete: .init(name: DsmAPIName.downloadStation2TaskComplete, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: .json, selectedVersion: 1)
            ]),
            session: AuthSession(sid: "REDACTED_SESSION", synoToken: nil, did: nil, isPortalPort: false),
            transport: transport,
            downloadFinishPollingIntervalNanoseconds: 1_000
        )
    }

    private func seedingTask(downloaded: Int64) -> DownloadStationTask {
        .init(id: "task-1", title: "synthetic", status: "seeding", sizeBytes: 4_096, downloadedBytes: downloaded)
    }

    private func page(status: String, downloaded: Int64) -> DsmHTTPResponse {
        response(#"{"tasks":[{"id":"task-1","title":"synthetic","status":"\#(status)","size":4096,"additional":{"transfer":{"size_downloaded":\#(downloaded)}}}],"offset":0,"total":1}"#)
    }

    private func response(_ data: String) -> DsmHTTPResponse {
        .init(data: Data(#"{"success":true,"data":\#(data)}"#.utf8), statusCode: 200)
    }

    private static func field(_ name: String, _ request: URLRequest) -> String? {
        URLComponents(string: "https://example.invalid/?" + String(data: request.httpBody ?? Data(), encoding: .utf8)!)?.queryItems?.first { $0.name == name }?.value
    }
}
