import DsmCore
import DsmLocalization
import CryptoKit
import Foundation
import XCTest
@testable import DsmNetwork

final class DsmFileRepositoryTests: XCTestCase {
    func test普通文件空挂载类型不阻止现有读写删除权限() async throws {
        for mountType in ["", "remote", "cifs"] {
            let body = """
            {"success":true,"data":{"files":[{"name":"file.txt","path":"/synthetic/file.txt","isdir":false,"additional":{"mount_point_type":"\(mountType)","perm":{"is_acl_mode":true,"posix":777,"acl":{"read":true,"write":true,"del":true,"append":true,"exec":true}}}}],"offset":0,"total":1}}
            """
            let repository = try makeRepository(capabilities: .init([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]), transport: MockHTTPTransport(responses: [response(body), response(body)]))
            let page = try await repository.listFolder(path: "/synthetic")
            let details = try await repository.getInfo(paths: ["/synthetic/file.txt"])
            for item in [try XCTUnwrap(page.items.first), try XCTUnwrap(details.first)] {
                XCTAssertEqual(item.mountPointType, mountType.isEmpty ? nil : mountType)
                XCTAssertEqual(item.permissions?.canWrite, true)
                XCTAssertEqual(item.permissions?.canDelete, true)
            }
        }
    }

    func test回收站恢复按接口能力开放而不要求实测标记() throws {
        let supported = copyMoveCapabilities()
        let repository = try makeRepository(capabilities: supported, transport: MockHTTPTransport(responses: []))
        XCTAssertTrue(repository.allowsVerifiedRestore)
        for missing in [DsmAPIName.fileStationCopyMove, DsmAPIName.fileStationList, DsmAPIName.fileStationCheckPermission] {
            let names = [DsmAPIName.fileStationCopyMove, DsmAPIName.fileStationList, DsmAPIName.fileStationCheckPermission]
            let entries = Dictionary(uniqueKeysWithValues: names.filter { $0 != missing }.compactMap { name in
                supported[name].map { (name, $0) }
            })
            let unavailable = try makeRepository(capabilities: CapabilitySet(entries), transport: MockHTTPTransport(responses: []))
            XCTAssertFalse(unavailable.allowsVerifiedRestore)
        }
    }

    func test下载本地权限与空间错误给出可恢复提示() async throws {
        for (code, category) in [
            (CocoaError.Code.fileWriteNoPermission.rawValue, AppErrorCategory.permissionDenied),
            (CocoaError.Code.fileWriteOutOfSpace.rawValue, AppErrorCategory.localStorageFull)
        ] {
            let transport = MockHTTPTransport(steps: [.cocoaError(code)])
            let repository = try makeRepository(capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(DsmAPIName.fileStationDownload, version: 2)
            ]), transport: transport)
            let destination = FileManager.default.temporaryDirectory.appendingPathComponent("\(UUID().uuidString).bin")
            do { try await repository.download(remotePath: "/synthetic/file.bin", to: destination, expectedSize: nil, progress: { _, _ in }); XCTFail("本地写失败不能报下载成功") }
            catch let error as AppError { XCTAssertEqual(error.category, category) }
            XCTAssertFalse(FileManager.default.fileExists(atPath: destination.path))
        }
    }

    func test目录大小使用官方V2任务且只保留安全汇总字段() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"taskid":"dirsize-task"}}"#),
            response(#"{"success":true,"data":{"finished":false,"path":"/home/private","password":"PRIVATE_PASSWORD"}}"#),
            response(#"{"success":true,"data":{"finished":true,"total_size":"4096","num_file":"3","num_dir":"2","processing_path":"/home/private/current"}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDirSize: capability(DsmAPIName.fileStationDirSize, version: 2)
            ]),
            transport: transport,
            directorySizePollingPolicy: .init(
                maxAttempts: 3,
                initialDelayNanoseconds: 0,
                maximumDelayNanoseconds: 0
            )
        )

        let summary = try await repository.calculateDirectorySize(path: "/home//private/")

        XCTAssertEqual(summary.totalBytes, 4_096)
        XCTAssertEqual(summary.fileCount, 3)
        XCTAssertEqual(summary.directoryCount, 2)
        XCTAssertFalse(String(describing: summary).contains("/home/private"))
        XCTAssertFalse(String(describing: summary).contains("PRIVATE_PASSWORD"))
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.compactMap { requestParameter("method", in: $0) }, ["start", "status", "status"])
        XCTAssertTrue(requests.allSatisfy { requestParameter("version", in: $0) == "2" })
        let encodedPaths = try XCTUnwrap(requestParameter("path", in: requests[0]))
        XCTAssertEqual(
            try JSONDecoder().decode([String].self, from: Data(encodedPaths.utf8)),
            ["/home/private"]
        )
        XCTAssertEqual(requestParameter("taskid", in: requests[1]), "dirsize-task")
        XCTAssertFalse(requests.contains { $0.url?.absoluteString.contains("private") == true })
    }

    func test目录大小缺少能力或路径无效时不发请求() async throws {
        let missingTransport = MockHTTPTransport(responses: [])
        let missingRepository = try makeRepository(
            capabilities: CapabilitySet([:]),
            transport: missingTransport
        )
        do {
            _ = try await missingRepository.calculateDirectorySize(path: "/home/docs")
            XCTFail("缺少能力时不应继续")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .apiUnavailable)
        }
        let missingRequests = await missingTransport.recordedRequests()
        XCTAssertTrue(missingRequests.isEmpty)

        for invalidPath in ["", "home/docs", "/home/../private"] {
            let transport = MockHTTPTransport(responses: [])
            let repository = try makeRepository(
                capabilities: CapabilitySet([
                    DsmAPIName.fileStationDirSize: capability(DsmAPIName.fileStationDirSize, version: 2)
                ]),
                transport: transport
            )
            do {
                _ = try await repository.calculateDirectorySize(path: invalidPath)
                XCTFail("无效路径不应继续")
            } catch let error as AppError {
                XCTAssertFalse(error.isRetryable)
            }
            let requests = await transport.recordedRequests()
            XCTAssertTrue(requests.isEmpty)
        }
    }

    func test目录大小轮询超时会停止任务且不会重放启动() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"taskid":"dirsize-timeout"}}"#),
            response(#"{"success":true,"data":{"finished":false}}"#),
            response(#"{"success":true,"data":{"finished":false}}"#),
            response(#"{"success":true}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDirSize: capability(DsmAPIName.fileStationDirSize, version: 2)
            ]),
            transport: transport,
            directorySizePollingPolicy: .init(
                maxAttempts: 2,
                initialDelayNanoseconds: 0,
                maximumDelayNanoseconds: 0
            )
        )

        do {
            _ = try await repository.calculateDirectorySize(path: "/home/docs")
            XCTFail("达到轮询上限后应报告超时")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .timeout)
        }

        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods, ["start", "status", "status", "stop"])
        XCTAssertEqual(methods.filter { $0 == "start" }.count, 1)
    }

    func test目录大小提交后取消会停止远端任务() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(response(#"{"success":true,"data":{"taskid":"dirsize-cancel"}}"#)),
            .waitUntilCancelled,
            .response(response(#"{"success":true}"#)),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDirSize: capability(DsmAPIName.fileStationDirSize, version: 2)
            ]),
            transport: transport,
            directorySizePollingPolicy: .init(
                maxAttempts: 2,
                initialDelayNanoseconds: 0,
                maximumDelayNanoseconds: 0
            )
        )
        let task = Task {
            try await repository.calculateDirectorySize(path: "/home/docs")
        }
        while await transport.recordedRequests().count < 2 {
            await Task.yield()
        }

        task.cancel()
        do {
            _ = try await task.value
            XCTFail("取消后不应返回结果")
        } catch is CancellationError {
            // 预期取消。
        }

        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods, ["start", "status", "stop"])
    }

    func test目录大小拒绝重复规范化路径并在结束后释放占用() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(response(#"{"success":true,"data":{"taskid":"dirsize-active"}}"#)),
            .waitUntilCancelled,
            .response(response(#"{"success":true}"#)),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDirSize: capability(DsmAPIName.fileStationDirSize, version: 2)
            ]),
            transport: transport,
            directorySizePollingPolicy: .init(
                maxAttempts: 2,
                initialDelayNanoseconds: 0,
                maximumDelayNanoseconds: 0
            )
        )
        let firstTask = Task {
            try await repository.calculateDirectorySize(path: "/home/docs/")
        }
        while await transport.recordedRequests().count < 2 {
            await Task.yield()
        }

        do {
            _ = try await repository.calculateDirectorySize(path: "/home//docs")
            XCTFail("相同规范化路径不应重复提交")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .conflict)
        }
        firstTask.cancel()
        _ = try? await firstTask.value

        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods, ["start", "status", "stop"])
    }

    func test目录大小完成响应缺字段时不再停止已完成任务() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"taskid":"dirsize-finished"}}"#),
            response(#"{"success":true,"data":{"finished":true,"total_size":4096,"num_file":-1}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDirSize: capability(DsmAPIName.fileStationDirSize, version: 2)
            ]),
            transport: transport
        )

        do {
            _ = try await repository.calculateDirectorySize(path: "/home/docs")
            XCTFail("完成响应缺少有效汇总时应失败")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .invalidResponse)
        }

        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods, ["start", "status"])
    }

    func test后台任务列表使用有界官方V3请求() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"offset":0,"total":0,"tasks":[]}}"#)
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationBackgroundTask: capability(
                    DsmAPIName.fileStationBackgroundTask,
                    version: 3
                )
            ]),
            transport: transport
        )

        let page = try await repository.listBackgroundTasks(offset: -20, limit: 5_000)

        XCTAssertTrue(page.tasks.isEmpty)
        let requests = await transport.recordedRequests()
        let request = try XCTUnwrap(requests.first)
        XCTAssertEqual(requestParameter("api", in: request), DsmAPIName.fileStationBackgroundTask)
        XCTAssertEqual(requestParameter("version", in: request), "3")
        XCTAssertEqual(requestParameter("method", in: request), "list")
        XCTAssertEqual(requestParameter("offset", in: request), "0")
        XCTAssertEqual(requestParameter("limit", in: request), "100")
        XCTAssertEqual(requestParameter("sort_by", in: request), "crtime")
        XCTAssertEqual(requestParameter("sort_direction", in: request), "desc")
        XCTAssertEqual(
            requestParameter("api_filter", in: request),
            #"["SYNO.FileStation.CopyMove","SYNO.FileStation.Delete","SYNO.FileStation.Extract","SYNO.FileStation.Compress"]"#
        )
        XCTAssertNil(requestParameter("path", in: request))
    }

    func test缺少后台任务能力时零请求降级() async throws {
        let transport = MockHTTPTransport(responses: [])
        let repository = try makeRepository(
            capabilities: CapabilitySet([:]),
            transport: transport
        )

        do {
            _ = try await repository.listBackgroundTasks(offset: 0, limit: 100)
            XCTFail("缺少能力时不应发起请求")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .apiUnavailable)
        }

        let requests = await transport.recordedRequests()
        XCTAssertTrue(requests.isEmpty)
    }

    func test后台任务只保留白名单字段且已结束不等于成功() async throws {
        let body = #"{"success":true,"data":{"offset":0,"total":2,"tasks":[{"api":"SYNO.FileStation.CopyMove","taskid":"copy-1","finished":false,"progress":0.25,"crtime":1700000000,"processed_num":2,"processed_size":1024,"total":4096,"params":{"password":"PRIVATE_PASSWORD"},"path":"/volume1/private/source.txt","processing_path":"/volume1/private/current.txt","message":"PRIVATE_MESSAGE"},{"api":"SYNO.FileStation.Compress","taskid":"compress-1","finished":true,"progress":1,"processed_num":3,"processed_size":2048,"total":99,"params":{"password":"PRIVATE_ARCHIVE_PASSWORD"}}]}}"#
        let transport = MockHTTPTransport(responses: [response(body)])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationBackgroundTask: capability(
                    DsmAPIName.fileStationBackgroundTask,
                    version: 3
                )
            ]),
            transport: transport
        )

        let page = try await repository.listBackgroundTasks(offset: 0, limit: 100)

        XCTAssertEqual(page.tasks.map(\.id), ["copy-1", "compress-1"])
        XCTAssertEqual(page.tasks[0].kind, .copyOrMove)
        XCTAssertEqual(page.tasks[0].state, .active)
        XCTAssertEqual(page.tasks[0].progress, 0.25)
        XCTAssertEqual(page.tasks[0].totalBytes, 4_096)
        XCTAssertEqual(page.tasks[1].kind, .compress)
        XCTAssertEqual(page.tasks[1].state, .finished)
        XCTAssertNil(page.tasks[1].totalBytes)
        XCTAssertNil(page.tasks[1].totalItemCount)
        let description = String(describing: page)
        XCTAssertFalse(description.contains("/volume1"))
        XCTAssertFalse(description.contains("PRIVATE_PASSWORD"))
        XCTAssertFalse(description.contains("PRIVATE_ARCHIVE_PASSWORD"))
        XCTAssertFalse(description.contains("PRIVATE_MESSAGE"))
    }

    func test后台任务按原始行推进并丢弃未知类型坏ID和重复ID() async throws {
        let body = #"{"success":true,"data":{"offset":10,"total":15,"tasks":[{"api":"SYNO.FileStation.CopyMove","taskid":"safe-1","finished":false},{"api":"SYNO.FileStation.Future","taskid":"future-1","finished":false},{"api":"SYNO.FileStation.Delete","taskid":"/volume1/private/task","finished":false},{"api":"SYNO.FileStation.CopyMove","taskid":"safe-1","finished":true},{"api":"SYNO.FileStation.Delete","taskid":"safe-2","finished":false,"processed_num":4,"total":9}]}}"#
        let transport = MockHTTPTransport(responses: [response(body)])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationBackgroundTask: capability(
                    DsmAPIName.fileStationBackgroundTask,
                    version: 3
                )
            ]),
            transport: transport
        )

        let page = try await repository.listBackgroundTasks(offset: 10, limit: 100)

        XCTAssertEqual(page.tasks.map(\.id), ["safe-1", "safe-2"])
        XCTAssertEqual(page.tasks.last?.totalItemCount, 9)
        XCTAssertEqual(page.nextOffset, 15)
        XCTAssertFalse(page.hasMore)
        XCTAssertFalse(String(describing: page).contains("/volume1/private/task"))
    }

    func test后台任务空页停止继续分页() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"offset":20,"total":100,"tasks":[]}}"#)
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationBackgroundTask: capability(
                    DsmAPIName.fileStationBackgroundTask,
                    version: 3
                )
            ]),
            transport: transport
        )

        let page = try await repository.listBackgroundTasks(offset: 20, limit: 100)

        XCTAssertEqual(page.nextOffset, 20)
        XCTAssertFalse(page.hasMore)
    }

    func test三端共享Fixture兼容字符串数字和异常附加信息() async throws {
        let stringNumbers = try await pageFromFixture("synthetic-string-numbers")
        XCTAssertEqual(stringNumbers.total, 2)
        XCTAssertEqual(stringNumbers.items.count, 2)
        XCTAssertEqual(stringNumbers.items.first?.sizeBytes, 5)
        XCTAssertEqual(
            stringNumbers.items.first?.times?.modifiedAt,
            Date(timeIntervalSince1970: 1_700_000_000)
        )

        let missingAdditional = try await pageFromFixture("synthetic-missing-additional")
        XCTAssertEqual(missingAdditional.items.count, 1)
        XCTAssertEqual(missingAdditional.items.first?.isDirectory, false)

        let malformedAdditional = try await pageFromFixture("synthetic-malformed-additional")
        XCTAssertEqual(malformedAdditional.items.count, 2)
    }

    func test使用官方接口计算文件校验值且不在地址暴露路径() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(
                data: Data(#"{"success":true,"data":{"taskid":"md5-task"}}"#.utf8),
                statusCode: 200
            ),
            DsmHTTPResponse(
                data: Data(#"{"success":true,"data":{"finished":false}}"#.utf8),
                statusCode: 200
            ),
            DsmHTTPResponse(
                data: Data(#"{"success":true,"data":{"finished":true,"md5":"6336C5A59AA63DD2042783F88E15410A"}}"#.utf8),
                statusCode: 200
            )
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationMD5: capability(DsmAPIName.fileStationMD5, version: 2)
            ]),
            transport: transport
        )

        let checksum = try await repository.fileMD5(remotePath: "/共享/示例.zip")

        XCTAssertEqual(checksum, "6336c5a59aa63dd2042783f88e15410a")
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 3)
        XCTAssertEqual(requestParameter("method", in: requests[0]), "start")
        XCTAssertEqual(requestParameter("file_path", in: requests[0]), "/共享/示例.zip")
        XCTAssertEqual(requestParameter("method", in: requests[1]), "status")
        XCTAssertFalse(requests.contains { $0.url?.absoluteString.contains("/共享/示例.zip") == true })
    }

    private func pageFromFixture(_ fixtureID: String) async throws -> FilePage {
        var repositoryRoot = URL(fileURLWithPath: #filePath)
        for _ in 0..<5 {
            repositoryRoot.deleteLastPathComponent()
        }
        let responseURL = repositoryRoot
            .appendingPathComponent("contracts/fixtures-redacted/file-station/list-folder")
            .appendingPathComponent(fixtureID)
            .appendingPathComponent("response.json")
        let response = DsmHTTPResponse(
            data: try Data(contentsOf: responseURL),
            statusCode: 200
        )
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: MockHTTPTransport(responses: [response])
        )
        return try await repository.listFolder(path: "/fixture", offset: 0, limit: 500)
    }

    func test解析共享文件夹与附加信息() async throws {
        let response = DsmHTTPResponse(
            data: Data(
                #"{"success":true,"data":{"offset":0,"total":1,"shares":[{"name":"projects","path":"/projects","isdir":true,"additional":{"size":4096,"type":"dir","mount_point_type":"cifs","owner":{"user":"tester","group":"users"},"time":{"mtime":1700000000,"crtime":1690000000,"atime":1700000100},"perm":{"posix":493,"adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#.utf8
            ),
            statusCode: 200
        )
        let transport = MockHTTPTransport(responses: [response])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: transport
        )

        let page = try await repository.listShares(offset: 0, limit: 100)

        XCTAssertEqual(page.total, 1)
        let share = try XCTUnwrap(page.items.first)
        XCTAssertEqual(share.path, "/projects")
        XCTAssertTrue(share.isDirectory)
        XCTAssertEqual(share.owner, "tester")
        XCTAssertEqual(share.permissions?.canWrite, true)
        XCTAssertEqual(share.mountPointType, "cifs")
        let requests = await transport.recordedRequests()
        let request = try XCTUnwrap(requests.first)
        XCTAssertEqual(requestParameter("sort_by", in: request), "name")
        XCTAssertEqual(requestParameter("sort_direction", in: request), "asc")
        XCTAssertNil(requestParameter("filetype", in: request))
    }

    func test共享缺少权限不根据可见性生成只读或可写结论() async throws {
        let data = response(#"{"success":true,"data":{"offset":0,"total":3,"shares":[{"name":"缺失权限","path":"/unknown","isdir":true},{"name":"空权限","path":"/empty","isdir":true,"additional":{"perm":{}}},{"name":"已知只读","path":"/read-only","isdir":true,"additional":{"perm":{"adv_right":{"read":true,"write":false}}}}]}}"#)
        let repository = try makeRepository(capabilities: CapabilitySet([
            DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
        ]), transport: MockHTTPTransport(responses: [data, data]))
        let page = try await repository.listShares(offset: 0, limit: 200)
        XCTAssertNil(page.items.first(where: { $0.name == "缺失权限" })?.permissions)
        XCTAssertEqual(page.items.first(where: { $0.name == "空权限" })?.permissions?.canRead, false)
        let directory = try await FileStationShareAccessRepository(repository: repository).loadShareAccess()
        XCTAssertEqual(directory.shares.first(where: { $0.name == "缺失权限" })?.accessLevel, .unknown)
        XCTAssertEqual(directory.shares.first(where: { $0.name == "空权限" })?.accessLevel, .unknown)
        XCTAssertEqual(directory.shares.first(where: { $0.name == "已知只读" })?.accessLevel, .readOnly)
        XCTAssertTrue(directory.shares.allSatisfy { !$0.canDelete })
    }

    func test当前账号共享访问分页去重并排除远程挂载() async throws {
        let transport = MockHTTPTransport(responses: [
            response(
                #"{"success":true,"data":{"offset":0,"total":4,"shares":[{"name":"资料","path":"/data","isdir":true,"additional":{"mount_point_type":"normal","perm":{"adv_right":{"read":true,"write":false,"delete":false}}}},{"name":"项目","path":"/projects","isdir":true,"additional":{"mount_point_type":"normal","perm":{"adv_right":{"read":true,"write":true,"delete":true}}}},{"name":"远程位置","path":"/remote","isdir":true,"additional":{"mount_point_type":"cifs","perm":{"adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#
            ),
            response(
                #"{"success":true,"data":{"offset":3,"total":4,"shares":[{"name":"资料","path":"/data","isdir":true,"additional":{"mount_point_type":"normal","perm":{"adv_right":{"read":true,"write":true,"delete":false}}}}]}}"#
            )
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: transport
        )
        let accessRepository = FileStationShareAccessRepository(repository: repository)

        let directory = try await accessRepository.loadShareAccess()

        XCTAssertEqual(Set(directory.shares.map(\.name)), Set(["资料", "项目"]))
        XCTAssertEqual(directory.shares.count, 2)
        let dataShare = try XCTUnwrap(directory.shares.first { $0.name == "资料" })
        XCTAssertEqual(dataShare.accessLevel, .readWrite)
        XCTAssertFalse(dataShare.canDelete)
        let projectShare = try XCTUnwrap(directory.shares.first { $0.name == "项目" })
        XCTAssertEqual(projectShare.accessLevel, .readWrite)
        XCTAssertTrue(projectShare.canDelete)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 2)
        XCTAssertEqual(requestParameter("method", in: requests[0]), "list_share")
        XCTAssertEqual(requestParameter("offset", in: requests[1]), "3")
    }

    func test目录列表容忍字符串分页字段和异常附加信息() async throws {
        let response = DsmHTTPResponse(
            data: Data(
                #"{"success":true,"data":{"offset":"0","total":"2","files":[{"name":"正常.jpg","path":"/photo/正常.jpg","isdir":false,"additional":[]},{"name":"视频.mp4","path":"/photo/视频.mp4","isdir":"0"}]}}"#.utf8
            ),
            statusCode: 200
        )
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: MockHTTPTransport(responses: [response])
        )

        let page = try await repository.listFolder(path: "/photo", offset: 0, limit: 100)

        XCTAssertEqual(page.items.map(\.name), ["正常.jpg", "视频.mp4"])
        XCTAssertEqual(page.offset, 0)
        XCTAssertEqual(page.total, 2)
    }

    func test目录列表默认请求保持名称升序且不发送类型筛选() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"offset":0,"total":0,"files":[]}}"#)
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: transport
        )

        _ = try await repository.listFolder(path: "/fixture", offset: 0, limit: 200)

        let requests = await transport.recordedRequests()
        let request = try XCTUnwrap(requests.first)
        XCTAssertEqual(requestParameter("sort_by", in: request), "name")
        XCTAssertEqual(requestParameter("sort_direction", in: request), "asc")
        XCTAssertNil(requestParameter("filetype", in: request))
        XCTAssertNil(requestParameter("pattern", in: request))
        XCTAssertNil(requestParameter("search_type", in: request))
    }

    func test目录列表把稳定排序与类型筛选映射为公开参数() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"offset":0,"total":0,"files":[]}}"#),
            response(#"{"success":true,"data":{"offset":0,"total":0,"files":[]}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: transport
        )

        _ = try await repository.listFolder(
            path: "/fixture",
            offset: 0,
            limit: 200,
            options: FileListOptions(
                sortField: .size,
                sortDirection: .descending,
                typeFilter: .files
            )
        )
        _ = try await repository.listFolder(
            path: "/fixture",
            offset: 0,
            limit: 200,
            options: FileListOptions(
                sortField: .modifiedTime,
                sortDirection: .ascending,
                typeFilter: .folders
            )
        )

        let requests = await transport.recordedRequests()
        XCTAssertEqual(requestParameter("sort_by", in: requests[0]), "size")
        XCTAssertEqual(requestParameter("sort_direction", in: requests[0]), "desc")
        XCTAssertEqual(requestParameter("filetype", in: requests[0]), "file")
        XCTAssertEqual(requestParameter("sort_by", in: requests[1]), "mtime")
        XCTAssertEqual(requestParameter("sort_direction", in: requests[1]), "asc")
        XCTAssertEqual(requestParameter("filetype", in: requests[1]), "dir")
    }

    func test全部类型筛选与共享根规范化为名称排序且不发送Filetype() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"offset":0,"total":0,"files":[]}}"#),
            response(#"{"success":true,"data":{"offset":0,"total":0,"shares":[]}}"#),
            response(#"{"success":true,"data":{"offset":0,"total":0,"shares":[]}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: transport
        )

        _ = try await repository.listFolder(
            path: "/fixture",
            offset: 0,
            limit: 200,
            options: FileListOptions(typeFilter: .all)
        )
        _ = try await repository.listShares(
            offset: 0,
            limit: 200,
            options: FileListOptions(
                sortField: .size,
                sortDirection: .descending,
                typeFilter: .files
            )
        )
        _ = try await repository.listShares(
            offset: 0,
            limit: 200,
            options: FileListOptions(
                sortField: .modifiedTime,
                sortDirection: .ascending,
                typeFilter: .folders
            )
        )

        let requests = await transport.recordedRequests()
        XCTAssertNil(requestParameter("filetype", in: requests[0]))
        XCTAssertEqual(requestParameter("sort_by", in: requests[1]), "name")
        XCTAssertEqual(requestParameter("sort_direction", in: requests[1]), "desc")
        XCTAssertNil(requestParameter("filetype", in: requests[1]))
        XCTAssertEqual(requestParameter("sort_by", in: requests[2]), "name")
        XCTAssertEqual(requestParameter("sort_direction", in: requests[2]), "asc")
        XCTAssertNil(requestParameter("filetype", in: requests[2]))
    }

    func test虚拟文件夹先读取协议并按CIFSNFSISO分别请求() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"support_virtual_protocol":" cifs, NFS,iso,unknown "}}"#),
            response(#"{"success":true,"data":{"offset":0,"total":1,"folders":[{"name":"CIFS 资料","path":"/remote/shared","isdir":true,"additional":{"mount_point_type":"cifs"}}]}}"#),
            response(#"{"success":true,"data":{"offset":0,"total":1,"folders":[{"name":"NFS 资料","path":"/remote/shared","isdir":true,"additional":{"mount_point_type":"nfs"}}]}}"#),
            response(#"{"success":true,"data":{"offset":0,"total":1,"folders":[{"name":"ISO 映像","path":"/remote/shared","isdir":true,"additional":{"mount_point_type":"iso"}}]}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationInfo: capability(DsmAPIName.fileStationInfo, version: 3),
                DsmAPIName.fileStationVirtualFolder: capability(DsmAPIName.fileStationVirtualFolder, version: 3)
            ]),
            transport: transport
        )

        let page = try await repository.listVirtualFolders(offset: 0, limit: 100)

        XCTAssertEqual(page.total, 3)
        XCTAssertEqual(page.folders.count, 3)
        XCTAssertEqual(Set(page.folders.map(\.id)).count, 3)
        XCTAssertEqual(Set(page.folders.map(\.protocolType)), Set(FileVirtualProtocol.allCases))
        XCTAssertTrue(page.unavailableProtocols.isEmpty)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 4)
        XCTAssertEqual(requestParameter("api", in: requests[0]), DsmAPIName.fileStationInfo)
        XCTAssertEqual(requestParameter("method", in: requests[0]), "get")
        XCTAssertEqual(requestParameter("version", in: requests[0]), "2")
        XCTAssertNil(requestParameter("additional", in: requests[0]))
        XCTAssertEqual(requests.dropFirst().compactMap { requestParameter("type", in: $0) }, ["cifs", "nfs", "iso"])
        XCTAssertFalse(requests.contains { requestParameter("type", in: $0) == "all" })
        for request in requests.dropFirst() {
            XCTAssertEqual(requestParameter("api", in: request), DsmAPIName.fileStationVirtualFolder)
            XCTAssertEqual(requestParameter("method", in: request), "list")
            XCTAssertEqual(requestParameter("version", in: request), "2")
            let encodedAdditional = try XCTUnwrap(requestParameter("additional", in: request))
            XCTAssertEqual(
                try JSONDecoder().decode([String].self, from: Data(encodedAdditional.utf8)),
                ["mount_point_type", "perm"]
            )
        }
    }

    func test虚拟文件夹非正分页大小会收敛为一条() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"support_virtual_protocol":"cifs"}}"#),
            response(#"{"success":true,"data":{"offset":0,"total":2,"folders":[{"name":"A","path":"/remote/one","isdir":true}]}}"#),
            response(#"{"success":true,"data":{"offset":1,"total":2,"folders":[{"name":"B","path":"/remote/two","isdir":true}]}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationInfo: capability(DsmAPIName.fileStationInfo, version: 2),
                DsmAPIName.fileStationVirtualFolder: capability(DsmAPIName.fileStationVirtualFolder, version: 2)
            ]),
            transport: transport
        )

        let page = try await repository.listVirtualFolders(offset: 0, limit: 0)

        XCTAssertEqual(page.folders.map(\.item.path), ["/remote/one"])
        XCTAssertTrue(page.hasMore)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.dropFirst().compactMap { requestParameter("offset", in: $0) }, ["0", "1"])
        XCTAssertEqual(requestParameter("limit", in: requests[1]), "500")
    }

    func test虚拟文件夹合并分页超过单次上限后仍能继续() async throws {
        let folderJSON: (Int) -> String = { index in
            let number = String(format: "%03d", index)
            return #"{"name":"位置 \#(number)","path":"/remote/item-\#(number)","isdir":true}"#
        }
        let firstPage = (0..<500).map(folderJSON).joined(separator: ",")
        let secondPage = (500..<502).map(folderJSON).joined(separator: ",")
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"support_virtual_protocol":"cifs"}}"#),
            response(#"{"success":true,"data":{"offset":0,"total":502,"folders":[\#(firstPage)]}}"#),
            response(#"{"success":true,"data":{"offset":500,"total":502,"folders":[\#(secondPage)]}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationInfo: capability(DsmAPIName.fileStationInfo, version: 2),
                DsmAPIName.fileStationVirtualFolder: capability(DsmAPIName.fileStationVirtualFolder, version: 2)
            ]),
            transport: transport
        )

        let page = try await repository.listVirtualFolders(offset: 501, limit: 1)

        XCTAssertEqual(page.folders.map(\.item.path), ["/remote/item-501"])
        XCTAssertEqual(page.total, 502)
        XCTAssertFalse(page.hasMore)
        XCTAssertFalse(page.isTruncated)
        let requests = await transport.recordedRequests().dropFirst()
        XCTAssertEqual(requests.compactMap { requestParameter("offset", in: $0) }, ["0", "500"])
        XCTAssertEqual(requests.compactMap { requestParameter("limit", in: $0) }, ["500", "2"])
    }

    func test虚拟文件夹部分协议失败仍返回成功结果() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"support_virtual_protocol":["cifs","nfs"]}}"#),
            response(#"{"success":false,"error":{"code":408}}"#),
            response(#"{"success":true,"data":{"offset":0,"total":1,"folders":[{"name":"NFS 资料","path":"/remote/nfs","isdir":true}]}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationInfo: capability(DsmAPIName.fileStationInfo, version: 2),
                DsmAPIName.fileStationVirtualFolder: capability(DsmAPIName.fileStationVirtualFolder, version: 2)
            ]),
            transport: transport
        )

        let page = try await repository.listVirtualFolders(offset: 0, limit: 100)

        XCTAssertEqual(page.folders.map(\.item.path), ["/remote/nfs"])
        XCTAssertEqual(page.folders.map(\.protocolType), [.nfs])
        XCTAssertEqual(page.unavailableProtocols, [.cifs])
    }

    func test虚拟文件夹全部协议失败时抛错() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"support_virtual_protocol":"cifs,nfs"}}"#),
            response(#"{"success":false,"error":{"code":408}}"#),
            response(#"{"success":false,"error":{"code":408}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationInfo: capability(DsmAPIName.fileStationInfo, version: 2),
                DsmAPIName.fileStationVirtualFolder: capability(DsmAPIName.fileStationVirtualFolder, version: 2)
            ]),
            transport: transport
        )

        do {
            _ = try await repository.listVirtualFolders(offset: 0, limit: 100)
            XCTFail("所有已宣告协议失败时不应返回空页")
        } catch {
            XCTAssertFalse(error is CancellationError)
        }

        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.dropFirst().compactMap { requestParameter("type", in: $0) }, ["cifs", "nfs"])
    }

    func test虚拟文件夹严格拒绝非原生分页字段和无效目录() async throws {
        let invalidPages = [
            #"{"success":true,"data":{"offset":"0","total":1,"folders":[{"name":"资料","path":"/remote/docs","isdir":true}]}}"#,
            #"{"success":true,"data":{"offset":0,"total":"1","folders":[{"name":"资料","path":"/remote/docs","isdir":true}]}}"#,
            #"{"success":true,"data":{"offset":0,"total":1,"folders":[{"name":"资料","path":"remote/docs","isdir":true}]}}"#,
            #"{"success":true,"data":{"offset":0,"total":1,"folders":[{"name":"资料","path":"/remote//docs","isdir":true}]}}"#,
            #"{"success":true,"data":{"offset":0,"total":1,"folders":[{"name":"资料","path":"/remote/docs","isdir":false}]}}"#,
        ]
        for body in invalidPages {
            let transport = MockHTTPTransport(responses: [
                response(#"{"success":true,"data":{"support_virtual_protocol":"cifs"}}"#),
                response(body),
            ])
            let repository = try makeRepository(
                capabilities: CapabilitySet([
                    DsmAPIName.fileStationInfo: capability(DsmAPIName.fileStationInfo, version: 2),
                    DsmAPIName.fileStationVirtualFolder: capability(DsmAPIName.fileStationVirtualFolder, version: 2)
                ]),
                transport: transport
            )
            do {
                _ = try await repository.listVirtualFolders(offset: 0, limit: 100)
                XCTFail("严格远程位置契约不应接受无效响应")
            } catch let error as AppError {
                XCTAssertEqual(error.category, .invalidResponse)
            }
        }
    }

    func test虚拟文件夹严格拒绝偏移漂移总数漂移和零进展() async throws {
        let invalidSequences = [
            [#"{"success":true,"data":{"offset":1,"total":1,"folders":[]}}"#],
            [#"{"success":true,"data":{"offset":0,"total":1,"folders":[]}}"#],
            [
                #"{"success":true,"data":{"offset":0,"total":2,"folders":[{"name":"一","path":"/remote/one","isdir":true}]}}"#,
                #"{"success":true,"data":{"offset":1,"total":3,"folders":[{"name":"二","path":"/remote/two","isdir":true}]}}"#,
            ],
        ]
        for sequence in invalidSequences {
            let transport = MockHTTPTransport(responses: [
                response(#"{"success":true,"data":{"support_virtual_protocol":"cifs"}}"#)
            ] + sequence.map(response))
            let repository = try makeRepository(
                capabilities: CapabilitySet([
                    DsmAPIName.fileStationInfo: capability(DsmAPIName.fileStationInfo, version: 2),
                    DsmAPIName.fileStationVirtualFolder: capability(DsmAPIName.fileStationVirtualFolder, version: 2)
                ]),
                transport: transport
            )
            do {
                _ = try await repository.listVirtualFolders(offset: 0, limit: 100)
                XCTFail("偏移、总数和零进展门禁不应被绕过")
            } catch let error as AppError {
                XCTAssertEqual(error.category, .invalidResponse)
            }
        }
    }

    func test虚拟文件夹取消会抛出CancellationError() async throws {
        let transport = MockHTTPTransport(steps: [.waitUntilCancelled])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationInfo: capability(DsmAPIName.fileStationInfo, version: 2),
                DsmAPIName.fileStationVirtualFolder: capability(DsmAPIName.fileStationVirtualFolder, version: 2)
            ]),
            transport: transport
        )
        let task = Task { try await repository.listVirtualFolders(offset: 0, limit: 100) }
        while await transport.recordedRequests().isEmpty { await Task.yield() }
        task.cancel()
        do {
            _ = try await task.value
            XCTFail("取消后不应返回远程位置页")
        } catch is CancellationError {
            // 预期取消。
        }
    }

    func test回收站只探测本地共享并区分不存在与权限不足() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"offset":0,"total":4,"shares":[{"name":"文档","path":"/docs","isdir":true,"additional":{"mount_point_type":"normal"}},{"name":"远程","path":"/remote","isdir":true,"additional":{"mount_point_type":"cifs"}},{"name":"未启用","path":"/plain","isdir":true},{"name":"受限","path":"/denied","isdir":true,"additional":{"mount_point_type":"shared_folder"}}]}}"#),
            response(#"{"success":true,"data":{"offset":0,"total":0,"files":[]}}"#),
            response(#"{"success":false,"error":{"code":408}}"#),
            response(#"{"success":false,"error":{"code":105}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 3)
            ]),
            transport: transport
        )

        let result = try await repository.discoverRecycleLocations()

        XCTAssertEqual(result.profileID, repository.profileID)
        XCTAssertEqual(result.locations, [
            FileRecycleLocation(
                shareName: "文档",
                sharePath: "/docs",
                recyclePath: "/docs/#recycle"
            )
        ])
        XCTAssertEqual(result.scannedShareCount, 3)
        XCTAssertEqual(result.permissionDeniedShareCount, 1)
        XCTAssertFalse(result.isTruncated)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.compactMap { requestParameter("method", in: $0) }, [
            "list_share", "list", "list", "list"
        ])
        XCTAssertEqual(requests.dropFirst().compactMap {
            requestParameter("folder_path", in: $0)
        }, ["/docs/#recycle", "/plain/#recycle", "/denied/#recycle"])
        XCTAssertFalse(requests.contains {
            requestParameter("folder_path", in: $0) == "/remote/#recycle"
        })
        XCTAssertTrue(requests.allSatisfy { requestParameter("version", in: $0) == "2" })
    }

    func test回收站共享分页严格拒绝字符串偏移总数漂移和零进展() async throws {
        let invalidSequences = [
            [#"{"success":true,"data":{"offset":"0","total":0,"shares":[]}}"#],
            [#"{"success":true,"data":{"offset":0,"total":1,"shares":[]}}"#],
            [
                #"{"success":true,"data":{"offset":0,"total":2,"shares":[{"name":"一","path":"/one","isdir":true,"additional":{"mount_point_type":"cifs"}}]}}"#,
                #"{"success":true,"data":{"offset":1,"total":3,"shares":[{"name":"二","path":"/two","isdir":true,"additional":{"mount_point_type":"cifs"}}]}}"#,
            ],
        ]
        for sequence in invalidSequences {
            let transport = MockHTTPTransport(responses: sequence.map(response))
            let repository = try makeRepository(
                capabilities: CapabilitySet([
                    DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
                ]),
                transport: transport
            )
            do {
                _ = try await repository.discoverRecycleLocations()
                XCTFail("回收站共享发现不应接受无效分页")
            } catch let error as AppError {
                XCTAssertEqual(error.category, .invalidResponse)
            }
        }
    }

    func test回收站探测非法响应和网络错误会终止整体发现() async throws {
        let sharePage = response(#"{"success":true,"data":{"offset":0,"total":1,"shares":[{"name":"文档","path":"/docs","isdir":true}]}}"#)
        let invalidTransport = MockHTTPTransport(responses: [
            sharePage,
            response(#"{"success":true,"data":{"offset":0,"total":1,"files":[]}}"#),
        ])
        let invalidRepository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: invalidTransport
        )
        do {
            _ = try await invalidRepository.discoverRecycleLocations()
            XCTFail("零进展探测不应被当成已发现")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .invalidResponse)
        }

        let networkTransport = MockHTTPTransport(steps: [
            .response(sharePage),
            .urlError(.notConnectedToInternet),
        ])
        let networkRepository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: networkTransport
        )
        do {
            _ = try await networkRepository.discoverRecycleLocations()
            XCTFail("网络错误不应返回部分回收站入口")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .networkUnavailable)
        }

        let authenticationTransport = MockHTTPTransport(responses: [
            sharePage,
            response(#"{"success":false,"error":{"code":119}}"#),
        ])
        let authenticationRepository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: authenticationTransport
        )
        do {
            _ = try await authenticationRepository.discoverRecycleLocations()
            XCTFail("认证错误不应返回部分回收站入口")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .authenticationRequired)
        }
    }

    func test回收站发现达到五百共享上限时截断且远程共享零探测() async throws {
        let shareJSON: (Int) -> String = { index in
            #"{"name":"远程 \#(index)","path":"/remote-\#(index)","isdir":true,"additional":{"mount_point_type":"nfs"}}"#
        }
        let pages = [0..<200, 200..<400, 400..<500].enumerated().map { page, range in
            response(
                #"{"success":true,"data":{"offset":\#(page * 200),"total":501,"shares":[\#(range.map(shareJSON).joined(separator: ","))]}}"#
            )
        }
        let transport = MockHTTPTransport(responses: pages)
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: transport
        )

        let result = try await repository.discoverRecycleLocations()

        XCTAssertTrue(result.isTruncated)
        XCTAssertEqual(result.scannedShareCount, 0)
        XCTAssertTrue(result.locations.isEmpty)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.compactMap { requestParameter("offset", in: $0) }, ["0", "200", "400"])
        XCTAssertEqual(requests.compactMap { requestParameter("limit", in: $0) }, ["200", "200", "100"])
        XCTAssertTrue(requests.allSatisfy { requestParameter("method", in: $0) == "list_share" })
    }

    func test回收站发现取消会抛出CancellationError() async throws {
        let transport = MockHTTPTransport(steps: [.waitUntilCancelled])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: transport
        )
        let task = Task { try await repository.discoverRecycleLocations() }
        while await transport.recordedRequests().isEmpty { await Task.yield() }
        task.cancel()
        do {
            _ = try await task.value
            XCTFail("取消后不应返回回收站发现结果")
        } catch is CancellationError {
            // 预期取消。
        }
    }

    func test读取官方ACL权限且显式拒绝优先于旧权限字段() async throws {
        let transport = MockHTTPTransport(responses: [response(#"{"success":true,"data":{"files":[{"path":"/home/allowed.txt","name":"allowed.txt","isdir":false,"additional":{"perm":{"is_acl_mode":true,"acl":{"read":true,"write":true,"del":true}}}},{"path":"/home/denied.txt","name":"denied.txt","isdir":false,"additional":{"perm":{"is_acl_mode":true,"acl":{"read":true,"write":false,"del":false},"adv_right":{"write":true,"delete":true}}}}]}}"#)])
        let repository = try makeRepository(capabilities: CapabilitySet([
            DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
        ]), transport: transport)
        let items = try await repository.getInfo(paths: ["/home/allowed.txt", "/home/denied.txt"])
        XCTAssertEqual(items.first?.permissions?.canWrite, true)
        XCTAssertEqual(items.first?.permissions?.canDelete, true)
        XCTAssertEqual(items.last?.permissions?.canWrite, false)
        XCTAssertEqual(items.last?.permissions?.canDelete, false)
    }

    func test详情整体成功但单项不存在时仍返回其他有效文件() async throws {
        let transport = MockHTTPTransport(responses: [response(#"{"success":true,"data":{"files":[{"path":"/home/missing.txt","code":408},{"path":"/home/kept.txt","name":"kept.txt","isdir":false}]}}"#)])
        let repository = try makeRepository(capabilities: CapabilitySet([
            DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
        ]), transport: transport)
        let items = try await repository.getInfo(paths: ["/home/missing.txt", "/home/kept.txt"])
        XCTAssertEqual(items.map(\.path), ["/home/kept.txt"])
    }

    func test详情单项权限错误不得被当作文件不存在() async throws {
        let transport = MockHTTPTransport(responses: [response(#"{"success":true,"data":{"files":[{"path":"/home/protected.txt","code":407}]}}"#)])
        let repository = try makeRepository(capabilities: CapabilitySet([
            DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
        ]), transport: transport)
        do {
            _ = try await repository.getInfo(paths: ["/home/protected.txt"])
            XCTFail("无权限不能等同不存在")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .permissionDenied)
        }
    }

    func test删除任务完成后回读逐项408才能确认已不存在() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"taskid":"delete-test"}}"#),
            response(#"{"success":true,"data":{"finished":true,"found_dir_num":0,"found_file_num":1,"found_file_size":72,"has_dir":false,"path":"/home/test.txt","processed_num":1,"processing_path":"","progress":1,"total":1}}"#),
            response(#"{"success":true,"data":{"files":[{"path":"/home/test.txt","code":408}]}}"#)
        ])
        let repository = try makeDeleteRepository(transport: transport)
        let result = try await repository.deleteResult(paths: ["/home/test.txt"], progress: { _, _ in })
        XCTAssertEqual(result.status, .confirmedSuccess)
        XCTAssertEqual(result.counts.succeeded, 1)
        XCTAssertEqual(result.counts.unknown, 0)
    }

    func test删除任务结束但文件仍存在时不能确认成功() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"taskid":"delete-not-applied"}}"#),
            response(#"{"success":true,"data":{"finished":true,"progress":1,"total":1}}"#),
            response(#"{"success":true,"data":{"files":[{"path":"/home/still-here.txt","name":"still-here.txt","isdir":false}]}}"#)
        ])
        let repository = try makeDeleteRepository(transport: transport)
        let result = try await repository.deleteResult(paths: ["/home/still-here.txt"], progress: { _, _ in })
        XCTAssertEqual(result.status, .confirmedFailure)
        XCTAssertEqual(result.counts.succeeded, 0)
        XCTAssertEqual(result.counts.failed, 1)
    }

    func test批量详情使用V2百条分块去重并按首次输入顺序返回() async throws {
        let paths = (0...101).map { "/home/item-\($0)" }
        let input = [paths[2], paths[0], paths[2], paths[1]] + Array(paths[3...])
        let orderedUnique = [paths[2], paths[0], paths[1]] + Array(paths[3...])
        let firstChunk = Array(orderedUnique.prefix(100))
        let secondChunk = Array(orderedUnique.dropFirst(100))
        let fileJSON: (String) -> String = { path in
            let name = String(path.split(separator: "/").last ?? "")
            return #"{"name":"\#(name)","path":"\#(path)","isdir":false}"#
        }
        let firstResponseItems = firstChunk.reversed()
            .filter { $0 != paths[1] }
            .map(fileJSON)
            + [fileJSON("/home/foreign")]
        let secondResponseItems = secondChunk.reversed().map(fileJSON)
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"files":[\#(firstResponseItems.joined(separator: ","))]}}"#),
            response(#"{"success":true,"data":{"files":[\#(secondResponseItems.joined(separator: ","))]}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: transport
        )

        let items = try await repository.getInfo(paths: input)

        XCTAssertEqual(items.map(\.path), orderedUnique.filter { $0 != paths[1] })
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 2)
        XCTAssertTrue(requests.allSatisfy { requestParameter("method", in: $0) == "getinfo" })
        XCTAssertTrue(requests.allSatisfy { requestParameter("version", in: $0) == "2" })
        let requestedChunks = try requests.map { request -> [String] in
            let encodedPaths = try XCTUnwrap(requestParameter("path", in: request))
            return try JSONDecoder().decode([String].self, from: Data(encodedPaths.utf8))
        }
        XCTAssertEqual(requestedChunks.map(\.count), [100, 2])
        XCTAssertEqual(requestedChunks.flatMap { $0 }, orderedUnique)
        XCTAssertFalse(requestedChunks.flatMap { $0 }.contains("/home/foreign"))
        for request in requests {
            let encodedAdditional = try XCTUnwrap(requestParameter("additional", in: request))
            XCTAssertEqual(
                try JSONDecoder().decode([String].self, from: Data(encodedAdditional.utf8)),
                ["size", "owner", "time", "perm", "type", "mount_point_type"]
            )
        }
    }

    func test二进制下载写入目标且凭据不进入URL() async throws {
        let response = DsmHTTPResponse(
            data: Data("hello".utf8),
            statusCode: 200,
            headers: ["content-type": "application/octet-stream"]
        )
        let transport = MockHTTPTransport(responses: [response])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(DsmAPIName.fileStationDownload, version: 2)
            ]),
            transport: transport
        )
        let destination = FileManager.default.temporaryDirectory
            .appendingPathComponent("DsmFileRepositoryTests-\(UUID().uuidString).txt")
        defer { try? FileManager.default.removeItem(at: destination) }

        try await repository.download(
            remotePath: "/projects/a.txt",
            to: destination,
            expectedSize: 5
        ) { _, _ in }

        XCTAssertEqual(try Data(contentsOf: destination), Data("hello".utf8))
        let requests = await transport.recordedRequests()
        let request = try XCTUnwrap(requests.first)
        XCTAssertEqual(request.httpMethod, "GET")
        XCTAssertEqual(request.value(forHTTPHeaderField: "Range"), "bytes=0-4")
        XCTAssertNotNil(request.url?.query)
        XCTAssertTrue(request.url?.absoluteString.contains("api=SYNO.FileStation.Download") == true)
        XCTAssertFalse(request.url?.absoluteString.contains("REDACTED_SESSION") == true)
    }

    func test下载中断时保留已有目标文件() async throws {
        let transport = PartialWriteFailureTransport()
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(DsmAPIName.fileStationDownload, version: 2)
            ]),
            transport: transport
        )
        let destination = FileManager.default.temporaryDirectory
            .appendingPathComponent("DsmFileRepositoryTests-Existing-\(UUID().uuidString).txt")
        let oldContents = Data("already-downloaded".utf8)
        try oldContents.write(to: destination)
        defer { try? FileManager.default.removeItem(at: destination) }

        do {
            try await repository.download(
                remotePath: "/projects/a.txt",
                to: destination,
                expectedSize: nil
            ) { _, _ in }
            XCTFail("中断下载不应报告成功。")
        } catch {
            // 预期：底层在临时分片写入后失败。
        }

        XCTAssertEqual(try Data(contentsOf: destination), oldContents)
    }

    func test下载返回错误JSON时抛出异常() async throws {
        let response = DsmHTTPResponse(
            data: Data(#"{"success":false,"error":{"code":119}}"#.utf8),
            statusCode: 200,
            headers: ["content-type": "application/json"]
        )
        let transport = MockHTTPTransport(responses: [response])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(DsmAPIName.fileStationDownload, version: 2)
            ]),
            transport: transport
        )
        let destination = FileManager.default.temporaryDirectory
            .appendingPathComponent("DsmFileRepositoryTests-Error-\(UUID().uuidString).txt")
        defer { try? FileManager.default.removeItem(at: destination) }

        do {
            try await repository.download(
                remotePath: "/projects/a.txt",
                to: destination,
                expectedSize: nil
            ) { _, _ in }
            XCTFail("应该抛出错误，但下载却被判定为成功")
        } catch let error as AppError {
            XCTAssertEqual(error.dsmCode, 119)
            XCTAssertEqual(error.category, .authenticationRequired)
            XCTAssertEqual(
                error.safeUserMessage,
                L10n.string("shared.18b4f39557c377e4")
            )
        }
    }

    func test下载从已有分片继续() async throws {
        let transport = MockHTTPTransport(responses: [
            rangedBinaryResponse(
                Data("llo".utf8),
                start: 2,
                end: 4,
                total: 5,
                etag: "\"version-one\""
            )
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(DsmAPIName.fileStationDownload, version: 2)
            ]),
            transport: transport
        )
        let destination = FileManager.default.temporaryDirectory
            .appendingPathComponent("DsmFileRepositoryTests-Resume-\(UUID().uuidString).txt")
        let identity = "\(repository.profileID.uuidString)|/projects/a.txt|5"
        let digest = SHA256.hash(data: Data(identity.utf8))
        let suffix = digest.prefix(8).map { String(format: "%02x", $0) }.joined()
        let partURL = DsmFileRepository.partialDownloadArtifactURL(localURL: destination, identitySuffix: suffix)
        try Data("he".utf8).write(to: partURL)
        try writeResumeMetadata(
            partURL: partURL,
            identityDigest: digest.map { String(format: "%02x", $0) }.joined(),
            expectedSize: 5,
            etag: "\"version-one\""
        )

        try await repository.download(
            remotePath: "/projects/a.txt",
            to: destination,
            expectedSize: 5
        ) { _, _ in }

        XCTAssertEqual(try Data(contentsOf: destination), Data("hello".utf8))
        let requests = await transport.recordedRequests()
        let request = try XCTUnwrap(requests.first)
        XCTAssertEqual(request.value(forHTTPHeaderField: "Range"), "bytes=2-4")
        XCTAssertEqual(request.value(forHTTPHeaderField: "If-Range"), "\"version-one\"")
        try? FileManager.default.removeItem(at: destination)
        try? FileManager.default.removeItem(at: partURL)
        try? FileManager.default.removeItem(
            at: partURL.appendingPathExtension("metadata")
        )
    }

    func test同路径同大小但ETag变化会丢弃旧断点并从零开始() async throws {
        let transport = MockHTTPTransport(responses: [
            rangedBinaryResponse(
                Data("rld".utf8),
                start: 2,
                end: 4,
                total: 5,
                etag: "\"version-two\""
            ),
            rangedBinaryResponse(
                Data("world".utf8),
                start: 0,
                end: 4,
                total: 5,
                etag: "\"version-two\""
            ),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(
                    DsmAPIName.fileStationDownload,
                    version: 2
                )
            ]),
            transport: transport
        )
        let destination = temporaryDownloadDestination("ChangedETag")
        let artifacts = partialDownloadArtifacts(
            repository: repository,
            remotePath: "/projects/a.txt",
            expectedSize: 5,
            destination: destination
        )
        defer { removePartialDownloadArtifacts(artifacts, destination: destination) }
        try Data("he".utf8).write(to: artifacts.partURL)
        try writeResumeMetadata(
            partURL: artifacts.partURL,
            identityDigest: artifacts.identityDigest,
            expectedSize: 5,
            etag: "\"version-one\""
        )

        try await repository.download(
            remotePath: "/projects/a.txt",
            to: destination,
            expectedSize: 5
        ) { _, _ in }

        XCTAssertEqual(try Data(contentsOf: destination), Data("world".utf8))
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.map { $0.value(forHTTPHeaderField: "Range") }, [
            "bytes=2-4",
            "bytes=0-4",
        ])
        XCTAssertEqual(
            requests[0].value(forHTTPHeaderField: "If-Range"),
            "\"version-one\""
        )
        XCTAssertNil(requests[1].value(forHTTPHeaderField: "If-Range"))
    }

    func test下载中远端版本改变不会混合不同分段() async throws {
        let defaults = UserDefaults.standard
        let previousChunkSize = defaults.object(forKey: "LanStash_DownloadChunkSize")
        defaults.set(4, forKey: "LanStash_DownloadChunkSize")
        defer {
            if let previousChunkSize {
                defaults.set(previousChunkSize, forKey: "LanStash_DownloadChunkSize")
            } else {
                defaults.removeObject(forKey: "LanStash_DownloadChunkSize")
            }
        }
        let chunkSize = 4 * 1_024 * 1_024
        let expectedSize = Int64(chunkSize + 1)
        let oldChunk = Data(repeating: 0x41, count: chunkSize)
        let newChunk = Data(repeating: 0x42, count: chunkSize)
        let transport = MockHTTPTransport(responses: [
            rangedBinaryResponse(
                oldChunk,
                start: 0,
                end: Int64(chunkSize - 1),
                total: expectedSize,
                etag: "\"version-one\""
            ),
            rangedBinaryResponse(
                Data([0x42]),
                start: Int64(chunkSize),
                end: Int64(chunkSize),
                total: expectedSize,
                etag: "\"version-two\""
            ),
            rangedBinaryResponse(
                newChunk,
                start: 0,
                end: Int64(chunkSize - 1),
                total: expectedSize,
                etag: "\"version-two\""
            ),
            rangedBinaryResponse(
                Data([0x42]),
                start: Int64(chunkSize),
                end: Int64(chunkSize),
                total: expectedSize,
                etag: "\"version-two\""
            ),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(
                    DsmAPIName.fileStationDownload,
                    version: 2
                )
            ]),
            transport: transport
        )
        let destination = temporaryDownloadDestination("ChangedDuringDownload")
        defer { try? FileManager.default.removeItem(at: destination) }

        try await repository.download(
            remotePath: "/projects/large.bin",
            to: destination,
            expectedSize: expectedSize
        ) { _, _ in }

        let expected = newChunk + Data([0x42])
        XCTAssertEqual(
            SHA256.hash(data: try Data(contentsOf: destination)),
            SHA256.hash(data: expected)
        )
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 4)
        XCTAssertEqual(
            requests[1].value(forHTTPHeaderField: "If-Range"),
            "\"version-one\""
        )
        XCTAssertEqual(requests[2].value(forHTTPHeaderField: "Range"), "bytes=0-\(chunkSize - 1)")
        XCTAssertNil(requests[2].value(forHTTPHeaderField: "If-Range"))
    }

    func test分段下载拒绝错误起始位置并丢弃断点() async throws {
        let transport = MockHTTPTransport(responses: [
            rangedBinaryResponse(
                Data("llo".utf8),
                start: 1,
                end: 3,
                total: 5,
                etag: "\"version-one\""
            ),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(
                    DsmAPIName.fileStationDownload,
                    version: 2
                )
            ]),
            transport: transport
        )
        let destination = temporaryDownloadDestination("WrongRangeStart")
        let artifacts = partialDownloadArtifacts(
            repository: repository,
            remotePath: "/projects/a.txt",
            expectedSize: 5,
            destination: destination
        )
        defer { removePartialDownloadArtifacts(artifacts, destination: destination) }
        try Data("he".utf8).write(to: artifacts.partURL)
        try writeResumeMetadata(
            partURL: artifacts.partURL,
            identityDigest: artifacts.identityDigest,
            expectedSize: 5,
            etag: "\"version-one\""
        )

        do {
            try await repository.download(
                remotePath: "/projects/a.txt",
                to: destination,
                expectedSize: 5
            ) { _, _ in }
            XCTFail("错误起始位置不能被接受。")
        } catch {}

        XCTAssertFalse(FileManager.default.fileExists(atPath: artifacts.partURL.path))
        XCTAssertFalse(FileManager.default.fileExists(atPath: artifacts.metadataURL.path))
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.map { $0.value(forHTTPHeaderField: "Range") }, [
            "bytes=2-4",
            "bytes=0-4",
        ])
    }

    func test分段下载拒绝长度正确但ContentRange总长错误的响应() async throws {
        let transport = MockHTTPTransport(responses: [
            rangedBinaryResponse(
                Data("llo".utf8),
                start: 2,
                end: 4,
                total: 6,
                etag: "\"version-one\""
            ),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(
                    DsmAPIName.fileStationDownload,
                    version: 2
                )
            ]),
            transport: transport
        )
        let destination = temporaryDownloadDestination("WrongRangeTotal")
        let artifacts = partialDownloadArtifacts(
            repository: repository,
            remotePath: "/projects/a.txt",
            expectedSize: 5,
            destination: destination
        )
        defer { removePartialDownloadArtifacts(artifacts, destination: destination) }
        try Data("he".utf8).write(to: artifacts.partURL)
        try writeResumeMetadata(
            partURL: artifacts.partURL,
            identityDigest: artifacts.identityDigest,
            expectedSize: 5,
            etag: "\"version-one\""
        )

        do {
            try await repository.download(
                remotePath: "/projects/a.txt",
                to: destination,
                expectedSize: 5
            ) { _, _ in }
            XCTFail("错误 Content-Range 不能被接受。")
        } catch {}

        XCTAssertFalse(FileManager.default.fileExists(atPath: artifacts.partURL.path))
        XCTAssertFalse(FileManager.default.fileExists(atPath: artifacts.metadataURL.path))
    }

    func test分段下载拒绝ContentRange正确但实体长度不符的响应() async throws {
        let transport = MockHTTPTransport(responses: [
            rangedBinaryResponse(
                Data("ll".utf8),
                start: 2,
                end: 4,
                total: 5,
                etag: "\"version-one\""
            ),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(
                    DsmAPIName.fileStationDownload,
                    version: 2
                )
            ]),
            transport: transport
        )
        let destination = temporaryDownloadDestination("WrongSegmentLength")
        let artifacts = partialDownloadArtifacts(
            repository: repository,
            remotePath: "/projects/a.txt",
            expectedSize: 5,
            destination: destination
        )
        defer { removePartialDownloadArtifacts(artifacts, destination: destination) }
        try Data("he".utf8).write(to: artifacts.partURL)
        try writeResumeMetadata(
            partURL: artifacts.partURL,
            identityDigest: artifacts.identityDigest,
            expectedSize: 5,
            etag: "\"version-one\""
        )

        do {
            try await repository.download(
                remotePath: "/projects/a.txt",
                to: destination,
                expectedSize: 5
            ) { _, _ in }
            XCTFail("实体长度与 Content-Range 不一致时不能续传。")
        } catch {}

        XCTAssertFalse(FileManager.default.fileExists(atPath: artifacts.partURL.path))
        XCTAssertFalse(FileManager.default.fileExists(atPath: artifacts.metadataURL.path))
    }

    func testIfRange失效返回200时从完整新版本开始() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(
                data: Data("world".utf8),
                statusCode: 200,
                headers: ["content-type": "application/octet-stream"]
            ),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(
                    DsmAPIName.fileStationDownload,
                    version: 2
                )
            ]),
            transport: transport
        )
        let destination = temporaryDownloadDestination("IfRange200")
        let artifacts = partialDownloadArtifacts(
            repository: repository,
            remotePath: "/projects/a.txt",
            expectedSize: 5,
            destination: destination
        )
        defer { removePartialDownloadArtifacts(artifacts, destination: destination) }
        try Data("he".utf8).write(to: artifacts.partURL)
        try writeResumeMetadata(
            partURL: artifacts.partURL,
            identityDigest: artifacts.identityDigest,
            expectedSize: 5,
            etag: "\"version-one\""
        )

        try await repository.download(
            remotePath: "/projects/a.txt",
            to: destination,
            expectedSize: 5
        ) { _, _ in }

        XCTAssertEqual(try Data(contentsOf: destination), Data("world".utf8))
        let recordedRequests = await transport.recordedRequests()
        let request = try XCTUnwrap(recordedRequests.first)
        XCTAssertEqual(request.value(forHTTPHeaderField: "If-Range"), "\"version-one\"")
        XCTAssertFalse(FileManager.default.fileExists(atPath: artifacts.metadataURL.path))
    }

    func test416会丢弃旧断点并重新从零请求() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(
                data: Data(),
                statusCode: 416,
                headers: ["content-type": "application/octet-stream"]
            ),
            rangedBinaryResponse(
                Data("world".utf8),
                start: 0,
                end: 4,
                total: 5,
                etag: "\"version-two\""
            ),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(
                    DsmAPIName.fileStationDownload,
                    version: 2
                )
            ]),
            transport: transport
        )
        let destination = temporaryDownloadDestination("Range416")
        let artifacts = partialDownloadArtifacts(
            repository: repository,
            remotePath: "/projects/a.txt",
            expectedSize: 5,
            destination: destination
        )
        defer { removePartialDownloadArtifacts(artifacts, destination: destination) }
        try Data("he".utf8).write(to: artifacts.partURL)
        try writeResumeMetadata(
            partURL: artifacts.partURL,
            identityDigest: artifacts.identityDigest,
            expectedSize: 5,
            etag: "\"version-one\""
        )

        try await repository.download(
            remotePath: "/projects/a.txt",
            to: destination,
            expectedSize: 5
        ) { _, _ in }

        XCTAssertEqual(try Data(contentsOf: destination), Data("world".utf8))
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.map { $0.value(forHTTPHeaderField: "Range") }, [
            "bytes=2-4",
            "bytes=0-4",
        ])
        XCTAssertEqual(requests[0].value(forHTTPHeaderField: "If-Range"), "\"version-one\"")
        XCTAssertNil(requests[1].value(forHTTPHeaderField: "If-Range"))
    }

    func test缺失或损坏sidecar会安全丢弃旧分片() async throws {
        for corruptMetadata in [false, true] {
            let transport = MockHTTPTransport(responses: [
                rangedBinaryResponse(
                    Data("hello".utf8),
                    start: 0,
                    end: 4,
                    total: 5,
                    etag: "\"version-one\""
                ),
            ])
            let repository = try makeRepository(
                capabilities: CapabilitySet([
                    DsmAPIName.fileStationDownload: capability(
                        DsmAPIName.fileStationDownload,
                        version: 2
                    )
                ]),
                transport: transport
            )
            let destination = temporaryDownloadDestination(
                corruptMetadata ? "CorruptSidecar" : "MissingSidecar"
            )
            let artifacts = partialDownloadArtifacts(
                repository: repository,
                remotePath: "/projects/a.txt",
                expectedSize: 5,
                destination: destination
            )
            defer { removePartialDownloadArtifacts(artifacts, destination: destination) }
            try Data("he".utf8).write(to: artifacts.partURL)
            if corruptMetadata {
                try Data("not-json".utf8).write(to: artifacts.metadataURL)
            }

            try await repository.download(
                remotePath: "/projects/a.txt",
                to: destination,
                expectedSize: 5
            ) { _, _ in }

            XCTAssertEqual(try Data(contentsOf: destination), Data("hello".utf8))
            let recordedRequests = await transport.recordedRequests()
            let request = try XCTUnwrap(recordedRequests.first)
            XCTAssertEqual(request.value(forHTTPHeaderField: "Range"), "bytes=0-4")
            XCTAssertNil(request.value(forHTTPHeaderField: "If-Range"))
        }
    }

    func test校验失败后最终文件哈希保持不变() async throws {
        let transport = MockHTTPTransport(responses: [
            rangedBinaryResponse(
                Data("llo".utf8),
                start: 1,
                end: 3,
                total: 5,
                etag: "\"version-one\""
            ),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(
                    DsmAPIName.fileStationDownload,
                    version: 2
                )
            ]),
            transport: transport
        )
        let destination = temporaryDownloadDestination("FinalHash")
        let original = Data("existing-local-file".utf8)
        try original.write(to: destination)
        let artifacts = partialDownloadArtifacts(
            repository: repository,
            remotePath: "/projects/a.txt",
            expectedSize: 5,
            destination: destination
        )
        defer { removePartialDownloadArtifacts(artifacts, destination: destination) }
        try Data("he".utf8).write(to: artifacts.partURL)
        try writeResumeMetadata(
            partURL: artifacts.partURL,
            identityDigest: artifacts.identityDigest,
            expectedSize: 5,
            etag: "\"version-one\""
        )
        let originalHash = SHA256.hash(data: original)

        do {
            try await repository.download(
                remotePath: "/projects/a.txt",
                to: destination,
                expectedSize: 5
            ) { _, _ in }
            XCTFail("校验失败不能覆盖已有最终文件。")
        } catch {}

        XCTAssertEqual(
            SHA256.hash(data: try Data(contentsOf: destination)),
            originalHash
        )
    }

    func test跨NAS分块复制绑定IfRange并校验远端版本() async throws {
        let chunkSize = 4 * 1_024 * 1_024
        let expectedSize = Int64(chunkSize + 1)
        let sourceTransport = MockHTTPTransport(responses: [
            rangedBinaryResponse(
                Data(repeating: 0x41, count: chunkSize),
                start: 0,
                end: Int64(chunkSize - 1),
                total: expectedSize,
                etag: "\"version-one\""
            ),
            rangedBinaryResponse(
                Data([0x42]),
                start: Int64(chunkSize),
                end: Int64(chunkSize),
                total: expectedSize,
                etag: "\"version-one\""
            ),
        ])
        let targetTransport = MockHTTPTransport(responses: [
            response(#"{"success":true}"#),
            response(#"{"success":true}"#),
        ])
        let source = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(
                    DsmAPIName.fileStationDownload,
                    version: 2
                )
            ]),
            transport: sourceTransport
        )
        let target = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationUpload: capability(
                    DsmAPIName.fileStationUpload,
                    version: 2
                ),
                DsmAPIName.fileStationCheckPermission: capability(
                    DsmAPIName.fileStationCheckPermission,
                    version: 2
                ),
            ]),
            transport: targetTransport
        )

        try await source.streamFileToNAS(
            remotePath: "/projects/source.bin",
            filename: "source.bin",
            expectedSize: expectedSize,
            target: target,
            destinationFolder: "/archive",
            overwrite: false
        ) { _, _ in }

        let requests = await sourceTransport.recordedRequests()
        XCTAssertEqual(requests.count, 2)
        XCTAssertEqual(requests[0].value(forHTTPHeaderField: "Range"), "bytes=0-\(chunkSize - 1)")
        XCTAssertEqual(requests[1].value(forHTTPHeaderField: "Range"), "bytes=\(chunkSize)-\(chunkSize)")
        XCTAssertEqual(requests[1].value(forHTTPHeaderField: "If-Range"), "\"version-one\"")
    }

    func test分段下载失败后保留已完成分片供下次续传() async throws {
        let chunkSize = 8 * 1_024 * 1_024
        let defaults = UserDefaults.standard
        let previousChunkSize = defaults.object(forKey: "LanStash_DownloadChunkSize")
        defaults.set(8, forKey: "LanStash_DownloadChunkSize")
        defer {
            if let previousChunkSize {
                defaults.set(previousChunkSize, forKey: "LanStash_DownloadChunkSize")
            } else {
                defaults.removeObject(forKey: "LanStash_DownloadChunkSize")
            }
        }
        let transport = MockHTTPTransport(responses: [
            rangedBinaryResponse(
                Data(repeating: 0x41, count: chunkSize),
                start: 0,
                end: Int64(chunkSize - 1),
                total: Int64(chunkSize + 1),
                etag: "\"version-one\""
            )
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(
                    DsmAPIName.fileStationDownload,
                    version: 2
                )
            ]),
            transport: transport
        )
        let destination = FileManager.default.temporaryDirectory
            .appendingPathComponent(
                "DsmFileRepositoryTests-Interrupted-\(UUID().uuidString).bin"
            )
        let expectedSize = Int64(chunkSize + 1)
        let identity = "\(repository.profileID.uuidString)|/projects/large.bin|\(expectedSize)"
        let digest = SHA256.hash(data: Data(identity.utf8))
        let suffix = digest.prefix(8).map {
            String(format: "%02x", $0)
        }.joined()
        let partURL = DsmFileRepository.partialDownloadArtifactURL(localURL: destination, identitySuffix: suffix)
        defer {
            try? FileManager.default.removeItem(at: destination)
            try? FileManager.default.removeItem(at: partURL)
            try? FileManager.default.removeItem(
                at: partURL.appendingPathExtension("metadata")
            )
        }

        do {
            try await repository.download(
                remotePath: "/projects/large.bin",
                to: destination,
                expectedSize: expectedSize
            ) { _, _ in }
            XCTFail("第二个分段没有响应时应失败")
        } catch {
            XCTAssertEqual(
                try partURL.resourceValues(forKeys: [.fileSizeKey]).fileSize,
                chunkSize
            )
        }

        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 2)
        XCTAssertEqual(
            requests[0].value(forHTTPHeaderField: "Range"),
            "bytes=0-\(chunkSize - 1)"
        )
        XCTAssertEqual(
            requests[1].value(forHTTPHeaderField: "Range"),
            "bytes=\(chunkSize)-\(chunkSize)"
        )
        XCTAssertEqual(
            requests[1].value(forHTTPHeaderField: "If-Range"),
            "\"version-one\""
        )
    }

    func test删除下载任务会清理对应分片() async throws {
        let transport = MockHTTPTransport(responses: [])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(DsmAPIName.fileStationDownload, version: 2)
            ]),
            transport: transport
        )
        let directory = FileManager.default.temporaryDirectory
            .appendingPathComponent("DsmFileRepositoryTests-Cleanup-\(UUID().uuidString)")
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: directory) }

        let destination = directory.appendingPathComponent("archive.zip")
        let legacyPart = directory.appendingPathComponent(".archive.zip.lanstash.part")
        let isolatedPart = directory.appendingPathComponent(".archive.zip.0123456789abcdef.lanstash.part")
        let isolatedMetadata = isolatedPart.appendingPathExtension("metadata")
        let unrelatedPart = directory.appendingPathComponent(".other.zip.0123456789abcdef.lanstash.part")
        let temporaryPart = DsmFileRepository.partialDownloadArtifactURL(localURL: destination, identitySuffix: "0123456789abcdef")
        let otherDestinationPart = DsmFileRepository.partialDownloadArtifactURL(localURL: directory.appendingPathComponent("other/archive.zip"), identitySuffix: "0123456789abcdef")
        defer {
            try? FileManager.default.removeItem(at: temporaryPart)
            try? FileManager.default.removeItem(at: otherDestinationPart)
        }
        try Data("current".utf8).write(to: temporaryPart)
        try Data("other destination".utf8).write(to: otherDestinationPart)
        try Data("legacy".utf8).write(to: legacyPart)
        try Data("isolated".utf8).write(to: isolatedPart)
        try Data("metadata".utf8).write(to: isolatedMetadata)
        try Data("keep".utf8).write(to: unrelatedPart)

        await repository.removePartialDownload(to: destination)

        XCTAssertFalse(FileManager.default.fileExists(atPath: legacyPart.path))
        XCTAssertFalse(FileManager.default.fileExists(atPath: isolatedPart.path))
        XCTAssertFalse(FileManager.default.fileExists(atPath: isolatedMetadata.path))
        XCTAssertTrue(FileManager.default.fileExists(atPath: unrelatedPart.path))
        XCTAssertFalse(FileManager.default.fileExists(atPath: temporaryPart.path))
        XCTAssertTrue(FileManager.default.fileExists(atPath: otherDestinationPart.path))
    }

    func test媒体流使用认证请求头且会话不进入URL() async throws {
        let transport = MockHTTPTransport(responses: [])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(DsmAPIName.fileStationDownload, version: 2)
            ]),
            transport: transport
        )

        let source = try await repository.mediaStreamSource(
            remotePath: "/projects/movie.mp4",
            fileExtension: "mp4",
            expectedContentLength: 2_500_000_000
        )

        let components = URLComponents(
            url: try XCTUnwrap(source.request.url),
            resolvingAgainstBaseURL: false
        )
        let query = Dictionary(
            uniqueKeysWithValues: (components?.queryItems ?? []).map { ($0.name, $0.value ?? "") }
        )
        XCTAssertEqual(query["api"], DsmAPIName.fileStationDownload)
        let encodedPath = try XCTUnwrap(query["path"]?.data(using: .utf8))
        XCTAssertEqual(
            try JSONDecoder().decode([String].self, from: encodedPath),
            ["/projects/movie.mp4"]
        )
        XCTAssertNil(query["_sid"])
        XCTAssertNil(query["SynoToken"])
        XCTAssertEqual(source.request.value(forHTTPHeaderField: "Cookie"), "id=REDACTED_SESSION")
        XCTAssertEqual(source.request.value(forHTTPHeaderField: "X-SYNO-TOKEN"), "REDACTED_SESSION")
        XCTAssertEqual(source.expectedContentLength, 2_500_000_000)
    }

    func test读取文件头使用Range且凭据不进入URL() async throws {
        let payload = Data(repeating: 0x47, count: 4_096)
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(
                data: payload,
                statusCode: 206,
                headers: ["content-type": "application/octet-stream"]
            )
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(DsmAPIName.fileStationDownload, version: 2)
            ]),
            transport: transport
        )

        let prefix = try await repository.readPrefix(
            remotePath: "/projects/ambiguous.ts",
            maximumLength: 4_096
        )

        XCTAssertEqual(prefix, payload)
        let requests = await transport.recordedRequests()
        let request = try XCTUnwrap(requests.first)
        XCTAssertEqual(request.value(forHTTPHeaderField: "Range"), "bytes=0-4095")
        XCTAssertEqual(request.value(forHTTPHeaderField: "Cookie"), "id=REDACTED_SESSION")
        XCTAssertEqual(request.value(forHTTPHeaderField: "X-SYNO-TOKEN"), "REDACTED_SESSION")
        XCTAssertFalse(request.url?.absoluteString.contains("REDACTED_SESSION") == true)
    }

    func test二进制上传包含CSRF头() async throws {
        let response1 = DsmHTTPResponse(
            data: Data(#"{"success":true}"#.utf8),
            statusCode: 200
        )
        let response2 = DsmHTTPResponse(
            data: Data(#"{"success":true}"#.utf8),
            statusCode: 200
        )
        let transport = MockHTTPTransport(responses: [response1, response2])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationUpload: capability(DsmAPIName.fileStationUpload, version: 2),
                DsmAPIName.fileStationCheckPermission: capability(DsmAPIName.fileStationCheckPermission, version: 1)
            ]),
            transport: transport
        )
        let localFile = FileManager.default.temporaryDirectory
            .appendingPathComponent("DsmFileRepositoryTests-Upload-\(UUID().uuidString).txt")
        try Data("test upload data".utf8).write(to: localFile)
        defer { try? FileManager.default.removeItem(at: localFile) }

        try await repository.upload(
            localURL: localFile,
            to: "/projects",
            overwrite: true
        ) { _, _ in }

        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 2)

        let checkPermRequest = requests[0]
        XCTAssertEqual(checkPermRequest.value(forHTTPHeaderField: "X-SYNO-TOKEN"), "REDACTED_SESSION")
        XCTAssertEqual(checkPermRequest.value(forHTTPHeaderField: "Cookie"), "id=REDACTED_SESSION")
        let checkPermBody = try XCTUnwrap(checkPermRequest.httpBody.flatMap { String(data: $0, encoding: .utf8) })
        XCTAssertTrue(checkPermBody.contains("create_only=true"))
        XCTAssertTrue(checkPermBody.contains("LanStash-Write-Check-"))

        let uploadRequest = requests[1]
        XCTAssertEqual(uploadRequest.value(forHTTPHeaderField: "X-SYNO-TOKEN"), "REDACTED_SESSION")
        XCTAssertEqual(uploadRequest.value(forHTTPHeaderField: "Cookie"), "id=REDACTED_SESSION")
        XCTAssertNotNil(uploadRequest.value(forHTTPHeaderField: "Content-Length"))

        let uploadURLComponents = URLComponents(url: try XCTUnwrap(uploadRequest.url), resolvingAgainstBaseURL: false)
        let uploadQuery = Dictionary(uniqueKeysWithValues: (uploadURLComponents?.queryItems ?? []).map { ($0.name, $0.value ?? "") })
        XCTAssertEqual(uploadQuery["api"], "SYNO.FileStation.Upload")
        XCTAssertEqual(uploadQuery["version"], "2")
        XCTAssertEqual(uploadQuery["method"], "upload")
        XCTAssertNil(uploadQuery["_sid"])
        XCTAssertNil(uploadQuery["SynoToken"])
        XCTAssertNil(uploadQuery["synotoken"])
        XCTAssertFalse(uploadRequest.url?.absoluteString.contains("REDACTED_SESSION") == true)
    }

    func test上传同名冲突显示可执行提示() async throws {
        let permissionResponse = DsmHTTPResponse(
            data: Data(#"{"success":true}"#.utf8),
            statusCode: 200
        )
        let uploadResponse = DsmHTTPResponse(
            data: Data(#"{"success":false,"error":{"code":1805}}"#.utf8),
            statusCode: 200
        )
        let transport = MockHTTPTransport(responses: [permissionResponse, uploadResponse])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationUpload: capability(DsmAPIName.fileStationUpload, version: 2),
                DsmAPIName.fileStationCheckPermission: capability(DsmAPIName.fileStationCheckPermission, version: 1)
            ]),
            transport: transport
        )
        let localFile = FileManager.default.temporaryDirectory
            .appendingPathComponent("DsmFileRepositoryTests-Conflict-\(UUID().uuidString).txt")
        try Data("test upload data".utf8).write(to: localFile)
        defer { try? FileManager.default.removeItem(at: localFile) }

        do {
            try await repository.upload(
                localURL: localFile,
                to: "/projects",
                overwrite: false
            ) { _, _ in }
            XCTFail("预期上传失败")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .conflict)
            XCTAssertEqual(error.dsmCode, 1805)
            XCTAssertEqual(
                error.safeUserMessage,
                L10n.string("shared.6c7c8cc0b215216b")
            )
        }
    }

    func test上传空间满或被拒错误映射() async throws {
        // 测试 108 (上传失败)
        let permissionResponse = DsmHTTPResponse(
            data: Data(#"{"success":true}"#.utf8),
            statusCode: 200
        )
        let uploadResponse108 = DsmHTTPResponse(
            data: Data(#"{"success":false,"error":{"code":108}}"#.utf8),
            statusCode: 200
        )
        let transport = MockHTTPTransport(responses: [permissionResponse, uploadResponse108])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationUpload: capability(DsmAPIName.fileStationUpload, version: 2),
                DsmAPIName.fileStationCheckPermission: capability(DsmAPIName.fileStationCheckPermission, version: 1)
            ]),
            transport: transport
        )
        let localFile = FileManager.default.temporaryDirectory
            .appendingPathComponent("DsmFileRepositoryTests-Error-\(UUID().uuidString).txt")
        try Data("test upload data".utf8).write(to: localFile)
        defer { try? FileManager.default.removeItem(at: localFile) }

        do {
            try await repository.upload(
                localURL: localFile,
                to: "/projects",
                overwrite: true
            ) { _, _ in }
            XCTFail("预期上传失败")
        } catch let error as AppError {
            XCTAssertEqual(error.dsmCode, 108)
            XCTAssertEqual(
                error.safeUserMessage,
                L10n.string("shared.074152c919ec8351")
            )
        }

        // 测试 115 (不允许上传)
        let uploadResponse115 = DsmHTTPResponse(
            data: Data(#"{"success":false,"error":{"code":115}}"#.utf8),
            statusCode: 200
        )
        let transport2 = MockHTTPTransport(responses: [permissionResponse, uploadResponse115])
        let repository2 = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationUpload: capability(DsmAPIName.fileStationUpload, version: 2),
                DsmAPIName.fileStationCheckPermission: capability(DsmAPIName.fileStationCheckPermission, version: 1)
            ]),
            transport: transport2
        )

        do {
            try await repository2.upload(
                localURL: localFile,
                to: "/projects",
                overwrite: true
            ) { _, _ in }
            XCTFail("预期上传失败")
        } catch let error as AppError {
            XCTAssertEqual(error.dsmCode, 115)
            XCTAssertEqual(error.category, .permissionDenied)
            XCTAssertEqual(
                error.safeUserMessage,
                L10n.string("shared.71de0e6207d12dc7")
            )
        }
    }

    func test批量下载把所有路径交给NAS生成压缩包() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(data: Data("PK".utf8), statusCode: 200, headers: ["content-type": "application/zip"])
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDownload: capability(DsmAPIName.fileStationDownload, version: 2)
            ]),
            transport: transport
        )
        let destination = FileManager.default.temporaryDirectory
            .appendingPathComponent("Batch-\(UUID().uuidString).zip")
        defer { try? FileManager.default.removeItem(at: destination) }

        try await repository.downloadArchive(
            remotePaths: ["/home/a.txt", "/home/folder"],
            to: destination
        ) { _, _ in }

        let recordedRequests = await transport.recordedRequests()
        let request = try XCTUnwrap(recordedRequests.first)
        let components = URLComponents(url: try XCTUnwrap(request.url), resolvingAgainstBaseURL: false)
        let pathValue = try XCTUnwrap(components?.queryItems?.first(where: { $0.name == "path" })?.value)
        XCTAssertEqual(
            try JSONDecoder().decode([String].self, from: Data(pathValue.utf8)),
            ["/home/a.txt", "/home/folder"]
        )
    }

    func test重命名使用公开接口并把名称放在请求正文() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200)
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationRename: capability(DsmAPIName.fileStationRename, version: 2)
            ]),
            transport: transport
        )

        try await repository.rename(path: "/home/旧名称.txt", newName: "新名称.txt")

        let requests = await transport.recordedRequests()
        let request = try XCTUnwrap(requests.first)
        XCTAssertEqual(request.httpMethod, "POST")
        let body = try XCTUnwrap(request.httpBody.flatMap { String(data: $0, encoding: .utf8) })
        let queryItems = URLComponents(string: "?\(body)")?.queryItems
        XCTAssertEqual(queryItems?.first(where: { $0.name == "api" })?.value, DsmAPIName.fileStationRename)
        XCTAssertEqual(queryItems?.first(where: { $0.name == "method" })?.value, "rename")
        let pathValue = try XCTUnwrap(queryItems?.first(where: { $0.name == "path" })?.value)
        let nameValue = try XCTUnwrap(queryItems?.first(where: { $0.name == "name" })?.value)
        XCTAssertEqual(try JSONDecoder().decode([String].self, from: Data(pathValue.utf8)), ["/home/旧名称.txt"])
        XCTAssertEqual(try JSONDecoder().decode([String].self, from: Data(nameValue.utf8)), ["新名称.txt"])
    }

    func test单文件复制固定V3FORM且独立回读后确认() async throws {
        let transport = MockHTTPTransport(responses: [
            copyMoveBaseline(),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true,"data":{"taskid":"copy-1"}}"#),
            response(#"{"success":true,"data":{"finished":true}}"#),
            copyMoveReadback(operation: .copy),
        ])
        let repository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: transport
        )

        let outcome = try await repository.copyMoveResult(
            copyMoveRequest(repository: repository, operation: .copy)
        ) { _, _ in }

        XCTAssertEqual(outcome.result.status, .confirmedSuccess)
        XCTAssertEqual(outcome.sourcePath, "/home/source.txt")
        XCTAssertEqual(outcome.destinationPath, "/archive/source.txt")
        XCTAssertEqual(outcome.item?.sizeBytes, 12)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(
            requests.compactMap { requestParameter("method", in: $0) },
            ["getinfo", "getinfo", "write", "start", "status", "getinfo"]
        )
        let start = try XCTUnwrap(requests.first {
            requestParameter("method", in: $0) == "start"
        })
        XCTAssertEqual(start.httpMethod, "POST")
        XCTAssertEqual(requestParameter("version", in: start), "3")
        XCTAssertEqual(requestParameter("dest_folder_path", in: start), "/archive")
        XCTAssertEqual(requestParameter("remove_src", in: start), "false")
        XCTAssertEqual(requestParameter("overwrite", in: start), "false")
        XCTAssertEqual(requestParameter("accurate_progress", in: start), "true")
        let path = try XCTUnwrap(requestParameter("path", in: start))
        XCTAssertEqual(
            try JSONDecoder().decode([String].self, from: Data(path.utf8)),
            ["/home/source.txt"]
        )
    }

    func test单文件移动确认目标同大小且源消失() async throws {
        let transport = MockHTTPTransport(responses: [
            copyMoveBaseline(),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true,"data":{"taskid":"move-1"}}"#),
            response(#"{"success":true,"data":{"finished":true}}"#),
            copyMoveReadback(operation: .move),
        ])
        let repository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: transport
        )

        let outcome = try await repository.copyMoveResult(
            copyMoveRequest(repository: repository, operation: .move)
        ) { _, _ in }

        XCTAssertEqual(outcome.result.status, .confirmedSuccess)
        let requests = await transport.recordedRequests()
        let start = try XCTUnwrap(requests.first {
            requestParameter("method", in: $0) == "start"
        })
        XCTAssertEqual(requestParameter("remove_src", in: start), "true")
        XCTAssertEqual(requests.filter { requestParameter("method", in: $0) == "start" }.count, 1)
    }

    func test单文件夹复制固定CopyMoveV3且不依赖目录大小() async throws {
        let transport = MockHTTPTransport(responses: [
            copyMoveFolderBaseline(),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true,"data":{"taskid":"copy-folder"}}"#),
            response(#"{"success":true,"data":{"finished":true}}"#),
            copyMoveFolderReadback(operation: .copy, destinationSize: 4096),
        ])
        let repository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: transport
        )

        let outcome = try await repository.copyMoveResult(
            copyMoveFolderRequest(repository: repository, operation: .copy)
        ) { _, _ in }

        XCTAssertEqual(outcome.result.status, .confirmedSuccess)
        XCTAssertEqual(outcome.sourcePath, "/home/folder")
        XCTAssertEqual(outcome.destinationPath, "/archive/folder")
        XCTAssertEqual(outcome.item?.kind, .directory)
        XCTAssertEqual(outcome.item?.sizeBytes, 4_096)
        let requests = await transport.recordedRequests()
        let start = try XCTUnwrap(requests.first {
            requestParameter("method", in: $0) == "start"
        })
        XCTAssertEqual(requestParameter("version", in: start), "3")
        XCTAssertEqual(requestParameter("dest_folder_path", in: start), "/archive")
        XCTAssertEqual(requestParameter("overwrite", in: start), "false")
        let path = try XCTUnwrap(requestParameter("path", in: start))
        XCTAssertEqual(
            try JSONDecoder().decode([String].self, from: Data(path.utf8)),
            ["/home/folder"]
        )
    }

    func test单文件移入已发现回收站固定DeleteV2且精确回读确认() async throws {
        let transport = MockHTTPTransport(responses: [
            recycleMovePreflight(),
            response(#"{"success":true,"data":{"taskid":"recycle-move"}}"#),
            response(#"{"success":true,"data":{"finished":true}}"#),
            recycleMoveReadback(),
        ])
        let repository = try makeRepository(
            capabilities: recycleMoveCapabilities(),
            transport: transport
        )

        let outcome = try await repository.moveToRecycleResult(
            FileMoveToRecycleRequest(
                profileID: repository.profileID,
                item: recycleMoveSource(repository: repository),
                recycleLocation: FileRecycleLocation(
                    shareName: "home",
                    sharePath: "/home",
                    recyclePath: "/home/#recycle"
                )
            )
        ) { _, _ in }

        XCTAssertEqual(outcome.result.status, .confirmedSuccess)
        XCTAssertEqual(outcome.result.operation, "moveToRecycle")
        XCTAssertEqual(outcome.sourcePath, "/home/docs/a.txt")
        XCTAssertEqual(outcome.destinationPath, "/home/#recycle/docs/a.txt")
        XCTAssertEqual(outcome.item?.path, "/home/#recycle/docs/a.txt")
        let requests = await transport.recordedRequests()
        XCTAssertEqual(
            requests.compactMap { requestParameter("method", in: $0) },
            ["getinfo", "start", "status", "getinfo"]
        )
        let start = try XCTUnwrap(requests.first {
            requestParameter("method", in: $0) == "start"
        })
        XCTAssertEqual(requestParameter("api", in: start), DsmAPIName.fileStationDelete)
        XCTAssertEqual(requestParameter("version", in: start), "2")
        XCTAssertEqual(requestParameter("recursive", in: start), "true")
        let path = try XCTUnwrap(requestParameter("path", in: start))
        XCTAssertEqual(
            try JSONDecoder().decode([String].self, from: Data(path.utf8)),
            ["/home/docs/a.txt"]
        )
    }

    func test单文件从回收站恢复固定CopyMoveV3且回读确认() async throws {
        let transport = MockHTTPTransport(responses: [
            recycleRestoreBaseline(),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true,"data":{"taskid":"restore-1"}}"#),
            response(#"{"success":true,"data":{"finished":true}}"#),
            recycleRestoreReadback(),
        ])
        let repository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: transport
        )

        let outcome = try await repository.restoreFromRecycleResult(
            FileRestoreFromRecycleRequest(
                profileID: repository.profileID,
                item: recycleRestoreSource(repository: repository)
            )
        ) { _, _ in }

        XCTAssertEqual(outcome.result.status, .confirmedSuccess)
        XCTAssertEqual(outcome.result.operation, "restoreFromRecycle")
        XCTAssertEqual(outcome.sourcePath, "/home/#recycle/docs/a.txt")
        XCTAssertEqual(outcome.destinationPath, "/home/docs/a.txt")
        XCTAssertEqual(outcome.item?.path, "/home/docs/a.txt")
        let requests = await transport.recordedRequests()
        XCTAssertEqual(
            requests.compactMap { requestParameter("method", in: $0) },
            ["getinfo", "getinfo", "write", "start", "status", "getinfo"]
        )
        let start = try XCTUnwrap(requests.first {
            requestParameter("method", in: $0) == "start"
        })
        XCTAssertEqual(requestParameter("api", in: start), DsmAPIName.fileStationCopyMove)
        XCTAssertEqual(requestParameter("version", in: start), "3")
        XCTAssertEqual(requestParameter("dest_folder_path", in: start), "/home/docs")
        XCTAssertEqual(requestParameter("remove_src", in: start), "true")
        XCTAssertEqual(requestParameter("overwrite", in: start), "false")
        let path = try XCTUnwrap(requestParameter("path", in: start))
        XCTAssertEqual(
            try JSONDecoder().decode([String].self, from: Data(path.utf8)),
            ["/home/#recycle/docs/a.txt"]
        )
    }

    func test文件夹移入和恢复使用真实Repository且不依赖目录大小() async throws {
        let permission = #""perm":{"adv_right":{"read":true,"write":true,"delete":true}}"#
        for restore in [false, true] {
            let source = restore ? "/home/#recycle/folder" : "/home/folder"
            let destination = restore ? "/home/folder" : "/home/#recycle/folder"
            let parent = restore ? #",{"name":"home","path":"/home","isdir":true,"additional":{\#(permission)}}"# : ""
            let baseline = response(#"{"success":true,"data":{"files":[{"name":"folder","path":"\#(source)","isdir":true,"additional":{\#(permission)}}\#(parent)]}}"#)
            var responses = [baseline]
            if restore { responses += [mutationInfo(), response(#"{"success":true}"#)] }
            responses += [response(#"{"success":true,"data":{"taskid":"folder-recycle"}}"#),
                response(#"{"success":true,"data":{"finished":true}}"#),
                response(#"{"success":true,"data":{"files":[{"name":"folder","path":"\#(destination)","isdir":true,"additional":{"size":4096}}]}}"#)]
            let transport = MockHTTPTransport(responses: responses)
            let repository = try makeRepository(capabilities: restore ? copyMoveCapabilities() : recycleMoveCapabilities(), transport: transport)
            let item = FileItem(profileID: repository.profileID, name: "folder", path: source, kind: .directory)
            let outcome: FileRecycleMutationOutcome
            if restore {
                outcome = try await repository.restoreFromRecycleResult(.init(profileID: repository.profileID, item: item)) { _, _ in }
            } else {
                outcome = try await repository.moveToRecycleResult(.init(profileID: repository.profileID, item: item,
                    recycleLocation: .init(shareName: "home", sharePath: "/home", recyclePath: "/home/#recycle"))) { _, _ in }
            }
            XCTAssertEqual(outcome.result.status, .confirmedSuccess)
            XCTAssertEqual(outcome.item?.kind, .directory)
            XCTAssertEqual(outcome.item?.path, destination)
            let requests = await transport.recordedRequests()
            let start = try XCTUnwrap(requests.first { requestParameter("method", in: $0) == "start" })
            XCTAssertEqual(requests.filter { requestParameter("method", in: $0) == "start" }.count, 1)
            XCTAssertEqual(requestParameter("version", in: start), restore ? "3" : "2")
            XCTAssertEqual(requestParameter("api", in: start), restore ? DsmAPIName.fileStationCopyMove : DsmAPIName.fileStationDelete)
            if restore { XCTAssertEqual(requestParameter("overwrite", in: start), "false") }
            else { XCTAssertEqual(requestParameter("recursive", in: start), "true") }
        }
    }

    func test回收站恢复未知结果会阻断二次提交只回读() async throws {
        let transport = MockHTTPTransport(responses: [
            recycleRestoreBaseline(),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true,"data":{"taskid":"restore-review"}}"#),
            response(#"{"success":true,"data":{"finished":true}}"#),
            mutationInfo(),
            mutationInfo(),
        ])
        let repository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: transport
        )
        let request = FileRestoreFromRecycleRequest(
            profileID: repository.profileID,
            item: recycleRestoreSource(repository: repository)
        )

        let first = try await repository.restoreFromRecycleResult(request) { _, _ in }
        let second = try await repository.restoreFromRecycleResult(request) { _, _ in }

        XCTAssertEqual(first.result.status, .submittedButUnverified)
        XCTAssertEqual(second.result.status, .submittedButUnverified)
        XCTAssertTrue(first.result.requiresRefresh)
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods.filter { $0 == "start" }.count, 1)
        XCTAssertEqual(methods.suffix(2), ["getinfo", "getinfo"])
    }

    func test回收站写操作拒绝链接伪路径与未发现回收站且零请求() async throws {
        let transport = MockHTTPTransport(responses: [])
        let repository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: transport
        )
        let invalidMove = try await repository.moveToRecycleResult(
            FileMoveToRecycleRequest(
                profileID: repository.profileID,
                item: recycleMoveSource(repository: repository),
                recycleLocation: FileRecycleLocation(
                    shareName: "photo",
                    sharePath: "/photo",
                    recyclePath: "/photo/#recycle"
                )
            )
        ) { _, _ in }
        let invalidRestore = try await repository.restoreFromRecycleResult(
            FileRestoreFromRecycleRequest(
                profileID: repository.profileID,
                item: FileItem(
                    profileID: repository.profileID,
                    name: "folder",
                    path: "/home/#recycle/folder",
                    kind: .symlink
                )
            )
        ) { _, _ in }

        XCTAssertEqual(invalidMove.result.status, .confirmedFailure)
        XCTAssertFalse(invalidMove.result.submitted)
        XCTAssertEqual(invalidRestore.result.status, .confirmedFailure)
        XCTAssertFalse(invalidRestore.result.submitted)
        let requests = await transport.recordedRequests()
        XCTAssertTrue(requests.isEmpty)
    }

    func test复制源同大小但修改时间漂移会在提交前冲突且零写() async throws {
        let transport = MockHTTPTransport(responses: [
            response(
                #"{"success":true,"data":{"files":[{"name":"source.txt","path":"/home/source.txt","isdir":false,"additional":{"size":12,"time":{"mtime":1700000001},"perm":{"adv_right":{"read":true,"write":true,"delete":true}}}},{"name":"archive","path":"/archive","isdir":true,"additional":{"perm":{"adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#
            ),
        ])
        let repository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: transport
        )
        let source = FileItem(
            profileID: repository.profileID,
            name: "source.txt",
            path: "/home/source.txt",
            kind: .file,
            sizeBytes: 12,
            times: FileTimes(
                modifiedAt: Date(timeIntervalSince1970: 1_700_000_000),
                createdAt: nil,
                accessedAt: nil
            ),
            permissions: FilePermissions(
                canRead: true,
                canWrite: true,
                canDelete: true,
                posixMode: nil
            )
        )

        let outcome = try await repository.copyMoveResult(
            FileCopyMoveRequest(
                profileID: repository.profileID,
                operation: .copy,
                source: source,
                destinationFolderPath: "/archive",
                overwrite: false
            )
        ) { _, _ in }

        XCTAssertEqual(outcome.result.status, .confirmedFailure)
        XCTAssertFalse(outcome.result.submitted)
        XCTAssertEqual(outcome.result.errorCategory, .conflict)
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods, ["getinfo"])
        XCTAssertFalse(methods.contains("start"))
    }

    func test复制开始请求断网后仍回读且不重放() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(copyMoveBaseline()),
            .response(mutationInfo()),
            .response(response(#"{"success":true}"#)),
            .urlError(.networkConnectionLost),
            .response(copyMoveReadback(operation: .copy)),
        ])
        let repository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: transport
        )

        let outcome = try await repository.copyMoveResult(
            copyMoveRequest(repository: repository, operation: .copy)
        ) { _, _ in }

        XCTAssertEqual(outcome.result.status, .confirmedSuccess)
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods.filter { $0 == "start" }.count, 1)
        XCTAssertEqual(methods.last, "getinfo")
    }

    func test复制目标目录为远程或未知挂载时写前拒绝且零start() async throws {
        for mountType in ["cifs", "future_remote_type"] {
            let transport = MockHTTPTransport(responses: [
                response(
                    #"{"success":true,"data":{"files":[{"name":"source.txt","path":"/home/source.txt","isdir":false,"additional":{"size":12,"mount_point_type":"normal","perm":{"adv_right":{"read":true,"write":true,"delete":true}}}},{"name":"archive","path":"/archive","isdir":true,"additional":{"mount_point_type":"\#(mountType)","perm":{"adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#
                ),
            ])
            let repository = try makeRepository(
                capabilities: copyMoveCapabilities(),
                transport: transport
            )

            let outcome = try await repository.copyMoveResult(
                copyMoveRequest(repository: repository, operation: .copy)
            ) { _, _ in }

            XCTAssertEqual(outcome.result.status, .confirmedFailure)
            XCTAssertFalse(outcome.result.submitted)
            let methods = await transport.recordedRequests().compactMap {
                requestParameter("method", in: $0)
            }
            XCTAssertEqual(methods, ["getinfo"])
            XCTAssertFalse(methods.contains("start"))
        }
    }

    func test复制合法回读大小不符会建立blocker且二次只回读() async throws {
        let transport = MockHTTPTransport(responses: [
            copyMoveBaseline(),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true,"data":{"taskid":"copy-review"}}"#),
            response(#"{"success":true,"data":{"finished":true}}"#),
            copyMoveReadback(operation: .copy, destinationSize: 13),
            copyMoveReadback(operation: .copy, destinationSize: 13),
        ])
        let repository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: transport
        )
        let request = copyMoveRequest(repository: repository, operation: .copy)

        let first = try await repository.copyMoveResult(request) { _, _ in }
        let second = try await repository.copyMoveResult(request) { _, _ in }

        XCTAssertEqual(first.result.status, .submittedButUnverified)
        XCTAssertEqual(second.result.status, .submittedButUnverified)
        XCTAssertTrue(first.result.requiresRefresh)
        XCTAssertNil(first.item)
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods.filter { $0 == "start" }.count, 1)
        XCTAssertEqual(methods.suffix(2), ["getinfo", "getinfo"])
    }

    func test复制未知结果跨Repository重建仍只回读零重放() async throws {
        let profile = try NasProfile(
            displayName: "测试设备",
            host: "nas.example.invalid",
            port: 5_001
        )
        let firstTransport = MockHTTPTransport(responses: [
            copyMoveBaseline(),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true,"data":{"taskid":"copy-session"}}"#),
            response(#"{"success":true,"data":{"finished":true}}"#),
            mutationInfo(),
        ])
        let firstRepository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: firstTransport,
            profile: profile
        )
        let first = try await firstRepository.copyMoveResult(
            copyMoveRequest(repository: firstRepository, operation: .copy)
        ) { _, _ in }
        XCTAssertEqual(first.result.status, .submittedButUnverified)

        let secondTransport = MockHTTPTransport(responses: [
            copyMoveReadback(operation: .copy),
        ])
        let secondRepository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: secondTransport,
            profile: profile
        )
        let second = try await secondRepository.copyMoveResult(
            copyMoveRequest(repository: secondRepository, operation: .copy)
        ) { _, _ in }

        XCTAssertEqual(second.result.status, .confirmedSuccess)
        let secondMethods = await secondTransport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(secondMethods, ["getinfo"])
        XCTAssertFalse(secondMethods.contains("start"))
    }

    func test复制提交后取消仍回读且不成为安全重试() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(copyMoveBaseline()),
            .response(mutationInfo()),
            .response(response(#"{"success":true}"#)),
            .response(response(#"{"success":true,"data":{"taskid":"copy-cancel"}}"#)),
            .waitUntilCancelled,
            .response(response(#"{"success":true}"#)),
            .response(mutationInfo()),
        ])
        let repository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: transport
        )
        let request = copyMoveRequest(repository: repository, operation: .copy)
        let task = Task {
            try await repository.copyMoveResult(request) { _, _ in }
        }
        while await transport.recordedRequests().count < 5 {
            await Task.yield()
        }
        task.cancel()

        let outcome = try await task.value
        XCTAssertEqual(outcome.result.status, .cancellationRequestedAfterSubmission)
        XCTAssertTrue(outcome.result.submitted)
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods.filter { $0 == "start" }.count, 1)
        XCTAssertEqual(methods.filter { $0 == "stop" }.count, 1)
        XCTAssertEqual(methods.last, "getinfo")
    }

    func test复制移动拒绝符号链接覆盖远程回收站与错误profile且零请求() async throws {
        let transport = MockHTTPTransport(responses: [])
        let repository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: transport
        )
        let otherProfileID = UUID()
        let invalidSources = [
            FileItem(profileID: repository.profileID, name: "link", path: "/home/link", kind: .symlink),
            FileItem(profileID: repository.profileID, name: "item.txt", path: "/home/#recycle/item.txt", kind: .file, sizeBytes: 12),
            FileItem(profileID: repository.profileID, name: "item.txt", path: "/remote/item.txt", kind: .file, sizeBytes: 12, mountPointType: "cifs"),
            FileItem(profileID: repository.profileID, name: "item.txt", path: "/remote/item.txt", kind: .file, sizeBytes: 12, mountPointType: "future_remote_type"),
            FileItem(profileID: otherProfileID, name: "item.txt", path: "/home/item.txt", kind: .file, sizeBytes: 12),
        ]
        for source in invalidSources {
            let outcome = try await repository.copyMoveResult(
                FileCopyMoveRequest(
                    profileID: repository.profileID,
                    operation: .copy,
                    source: source,
                    destinationFolderPath: "/archive",
                    overwrite: false
                )
            ) { _, _ in }
            XCTAssertEqual(outcome.result.status, .confirmedFailure)
        }
        let overwrite = try await repository.copyMoveResult(
            FileCopyMoveRequest(
                profileID: repository.profileID,
                operation: .copy,
                source: copyMoveSource(repository: repository),
                destinationFolderPath: "/archive",
                overwrite: true
            )
        ) { _, _ in }
        XCTAssertEqual(overwrite.result.status, .confirmedFailure)
        let requests = await transport.recordedRequests()
        XCTAssertTrue(requests.isEmpty)
    }

    func test复制移动要求V3FORM且写前认证失败原样传播零start() async throws {
        let unsupportedTransport = MockHTTPTransport(responses: [])
        let unsupportedRepository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationCopyMove: capability(
                    DsmAPIName.fileStationCopyMove,
                    version: 2
                ),
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2),
                DsmAPIName.fileStationCheckPermission: capability(
                    DsmAPIName.fileStationCheckPermission,
                    version: 2
                ),
            ]),
            transport: unsupportedTransport
        )
        let unsupported = try await unsupportedRepository.copyMoveResult(
            copyMoveRequest(repository: unsupportedRepository, operation: .copy)
        ) { _, _ in }
        XCTAssertEqual(unsupported.result.status, .unsupported)
        let unsupportedRequests = await unsupportedTransport.recordedRequests()
        XCTAssertTrue(unsupportedRequests.isEmpty)

        let authTransport = MockHTTPTransport(responses: [
            response(#"{"success":false,"error":{"code":119}}"#),
        ])
        let authRepository = try makeRepository(
            capabilities: copyMoveCapabilities(),
            transport: authTransport
        )
        do {
            _ = try await authRepository.copyMoveResult(
                copyMoveRequest(repository: authRepository, operation: .move)
            ) { _, _ in }
            XCTFail("认证失效应原样传播")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .authenticationRequired)
        }
        let methods = await authTransport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods, ["getinfo"])
        XCTAssertFalse(methods.contains("start"))
    }

    func test新建文件夹结果固定V2且仅在独立回读后确认() async throws {
        let transport = MockHTTPTransport(responses: [
            mutationInfo(path: "/home", isDirectory: true),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true}"#),
            mutationInfo(path: "/home/资料", isDirectory: true),
        ])
        let repository = try makeRepository(
            capabilities: mutationCapabilities(api: DsmAPIName.fileStationCreateFolder),
            transport: transport
        )

        let outcome = try await repository.createFolderResult(
            parentPath: "/home",
            name: "资料"
        )

        XCTAssertEqual(outcome.result.status, .confirmedSuccess)
        XCTAssertEqual(outcome.item?.path, "/home/资料")
        let requests = await transport.recordedRequests()
        XCTAssertEqual(
            requests.compactMap { requestParameter("method", in: $0) },
            ["getinfo", "getinfo", "write", "create", "getinfo"]
        )
        let mutation = try XCTUnwrap(requests.first {
            requestParameter("method", in: $0) == "create"
        })
        XCTAssertEqual(mutation.httpMethod, "POST")
        XCTAssertEqual(requestParameter("version", in: mutation), "2")
        XCTAssertEqual(requestParameter("folder_path", in: mutation), "/home")
        XCTAssertEqual(requestParameter("name", in: mutation), "资料")
    }

    func test重命名提交断网后只回读不重放并可确认() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(mutationInfo(path: "/home/旧.txt", isDirectory: false)),
            .response(mutationInfo()),
            .response(response(#"{"success":true}"#)),
            .urlError(.networkConnectionLost),
            .response(mutationInfo(path: "/home/新.txt", isDirectory: false)),
        ])
        let repository = try makeRepository(
            capabilities: mutationCapabilities(api: DsmAPIName.fileStationRename),
            transport: transport
        )

        let outcome = try await repository.renameResult(
            path: "/home/旧.txt",
            newName: "新.txt"
        )

        XCTAssertEqual(outcome.result.status, .confirmedSuccess)
        XCTAssertEqual(outcome.item?.path, "/home/新.txt")
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods.filter { $0 == "rename" }.count, 1)
        XCTAssertEqual(methods.last, "getinfo")
    }

    func test新建状态未知后同目标仅回读且不重放() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(mutationInfo(path: "/home", isDirectory: true)),
            .response(mutationInfo()),
            .response(response(#"{"success":true}"#)),
            .urlError(.networkConnectionLost),
            .response(mutationInfo()),
            .response(mutationInfo()),
        ])
        let repository = try makeRepository(
            capabilities: mutationCapabilities(api: DsmAPIName.fileStationCreateFolder),
            transport: transport
        )

        let first = try await repository.createFolderResult(parentPath: "/home", name: "待复核")
        let second = try await repository.createFolderResult(parentPath: "/home", name: "待复核")

        XCTAssertEqual(first.result.status, .submittedButUnverified)
        XCTAssertEqual(second.result.status, .submittedButUnverified)
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods.filter { $0 == "create" }.count, 1)
        XCTAssertEqual(methods.suffix(2), ["getinfo", "getinfo"])
    }

    func test新建提交成功但回读解析失败会阻断重放直至复核确认() async throws {
        let transport = MockHTTPTransport(responses: [
            mutationInfo(path: "/home", isDirectory: true),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true}"#),
            response(#"{"success":true,"data":{"files":"invalid"}}"#),
            mutationInfo(path: "/home/待确认", isDirectory: true),
        ])
        let repository = try makeRepository(
            capabilities: mutationCapabilities(api: DsmAPIName.fileStationCreateFolder),
            transport: transport
        )

        let first = try await repository.createFolderResult(parentPath: "/home", name: "待确认")
        let second = try await repository.createFolderResult(parentPath: "/home", name: "待确认")

        XCTAssertEqual(first.result.status, .submittedButUnverified)
        XCTAssertEqual(second.result.status, .confirmedSuccess)
        XCTAssertEqual(second.item?.path, "/home/待确认")
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods.filter { $0 == "create" }.count, 1)
    }

    func test新建成功响应但合法回读不匹配会阻断二次写() async throws {
        let transport = MockHTTPTransport(responses: [
            mutationInfo(path: "/home", isDirectory: true),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true}"#),
            mutationInfo(),
            mutationInfo(),
        ])
        let repository = try makeRepository(
            capabilities: mutationCapabilities(api: DsmAPIName.fileStationCreateFolder),
            transport: transport
        )

        let first = try await repository.createFolderResult(parentPath: "/home", name: "待核对")
        let second = try await repository.createFolderResult(parentPath: "/home", name: "待核对")

        XCTAssertEqual(first.result.status, .submittedButUnverified)
        XCTAssertEqual(second.result.status, .submittedButUnverified)
        XCTAssertTrue(first.result.requiresRefresh)
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods.filter { $0 == "create" }.count, 1)
        XCTAssertEqual(methods.suffix(2), ["getinfo", "getinfo"])
    }

    func test重命名冻结源类型且类型翻转不能确认成功或重放() async throws {
        let transport = MockHTTPTransport(responses: [
            mutationInfo(path: "/home/旧目录", isDirectory: true),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true}"#),
            mutationInfo(path: "/home/新目录", isDirectory: false),
            mutationInfo(path: "/home/新目录", isDirectory: false),
        ])
        let repository = try makeRepository(
            capabilities: mutationCapabilities(api: DsmAPIName.fileStationRename),
            transport: transport
        )

        let first = try await repository.renameResult(path: "/home/旧目录", newName: "新目录")
        let second = try await repository.renameResult(path: "/home/旧目录", newName: "新目录")

        XCTAssertEqual(first.result.status, .submittedButUnverified)
        XCTAssertEqual(second.result.status, .submittedButUnverified)
        XCTAssertNil(first.item)
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods.filter { $0 == "rename" }.count, 1)
    }

    func test文件项变更认证失败原样传播且零写() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":false,"error":{"code":119}}"#),
        ])
        let repository = try makeRepository(
            capabilities: mutationCapabilities(api: DsmAPIName.fileStationCreateFolder),
            transport: transport
        )

        do {
            _ = try await repository.createFolderResult(parentPath: "/home", name: "资料")
            XCTFail("认证失效不应降级为可重试写结果")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .authenticationRequired)
        }
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods, ["getinfo"])
    }

    func test同目标新建重入会在写前拒绝且释放锁() async throws {
        let transport = MockHTTPTransport(steps: [.waitUntilCancelled])
        let repository = try makeRepository(
            capabilities: mutationCapabilities(api: DsmAPIName.fileStationCreateFolder),
            transport: transport
        )
        let first = Task {
            try await repository.createFolderResult(parentPath: "/home", name: "资料")
        }
        while await transport.recordedRequests().isEmpty {
            await Task.yield()
        }

        let duplicate = try await repository.createFolderResult(parentPath: "/home", name: "资料")
        XCTAssertEqual(duplicate.result.status, .confirmedFailure)
        XCTAssertEqual(duplicate.result.errorCategory, .conflict)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 1)

        first.cancel()
        let cancelled = try await first.value
        XCTAssertEqual(cancelled.result.status, .cancelledBeforeSubmission)
    }

    func test文件项变更无效路径名称或非FORM能力均不发送请求() async throws {
        for (path, name) in [("home", "资料"), ("/home", "../资料"), ("/", "资料")] {
            let transport = MockHTTPTransport(responses: [])
            let repository = try makeRepository(
                capabilities: mutationCapabilities(api: DsmAPIName.fileStationCreateFolder),
                transport: transport
            )
            let outcome = try await repository.createFolderResult(parentPath: path, name: name)
            XCTAssertEqual(outcome.result.status, .confirmedFailure)
            let requests = await transport.recordedRequests()
            XCTAssertTrue(requests.isEmpty)
        }

        let transport = MockHTTPTransport(responses: [
            mutationInfo(path: "/home/a", isDirectory: false),
            mutationInfo(),
            response(#"{"success":true}"#),
            response(#"{"success":true}"#),
            mutationInfo(path: "/home/b", isDirectory: false),
        ])
        let jsonCapability = ApiCapability(
            name: DsmAPIName.fileStationRename,
            path: "entry.cgi",
            minVersion: 1,
            maxVersion: 2,
            requestFormat: .json,
            selectedVersion: 2
        )
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationRename: jsonCapability,
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2),
                DsmAPIName.fileStationCheckPermission: capability(
                    DsmAPIName.fileStationCheckPermission,
                    version: 2
                ),
            ]),
            transport: transport
        )
        let outcome = try await repository.renameResult(path: "/home/a", newName: "b")
        XCTAssertEqual(outcome.result.status, .confirmedSuccess)
        XCTAssertEqual(outcome.item?.path, "/home/b")
        let requests = await transport.recordedRequests()
        let renameRequest = try XCTUnwrap(requests.first {
            requestParameter("method", in: $0) == "rename"
        })
        let rawRenamePath = try XCTUnwrap(requestParameter("path", in: renameRequest))
        XCTAssertEqual(try JSONDecoder().decode([String].self, from: Data(rawRenamePath.utf8)), ["/home/a"])
        XCTAssertEqual(requestParameter("name", in: renameRequest), #"["b"]"#)
    }

    func test压缩使用NAS任务并把选项放在请求正文() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(data: Data(#"{"success":true,"data":{"taskid":"compress-1"}}"#.utf8), statusCode: 200),
            DsmHTTPResponse(data: Data(#"{"success":true,"data":{"finished":true}}"#.utf8), statusCode: 200)
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationCompress: capability(DsmAPIName.fileStationCompress, version: 3)
            ]),
            transport: transport
        )

        try await repository.compress(
            paths: ["/home/图片", "/home/说明.txt"],
            destinationFilePath: "/home/资料.7z",
            format: .sevenZip,
            level: .best,
            password: "REDACTED_ARCHIVE_PASSWORD"
        ) { _, _ in }

        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 2)
        let request = try XCTUnwrap(requests.first)
        XCTAssertEqual(request.httpMethod, "POST")
        XCTAssertFalse(request.url?.absoluteString.contains("REDACTED_ARCHIVE_PASSWORD") == true)
        let body = try XCTUnwrap(request.httpBody.flatMap { String(data: $0, encoding: .utf8) })
        let queryItems = URLComponents(string: "?\(body)")?.queryItems
        XCTAssertEqual(queryItems?.first(where: { $0.name == "api" })?.value, DsmAPIName.fileStationCompress)
        XCTAssertEqual(queryItems?.first(where: { $0.name == "method" })?.value, "start")
        XCTAssertEqual(queryItems?.first(where: { $0.name == "dest_file_path" })?.value, "/home/资料.7z")
        XCTAssertEqual(queryItems?.first(where: { $0.name == "format" })?.value, "7z")
        XCTAssertEqual(queryItems?.first(where: { $0.name == "level" })?.value, "best")
        XCTAssertEqual(queryItems?.first(where: { $0.name == "password" })?.value, "REDACTED_ARCHIVE_PASSWORD")
        let pathValue = try XCTUnwrap(queryItems?.first(where: { $0.name == "path" })?.value)
        XCTAssertEqual(
            try JSONDecoder().decode([String].self, from: Data(pathValue.utf8)),
            ["/home/图片", "/home/说明.txt"]
        )
    }

    func test解压缩使用NAS任务并兼容小数进度() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(data: Data(#"{"success":true,"data":{"taskid":"extract-1"}}"#.utf8), statusCode: 200),
            DsmHTTPResponse(data: Data(#"{"success":true,"data":{"finished":true,"progress":0.75}}"#.utf8), statusCode: 200)
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationExtract: capability(DsmAPIName.fileStationExtract, version: 2)
            ]),
            transport: transport
        )
        let progressRecorder = TestProgressRecorder()

        try await repository.extract(
            filePath: "/home/资料.zip",
            destinationFolder: "/home",
            overwrite: false,
            keepDirectoryStructure: true,
            createSubfolder: true,
            codepage: "chs",
            password: nil
        ) { value, _ in
            progressRecorder.record(value)
        }

        XCTAssertEqual(progressRecorder.value, 75)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 2)
        let request = try XCTUnwrap(requests.first)
        let body = try XCTUnwrap(request.httpBody.flatMap { String(data: $0, encoding: .utf8) })
        let queryItems = URLComponents(string: "?\(body)")?.queryItems
        XCTAssertEqual(queryItems?.first(where: { $0.name == "api" })?.value, DsmAPIName.fileStationExtract)
        XCTAssertEqual(queryItems?.first(where: { $0.name == "file_path" })?.value, "/home/资料.zip")
        XCTAssertEqual(queryItems?.first(where: { $0.name == "dest_folder_path" })?.value, "/home")
        XCTAssertEqual(queryItems?.first(where: { $0.name == "overwrite" })?.value, "false")
        XCTAssertEqual(queryItems?.first(where: { $0.name == "keep_dir" })?.value, "true")
        XCTAssertEqual(queryItems?.first(where: { $0.name == "create_subfolder" })?.value, "true")
        XCTAssertEqual(queryItems?.first(where: { $0.name == "codepage" })?.value, "chs")
    }

    func test读取压缩包内容用于密码与文件名检测() async throws {
        // 官方 Extract.list 的 path 是包内相对路径；绝对路径由独立安全测试拒绝。
        let response = DsmHTTPResponse(
            data: Data(#"{"success":true,"data":{"items":[{"itemid":7,"name":"存档","path":"存档","size":0,"pack_size":0,"mtime":"0","is_dir":true}]}}"#.utf8),
            statusCode: 200
        )
        let transport = MockHTTPTransport(responses: [response])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationExtract: capability(DsmAPIName.fileStationExtract, version: 2)
            ]),
            transport: transport
        )

        let items = try await repository.listArchiveItems(
            filePath: "/home/存档.zip",
            codepage: "chs",
            password: "REDACTED_ARCHIVE_PASSWORD"
        )

        XCTAssertEqual(items, [ArchiveItem(id: 7, name: "存档", path: "存档", isDirectory: true, sizeBytes: 0)])
        let requests = await transport.recordedRequests()
        let request = try XCTUnwrap(requests.first)
        let body = try XCTUnwrap(request.httpBody.flatMap { String(data: $0, encoding: .utf8) })
        let queryItems = URLComponents(string: "?\(body)")?.queryItems
        XCTAssertEqual(queryItems?.first(where: { $0.name == "method" })?.value, "list")
        XCTAssertEqual(queryItems?.first(where: { $0.name == "codepage" })?.value, "chs")
        XCTAssertEqual(queryItems?.first(where: { $0.name == "password" })?.value, "REDACTED_ARCHIVE_PASSWORD")
    }

    func test递归搜索会清理NAS上的搜索任务() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(data: Data(#"{"success":true,"data":{"taskid":"task-1"}}"#.utf8), statusCode: 200),
            DsmHTTPResponse(data: Data(#"{"success":true,"data":{"offset":0,"total":1,"finished":true,"files":[{"name":"说明.txt","path":"/home/docs/说明.txt","isdir":false}]}}"#.utf8), statusCode: 200),
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200)
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationSearch: capability(DsmAPIName.fileStationSearch, version: 2)
            ]),
            transport: transport
        )

        let results = try await repository.search(folderPath: "/home", query: "说明")

        XCTAssertEqual(results.map(\.path), ["/home/docs/说明.txt"])
        let requests = await transport.recordedRequests()
        let folders = try JSONDecoder().decode(
            [String].self, from: Data(try XCTUnwrap(requestParameter("folder_path", in: requests[0])).utf8)
        )
        XCTAssertEqual(folders, ["/home"])
        XCTAssertNil(requestParameter("search_content", in: requests[0]))
        let methods = await transport.recordedRequests().compactMap { request in
            if let value = URLComponents(url: request.url!, resolvingAgainstBaseURL: false)?
                .queryItems?.first(where: { $0.name == "method" })?.value {
                return value
            }
            guard let body = request.httpBody.flatMap({ String(data: $0, encoding: .utf8) }) else { return nil }
            return URLComponents(string: "?\(body)")?.queryItems?.first(where: { $0.name == "method" })?.value
        }
        XCTAssertEqual(methods, ["start", "list", "clean"])
    }

    func test递归搜索完成后继续读取剩余分页() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(data: Data(#"{"success":true,"data":{"taskid":"task-2"}}"#.utf8), statusCode: 200),
            DsmHTTPResponse(data: Data(#"{"success":true,"data":{"offset":0,"total":2,"finished":true,"files":[{"name":"一.jpg","path":"/photo/一.jpg","isdir":false}]}}"#.utf8), statusCode: 200),
            DsmHTTPResponse(data: Data(#"{"success":true,"data":{"offset":1,"total":2,"finished":true,"files":[{"name":"二.jpg","path":"/photo/二.jpg","isdir":false}]}}"#.utf8), statusCode: 200),
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200)
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationSearch: capability(DsmAPIName.fileStationSearch, version: 2)
            ]),
            transport: transport
        )

        let results = try await repository.search(folderPath: "/photo", query: "*")

        XCTAssertEqual(results.map(\.name), ["一.jpg", "二.jpg"])
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requestParameter("offset", in: requests[2]), "1")
    }

    func testJSON搜索目录为数组并正确编码通配符和任务标识() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"taskid":"search-task"}}"#),
            response(#"{"success":true,"data":{"offset":0,"total":0,"finished":true,"files":[]}}"#),
            response(#"{"success":true}"#)
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationSearch: ApiCapability(
                    name: DsmAPIName.fileStationSearch, path: "entry.cgi",
                    minVersion: 1, maxVersion: 2, requestFormat: .json, selectedVersion: 2
                )
            ]),
            transport: transport
        )
        let results = try await repository.search(folderPath: "/共享目录", query: "*")

        XCTAssertTrue(results.isEmpty)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 3)
        let folders = try JSONDecoder().decode(
            [String].self, from: Data(try XCTUnwrap(requestParameter("folder_path", in: requests[0])).utf8)
        )
        XCTAssertEqual(folders, ["/共享目录"])
        XCTAssertEqual(requestParameter("pattern", in: requests[0]), #""*""#)
        XCTAssertEqual(requestParameter("recursive", in: requests[0]), "true")
        XCTAssertNil(requestParameter("search_content", in: requests[0]))
        XCTAssertEqual(requestParameter("taskid", in: requests[1]), #""search-task""#)
        XCTAssertEqual(requestParameter("method", in: requests[2]), "clean")
    }

    func test收藏严格构建全局去重快照后再分页() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"offset":0,"total":3,"favorites":[{"name":"乙","path":"/home/b"},{"name":"甲","path":"/home/a"}]}}"#),
            response(#"{"success":true,"data":{"offset":2,"total":3,"favorites":[{"name":"重复","path":"/home/a"}]}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(DsmAPIName.fileStationFavorite, version: 3)
            ]),
            transport: transport
        )

        let page = try await repository.listFavoritesPage(offset: 1, limit: 1)

        XCTAssertEqual(page.locations.map(\.path), ["/home/a"])
        XCTAssertEqual(page.offset, 1)
        XCTAssertEqual(page.nextOffset, 2)
        XCTAssertEqual(page.total, 2)
        XCTAssertEqual(page.sourceTotal, 3)
        XCTAssertFalse(page.hasMore)
        XCTAssertFalse(page.isTruncated)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.compactMap { requestParameter("offset", in: $0) }, ["0", "2"])
        XCTAssertTrue(requests.allSatisfy { requestParameter("version", in: $0) == "2" })
    }

    func test收藏兼容完全缺失分页字段并严格拒绝半缺失和字符串数字() async throws {
        let compatibleTransport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"favorites":[{"path":"/home/docs"}]}}"#)
        ])
        let compatibleRepository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(DsmAPIName.fileStationFavorite, version: 2)
            ]),
            transport: compatibleTransport
        )
        let compatible = try await compatibleRepository.listFavoritesPage(offset: 0, limit: 100)
        XCTAssertEqual(compatible.locations.map(\.name), ["docs"])
        XCTAssertEqual(compatible.sourceTotal, 1)
        XCTAssertFalse(compatible.isTruncated)

        let invalidBodies = [
            #"{"success":true,"data":{"offset":0,"favorites":[]}}"#,
            #"{"success":true,"data":{"total":0,"favorites":[]}}"#,
            #"{"success":true,"data":{"offset":"0","total":0,"favorites":[]}}"#,
            #"{"success":true,"data":{"offset":0,"total":"0","favorites":[]}}"#,
        ]
        for body in invalidBodies {
            let transport = MockHTTPTransport(responses: [response(body)])
            let repository = try makeRepository(
                capabilities: CapabilitySet([
                    DsmAPIName.fileStationFavorite: capability(DsmAPIName.fileStationFavorite, version: 2)
                ]),
                transport: transport
            )
            do {
                _ = try await repository.listFavoritesPage(offset: 0, limit: 100)
                XCTFail("收藏分页字段不应接受半缺失或字符串数字")
            } catch let error as AppError {
                XCTAssertEqual(error.category, .invalidResponse)
            }
        }
    }

    func test收藏严格拒绝偏移总数漂移零进展和非规范路径() async throws {
        let sequences = [
            [#"{"success":true,"data":{"offset":1,"total":1,"favorites":[]}}"#],
            [#"{"success":true,"data":{"offset":0,"total":1,"favorites":[]}}"#],
            [#"{"success":true,"data":{"offset":0,"total":1,"favorites":[{"name":"资料","path":"/home//docs"}]}}"#],
            [
                #"{"success":true,"data":{"offset":0,"total":2,"favorites":[{"name":"一","path":"/home/one"}]}}"#,
                #"{"success":true,"data":{"offset":1,"total":3,"favorites":[{"name":"二","path":"/home/two"}]}}"#,
            ],
        ]
        for sequence in sequences {
            let transport = MockHTTPTransport(responses: sequence.map(response))
            let repository = try makeRepository(
                capabilities: CapabilitySet([
                    DsmAPIName.fileStationFavorite: capability(DsmAPIName.fileStationFavorite, version: 2)
                ]),
                transport: transport
            )
            do {
                _ = try await repository.listFavoritesPage(offset: 0, limit: 100)
                XCTFail("收藏严格分页门禁不应接受无效响应")
            } catch let error as AppError {
                XCTAssertEqual(error.category, .invalidResponse)
            }
        }
    }

    func test收藏认证错误原样传播() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":false,"error":{"code":119}}"#)
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(DsmAPIName.fileStationFavorite, version: 2)
            ]),
            transport: transport
        )
        do {
            _ = try await repository.listFavoritesPage(offset: 0, limit: 100)
            XCTFail("认证错误不应被转换为收藏空页")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .authenticationRequired)
        }
    }

    func test收藏取消会抛出CancellationError() async throws {
        let transport = MockHTTPTransport(steps: [.waitUntilCancelled])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(DsmAPIName.fileStationFavorite, version: 2)
            ]),
            transport: transport
        )
        let task = Task { try await repository.listFavoritesPage(offset: 0, limit: 100) }
        while await transport.recordedRequests().isEmpty { await Task.yield() }
        task.cancel()
        do {
            _ = try await task.value
            XCTFail("取消后不应返回收藏页")
        } catch is CancellationError {
            // 预期取消。
        }
    }

    func test收藏和分享链接可以创建列出并取消() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200),
            DsmHTTPResponse(data: Data(#"{"success":true,"data":{"favorites":[{"name":"文档","path":"/home/docs"}]}}"#.utf8), statusCode: 200),
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200),
            shareTargetInfo(path: "/home/说明.txt"),
            shareTargetInfo(path: "/home/说明.txt"),
            sharePage(offset: 0, total: 0, links: []),
            shareCreate(path: "/home/说明.txt", id: "link-1"),
            sharePage(offset: 0, total: 1, links: [
                shareLinkJSON(id: "link-1", path: "/home/说明.txt", hasPassword: true, expiresAt: "2026-08-01")
            ]),
            sharePage(offset: 0, total: 1, links: [
                shareLinkJSON(id: "link-1", path: "/home/说明.txt", hasPassword: true, expiresAt: "2026-08-01")
            ]),
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200)
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(DsmAPIName.fileStationFavorite, version: 2),
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2),
                DsmAPIName.fileStationSharing: capability(DsmAPIName.fileStationSharing, version: 3)
            ]),
            transport: transport
        )

        try await repository.addFavorite(path: "/home/docs", name: "文档")
        let favorites = try await repository.listFavorites()
        XCTAssertEqual(favorites.map(\.path), ["/home/docs"])
        try await repository.removeFavorite(path: "/home/docs")
        let created = try await repository.createShareLink(
            paths: ["/home/说明.txt"],
            password: "REDACTED_PASS",
            expiresAt: "2026-08-01"
        )
        XCTAssertEqual(created.id, "link-1")
        let links = try await repository.listShareLinks()
        XCTAssertEqual(links.map(\.id), ["link-1"])
        try await repository.deleteShareLinks(ids: ["link-1"])
    }

    func test分享创建要求V3与ListV2能力且不满足时零请求() async throws {
        for repositoryConfig in [(version: 2, includesList: true), (version: 3, includesList: false)] {
            let transport = MockHTTPTransport(responses: [])
            let repository = try makeShareRepository(
                transport: transport,
                sharingVersion: repositoryConfig.version,
                includesList: repositoryConfig.includesList
            )
            let outcome = try await repository.createShareLinkResult(
                FileShareLinkCreateRequest(target: shareTarget(repository: repository))
            )

            XCTAssertEqual(repository.fileShareLinkAvailability.status, .unsupported)
            XCTAssertEqual(outcome.result.status, .unsupported)
            let requests = await transport.recordedRequests()
            XCTAssertTrue(requests.isEmpty)
        }
    }

    func test分享创建在Baseline漂移或缺少读取权限时零写拒绝() async throws {
        let driftTransport = MockHTTPTransport(responses: [
            shareTargetInfo(size: 13)
        ])
        let driftRepository = try makeShareRepository(transport: driftTransport)
        let drift = try await driftRepository.createShareLinkResult(
            FileShareLinkCreateRequest(target: shareTarget(repository: driftRepository))
        )
        XCTAssertEqual(drift.result.status, .confirmedFailure)
        XCTAssertEqual(drift.result.errorCategory, .conflict)
        let driftMethods = await driftTransport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(driftMethods, ["getinfo"])

        let deniedTransport = MockHTTPTransport(responses: [
            shareTargetInfo(canRead: false)
        ])
        let deniedRepository = try makeShareRepository(transport: deniedTransport)
        let denied = try await deniedRepository.createShareLinkResult(
            FileShareLinkCreateRequest(
                target: shareTarget(repository: deniedRepository, canRead: false)
            )
        )
        XCTAssertEqual(denied.result.status, .permissionDenied)
        XCTAssertEqual(denied.result.errorCategory, .permission)
        let deniedMethods = await deniedTransport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(deniedMethods, ["getinfo"])
    }

    func test分享创建同路径锁拒绝第二次提交且提交后取消不重放() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(shareTargetInfo()),
            .response(sharePage(offset: 0, total: 0, links: [])),
            .waitUntilCancelled,
        ])
        let repository = try makeShareRepository(transport: transport)
        let request = try FileShareLinkCreateRequest(
            target: shareTarget(repository: repository)
        )
        let first = Task { try await repository.createShareLinkResult(request) }
        while await transport.recordedRequests().count < 3 {
            await Task.yield()
        }

        let duplicate = try await repository.createShareLinkResult(request)
        XCTAssertEqual(duplicate.result.status, .confirmedFailure)
        XCTAssertEqual(duplicate.result.errorCategory, .conflict)
        XCTAssertFalse(duplicate.result.submitted)

        first.cancel()
        let cancelled = try await first.value
        XCTAssertEqual(cancelled.result.status, .cancellationRequestedAfterSubmission)
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods.filter { $0 == "create" }.count, 1)
    }

    func test分享创建提交前取消不访问网络() async throws {
        let transport = MockHTTPTransport(responses: [])
        let repository = try makeShareRepository(transport: transport)
        let request = try FileShareLinkCreateRequest(
            target: shareTarget(repository: repository)
        )
        let task = Task { try await repository.createShareLinkResult(request) }
        task.cancel()

        let outcome = try await task.value

        XCTAssertEqual(outcome.result.status, .cancelledBeforeSubmission)
        let requests = await transport.recordedRequests()
        XCTAssertTrue(requests.isEmpty)
    }

    func test分享创建断线后只回读且无ID响应可由唯一新链接确认() async throws {
        let disconnectedTransport = MockHTTPTransport(steps: [
            .response(shareTargetInfo()),
            .response(sharePage(offset: 0, total: 0, links: [])),
            .urlError(.networkConnectionLost),
            .response(sharePage(offset: 0, total: 1, links: [shareLinkJSON(id: "link-new")])),
        ])
        let disconnectedRepository = try makeShareRepository(transport: disconnectedTransport)
        let disconnected = try await disconnectedRepository.createShareLinkResult(
            FileShareLinkCreateRequest(target: shareTarget(repository: disconnectedRepository))
        )
        XCTAssertEqual(disconnected.result.status, .confirmedSuccess)
        XCTAssertEqual(disconnected.confirmedLink?.id, "link-new")
        let disconnectedMethods = await disconnectedTransport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(disconnectedMethods.filter { $0 == "create" }.count, 1)

        let noIDTransport = MockHTTPTransport(responses: [
            shareTargetInfo(),
            sharePage(offset: 0, total: 0, links: []),
            shareCreate(id: nil),
            sharePage(offset: 0, total: 1, links: [shareLinkJSON(id: "link-readback")]),
        ])
        let noIDRepository = try makeShareRepository(transport: noIDTransport)
        let noID = try await noIDRepository.createShareLinkResult(
            FileShareLinkCreateRequest(target: shareTarget(repository: noIDRepository))
        )
        XCTAssertEqual(noID.result.status, .confirmedSuccess)
        XCTAssertEqual(noID.confirmedLink?.id, "link-readback")

        let invalidResponseTransport = MockHTTPTransport(responses: [
            shareTargetInfo(),
            sharePage(offset: 0, total: 0, links: []),
            response(#"{"success":true,"data":{"links":"invalid"}}"#),
            sharePage(offset: 0, total: 0, links: []),
        ])
        let invalidResponseRepository = try makeShareRepository(
            transport: invalidResponseTransport
        )
        let invalidResponse = try await invalidResponseRepository.createShareLinkResult(
            FileShareLinkCreateRequest(
                target: shareTarget(repository: invalidResponseRepository)
            )
        )
        XCTAssertEqual(invalidResponse.result.status, .submittedButUnverified)
        let invalidResponseMethods = await invalidResponseTransport
            .recordedRequests().compactMap {
                requestParameter("method", in: $0)
            }
        XCTAssertEqual(invalidResponseMethods.filter { $0 == "create" }.count, 1)
    }

    func test分享创建旧ID零匹配多匹配和单项错误均不得冒充成功() async throws {
        let oldLink = shareLinkJSON(id: "link-old")
        let oldIDTransport = MockHTTPTransport(responses: [
            shareTargetInfo(),
            sharePage(offset: 0, total: 1, links: [oldLink]),
            shareCreate(id: "link-old"),
            sharePage(offset: 0, total: 1, links: [oldLink]),
        ])
        let oldIDRepository = try makeShareRepository(transport: oldIDTransport)
        let oldID = try await oldIDRepository.createShareLinkResult(
            FileShareLinkCreateRequest(target: shareTarget(repository: oldIDRepository))
        )
        XCTAssertEqual(oldID.result.status, .submittedButUnverified)
        XCTAssertNil(oldID.confirmedLink)

        let zeroTransport = MockHTTPTransport(responses: [
            shareTargetInfo(),
            sharePage(offset: 0, total: 0, links: []),
            shareCreate(id: nil),
            sharePage(offset: 0, total: 0, links: []),
        ])
        let zeroRepository = try makeShareRepository(transport: zeroTransport)
        let zero = try await zeroRepository.createShareLinkResult(
            FileShareLinkCreateRequest(target: shareTarget(repository: zeroRepository))
        )
        XCTAssertEqual(zero.result.status, .submittedButUnverified)

        let multipleTransport = MockHTTPTransport(responses: [
            shareTargetInfo(),
            sharePage(offset: 0, total: 0, links: []),
            shareCreate(id: nil),
            sharePage(offset: 0, total: 2, links: [
                shareLinkJSON(id: "link-a"), shareLinkJSON(id: "link-b")
            ]),
        ])
        let multipleRepository = try makeShareRepository(transport: multipleTransport)
        let multiple = try await multipleRepository.createShareLinkResult(
            FileShareLinkCreateRequest(target: shareTarget(repository: multipleRepository))
        )
        XCTAssertEqual(multiple.result.status, .submittedButUnverified)

        let rejectedTransport = MockHTTPTransport(responses: [
            shareTargetInfo(),
            sharePage(offset: 0, total: 0, links: []),
            shareCreate(id: "link-rejected", error: 105),
        ])
        let rejectedRepository = try makeShareRepository(transport: rejectedTransport)
        let rejected = try await rejectedRepository.createShareLinkResult(
            FileShareLinkCreateRequest(target: shareTarget(repository: rejectedRepository))
        )
        XCTAssertEqual(rejected.result.status, .permissionDenied)
        XCTAssertEqual(rejected.result.errorCategory, .permission)
        let rejectedRequests = await rejectedTransport.recordedRequests()
        XCTAssertEqual(rejectedRequests.count, 3)
    }

    func test分享创建回读必须匹配密码状态与到期日() async throws {
        let expiry = try FileShareLinkCalendarDate(iso8601: "2026-08-20")
        let candidateTransport = MockHTTPTransport(responses: [
            shareTargetInfo(),
            sharePage(offset: 0, total: 0, links: []),
            shareCreate(id: "candidate"),
            sharePage(offset: 0, total: 1, links: [
                shareLinkJSON(
                    id: "candidate",
                    hasPassword: false,
                    expiresAt: expiry.iso8601
                )
            ]),
        ])
        let candidateRepository = try makeShareRepository(transport: candidateTransport)
        let candidate = try await candidateRepository.createShareLinkResult(
            FileShareLinkCreateRequest(
                target: shareTarget(repository: candidateRepository),
                password: "secret",
                expiresOn: expiry
            )
        )
        XCTAssertEqual(candidate.result.status, .submittedButUnverified)
        XCTAssertNil(candidate.confirmedLink)

        let noIDTransport = MockHTTPTransport(responses: [
            shareTargetInfo(),
            sharePage(offset: 0, total: 0, links: []),
            shareCreate(id: nil),
            sharePage(offset: 0, total: 1, links: [
                shareLinkJSON(id: "readback", hasPassword: false, expiresAt: "0")
            ]),
        ])
        let noIDRepository = try makeShareRepository(transport: noIDTransport)
        let noID = try await noIDRepository.createShareLinkResult(
            FileShareLinkCreateRequest(
                target: shareTarget(repository: noIDRepository),
                expiresOn: expiry
            )
        )
        XCTAssertEqual(noID.result.status, .submittedButUnverified)
        XCTAssertNil(noID.confirmedLink)
    }

    func test分享创建请求拒绝超长密码无效日期和倒置日期范围() throws {
        let repository = try makeShareRepository(
            transport: MockHTTPTransport(responses: [])
        )
        let target = shareTarget(repository: repository)
        XCTAssertThrowsError(
            try FileShareLinkCreateRequest(
                target: target,
                password: String(repeating: "a", count: 17)
            )
        )
        XCTAssertThrowsError(try FileShareLinkCalendarDate(iso8601: "2026-02-30"))
        XCTAssertThrowsError(
            try FileShareLinkCreateRequest(
                target: target,
                availableOn: try FileShareLinkCalendarDate(iso8601: "2026-08-20"),
                expiresOn: try FileShareLinkCalendarDate(iso8601: "2026-08-10")
            )
        )
    }

    func test分享列表严格分页并拒绝截断漂移零进展重复ID和敏感URL() async throws {
        let validTransport = MockHTTPTransport(responses: [
            sharePage(offset: 0, total: 2, links: [shareLinkJSON(id: "link-a")]),
            sharePage(offset: 1, total: 2, links: [shareLinkJSON(id: "link-b")]),
        ])
        let validRepository = try makeShareRepository(transport: validTransport)
        let validIDs = try await validRepository.listShareLinks().map(\.id)
        XCTAssertEqual(validIDs, ["link-a", "link-b"])

        let invalidBodies = [
            #"{"success":true,"data":{"offset":0,"total":5001,"links":[]}}"#,
            #"{"success":true,"data":{"offset":0,"total":1,"links":[]}}"#,
            #"{"success":true,"data":{"offset":1,"total":2,"links":[{"id":"dup","path":"/fixture/item.txt","url":"https://share.example.invalid/dup","has_password":false,"date_expired":"0"}]}}"#,
            #"{"success":true,"data":{"offset":0,"total":1,"links":[{"id":"sensitive","path":"/fixture/item.txt","url":"https://user:pass@share.example.invalid/x","has_password":false,"date_expired":"0"}]}}"#,
            #"{"success":true,"data":{"offset":0,"total":1,"links":[{"id":"missing-flag","path":"/fixture/item.txt","url":"https://share.example.invalid/x","date_expired":"0"}]}}"#,
            #"{"success":true,"data":{"offset":0,"total":1,"links":[{"id":"missing-date","path":"/fixture/item.txt","url":"https://share.example.invalid/x","has_password":false}]}}"#,
            #"{"success":true,"data":{"offset":0,"total":1,"links":[{"id":"wrong-date-type","path":"/fixture/item.txt","url":"https://share.example.invalid/x","has_password":false,"date_expired":false}]}}"#,
            #"{"success":true,"data":{"offset":0,"total":1,"links":[{"id":"bad-date","path":"/fixture/item.txt","url":"https://share.example.invalid/x","has_password":0,"date_expired":"2026-02-30"}]}}"#,
        ]
        for body in invalidBodies {
            let transport = MockHTTPTransport(responses: [response(body)])
            let repository = try makeShareRepository(transport: transport)
            do {
                _ = try await repository.listShareLinks()
                XCTFail("严格分享分页不应接受无效响应")
            } catch let error as AppError {
                XCTAssertEqual(error.category, .invalidResponse)
            }
        }

        let driftTransport = MockHTTPTransport(responses: [
            sharePage(offset: 0, total: 2, links: [shareLinkJSON(id: "link-a")]),
            sharePage(offset: 1, total: 3, links: [shareLinkJSON(id: "link-b")]),
        ])
        let driftRepository = try makeShareRepository(transport: driftTransport)
        do {
            _ = try await driftRepository.listShareLinks()
            XCTFail("总数漂移不应拼接为一个列表")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .invalidResponse)
        }

        let duplicateTransport = MockHTTPTransport(responses: [
            sharePage(offset: 0, total: 2, links: [shareLinkJSON(id: "same")]),
            sharePage(offset: 1, total: 2, links: [shareLinkJSON(id: "same")]),
        ])
        let duplicateRepository = try makeShareRepository(transport: duplicateTransport)
        do {
            _ = try await duplicateRepository.listShareLinks()
            XCTFail("跨页重复ID不应被接受")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .invalidResponse)
        }
    }

    func test收藏结果在写后回读一致时确认成功() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(
                data: Data(#"{"success":true}"#.utf8),
                statusCode: 200
            ),
            DsmHTTPResponse(
                data: Data(
                    #"{"success":true,"data":{"favorites":[{"name":"文档","path":"/home/docs"}]}}"#
                        .utf8
                ),
                statusCode: 200
            ),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(
                    DsmAPIName.fileStationFavorite,
                    version: 2
                ),
            ]),
            transport: transport
        )

        let result = try await repository.addFavoriteResult(
            path: "/home/docs",
            name: "文档"
        )

        XCTAssertEqual(result.status, .confirmedSuccess)
        XCTAssertTrue(result.submitted)
        XCTAssertFalse(result.requiresRefresh)
        XCTAssertEqual(result.counts.succeeded, 1)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(
            requests.compactMap { requestParameter("method", in: $0) },
            ["add", "list"]
        )
    }

    func test收藏被服务明确拒绝时返回权限不足() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(
                data: Data(#"{"success":false,"error":{"code":105}}"#.utf8),
                statusCode: 200
            ),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(
                    DsmAPIName.fileStationFavorite,
                    version: 2
                ),
            ]),
            transport: transport
        )

        let result = try await repository.addFavoriteResult(
            path: "/home/docs",
            name: "文档"
        )

        XCTAssertEqual(result.status, .permissionDenied)
        XCTAssertTrue(result.submitted)
        XCTAssertEqual(result.counts.failed, 1)
        XCTAssertEqual(result.errorCategory, .permission)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 1)
    }

    func test收藏提交时网络中断不会伪装成明确失败() async throws {
        let transport = MockHTTPTransport(steps: [
            .urlError(.networkConnectionLost),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(
                    DsmAPIName.fileStationFavorite,
                    version: 2
                ),
            ]),
            transport: transport
        )

        let result = try await repository.addFavoriteResult(
            path: "/home/docs",
            name: "文档"
        )

        XCTAssertEqual(result.status, .submittedButUnverified)
        XCTAssertTrue(result.submitted)
        XCTAssertTrue(result.requiresRefresh)
        XCTAssertEqual(result.counts.unknown, 1)
        XCTAssertEqual(result.errorCategory, .network)
    }

    func test收藏提交成功但回读失败时要求刷新而不自动重试() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(
                DsmHTTPResponse(
                    data: Data(#"{"success":true}"#.utf8),
                    statusCode: 200
                )
            ),
            .urlError(.timedOut),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(
                    DsmAPIName.fileStationFavorite,
                    version: 2
                ),
            ]),
            transport: transport
        )

        let result = try await repository.addFavoriteResult(
            path: "/home/docs",
            name: "文档"
        )

        XCTAssertEqual(result.status, .submittedButUnverified)
        XCTAssertTrue(result.requiresRefresh)
        XCTAssertEqual(result.counts.unknown, 1)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 2)
    }

    func test收藏回读明确缺少目标时返回确认失败() async throws {
        let transport = MockHTTPTransport(responses: [
            DsmHTTPResponse(
                data: Data(#"{"success":true}"#.utf8),
                statusCode: 200
            ),
            DsmHTTPResponse(
                data: Data(#"{"success":true,"data":{"favorites":[]}}"#.utf8),
                statusCode: 200
            ),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(
                    DsmAPIName.fileStationFavorite,
                    version: 2
                ),
            ]),
            transport: transport
        )

        let result = try await repository.addFavoriteResult(
            path: "/home/docs",
            name: "文档"
        )

        XCTAssertEqual(result.status, .confirmedFailure)
        XCTAssertEqual(result.counts.failed, 1)
        XCTAssertFalse(result.requiresRefresh)
    }

    func test收藏在提交前取消时不发出请求() async throws {
        let transport = MockHTTPTransport(responses: [])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(
                    DsmAPIName.fileStationFavorite,
                    version: 2
                ),
            ]),
            transport: transport
        )

        let task = Task {
            withUnsafeCurrentTask { currentTask in
                currentTask?.cancel()
            }
            return try await repository.addFavoriteResult(
                path: "/home/docs",
                name: "文档"
            )
        }
        let result = try await task.value

        XCTAssertEqual(result.status, .cancelledBeforeSubmission)
        XCTAssertFalse(result.submitted)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 0)
    }

    func test移除收藏根据完整回读区分成功保留和权限拒绝() async throws {
        for (payload, expected) in [
            (#"{"success":true,"data":{"favorites":[]}}"#, MutationResultStatus.confirmedSuccess),
            (#"{"success":true,"data":{"favorites":[{"name":"Sample","path":"/fixture/sample"}]}}"#, .confirmedFailure)
        ] {
            let transport = MockHTTPTransport(responses: [response(#"{"success":true}"#), response(payload)])
            let repository = try makeRepository(capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(DsmAPIName.fileStationFavorite, version: 2)
            ]), transport: transport)
            let result = try await repository.removeFavoriteResult(path: "/fixture/sample")
            XCTAssertEqual(result.status, expected); XCTAssertFalse(result.requiresRefresh)
            let requests = await transport.recordedRequests()
            XCTAssertEqual(requests.compactMap { requestParameter("method", in: $0) }, ["delete", "list"])
        }
        let transport = MockHTTPTransport(responses: [response(#"{"success":false,"error":{"code":105}}"#)])
        let repository = try makeRepository(capabilities: CapabilitySet([
            DsmAPIName.fileStationFavorite: capability(DsmAPIName.fileStationFavorite, version: 2)
        ]), transport: transport)
        let result = try await repository.removeFavoriteResult(path: "/fixture/sample")
        XCTAssertEqual(result.status, .permissionDenied); XCTAssertFalse(result.requiresRefresh)
    }

    func test移除收藏丢失响应或回读失败保留未知且不会重发() async throws {
        let scenarios: [[MockHTTPTransport.Step]] = [
            [.urlError(.networkConnectionLost)],
            [.response(response(#"{"success":true}"#)), .urlError(.timedOut)]
        ]
        for steps in scenarios {
            let transport = MockHTTPTransport(steps: steps)
            let repository = try makeRepository(capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(DsmAPIName.fileStationFavorite, version: 2)
            ]), transport: transport)
            let result = try await repository.removeFavoriteResult(path: "/fixture/sample")
            XCTAssertTrue(result.requiresRefresh); XCTAssertEqual(result.status, .submittedButUnverified)
            let requests = await transport.recordedRequests()
            XCTAssertEqual(requests.filter { requestParameter("method", in: $0) == "delete" }.count, 1)
        }
    }

    func test收藏增加和移除不把截断快照缺失当作结果() async throws {
        for removing in [false, true] {
            var responses = [response(#"{"success":true}"#)]
            for offset in stride(from: 0, to: 5_000, by: 500) {
                let favorites = (offset..<offset + 500).map { ["name": "Sample \($0)", "path": "/fixture/item-\($0)"] }
                responses.append(.init(data: try JSONSerialization.data(withJSONObject: ["success": true,
                    "data": ["favorites": favorites, "offset": offset, "total": 5_001]]), statusCode: 200))
            }
            let transport = MockHTTPTransport(responses: responses)
            let repository = try makeRepository(capabilities: CapabilitySet([
                DsmAPIName.fileStationFavorite: capability(DsmAPIName.fileStationFavorite, version: 2)
            ]), transport: transport)
            let result: MutationResult
            if removing { result = try await repository.removeFavoriteResult(path: "/fixture/target") }
            else { result = try await repository.addFavoriteResult(path: "/fixture/target", name: "Target") }
            XCTAssertEqual(result.status, .submittedButUnverified); XCTAssertTrue(result.requiresRefresh)
            let requests = await transport.recordedRequests(); XCTAssertEqual(requests.count, 11)
        }
    }

    func test删除任务完成且逐项回读不存在时确认成功() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"taskid":"delete-task"}}"#),
            response(#"{"success":true,"data":{"finished":true}}"#),
            response(#"{"success":true,"data":{"files":[]}}"#),
        ])
        let repository = try makeDeleteRepository(transport: transport)

        let result = try await repository.deleteResult(
            paths: ["/home/docs/a.txt"],
            progress: { _, _ in }
        )

        XCTAssertEqual(result.status, .confirmedSuccess)
        XCTAssertEqual(result.counts.succeeded, 1)
        XCTAssertFalse(result.requiresRefresh)
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods, ["start", "status", "getinfo"])
    }

    func test删除保留文件名尾部空格且请求与回读使用同一原路径() async throws {
        let paths = ["/home/a.txt", "/home/a.txt "]
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"taskid":"delete-exact"}}"#),
            response(#"{"success":true,"data":{"finished":true}}"#),
            mutationInfo(), mutationInfo(),
        ])
        let repository = try makeDeleteRepository(transport: transport)
        let result = try await repository.deleteResult(paths: paths, progress: { _, _ in })
        XCTAssertEqual(result.status, .confirmedSuccess)
        XCTAssertEqual(result.counts.succeeded, 2)
        let requests = await transport.recordedRequests()
        let start = try XCTUnwrap(requests.first { requestParameter("method", in: $0) == "start" })
        let encoded = try XCTUnwrap(requestParameter("path", in: start))
        XCTAssertEqual(try JSONDecoder().decode([String].self, from: Data(encoded.utf8)), paths)
        let readPaths = try requests.filter { requestParameter("method", in: $0) == "getinfo" }.flatMap {
            try JSONDecoder().decode([String].self, from: Data(XCTUnwrap(requestParameter("path", in: $0)).utf8))
        }
        XCTAssertEqual(readPaths, paths)
    }

    func test删除被服务明确拒绝时返回权限不足() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":false,"error":{"code":105}}"#),
        ])
        let repository = try makeDeleteRepository(transport: transport)

        let result = try await repository.deleteResult(
            paths: ["/home/docs/a.txt"],
            progress: { _, _ in }
        )

        XCTAssertEqual(result.status, .permissionDenied)
        XCTAssertEqual(result.counts.failed, 1)
        XCTAssertEqual(result.errorCategory, .permission)
        XCTAssertFalse(result.requiresRefresh)
    }

    func test挂载非递归删除明确传递false且原有删除仍传递true() async throws {
        for recursive in [false, true] {
            let transport = MockHTTPTransport(responses: [
                response(#"{"success":true,"data":{"taskid":"delete-task"}}"#),
                response(#"{"success":true,"data":{"finished":true}}"#),
                response(#"{"success":true,"data":{"files":[]}}"#),
            ])
            let repository = try makeDeleteRepository(transport: transport)
            let result: MutationResult
            if recursive { result = try await repository.deleteResult(paths: ["/home/empty"], progress: { _, _ in }) }
            else { result = try await repository.deleteResult(paths: ["/home/empty"], recursive: false, progress: { _, _ in }) }
            XCTAssertEqual(result.status, .confirmedSuccess)
            let requests = await transport.recordedRequests()
            XCTAssertEqual(requestParameter("recursive", in: try XCTUnwrap(requests.first)), recursive ? "true" : "false")
        }
    }

    func test删除被文件权限禁止时保留明确拒绝而不是未知错误() async throws {
        let repository = try makeDeleteRepository(transport: MockHTTPTransport(responses: [
            response(#"{"success":false,"error":{"code":407}}"#)
        ]))
        let result = try await repository.deleteResult(paths: ["/home/protected.txt"], progress: { _, _ in })
        XCTAssertEqual(result.status, .permissionDenied)
        XCTAssertEqual(result.counts.failed, 1)
        XCTAssertEqual(result.counts.unknown, 0)
    }

    func test删除提交时连接中断保留未确认语义() async throws {
        let transport = MockHTTPTransport(steps: [
            .urlError(.networkConnectionLost),
        ])
        let repository = try makeDeleteRepository(transport: transport)

        let result = try await repository.deleteResult(
            paths: ["/home/docs/a.txt"],
            progress: { _, _ in }
        )

        XCTAssertEqual(result.status, .submittedButUnverified)
        XCTAssertEqual(result.counts.unknown, 1)
        XCTAssertTrue(result.requiresRefresh)
        XCTAssertEqual(result.errorCategory, .network)
    }

    func test删除任务完成但回读超时时要求刷新() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(response(#"{"success":true,"data":{"taskid":"delete-task"}}"#)),
            .response(response(#"{"success":true,"data":{"finished":true}}"#)),
            .urlError(.timedOut),
        ])
        let repository = try makeDeleteRepository(transport: transport)

        let result = try await repository.deleteResult(
            paths: ["/home/docs/a.txt"],
            progress: { _, _ in }
        )

        XCTAssertEqual(result.status, .submittedButUnverified)
        XCTAssertEqual(result.counts.unknown, 1)
        XCTAssertTrue(result.requiresRefresh)
    }

    func test批量删除逐项回读不一致时返回部分成功() async throws {
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"taskid":"delete-task"}}"#),
            response(#"{"success":true,"data":{"finished":true}}"#),
            response(#"{"success":true,"data":{"files":[]}}"#),
            response(
                #"{"success":true,"data":{"files":[{"name":"b.txt","path":"/home/docs/b.txt","isdir":false}]}}"#
            ),
        ])
        let repository = try makeDeleteRepository(transport: transport)

        let result = try await repository.deleteResult(
            paths: ["/home/docs/a.txt", "/home/docs/b.txt"],
            progress: { _, _ in }
        )

        XCTAssertEqual(result.status, .partialSuccess)
        XCTAssertEqual(result.counts.succeeded, 1)
        XCTAssertEqual(result.counts.failed, 1)
        XCTAssertEqual(result.counts.unknown, 0)
        XCTAssertTrue(result.requiresRefresh)
    }

    func test删除在提交前取消时不发出请求() async throws {
        let transport = MockHTTPTransport(responses: [])
        let repository = try makeDeleteRepository(transport: transport)

        let task = Task {
            withUnsafeCurrentTask { currentTask in
                currentTask?.cancel()
            }
            return try await repository.deleteResult(
                paths: ["/home/docs/a.txt"],
                progress: { _, _ in }
            )
        }
        let result = try await task.value

        XCTAssertEqual(result.status, .cancelledBeforeSubmission)
        XCTAssertFalse(result.submitted)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.count, 0)
    }

    func test删除提交后取消会请求停止并要求刷新() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(response(#"{"success":true,"data":{"taskid":"delete-task"}}"#)),
            .waitUntilCancelled,
            .response(response(#"{"success":true}"#)),
        ])
        let repository = try makeDeleteRepository(transport: transport)
        let task = Task {
            try await repository.deleteResult(
                paths: ["/home/docs/a.txt"],
                progress: { _, _ in }
            )
        }
        while await transport.recordedRequests().count < 2 {
            await Task.yield()
        }

        task.cancel()
        let result = try await task.value

        XCTAssertEqual(result.status, .cancellationRequestedAfterSubmission)
        XCTAssertEqual(result.counts.unknown, 1)
        XCTAssertTrue(result.requiresRefresh)
        let methods = await transport.recordedRequests().compactMap {
            requestParameter("method", in: $0)
        }
        XCTAssertEqual(methods, ["start", "status", "stop"])
    }

    func test父目录删除进行中时拒绝子路径重复提交() async throws {
        let transport = MockHTTPTransport(steps: [
            .response(response(#"{"success":true,"data":{"taskid":"delete-task"}}"#)),
            .waitUntilCancelled,
            .response(response(#"{"success":true}"#)),
        ])
        let repository = try makeDeleteRepository(transport: transport)
        let firstTask = Task {
            try await repository.deleteResult(
                paths: ["/home/docs"],
                progress: { _, _ in }
            )
        }
        while await transport.recordedRequests().count < 2 {
            await Task.yield()
        }

        let duplicate = try await repository.deleteResult(
            paths: ["/home/docs/a.txt"],
            progress: { _, _ in }
        )
        firstTask.cancel()
        _ = try await firstTask.value

        XCTAssertEqual(duplicate.status, .confirmedFailure)
        XCTAssertFalse(duplicate.submitted)
        XCTAssertEqual(duplicate.errorCategory, .conflict)
    }

    func test删除拒绝根目录上级路径和非绝对原路径且不发出请求() async throws {
        let transport = MockHTTPTransport(responses: [])
        let repository = try makeDeleteRepository(transport: transport)
        for path in ["/", "/home/../", " /home/a.txt"] {
            let result = try await repository.deleteResult(paths: [path], progress: { _, _ in })
            XCTAssertEqual(result.status, .confirmedFailure)
            XCTAssertFalse(result.submitted)
            XCTAssertEqual(result.errorCategory, .validation)
        }
        let requests = await transport.recordedRequests()
        XCTAssertTrue(requests.isEmpty)
    }

    func test容量只汇总当前账号可见卷并去除重复共享() async throws {
        let response = DsmHTTPResponse(
            data: Data(
                #"{"success":true,"data":{"shares":[{"name":"home","path":"/home","isdir":true,"additional":{"real_path":"/volume1/homes/tester","volume_status":{"totalspace":"1000","freespace":"250"}}},{"name":"projects","path":"/projects","isdir":true,"additional":{"real_path":"/volume1/projects","volume_status":{"total_space":1000,"free_space":250}}},{"name":"archive","path":"/archive","isdir":true,"additional":{"real_path":"/volume2/archive","volume_status":{"total":2000,"available":800}}}]}}"#.utf8
            ),
            statusCode: 200
        )
        let transport = MockHTTPTransport(responses: [response])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: transport
        )

        let loadedSummary = try await repository.storageSpaceSummary()
        let summary = try XCTUnwrap(loadedSummary)

        XCTAssertEqual(summary.totalBytes, 3_000)
        XCTAssertEqual(summary.remainingBytes, 1_050)
        XCTAssertEqual(summary.usedBytes, 1_950)
        XCTAssertEqual(summary.volumeCount, 2)
    }

    func test容量忽略远程挂载但本地卷缺失或畸形容量会失败() async throws {
        let invalidLocalShares = [
            #"{"name":"home","path":"/home","isdir":true,"additional":{"real_path":"/volume1/home"}}"#,
            #"{"name":"home","path":"/home","isdir":true,"additional":{"mount_point_type":"normal","volume_status":{"totalspace":1000,"freespace":250}}}"#,
            #"{"name":"home","path":"/home","isdir":true,"additional":{"mount_point_type":"shared_folder","real_path":"/not-a-local-volume/home","volume_status":{"totalspace":1000,"freespace":250}}}"#,
            #"{"name":"home","path":"/home","isdir":true,"additional":{"real_path":"/volume1/home","volume_status":{"totalspace":"bad","freespace":250}}}"#,
            #"{"name":"home","path":"/home","isdir":true,"additional":{"real_path":"/volume1/home","volume_status":{"totalspace":1000,"freespace":1001}}}"#,
        ]
        for share in invalidLocalShares {
            let transport = MockHTTPTransport(responses: [
                response(#"{"success":true,"data":{"shares":[\#(share)]}}"#)
            ])
            let repository = try makeRepository(
                capabilities: CapabilitySet([
                    DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
                ]),
                transport: transport
            )

            do {
                _ = try await repository.storageSpaceSummary()
                XCTFail("本地卷容量不完整时不应发布汇总")
            } catch let error as AppError {
                XCTAssertEqual(error.category, .invalidResponse)
                XCTAssertFalse(error.isRetryable)
            }
        }

        let remoteTransport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"shares":[{"name":"home","path":"/home","isdir":true,"additional":{"real_path":"/volume1/home","mount_point_type":"normal","volume_status":{"totalspace":1000,"freespace":250}}},{"name":"remote","path":"/remote","isdir":true,"additional":{"real_path":"/volume2/remote","mount_point_type":"cifs"}}]}}"#)
        ])
        let remoteRepository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: remoteTransport
        )

        let loadedRemoteSummary = try await remoteRepository.storageSpaceSummary()
        let summary = try XCTUnwrap(loadedRemoteSummary)
        XCTAssertEqual(summary.totalBytes, 1_000)
        XCTAssertEqual(summary.remainingBytes, 250)
        XCTAssertEqual(summary.volumeCount, 1)
    }

    func test容量拒绝同卷冲突和整数溢出() async throws {
        let invalidBodies = [
            #"{"success":true,"data":{"shares":[{"name":"home","path":"/home","isdir":true,"additional":{"real_path":"/volume1/home","volume_status":{"totalspace":1000,"freespace":250}}},{"name":"projects","path":"/projects","isdir":true,"additional":{"real_path":"/volume1/projects","volume_status":{"totalspace":1000,"freespace":300}}}]}}"#,
            #"{"success":true,"data":{"shares":[{"name":"home","path":"/home","isdir":true,"additional":{"real_path":"/volume1/home","volume_status":{"totalspace":9223372036854775807,"freespace":0}}},{"name":"archive","path":"/archive","isdir":true,"additional":{"real_path":"/volume2/archive","volume_status":{"totalspace":1,"freespace":0}}}]}}"#,
        ]
        for body in invalidBodies {
            let transport = MockHTTPTransport(responses: [response(body)])
            let repository = try makeRepository(
                capabilities: CapabilitySet([
                    DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
                ]),
                transport: transport
            )

            do {
                _ = try await repository.storageSpaceSummary()
                XCTFail("冲突或溢出的容量不应发布汇总")
            } catch let error as AppError {
                XCTAssertEqual(error.category, .invalidResponse)
                XCTAssertFalse(error.isRetryable)
            }
        }
    }

    func test容量分页完整时汇总全部可见卷() async throws {
        let firstPageShares = (0..<500).map { index in
            #"{"name":"share-\#(index)","path":"/share-\#(index)","isdir":true,"additional":{"real_path":"/volume1/share-\#(index)","volume_status":{"totalspace":1000,"freespace":250}}}"#
        }.joined(separator: ",")
        let transport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"offset":0,"total":501,"shares":[\#(firstPageShares)]}}"#),
            response(#"{"success":true,"data":{"offset":500,"total":501,"shares":[{"name":"archive","path":"/archive","isdir":true,"additional":{"real_path":"/volume2/archive","volume_status":{"totalspace":2000,"freespace":800}}}]}}"#),
        ])
        let repository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: transport
        )

        let loadedSummary = try await repository.storageSpaceSummary()
        let summary = try XCTUnwrap(loadedSummary)
        XCTAssertEqual(summary.totalBytes, 3_000)
        XCTAssertEqual(summary.remainingBytes, 1_050)
        XCTAssertEqual(summary.volumeCount, 2)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.compactMap { requestParameter("offset", in: $0) }, ["0", "500"])
        XCTAssertTrue(requests.allSatisfy { requestParameter("limit", in: $0) == "500" })
        XCTAssertTrue(requests.allSatisfy { requestParameter("method", in: $0) == "list_share" })
    }

    func test容量拒绝畸形分页和无总数满页() async throws {
        let fullPageShares = (0..<500).map { index in
            #"{"name":"share-\#(index)","path":"/share-\#(index)","isdir":true,"additional":{"real_path":"/volume1/share-\#(index)","volume_status":{"totalspace":1000,"freespace":250}}}"#
        }.joined(separator: ",")
        let invalidBodies = [
            #"{"success":true,"data":{"offset":"bad","total":0,"shares":[]}}"#,
            #"{"success":true,"data":{"offset":0,"total":"bad","shares":[]}}"#,
            #"{"success":true,"data":{"offset":1,"total":1,"shares":[]}}"#,
            #"{"success":true,"data":{"offset":0,"total":10001,"shares":[]}}"#,
            #"{"success":true,"data":{"shares":[\#(fullPageShares)]}}"#,
        ]
        for body in invalidBodies {
            let transport = MockHTTPTransport(responses: [response(body)])
            let repository = try makeRepository(
                capabilities: CapabilitySet([
                    DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
                ]),
                transport: transport
            )

            do {
                _ = try await repository.storageSpaceSummary()
                XCTFail("畸形或不完整分页不应发布容量")
            } catch let error as AppError {
                XCTAssertEqual(error.category, .invalidResponse)
                XCTAssertFalse(error.isRetryable)
            }
            let requests = await transport.recordedRequests()
            XCTAssertEqual(requests.count, 1)
        }

        let driftingTransport = MockHTTPTransport(responses: [
            response(#"{"success":true,"data":{"offset":0,"total":501,"shares":[\#(fullPageShares)]}}"#),
            response(#"{"success":true,"data":{"offset":500,"total":502,"shares":[{"name":"archive","path":"/archive","isdir":true,"additional":{"real_path":"/volume2/archive","volume_status":{"totalspace":2000,"freespace":800}}}]}}"#),
        ])
        let driftingRepository = try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]),
            transport: driftingTransport
        )
        do {
            _ = try await driftingRepository.storageSpaceSummary()
            XCTFail("分页总数漂移不应发布容量")
        } catch let error as AppError {
            XCTAssertEqual(error.category, .invalidResponse)
            XCTAssertFalse(error.isRetryable)
        }
        let driftingRequests = await driftingTransport.recordedRequests()
        XCTAssertEqual(driftingRequests.count, 2)
    }

    func test远程挂载创建后复查结果且密码不进入URL() async throws {
        let transport = MockHTTPTransport(responses: mountCreatePreflight("/home/远程资料") + [
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200),
            mountedInfo(path: "/home/远程资料", type: "cifs"),
            mountInventory([("/home/远程资料", "//192.0.2.20/资料", "CIFS", false)])
        ])
        let repository = try makeRemoteMountRepository(transport: transport)

        try await repository.createRemoteMount(
            RemoteMountConfiguration(
                protocolType: .smb,
                server: "192.0.2.20",
                remotePath: "资料",
                mountPoint: "/home/远程资料",
                username: "tester",
                password: "REDACTED_PASSWORD",
                domain: "WORKGROUP",
                readOnly: false
            )
        )

        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.map { requestParameter("method", in: $0) }, ["get", "getinfo", "mount_remote", "getinfo", "get"])
        let request = try XCTUnwrap(requests.first { requestParameter("method", in: $0) == "mount_remote" })
        XCTAssertEqual(requestParameter("mount_point", in: request), "/home/远程资料")
        XCTAssertEqual(requestParameter("mount_type", in: request), "CIFS")
        XCTAssertEqual(requestParameter("server_ip", in: request), "//192.0.2.20/资料")
        XCTAssertEqual(requestParameter("account", in: request), "WORKGROUP\\tester")
        XCTAssertEqual(requestParameter("passwd", in: request), "REDACTED_PASSWORD")
        XCTAssertEqual(requestParameter("user_set", in: request), "true")
        XCTAssertEqual(requestParameter("auto_mount", in: request), "false")
        for alias in ["read_only", "password", "username", "domain", "connection_type", "remote_path", "src_folder", "server", "remote_folder", "dst_folder"] {
            XCTAssertNil(requestParameter(alias, in: request))
        }
        XCTAssertEqual(request.httpMethod, "POST")
        XCTAssertFalse(request.url?.absoluteString.contains("REDACTED_PASSWORD") == true)
    }

    func test远程挂载修改会先确认新位置再断开旧位置() async throws {
        let transport = MockHTTPTransport(responses: mountPreflight("/home/旧远程资料", destination: "/home/新远程资料") + [
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200),
            mountedInfo(path: "/home/新远程资料", type: "nfs"),
            mountInventory([("/home/新远程资料", "192.0.2.30:/exports/media", "NFS", false)]),
            mountInventory([("/home/旧远程资料", "//old.invalid/share", "CIFS", false), ("/home/新远程资料", "192.0.2.30:/exports/media", "NFS", false)]),
            mountedInfo(path: "/home/旧远程资料", type: "remote"),
            mountedInfo(path: "/home/新远程资料", type: "remote"),
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200),
            mountedInfo(path: "/home/旧远程资料", type: "normal"),
            mountInventory([("/home/新远程资料", "192.0.2.30:/exports/media", "NFS", false)]),
            mountedInfo(path: "/home/新远程资料", type: "remote"),
            mountInventory([("/home/新远程资料", "192.0.2.30:/exports/media", "NFS", false)])
        ])
        let repository = try makeRemoteMountRepository(transport: transport)

        try await repository.updateRemoteMount(
            expectedConnection: expectedMount("/home/旧远程资料", repository: repository),
            configuration: RemoteMountConfiguration(
                protocolType: .nfs,
                server: "192.0.2.30",
                remotePath: "exports/media",
                mountPoint: "/home/新远程资料"
            )
        )

        let requests = await transport.recordedRequests()
        XCTAssertEqual(
            requests.map { requestParameter("method", in: $0) },
            ["get", "getinfo", "getinfo", "mount_remote", "getinfo", "get", "get", "getinfo", "getinfo", "unmount", "getinfo", "get", "getinfo", "get"]
        )
        let create = try XCTUnwrap(requests.first { requestParameter("method", in: $0) == "mount_remote" })
        XCTAssertEqual(requestParameter("mount_type", in: create), "NFS")
        XCTAssertEqual(requestParameter("server_ip", in: create), "192.0.2.30:/exports/media")
        XCTAssertEqual(requestParameter("nfs_version", in: create), "3")
        XCTAssertEqual(requestParameter("protocol", in: create), "tcp")
        XCTAssertNil(requestParameter("account", in: create)); XCTAssertNil(requestParameter("passwd", in: create))
    }

    func test删除远程挂载只断开并复查结果() async throws {
        let transport = MockHTTPTransport(responses: mountPreflight("/home/远程资料") + [
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200),
            mountedInfo(path: "/home/远程资料", type: "normal"),
            mountInventory()
        ])
        let repository = try makeRemoteMountRepository(transport: transport)

        try await repository.removeRemoteMount(expectedConnection: expectedMount("/home/远程资料", repository: repository))

        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.map { requestParameter("method", in: $0) }, ["get", "getinfo", "unmount", "getinfo", "get"])
        let request = try XCTUnwrap(requests.first { requestParameter("method", in: $0) == "unmount" })
        XCTAssertEqual(requestParameter("api", in: request), DsmAPIName.fileStationMountList)
        XCTAssertEqual(try JSONDecoder().decode([String].self, from: Data(try XCTUnwrap(requestParameter("mount_point", in: request)).utf8)), ["/home/远程资料"])
        XCTAssertNil(requestParameter("path", in: request)); XCTAssertNil(requestParameter("folder_path", in: request))
    }

    func test断开后的读取失败不能冒充已断开() async throws {
        let transport = MockHTTPTransport(steps: mountPreflight("/home/test-mount").map { MockHTTPTransport.Step.response($0) } + [
            .response(DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200)),
            .urlError(.timedOut)
        ])
        let repository = try makeRemoteMountRepository(transport: transport)
        do { try await repository.removeRemoteMount(expectedConnection: expectedMount("/home/test-mount", repository: repository)); XCTFail("读取失败不能当作已断开") }
        catch let error as AppError { XCTAssertEqual(error.category, .timeout) }
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.map { requestParameter("method", in: $0) }, ["get", "getinfo", "unmount", "getinfo"])
    }

    func test断开回查遗漏目标或挂载类型不明不得成功() async throws {
        let responses = [
            #"{"success":true,"data":{"files":[]}}"#,
            #"{"success":true,"data":{"files":[{"path":"/home/other","name":"other","isdir":true,"additional":{"mount_point_type":"normal"}}]}}"#,
            #"{"success":true,"data":{"files":[{"path":"/home/test-mount","name":"test-mount","isdir":true}]}}"#,
            #"{"success":true,"data":{"files":[{"path":"/home/test-mount","name":"test-mount","isdir":true,"additional":{"mount_point_type":"remotefail"}}]}}"#,
            #"{"success":true,"data":{"files":[{"path":"/home/test-mount","name":"test-mount","isdir":true,"additional":{"mount_point_type":"iso"}}]}}"#,
            #"{"success":true,"data":{"files":[{"path":"/home/test-mount","name":"test-mount","isdir":true,"additional":{"mount_point_type":123}}]}}"#
        ]
        for body in responses {
            let transport = MockHTTPTransport(responses: mountPreflight("/home/test-mount") + [
                DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200),
                DsmHTTPResponse(data: Data(body.utf8), statusCode: 200)
            ])
            let repository = try makeRemoteMountRepository(transport: transport)
            do { try await repository.removeRemoteMount(expectedConnection: expectedMount("/home/test-mount", repository: repository)); XCTFail("状态不明不能确认断开") }
            catch let error as AppError { XCTAssertEqual(error.category, .invalidResponse) }
            let requests = await transport.recordedRequests(); XCTAssertEqual(requests.count, 4)
        }
    }

    func test明确单项目标不存在码可以确认断开() async throws {
        let transport = MockHTTPTransport(responses: mountPreflight("/home/test-mount") + [
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200),
            DsmHTTPResponse(data: Data(#"{"success":true,"data":{"files":[{"path":"/home/test-mount","code":408}]}}"#.utf8), statusCode: 200),
            mountInventory()
        ])
        let repository = try makeRemoteMountRepository(transport: transport)
        try await repository.removeRemoteMount(expectedConnection: expectedMount("/home/test-mount", repository: repository))
        let requests = await transport.recordedRequests(); XCTAssertEqual(requests.count, 5)
    }

    func test修改后旧位置状态未知不得盲目卸载新位置() async throws {
        let transport = MockHTTPTransport(steps: mountPreflight("/home/old-mount", destination: "/home/new-mount").map { MockHTTPTransport.Step.response($0) } + [
            .response(DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200)),
            .response(mountedInfo(path: "/home/new-mount", type: "remote")),
            .response(mountInventory([("/home/new-mount", "192.0.2.30:/exports/media", "NFS", false)])),
            .response(mountInventory([("/home/old-mount", "//old.invalid/share", "CIFS", false), ("/home/new-mount", "192.0.2.30:/exports/media", "NFS", false)])),
            .response(mountedInfo(path: "/home/old-mount", type: "remote")),
            .response(mountedInfo(path: "/home/new-mount", type: "remote")),
            .response(DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200)),
            .urlError(.networkConnectionLost)
        ])
        let repository = try makeRemoteMountRepository(transport: transport)
        do {
            try await repository.updateRemoteMount(expectedConnection: expectedMount("/home/old-mount", repository: repository),
                configuration: RemoteMountConfiguration(protocolType: .nfs, server: "192.0.2.30", remotePath: "exports/media", mountPoint: "/home/new-mount"))
            XCTFail("旧位置状态未知不能报告成功")
        } catch let error as AppError { XCTAssertEqual(error.category, .partialFailure); XCTAssertFalse(error.isRetryable) }
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.map { requestParameter("method", in: $0) }, ["get", "getinfo", "getinfo", "mount_remote", "getinfo", "get", "get", "getinfo", "getinfo", "unmount", "getinfo"])
        let unmount = try XCTUnwrap(requests.first { requestParameter("method", in: $0) == "unmount" })
        XCTAssertEqual(try JSONDecoder().decode([String].self, from: Data(try XCTUnwrap(requestParameter("mount_point", in: unmount)).utf8)), ["/home/old-mount"])
    }

    func test新位置无法确认时既不卸载旧位置也不猜测回滚() async throws {
        let transport = MockHTTPTransport(steps: mountPreflight("/home/old-mount", destination: "/home/new-mount").map { MockHTTPTransport.Step.response($0) } + [
            .response(DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200)), .urlError(.timedOut)
        ])
        let repository = try makeRemoteMountRepository(transport: transport)
        do {
            try await repository.updateRemoteMount(expectedConnection: expectedMount("/home/old-mount", repository: repository),
                configuration: RemoteMountConfiguration(protocolType: .nfs, server: "192.0.2.30", remotePath: "exports/media", mountPoint: "/home/new-mount"))
            XCTFail("无法确认新位置不能继续写")
        } catch let error as AppError { XCTAssertEqual(error.category, .partialFailure) }
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.map { requestParameter("method", in: $0) }, ["get", "getinfo", "getinfo", "mount_remote", "getinfo"])
    }

    func test挂载JSON格式保留布尔类型和字符串选项() async throws {
        for proto in [RemoteMountProtocol.smb, .nfs] {
            let transport = MockHTTPTransport(responses: mountCreatePreflight("/home/test-mount") + [
                DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200),
                mountedInfo(path: "/home/test-mount", type: "remote"),
                mountInventory([("/home/test-mount", proto == .smb ? "//server.invalid/share" : "server.invalid:/share", proto.rawValue, false)])
            ])
            let repository = try makeRemoteMountRepository(transport: transport, format: .json)
            try await repository.createRemoteMount(RemoteMountConfiguration(protocolType: proto, server: "server.invalid",
                remotePath: "share", mountPoint: "/home/test-mount", username: proto == .smb ? "tester" : "",
                password: proto == .smb ? " synthetic secret " : "", domain: proto == .smb ? "DOMAIN" : "",
                nfsVersion: .v4, nfsTransport: .tcp))
            let requests = await transport.recordedRequests(); let request = try XCTUnwrap(requests.first { requestParameter("method", in: $0) == "mount_remote" })
            func string(_ key: String) throws -> String {
                try JSONDecoder().decode(String.self, from: Data(try XCTUnwrap(requestParameter(key, in: request)).utf8))
            }
            XCTAssertEqual(try string("mount_type"), proto == .smb ? "CIFS" : "NFS")
            XCTAssertEqual(try string("server_ip"), proto == .smb ? "//server.invalid/share" : "server.invalid:/share")
            XCTAssertEqual(requestParameter("user_set", in: request), "true")
            XCTAssertEqual(requestParameter("auto_mount", in: request), "false")
            if proto == .smb {
                XCTAssertEqual(try string("account"), "DOMAIN\\tester")
                XCTAssertEqual(try string("passwd"), " synthetic secret ")
                XCTAssertNil(requestParameter("nfs_version", in: request))
            } else {
                XCTAssertEqual(try string("nfs_version"), "4"); XCTAssertEqual(try string("protocol"), "tcp")
                XCTAssertNil(requestParameter("account", in: request)); XCTAssertNil(requestParameter("passwd", in: request))
            }
            XCTAssertFalse(request.url?.absoluteString.contains("synthetic") == true)
        }
    }

    func testJSON断开使用MountList路径数组且不删除目录() async throws {
        let transport = MockHTTPTransport(responses: mountPreflight("/home/test-mount") + [
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200),
            mountedInfo(path: "/home/test-mount", type: "normal"),
            mountInventory()
        ])
        let repository = try makeRemoteMountRepository(transport: transport, format: .json)
        try await repository.removeRemoteMount(expectedConnection: expectedMount("/home/test-mount", repository: repository))
        let requests = await transport.recordedRequests(); let request = try XCTUnwrap(requests.first { requestParameter("method", in: $0) == "unmount" })
        XCTAssertEqual(requestParameter("api", in: request), DsmAPIName.fileStationMountList)
        XCTAssertEqual(requestParameter("version", in: request), "1")
        XCTAssertEqual(try JSONDecoder().decode([String].self, from: Data(try XCTUnwrap(requestParameter("mount_point", in: request)).utf8)), ["/home/test-mount"])
        XCTAssertFalse(requests.contains { requestParameter("api", in: $0) == DsmAPIName.fileStationDelete })
    }

    func test不支持的挂载选项在修改旧连接前拒绝() async throws {
        let configurations = [
            RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/test-mount", readOnly: true),
            RemoteMountConfiguration(protocolType: .nfs, server: "server.invalid", remotePath: "share", mountPoint: "/home/test-mount", nfsVersion: .v4, nfsTransport: .udp),
            RemoteMountConfiguration(protocolType: .nfs, server: "server.invalid", remotePath: "share", mountPoint: "/home/test-mount", password: "unexpected"),
            RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/test-mount", username: "DOMAIN\\user", domain: "OTHER")
        ]
        for configuration in configurations {
            let transport = MockHTTPTransport(responses: []); let repository = try makeRemoteMountRepository(transport: transport)
            do { try await repository.updateRemoteMount(expectedConnection: expectedMount("/home/test-mount", repository: repository), configuration: configuration); XCTFail("非法配置不能先断开旧连接") }
            catch let error as AppError { XCTAssertFalse(error.isRetryable) }
            let requests = await transport.recordedRequests(); XCTAssertTrue(requests.isEmpty)
        }
    }

    func test挂载路径控制字符与别名不得静默修复() async throws {
        for path in ["/home/test\n", "/home/../test", "/home//test", "/home/test\\child", "/home/test/"] {
            let transport = MockHTTPTransport(responses: []); let repository = try makeRemoteMountRepository(transport: transport)
            do { try await repository.removeRemoteMount(expectedConnection: expectedMount(path, repository: repository)); XCTFail("非法目标不能发送") }
            catch let error as AppError { XCTAssertFalse(error.isRetryable) }
            let requests = await transport.recordedRequests(); XCTAssertTrue(requests.isEmpty)
        }
        for source in ["share\n", "share/../other", "//different.invalid/share", "share//child"] {
            let transport = MockHTTPTransport(responses: []); let repository = try makeRemoteMountRepository(transport: transport)
            do {
                try await repository.createRemoteMount(RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: source, mountPoint: "/home/test"))
                XCTFail("非法共享来源不能发送")
            } catch let error as AppError { XCTAssertFalse(error.isRetryable) }
            let requests = await transport.recordedRequests(); XCTAssertTrue(requests.isEmpty)
        }
    }

    func test缺少断开或回查能力时不开始修改() async throws {
        for missing in [DsmAPIName.fileStationMountList, DsmAPIName.fileStationList] {
            let transport = MockHTTPTransport(responses: [])
            var capabilities = [
                DsmAPIName.fileStationMount: capability(DsmAPIName.fileStationMount, version: 1),
                DsmAPIName.fileStationMountList: capability(DsmAPIName.fileStationMountList, version: 1),
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2)
            ]
            capabilities.removeValue(forKey: missing)
            let repository = try makeRepository(capabilities: CapabilitySet(capabilities), transport: transport)
            XCTAssertFalse(repository.allowsRemoteMountManagement)
            do {
                try await repository.createRemoteMount(RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/test"))
                XCTFail("能力缺失不能开始危险写")
            } catch let error as AppError { XCTAssertEqual(error.category, .apiUnavailable) }
            let requests = await transport.recordedRequests(); XCTAssertTrue(requests.isEmpty)
        }
    }

    func test挂载默认NFS选项兼容且调试描述不泄露凭据() {
        let configuration = RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/test",
            username: "private-user", password: "synthetic-secret")
        XCTAssertEqual(configuration.nfsVersion, .v3); XCTAssertEqual(configuration.nfsTransport, .tcp)
        XCTAssertEqual(String(describing: configuration), "RemoteMountConfiguration")
        XCTAssertEqual(String(reflecting: configuration), "RemoteMountConfiguration")
    }

    func test修改挂载不能把新旧位置设为父子目录() async throws {
        for destination in ["/home/test/child", "/home"] {
            let transport = MockHTTPTransport(responses: []); let repository = try makeRemoteMountRepository(transport: transport)
            do {
                try await repository.updateRemoteMount(expectedConnection: expectedMount("/home/test", repository: repository), configuration:
                    RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: destination))
                XCTFail("父子挂载不能执行修改")
            } catch let error as AppError { XCTAssertEqual(error.category, .conflict) }
            let requests = await transport.recordedRequests(); XCTAssertTrue(requests.isEmpty)
        }
    }

    func test挂载清单绑定设备并规范来源且保留未知自动挂载() async throws {
        let transport = MockHTTPTransport(responses: [mountInventory([
            ("/home/one", "\\\\SERVER.invalid\\share\\Case", "CIFS", nil),
            ("/home/two", "SERVER.invalid:/export/Case", "NFS", false)
        ])])
        let repository = try makeRemoteMountRepository(transport: transport, format: .json)
        let result = try await repository.remoteMountInventory()
        XCTAssertEqual(result.profileID, repository.profileID); XCTAssertTrue(result.isRemoteMountingEnabled)
        XCTAssertEqual(result.connections.map(\.source), ["//server.invalid/share/Case", "server.invalid:/export/Case"])
        XCTAssertNil(result.connections[0].automaticMount); XCTAssertEqual(result.connections[1].automaticMount, false)
        XCTAssertTrue(result.connections.allSatisfy { $0.profileID == repository.profileID })
        XCTAssertEqual(String(reflecting: result), "RemoteMountInventory")
        XCTAssertEqual(String(reflecting: result.connections[0]), "RemoteMountConnection")
        let requests = await transport.recordedRequests(); XCTAssertEqual(requests.count, 1)
        XCTAssertEqual(requestParameter("api", in: requests[0]), DsmAPIName.fileStationMountList)
        XCTAssertEqual(requestParameter("method", in: requests[0]), "get")
        XCTAssertNil(requestParameter("offset", in: requests[0])); XCTAssertNil(requestParameter("limit", in: requests[0]))
    }

    func test挂载清单缺字段和类型错误不冒充空清单() async throws {
        let invalid = [
            #"{}"#,
            #"{"mountConfig":{"enable_remote_mount":"true"},"remoteList":[]}"#,
            #"{"mountConfig":{"enable_remote_mount":true},"remoteList":[{}]}"#,
            #"{"mountConfig":{"enable_remote_mount":true},"remoteList":[{"type":"CIFS","source":"//server.invalid/share","mount_point":"/home/test","auto_mount":null}]}"#,
            #"{"mountConfig":{"enable_remote_mount":true},"remoteList":[{"type":"CIFS","source":"//server.invalid/share","mount_point":"/home/test","auto_mount":"false"}]}"#,
            #"{"mountConfig":{"enable_remote_mount":true},"remoteList":[{"type":"ISO","source":"/share/disc.iso","mount_point":"/home/test"}]}"#
        ]
        for data in invalid {
            let transport = MockHTTPTransport(responses: [DsmHTTPResponse(data: Data("{\"success\":true,\"data\":\(data)}".utf8), statusCode: 200)])
            let repository = try makeRemoteMountRepository(transport: transport)
            do { _ = try await repository.remoteMountInventory(); XCTFail("不完整身份清单不能成功") } catch {}
            let requests = await transport.recordedRequests(); XCTAssertEqual(requests.count, 1)
        }
    }

    func test重复路径或不规范来源不能形成确认身份() async throws {
        let responses = [
            mountInventory([("/home/test", "//server.invalid/share", "CIFS", false), ("/home/test", "//other.invalid/share", "CIFS", false)]),
            mountInventory([("/home/test/", "//server.invalid/share", "CIFS", false)]),
            mountInventory([("/home/test", "//server.invalid/share/../other", "CIFS", false)]),
            mountInventory([("/home/test", "server.invalid:/export\n", "NFS", false)])
        ]
        for response in responses {
            let transport = MockHTTPTransport(responses: [response]); let repository = try makeRemoteMountRepository(transport: transport)
            do { _ = try await repository.remoteMountInventory(); XCTFail("歧义身份不能成功") } catch {}
        }
    }

    func test新挂载身份或自动挂载标志不符时不卸载旧位置() async throws {
        let variants: [(String, Bool?)] = [("//other.invalid/share", false), ("//server.invalid/share", true), ("//server.invalid/share", nil)]
        for (source, automatic) in variants {
            let pair = [mountedInfo(path: "/home/new", type: "remote"), mountInventory([("/home/new", source, "CIFS", automatic)])]
            let transport = MockHTTPTransport(responses: mountPreflight("/home/old", destination: "/home/new") + [DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200)] + Array(repeating: pair, count: 4).flatMap { $0 })
            let repository = try makeRemoteMountRepository(transport: transport)
            do {
                try await repository.updateRemoteMount(expectedConnection: expectedMount("/home/old", repository: repository), configuration:
                    RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/new"))
                XCTFail("来源不符不能继续断开旧连接")
            } catch let error as AppError { XCTAssertEqual(error.category, .partialFailure); XCTAssertFalse(error.isRetryable) }
            let requests = await transport.recordedRequests()
            XCTAssertEqual(requests.filter { requestParameter("method", in: $0) == "mount_remote" }.count, 1)
            XCTAssertFalse(requests.contains { requestParameter("method", in: $0) == "unmount" })
            XCTAssertEqual(requests.count, 12)
        }
    }

    func test断开后的目录正常但挂载清单仍含目标不能成功() async throws {
        let pair = [mountedInfo(path: "/home/test", type: "normal"), mountInventory([("/home/test", "//server.invalid/share", "CIFS", false)])]
        let transport = MockHTTPTransport(responses: mountPreflight("/home/test") + [DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200)] + Array(repeating: pair, count: 4).flatMap { $0 })
        let repository = try makeRemoteMountRepository(transport: transport)
        do { try await repository.removeRemoteMount(expectedConnection: expectedMount("/home/test", repository: repository)); XCTFail("证据不一致不能确认断开") }
        catch let error as AppError { XCTAssertEqual(error.category, .invalidResponse) }
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.filter { requestParameter("method", in: $0) == "unmount" }.count, 1)
        XCTAssertEqual(requests.count, 11)
    }

    func test目录协议与确认协议不同不能报告连接成功() async throws {
        let transport = MockHTTPTransport(responses: mountCreatePreflight("/home/test") + [DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200), mountedInfo(path: "/home/test", type: "nfs")])
        let repository = try makeRemoteMountRepository(transport: transport)
        do {
            try await repository.createRemoteMount(RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/test"))
            XCTFail("目录协议不一致不能成功")
        } catch let error as AppError { XCTAssertEqual(error.category, .invalidResponse) }
        let requests = await transport.recordedRequests(); XCTAssertEqual(requests.count, 4)
    }

    func test无身份旧挂载签名不能绕过前置核查() async throws {
        let transport = MockHTTPTransport(responses: []); let repository = try makeRemoteMountRepository(transport: transport)
        do {
            try await repository.updateRemoteMount(existingMountPoint: "/home/old", configuration:
                RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/new"))
            XCTFail("旧签名不应提交")
        } catch let error as AppError { XCTAssertEqual(error.category, .apiUnavailable) }
        do { try await repository.removeRemoteMount(mountPoint: "/home/old"); XCTFail("旧签名不应提交") }
        catch let error as AppError { XCTAssertEqual(error.category, .apiUnavailable) }
        let requests = await transport.recordedRequests(); XCTAssertTrue(requests.isEmpty)
    }

    func test确认后的旧挂载来源变化不发送卸载() async throws {
        let transport = MockHTTPTransport(responses: [mountInventory([("/home/old", "//replacement.invalid/share", "CIFS", false)])])
        let repository = try makeRemoteMountRepository(transport: transport)
        do { try await repository.removeRemoteMount(expectedConnection: expectedMount("/home/old", repository: repository)); XCTFail("不可卸载已替换的连接") }
        catch let error as AppError { XCTAssertEqual(error.category, .conflict) }
        let requests = await transport.recordedRequests(); XCTAssertEqual(requests.map { requestParameter("method", in: $0) }, ["get"])
    }

    func test其他设备确认身份不能发送任何请求() async throws {
        let transport = MockHTTPTransport(responses: []); let repository = try makeRemoteMountRepository(transport: transport)
        let foreign = RemoteMountConnection(profileID: UUID(), mountPoint: "/home/old", source: "//old.invalid/share", protocolType: .smb, automaticMount: false)
        do { try await repository.removeRemoteMount(expectedConnection: foreign); XCTFail("不能跨设备使用确认") }
        catch let error as AppError { XCTAssertEqual(error.category, .conflict) }
        let requests = await transport.recordedRequests(); XCTAssertTrue(requests.isEmpty)
    }

    func test旧连接包含其他挂载时不隐式卸载子连接() async throws {
        let transport = MockHTTPTransport(responses: [mountInventory([
            ("/home/old", "//old.invalid/share", "CIFS", false), ("/home/old/child", "//other.invalid/share", "CIFS", false)
        ])])
        let repository = try makeRemoteMountRepository(transport: transport)
        do { try await repository.removeRemoteMount(expectedConnection: expectedMount("/home/old", repository: repository)); XCTFail("不应连带断开嵌套挂载") }
        catch let error as AppError { XCTAssertEqual(error.category, .conflict) }
        let requests = await transport.recordedRequests(); XCTAssertEqual(requests.count, 1)
    }

    func test新目标已占用或不存在时不开始换位置修改() async throws {
        let occupied = [mountInventory([("/home/old", "//old.invalid/share", "CIFS", false), ("/home/new", "//other.invalid/share", "CIFS", false)]), mountedInfo(path: "/home/old", type: "remote")]
        let missing = mountPreflight("/home/old") + [DsmHTTPResponse(data: Data(#"{"success":true,"data":{"files":[{"path":"/home/new","code":408}]}}"#.utf8), statusCode: 200)]
        for responses in [occupied, missing] {
            let transport = MockHTTPTransport(responses: responses); let repository = try makeRemoteMountRepository(transport: transport)
            do {
                try await repository.updateRemoteMount(expectedConnection: expectedMount("/home/old", repository: repository), configuration:
                    RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/new"))
                XCTFail("目标不可用不能开始连接")
            } catch {}
            let requests = await transport.recordedRequests()
            XCTAssertFalse(requests.contains { ["mount_remote", "unmount"].contains(requestParameter("method", in: $0) ?? "") })
        }
    }

    func test新位置连接后旧来源漂移不能执行第二个写步骤() async throws {
        let transport = MockHTTPTransport(responses: mountPreflight("/home/old", destination: "/home/new") + [
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200),
            mountedInfo(path: "/home/new", type: "remote"),
            mountInventory([("/home/new", "//server.invalid/share", "CIFS", false)]),
            mountInventory([("/home/old", "//replacement.invalid/share", "CIFS", false), ("/home/new", "//server.invalid/share", "CIFS", false)])
        ])
        let repository = try makeRemoteMountRepository(transport: transport)
        do {
            try await repository.updateRemoteMount(expectedConnection: expectedMount("/home/old", repository: repository), configuration:
                RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/new"))
            XCTFail("不得断开被替换的旧连接")
        } catch let error as AppError { XCTAssertEqual(error.category, .partialFailure) }
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.filter { requestParameter("method", in: $0) == "mount_remote" }.count, 1)
        XCTAssertFalse(requests.contains { requestParameter("method", in: $0) == "unmount" }); XCTAssertEqual(requests.count, 7)
    }

    func test同位置修改在确认身份和断开证明后连接新配置() async throws {
        let transport = MockHTTPTransport(responses: mountPreflight("/home/old") + [
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200), mountedInfo(path: "/home/old", type: "normal"), mountInventory(),
            mountInventory(), mountedInfo(path: "/home/old", type: "normal"),
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200), mountedInfo(path: "/home/old", type: "remote"),
            mountInventory([("/home/old", "//server.invalid/share", "CIFS", false)])
        ])
        let repository = try makeRemoteMountRepository(transport: transport)
        try await repository.updateRemoteMount(expectedConnection: expectedMount("/home/old", repository: repository), configuration:
            RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/old"))
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.map { requestParameter("method", in: $0) }, ["get", "getinfo", "unmount", "getinfo", "get", "get", "getinfo", "mount_remote", "getinfo", "get"])
    }

    func test挂载前置核查等待期间保护父子路径且取消后释放() async throws {
        let responses = mountPreflight("/home/old") + [DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200), mountedInfo(path: "/home/old", type: "normal"), mountInventory()]
        let transport = MockHTTPTransport(steps: [.waitUntilCancelled] + responses.map { .response($0) })
        let repository = try makeRemoteMountRepository(transport: transport)
        let expected = expectedMount("/home/old", repository: repository)
        let first = Task { try await repository.removeRemoteMount(expectedConnection: expected) }
        defer { first.cancel() }
        for _ in 0..<100 {
            if !(await transport.recordedRequests()).isEmpty { break }
            try await Task.sleep(for: .milliseconds(10))
        }
        let initialRequests = await transport.recordedRequests(); _ = try XCTUnwrap(initialRequests.first); XCTAssertEqual(initialRequests.count, 1)
        do { try await repository.removeRemoteMount(expectedConnection: expectedMount("/home/old/child", repository: repository)); XCTFail("并发目标必须互斥") }
        catch let error as AppError { XCTAssertEqual(error.category, .serverBusy) }
        first.cancel()
        do { try await first.value; XCTFail("已取消的前置核查不应成功") } catch {}
        try await repository.removeRemoteMount(expectedConnection: expected)
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.filter { requestParameter("method", in: $0) == "unmount" }.count, 1)
    }

    func test新建连接不能覆盖已占用位置或使用不存在目录() async throws {
        let occupied = [mountInventory([("/home/new", "//other.invalid/share", "CIFS", false)])]
        let missing = [mountInventory(), DsmHTTPResponse(data: Data(#"{"success":true,"data":{"files":[{"path":"/home/new","code":408}]}}"#.utf8), statusCode: 200)]
        for responses in [occupied, missing] {
            let transport = MockHTTPTransport(responses: responses); let repository = try makeRemoteMountRepository(transport: transport)
            do {
                try await repository.createRemoteMount(RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/new"))
                XCTFail("不可用目标不应连接")
            } catch {}
            let requests = await transport.recordedRequests()
            XCTAssertFalse(requests.contains { requestParameter("method", in: $0) == "mount_remote" })
        }
    }

    func test断开旧连接后仍须确认新连接存在() async throws {
        let transport = MockHTTPTransport(responses: mountPreflight("/home/old", destination: "/home/new") + [
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200), mountedInfo(path: "/home/new", type: "remote"),
            mountInventory([("/home/new", "//server.invalid/share", "CIFS", false)]),
            mountInventory([("/home/old", "//old.invalid/share", "CIFS", false), ("/home/new", "//server.invalid/share", "CIFS", false)]),
            mountedInfo(path: "/home/old", type: "remote"), mountedInfo(path: "/home/new", type: "remote"),
            DsmHTTPResponse(data: Data(#"{"success":true}"#.utf8), statusCode: 200), mountedInfo(path: "/home/old", type: "normal"), mountInventory()
        ] + Array(repeating: mountedInfo(path: "/home/new", type: "normal"), count: 4))
        let repository = try makeRemoteMountRepository(transport: transport)
        do {
            try await repository.updateRemoteMount(expectedConnection: expectedMount("/home/old", repository: repository), configuration:
                RemoteMountConfiguration(protocolType: .smb, server: "server.invalid", remotePath: "share", mountPoint: "/home/new"))
            XCTFail("新连接已消失不能报告修改完成")
        } catch let error as AppError { XCTAssertEqual(error.category, .partialFailure) }
        let requests = await transport.recordedRequests()
        XCTAssertEqual(requests.filter { requestParameter("method", in: $0) == "mount_remote" }.count, 1)
        XCTAssertEqual(requests.filter { requestParameter("method", in: $0) == "unmount" }.count, 1)
    }

    private func expectedMount(_ path: String, repository: DsmFileRepository) -> RemoteMountConnection {
        RemoteMountConnection(profileID: repository.profileID, mountPoint: path, source: "//old.invalid/share", protocolType: .smb, automaticMount: false)
    }

    private func mountPreflight(_ path: String, destination: String? = nil) -> [DsmHTTPResponse] {
        var result = [mountInventory([(path, "//old.invalid/share", "CIFS", false)]), mountedInfo(path: path, type: "remote")]
        if let destination, destination != path { result.append(mountedInfo(path: destination, type: "normal")) }
        return result
    }

    private func mountCreatePreflight(_ path: String) -> [DsmHTTPResponse] {
        [mountInventory(), mountedInfo(path: path, type: "normal")]
    }

    private func mountInventory(_ items: [(String, String, String, Bool?)] = []) -> DsmHTTPResponse {
        let rows: [[String: Any]] = items.map { point, source, type, automatic in
            var row: [String: Any] = ["mount_point": point, "source": source, "type": type]
            if let automatic { row["auto_mount"] = automatic }
            return row
        }
        let body: [String: Any] = ["success": true, "data": ["mountConfig": ["enable_remote_mount": true], "remoteList": rows]]
        return DsmHTTPResponse(data: try! JSONSerialization.data(withJSONObject: body), statusCode: 200)
    }

    private func mountedInfo(path: String, type: String) -> DsmHTTPResponse {
        let body = """
        {"success":true,"data":{"files":[{"name":"\(URL(fileURLWithPath: path).lastPathComponent)","path":"\(path)","isdir":true,"additional":{"mount_point_type":"\(type)"}}]}}
        """
        return DsmHTTPResponse(data: Data(body.utf8), statusCode: 200)
    }

    private func requestParameter(_ name: String, in request: URLRequest) -> String? {
        if let url = request.url,
           let value = URLComponents(url: url, resolvingAgainstBaseURL: false)?
            .queryItems?.first(where: { $0.name == name })?.value {
            return value
        }
        guard let body = request.httpBody.flatMap({ String(data: $0, encoding: .utf8) }) else {
            return nil
        }
        return URLComponents(string: "?\(body)")?
            .queryItems?.first(where: { $0.name == name })?.value
    }

    private func makeRemoteMountRepository(transport: MockHTTPTransport, format: DsmRequestFormat = .form) throws -> DsmFileRepository {
        try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2),
                DsmAPIName.fileStationMount: ApiCapability(name: DsmAPIName.fileStationMount, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: format, selectedVersion: 1),
                DsmAPIName.fileStationMountList: ApiCapability(name: DsmAPIName.fileStationMountList, path: "entry.cgi", minVersion: 1, maxVersion: 1, requestFormat: format, selectedVersion: 1)
            ]),
            transport: transport
        )
    }

    private func makeDeleteRepository(
        transport: MockHTTPTransport
    ) throws -> DsmFileRepository {
        try makeRepository(
            capabilities: CapabilitySet([
                DsmAPIName.fileStationDelete: capability(
                    DsmAPIName.fileStationDelete,
                    version: 2
                ),
                DsmAPIName.fileStationList: capability(
                    DsmAPIName.fileStationList,
                    version: 2
                ),
            ]),
            transport: transport
        )
    }

    private func response(_ body: String) -> DsmHTTPResponse {
        DsmHTTPResponse(data: Data(body.utf8), statusCode: 200)
    }

    private func mutationInfo(
        path: String? = nil,
        isDirectory: Bool = false
    ) -> DsmHTTPResponse {
        guard let path else {
            return response(#"{"success":true,"data":{"files":[]}}"#)
        }
        let name = URL(fileURLWithPath: path).lastPathComponent
        return response(
            #"{"success":true,"data":{"files":[{"name":"\#(name)","path":"\#(path)","isdir":\#(isDirectory),"additional":{"perm":{"adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#
        )
    }

    private func mutationCapabilities(api: String) -> CapabilitySet {
        CapabilitySet([
            api: capability(api, version: 2),
            DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2),
            DsmAPIName.fileStationCheckPermission: capability(
                DsmAPIName.fileStationCheckPermission,
                version: 2
            ),
        ])
    }

    private func copyMoveCapabilities() -> CapabilitySet {
        CapabilitySet([
            DsmAPIName.fileStationCopyMove: capability(
                DsmAPIName.fileStationCopyMove,
                version: 3
            ),
            DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2),
            DsmAPIName.fileStationCheckPermission: capability(
                DsmAPIName.fileStationCheckPermission,
                version: 2
            ),
        ])
    }

    private func copyMoveSource(repository: DsmFileRepository) -> FileItem {
        FileItem(
            profileID: repository.profileID,
            name: "source.txt",
            path: "/home/source.txt",
            kind: .file,
            sizeBytes: 12,
            permissions: FilePermissions(
                canRead: true,
                canWrite: true,
                canDelete: true,
                posixMode: nil
            )
        )
    }

    private func copyMoveFolderSource(repository: DsmFileRepository) -> FileItem {
        FileItem(
            profileID: repository.profileID,
            name: "folder",
            path: "/home/folder",
            kind: .directory,
            permissions: FilePermissions(
                canRead: true,
                canWrite: true,
                canDelete: true,
                posixMode: nil
            )
        )
    }

    private func copyMoveRequest(
        repository: DsmFileRepository,
        operation: FileCopyMoveOperation
    ) -> FileCopyMoveRequest {
        FileCopyMoveRequest(
            profileID: repository.profileID,
            operation: operation,
            source: copyMoveSource(repository: repository),
            destinationFolderPath: "/archive",
            overwrite: false
        )
    }

    private func copyMoveFolderRequest(
        repository: DsmFileRepository,
        operation: FileCopyMoveOperation
    ) -> FileCopyMoveRequest {
        FileCopyMoveRequest(
            profileID: repository.profileID,
            operation: operation,
            source: copyMoveFolderSource(repository: repository),
            destinationFolderPath: "/archive",
            overwrite: false
        )
    }

    private func copyMoveBaseline() -> DsmHTTPResponse {
        response(
            #"{"success":true,"data":{"files":[{"name":"source.txt","path":"/home/source.txt","isdir":false,"additional":{"size":12,"perm":{"adv_right":{"read":true,"write":true,"delete":true}}}},{"name":"archive","path":"/archive","isdir":true,"additional":{"perm":{"adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#
        )
    }

    private func copyMoveFolderBaseline() -> DsmHTTPResponse {
        response(
            #"{"success":true,"data":{"files":[{"name":"folder","path":"/home/folder","isdir":true,"additional":{"perm":{"adv_right":{"read":true,"write":true,"delete":true}}}},{"name":"archive","path":"/archive","isdir":true,"additional":{"perm":{"adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#
        )
    }

    private func copyMoveReadback(
        operation: FileCopyMoveOperation,
        destinationSize: Int64 = 12
    ) -> DsmHTTPResponse {
        let source = operation == .copy
            ? #"{"name":"source.txt","path":"/home/source.txt","isdir":false,"additional":{"size":12}},"#
            : ""
        return response(
            "{\"success\":true,\"data\":{\"files\":[" + source +
                "{\"name\":\"source.txt\",\"path\":\"/archive/source.txt\",\"isdir\":false," +
                "\"additional\":{\"size\":\(destinationSize)}}]}}"
        )
    }

    private func copyMoveFolderReadback(
        operation: FileCopyMoveOperation,
        destinationSize: Int64? = nil
    ) -> DsmHTTPResponse {
        let source = operation == .copy
            ? #"{"name":"folder","path":"/home/folder","isdir":true},"#
            : ""
        let additional = destinationSize.map { #","additional":{"size":\#($0)}"# } ?? ""
        return response(
            "{\"success\":true,\"data\":{\"files\":[" + source +
                "{\"name\":\"folder\",\"path\":\"/archive/folder\",\"isdir\":true" +
                additional + "}]}}"
        )
    }

    private func recycleMoveCapabilities() -> CapabilitySet {
        CapabilitySet([
            DsmAPIName.fileStationDelete: capability(
                DsmAPIName.fileStationDelete,
                version: 2
            ),
            DsmAPIName.fileStationList: capability(DsmAPIName.fileStationList, version: 2),
        ])
    }

    private func recycleMoveSource(repository: DsmFileRepository) -> FileItem {
        FileItem(
            profileID: repository.profileID,
            name: "a.txt",
            path: "/home/docs/a.txt",
            kind: .file,
            sizeBytes: 12,
            permissions: FilePermissions(
                canRead: true,
                canWrite: true,
                canDelete: true,
                posixMode: nil
            )
        )
    }

    private func recycleRestoreSource(repository: DsmFileRepository) -> FileItem {
        FileItem(
            profileID: repository.profileID,
            name: "a.txt",
            path: "/home/#recycle/docs/a.txt",
            kind: .file,
            sizeBytes: 12,
            permissions: FilePermissions(
                canRead: true,
                canWrite: true,
                canDelete: true,
                posixMode: nil
            )
        )
    }

    private func recycleMovePreflight() -> DsmHTTPResponse {
        response(
            #"{"success":true,"data":{"files":[{"name":"a.txt","path":"/home/docs/a.txt","isdir":false,"additional":{"size":12,"perm":{"adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#
        )
    }

    private func recycleMoveReadback() -> DsmHTTPResponse {
        response(
            #"{"success":true,"data":{"files":[{"name":"a.txt","path":"/home/#recycle/docs/a.txt","isdir":false,"additional":{"size":12}}]}}"#
        )
    }

    private func recycleRestoreBaseline() -> DsmHTTPResponse {
        response(
            #"{"success":true,"data":{"files":[{"name":"a.txt","path":"/home/#recycle/docs/a.txt","isdir":false,"additional":{"size":12,"perm":{"adv_right":{"read":true,"write":true,"delete":true}}}},{"name":"docs","path":"/home/docs","isdir":true,"additional":{"perm":{"adv_right":{"read":true,"write":true,"delete":true}}}}]}}"#
        )
    }

    private func recycleRestoreReadback() -> DsmHTTPResponse {
        response(
            #"{"success":true,"data":{"files":[{"name":"a.txt","path":"/home/docs/a.txt","isdir":false,"additional":{"size":12}}]}}"#
        )
    }

    private func shareTargetInfo(
        path: String = "/fixture/item.txt",
        canRead: Bool = true,
        size: Int64 = 12,
        modifiedAt: Int64 = 1_700_000_000
    ) -> DsmHTTPResponse {
        let name = URL(fileURLWithPath: path).lastPathComponent
        return response(
            #"{"success":true,"data":{"files":[{"name":"\#(name)","path":"\#(path)","isdir":false,"additional":{"size":\#(size),"owner":{"user":"tester","group":"users"},"time":{"mtime":\#(modifiedAt)},"perm":{"adv_right":{"read":\#(canRead),"write":false,"delete":false}}}}]}}"#
        )
    }

    private func shareLinkJSON(
        id: String,
        path: String = "/fixture/item.txt",
        hasPassword: Bool = false,
        expiresAt: String = "0"
    ) -> String {
        let name = URL(fileURLWithPath: path).lastPathComponent
        return #"{"id":"\#(id)","name":"\#(name)","path":"\#(path)","url":"https://share.example.invalid/\#(id)","has_password":\#(hasPassword),"date_expired":"\#(expiresAt)"}"#
    }

    private func sharePage(
        offset: Int,
        total: Int,
        links: [String]
    ) -> DsmHTTPResponse {
        response(
            #"{"success":true,"data":{"offset":\#(offset),"total":\#(total),"links":[\#(links.joined(separator: ","))]}}"#
        )
    }

    private func shareCreate(
        path: String = "/fixture/item.txt",
        id: String?,
        error: Int = 0
    ) -> DsmHTTPResponse {
        let idField = id.map { #", "id":"\#($0)""# } ?? ""
        return response(
            #"{"success":true,"data":{"links":[{"path":"\#(path)","url":"https://share.example.invalid/candidate","qrcode":"synthetic","error":\#(error)\#(idField)}]}}"#
        )
    }

    private func shareTarget(
        repository: DsmFileRepository,
        path: String = "/fixture/item.txt",
        canRead: Bool = true,
        size: Int64 = 12,
        modifiedAt: Int64 = 1_700_000_000
    ) -> FileItem {
        FileItem(
            profileID: repository.profileID,
            name: URL(fileURLWithPath: path).lastPathComponent,
            path: path,
            kind: .file,
            sizeBytes: size,
            owner: "tester",
            group: "users",
            times: FileTimes(
                modifiedAt: Date(timeIntervalSince1970: TimeInterval(modifiedAt)),
                createdAt: nil,
                accessedAt: nil
            ),
            permissions: FilePermissions(
                canRead: canRead,
                canWrite: false,
                canDelete: false,
                posixMode: nil
            )
        )
    }

    private func makeShareRepository(
        transport: MockHTTPTransport,
        sharingVersion: Int = 3,
        includesList: Bool = true
    ) throws -> DsmFileRepository {
        var values: [String: ApiCapability] = [
            DsmAPIName.fileStationSharing: capability(
                DsmAPIName.fileStationSharing,
                version: sharingVersion
            )
        ]
        if includesList {
            values[DsmAPIName.fileStationList] = capability(
                DsmAPIName.fileStationList,
                version: 2
            )
        }
        return try makeRepository(
            capabilities: CapabilitySet(values),
            transport: transport
        )
    }

    private func rangedBinaryResponse(
        _ data: Data,
        start: Int64,
        end: Int64,
        total: Int64,
        etag: String? = nil,
        lastModified: String? = nil
    ) -> DsmHTTPResponse {
        var headers = [
            "content-type": "application/octet-stream",
            "content-range": "bytes \(start)-\(end)/\(total)",
        ]
        if let etag {
            headers["etag"] = etag
        }
        if let lastModified {
            headers["last-modified"] = lastModified
        }
        return DsmHTTPResponse(
            data: data,
            statusCode: 206,
            headers: headers
        )
    }

    private func temporaryDownloadDestination(_ name: String) -> URL {
        FileManager.default.temporaryDirectory.appendingPathComponent(
            "DsmFileRepositoryTests-\(name)-\(UUID().uuidString).bin"
        )
    }

    private func partialDownloadArtifacts(
        repository: DsmFileRepository,
        remotePath: String,
        expectedSize: Int64,
        destination: URL
    ) -> (
        partURL: URL,
        metadataURL: URL,
        identityDigest: String
    ) {
        let identity = "\(repository.profileID.uuidString)|\(remotePath)|\(expectedSize)"
        let identityDigest = SHA256.hash(data: Data(identity.utf8)).map {
            String(format: "%02x", $0)
        }.joined()
        let partURL = DsmFileRepository.partialDownloadArtifactURL(localURL: destination, identitySuffix: String(identityDigest.prefix(16)))
        return (
            partURL,
            partURL.appendingPathExtension("metadata"),
            identityDigest
        )
    }

    private func writeResumeMetadata(
        partURL: URL,
        identityDigest: String,
        expectedSize: Int64,
        etag: String? = nil,
        lastModified: String? = nil
    ) throws {
        let headers = [
            "etag": etag,
            "last-modified": lastModified,
        ].compactMapValues { $0 }
        let contentVersion = try XCTUnwrap(
            DownloadContentVersion(headers: headers)
        )
        let metadata = DownloadResumeMetadata(
            identityDigest: identityDigest,
            expectedSize: expectedSize,
            contentVersion: contentVersion
        )
        try JSONEncoder().encode(metadata).write(
            to: partURL.appendingPathExtension("metadata"),
            options: .atomic
        )
    }

    private func removePartialDownloadArtifacts(
        _ artifacts: (
            partURL: URL,
            metadataURL: URL,
            identityDigest: String
        ),
        destination: URL
    ) {
        try? FileManager.default.removeItem(at: artifacts.partURL)
        try? FileManager.default.removeItem(at: artifacts.metadataURL)
        try? FileManager.default.removeItem(at: destination)
    }

    private func makeRepository(
        capabilities: CapabilitySet,
        transport: any DsmBinaryHTTPTransport,
        directorySizePollingPolicy: DirectorySizePollingPolicy = .production,
        profile suppliedProfile: NasProfile? = nil
    ) throws -> DsmFileRepository {
        let profile = try suppliedProfile ?? NasProfile(
            displayName: "测试设备",
            host: "nas.example.invalid",
            port: 5_001
        )
        return try DsmFileRepository(
            profile: profile,
            capabilities: capabilities,
            session: AuthSession(
                sid: "REDACTED_SESSION",
                synoToken: "REDACTED_SESSION",
                did: nil,
                isPortalPort: false
            ),
            transport: transport,
            directorySizePollingPolicy: directorySizePollingPolicy
        )
    }

    private func capability(_ name: String, version: Int) -> ApiCapability {
        ApiCapability(
            name: name,
            path: "entry.cgi",
            minVersion: 1,
            maxVersion: version,
            requestFormat: .form,
            selectedVersion: version
        )
    }
}

private actor PartialWriteFailureTransport: DsmBinaryHTTPTransport {
    func send(_ request: URLRequest) async throws -> DsmHTTPResponse {
        throw URLError(.networkConnectionLost)
    }

    func download(
        _ request: URLRequest,
        to destinationURL: URL,
        progress: @escaping FileTransferProgress
    ) async throws -> DsmHTTPResponse {
        try Data("incomplete".utf8).write(to: destinationURL)
        progress(10, nil)
        throw URLError(.networkConnectionLost)
    }

    func upload(
        _ request: URLRequest,
        from bodyFileURL: URL,
        progress: @escaping FileTransferProgress
    ) async throws -> DsmHTTPResponse {
        throw URLError(.networkConnectionLost)
    }
}

private final class TestProgressRecorder: @unchecked Sendable {
    private let lock = NSLock()
    private var storedValue: Int64 = 0

    var value: Int64 {
        lock.withLock { storedValue }
    }

    func record(_ value: Int64) {
        lock.withLock { storedValue = value }
    }
}
