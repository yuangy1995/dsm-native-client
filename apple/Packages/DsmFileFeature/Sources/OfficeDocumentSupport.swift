import DsmCore
import Foundation

/// Apple 展示层的 Office 格式白名单，不改变共享预览分类契约。
public enum OfficeDocumentFormat {
    public static let extensions: Set<String> = ["doc", "docx", "xls", "xlsx", "ppt", "pptx"]

    public static func supports(_ item: FileItem) -> Bool {
        !item.isDirectory && extensions.contains(item.fileExtension?.lowercased() ?? "")
    }

    public static func canPreview(_ item: FileItem) -> Bool {
        !item.isDirectory && (supports(item) || PreviewKind.classify(item) != .unsupported)
    }
}
