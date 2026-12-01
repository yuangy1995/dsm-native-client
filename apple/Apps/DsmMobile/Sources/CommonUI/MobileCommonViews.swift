import DsmCore
import SwiftUI

func fileIcon(_ item: FileItem) -> String {
    switch item.fileExtension {
    case "jpg", "jpeg", "png", "gif", "heic", "heif", "webp":
        "photo"
    case "mov", "mp4", "mkv":
        "film"
    case "mp3", "m4a", "flac", "wav":
        "music.note"
    case "pdf":
        "doc.richtext"
    case "zip", "7z", "rar", "tar", "gz":
        "archivebox"
    default:
        "doc"
    }
}

@MainActor
func statusIcon(_ status: String) -> some View {
    let normalized = status.lowercased()
    let image = if normalized.contains("down") || normalized.contains("seed") {
        "arrow.down.circle.fill"
    } else if normalized.contains("pause") {
        "pause.circle.fill"
    } else if normalized.contains("error") {
        "exclamationmark.circle.fill"
    } else {
        "clock.fill"
    }
    return Image(systemName: image)
        .font(.title2)
        .foregroundStyle(normalized.contains("error") ? Color.red : Color.blue)
}
