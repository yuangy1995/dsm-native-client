package io.github.qwertyuiop1995.dsmnativeclient.network

import io.github.qwertyuiop1995.dsmnativeclient.domain.ApiCapability
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonPrimitive

/**
 * 统一封装 DSM API 能力的请求路径、JSON 参数编码与版本判断，避免各业务模块散落重复判断。
 */
internal fun ApiCapability.resolvedApiPath(): String =
    if (path.startsWith("/")) path else "/webapi/$path"

internal fun ApiCapability.usesJsonRequestFormat(): Boolean =
    requestFormat.equals("JSON", ignoreCase = true)

internal fun ApiCapability.supportsJsonVersion(version: Int): Boolean =
    version in minVersion..maxVersion && usesJsonRequestFormat()

internal fun ApiCapability.encodeParameter(value: String): String =
    if (usesJsonRequestFormat()) JsonPrimitive(value).toString() else value

internal fun ApiCapability.encodeParameter(value: JsonElement): String =
    if (usesJsonRequestFormat() || value !is JsonPrimitive) value.toString() else value.content

internal fun ApiCapability.encodeJsonParameters(parameters: Map<String, JsonElement>): Map<String, String> =
    parameters.mapValues { (_, value) -> encodeParameter(value) }
