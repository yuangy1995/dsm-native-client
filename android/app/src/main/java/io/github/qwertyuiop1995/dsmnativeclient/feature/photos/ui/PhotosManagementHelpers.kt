package io.github.qwertyuiop1995.dsmnativeclient.feature.photos.ui

import io.github.qwertyuiop1995.dsmnativeclient.core.model.MutationResult
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.PhotoAlbum
import io.github.qwertyuiop1995.dsmnativeclient.feature.photos.model.PhotoItem
import java.util.Calendar
import java.util.TimeZone

internal data class LocalDateTimeParts(
    val year: Int,
    val monthOneBased: Int,
    val dayOfMonth: Int,
    val hourOfDay: Int,
    val minute: Int,
    val second: Int = 0,
)

internal data class PhotoMetadataEditPayload(
    val description: String?,
    val absoluteTimeEpochSeconds: Long?,
) {
    val hasChanges: Boolean
        get() = description != null || absoluteTimeEpochSeconds != null
}

internal enum class PhotoMutationOutcome {
    SUCCESS,
    UNCONFIRMED,
    FAILURE,
}

/** 仅允许删除非冻结、非临时共享的普通相册。 */
internal fun isDeletableNormalAlbum(album: PhotoAlbum): Boolean {
    val isNormal = album.type.equals("normal", ignoreCase = true) || album.type.isBlank()
    return isNormal && !album.isFrozen && !album.isTemporaryShared
}

internal fun epochSecondsToDateTimeParts(
    epochSeconds: Long,
    timeZone: TimeZone = TimeZone.getDefault(),
): LocalDateTimeParts {
    val cal = Calendar.getInstance(timeZone).apply {
        timeInMillis = epochSeconds * 1000L
    }
    return LocalDateTimeParts(
        year = cal.get(Calendar.YEAR),
        monthOneBased = cal.get(Calendar.MONTH) + 1,
        dayOfMonth = cal.get(Calendar.DAY_OF_MONTH),
        hourOfDay = cal.get(Calendar.HOUR_OF_DAY),
        minute = cal.get(Calendar.MINUTE),
        second = cal.get(Calendar.SECOND),
    )
}

/** 将编辑后的本地日期时间转换为固定 Unix 秒时间戳，避免传递相对偏移。 */
internal fun dateTimePartsToEpochSeconds(
    parts: LocalDateTimeParts,
    timeZone: TimeZone = TimeZone.getDefault(),
): Long {
    val cal = Calendar.getInstance(timeZone).apply {
        clear()
        set(Calendar.YEAR, parts.year)
        set(Calendar.MONTH, (parts.monthOneBased - 1).coerceIn(0, 11))
        set(Calendar.DAY_OF_MONTH, parts.dayOfMonth.coerceIn(1, 31))
        set(Calendar.HOUR_OF_DAY, parts.hourOfDay.coerceIn(0, 23))
        set(Calendar.MINUTE, parts.minute.coerceIn(0, 59))
        set(Calendar.SECOND, parts.second.coerceIn(0, 59))
        set(Calendar.MILLISECOND, 0)
    }
    return cal.timeInMillis / 1000L
}

internal fun buildPhotoMetadataEditPayload(
    original: PhotoItem,
    editedDescription: String,
    editedEpochSeconds: Long?,
): PhotoMetadataEditPayload {
    val normalizedDescription = editedDescription.trim()
    val descriptionDelta = normalizedDescription.takeIf { it != original.description }
    val timeDelta = editedEpochSeconds?.takeIf { it > 0L && it != original.takenEpochSeconds }
    return PhotoMetadataEditPayload(
        description = descriptionDelta,
        absoluteTimeEpochSeconds = timeDelta,
    )
}

/** 严禁将 SubmittedButUnverified 误判为成功。 */
internal fun classifyPhotoMutationOutcome(result: MutationResult<*>): PhotoMutationOutcome = when (result) {
    is MutationResult.ConfirmedSuccess -> PhotoMutationOutcome.SUCCESS
    is MutationResult.SubmittedButUnverified -> PhotoMutationOutcome.UNCONFIRMED
    else -> PhotoMutationOutcome.FAILURE
}
