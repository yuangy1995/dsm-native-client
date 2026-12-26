package io.github.qwertyuiop1995.dsmnativeclient.feature.nas.ui

import java.util.concurrent.atomic.AtomicBoolean

internal enum class SpkValidationError {
    INVALID_EXTENSION,
    INVALID_SIZE,
}

/** 校验用户选择的手动安装包为非空 .spk 文件。 */
internal fun validateSpkFileSelection(filename: String, sizeBytes: Long): SpkValidationError? {
    val normalized = filename.trim()
    if (!normalized.endsWith(".spk", ignoreCase = true) || normalized.length <= 4) {
        return SpkValidationError.INVALID_EXTENSION
    }
    if (sizeBytes <= 0L) {
        return SpkValidationError.INVALID_SIZE
    }
    return null
}

/** 防重复提交互斥锁：同一时刻仅允许一次手动安装包上传提交。 */
internal class ExclusiveSubmissionGuard {
    private val inFlight = AtomicBoolean(false)

    val isBusy: Boolean
        get() = inFlight.get()

    fun tryAcquire(): Boolean = inFlight.compareAndSet(false, true)

    fun release() {
        inFlight.set(false)
    }
}
