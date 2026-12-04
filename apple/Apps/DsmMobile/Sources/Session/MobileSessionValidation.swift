import DsmCore
import DsmNetwork
import Foundation

extension MobileSessionModel {
    /// 文件应用受限不代表登录失效；此时仍须由照片自身成功读取来确认会话。
    nonisolated static func validateWithFileAccess(_ workspace: MobileWorkspace) async throws {
        let files = try DsmFileRepository(profile: workspace.connection, capabilities: workspace.capabilities,
                                          session: workspace.session)
        do {
            _ = try await files.listShares(offset: 0, limit: 1)
        } catch let error as AppError where [.permissionDenied, .apiUnavailable, .versionUnsupported].contains(error.category) {
            try Task.checkCancellation()
            let photos = try SynologyPhotosRepository(profile: workspace.connection, capabilities: workspace.capabilities,
                                                      session: workspace.session)
            _ = try await photos.access()
        }
    }
}
