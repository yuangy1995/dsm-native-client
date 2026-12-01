import DsmCore
import DsmNetwork
import Foundation
import Observation
import DsmLocalization

extension MobileAppModel {
    func deactivateFileLocations() {
        fileBrowserModel.locations.deactivate()
        fileBrowserModel.copyMove.deactivate()
        fileBrowserModel.recycleAction.deactivate()
    }

    func purgeFileLocations(profileID: UUID) {
        fileBrowserModel.locations.purge(profileID: profileID)
    }

    func loadFiles() async throws {
        guard let fileRepository else { return }
        await fileBrowserModel.activate(profileID: activeProfile?.id, repository: fileRepository)
        fileBrowserModel.locations.activate(profileID: activeProfile?.id, repository: fileRepository)
        await fileBrowserModel.locations.loadIfNeeded(repository: fileRepository)
        await fileBrowserModel.refresh(repository: fileRepository)
    }
}
