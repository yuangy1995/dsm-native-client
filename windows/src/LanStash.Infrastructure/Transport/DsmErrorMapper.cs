using System.Net;
using System.Net.Sockets;
using LanStash.Domain.Common;

namespace LanStash.Infrastructure.Transport;

public enum DsmErrorContext
{
    General,
    FileStation,
    Authentication,
    AuthenticationWithOtp,
}

/// <summary>
/// 统一 HTTP、DSM 错误码与网络传输异常映射，严格对齐 apple/Packages/DsmNetwork/Sources/DsmErrorMapper.swift。
/// </summary>
public static class DsmErrorMapper
{
    public static AppErrorException MapHttpStatus(
        HttpStatusCode statusCode,
        DsmErrorContext context = DsmErrorContext.General,
        Guid? requestId = null)
    {
        var code = (int)statusCode;
        if (code == 401)
        {
            return new AppErrorException(
                AppErrorCategory.AuthenticationRequired,
                isRetryable: false,
                safeMessageKey: "ErrorAuthenticationRequired",
                httpStatus: code,
                requestId: requestId);
        }

        if (code == 403)
        {
            if (context is DsmErrorContext.Authentication or DsmErrorContext.AuthenticationWithOtp)
            {
                return new AppErrorException(
                    AppErrorCategory.AuthenticationRequired,
                    isRetryable: false,
                    safeMessageKey: "ErrorAuthenticationRequired",
                    httpStatus: code,
                    requestId: requestId);
            }

            return new AppErrorException(
                AppErrorCategory.PermissionDenied,
                isRetryable: false,
                safeMessageKey: "ErrorPermissionDenied",
                httpStatus: code,
                requestId: requestId);
        }

        if (code >= 500)
        {
            return new AppErrorException(
                AppErrorCategory.ServerBusy,
                isRetryable: true,
                safeMessageKey: "ErrorServerBusy",
                httpStatus: code,
                requestId: requestId);
        }

        return new AppErrorException(
            AppErrorCategory.InvalidResponse,
            isRetryable: false,
            safeMessageKey: "ErrorInvalidResponse",
            httpStatus: code,
            requestId: requestId);
    }

    public static AppErrorException MapDsmCode(
        int code,
        DsmErrorContext context = DsmErrorContext.General,
        Guid? requestId = null)
    {
        if (context is DsmErrorContext.Authentication or DsmErrorContext.AuthenticationWithOtp)
        {
            var otpSubmitted = context == DsmErrorContext.AuthenticationWithOtp;
            switch (code)
            {
                case 400:
                    return ApiError(AppErrorCategory.AuthenticationRequired, false, "ErrorInvalidCredentials", code, requestId);
                case 401:
                    return ApiError(AppErrorCategory.AuthenticationRequired, false, "ErrorAccountDisabled", code, requestId);
                case 402:
                    return ApiError(AppErrorCategory.PermissionDenied, false, "ErrorPermissionDenied", code, requestId);
                case 403:
                case 406:
                    return ApiError(AppErrorCategory.OtpRequired, false, "ErrorOtpRequired", code, requestId);
                case 404 when otpSubmitted:
                    return ApiError(AppErrorCategory.OtpRequired, false, "ErrorOtpInvalid", code, requestId);
                case 407:
                    return ApiError(AppErrorCategory.PermissionDenied, false, "ErrorIpBlocked", code, requestId);
                case 408:
                case 409:
                case 410:
                    return ApiError(AppErrorCategory.AuthenticationRequired, false, "ErrorAuthenticationRequired", code, requestId);
            }
        }

        if (context == DsmErrorContext.FileStation && code is 407 or 411)
        {
            return ApiError(AppErrorCategory.PermissionDenied, false, "ErrorPermissionDenied", code, requestId);
        }

        return code switch
        {
            102 or 103 => ApiError(AppErrorCategory.ApiUnavailable, false, "ErrorApiUnavailable", code, requestId),
            104 => ApiError(AppErrorCategory.VersionUnsupported, false, "ErrorVersionUnsupported", code, requestId),
            105 => ApiError(AppErrorCategory.PermissionDenied, false, "ErrorPermissionDenied", code, requestId),
            106 or 107 or 119 => ApiError(AppErrorCategory.AuthenticationRequired, false, "ErrorSessionExpired", code, requestId),
            109 or 110 or 111 or 117 or 118 => ApiError(AppErrorCategory.ServerBusy, true, "ErrorServerBusy", code, requestId),
            150 => ApiError(AppErrorCategory.NetworkUnavailable, false, "ErrorNetworkUnavailable", code, requestId),
            404 or 408 or 900 => ApiError(AppErrorCategory.NotFound, false, "ErrorNotFound", code, requestId),
            1300 or 1400 => ApiError(AppErrorCategory.Unknown, true, "ErrorUnknownRetryable", code, requestId),
            1301 or 1401 or 1402 or 1403 or 1404 or 1405 => ApiError(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse", code, requestId),
            _ => ApiError(AppErrorCategory.Unknown, false, "ErrorUnknown", code, requestId),
        };
    }

    public static AppErrorException MapTransportException(
        Exception exception,
        CancellationToken cancellationToken,
        Guid? requestId = null)
    {
        if (exception is AppErrorException appError)
        {
            return appError;
        }

        if (cancellationToken.IsCancellationRequested || exception is OperationCanceledException)
        {
            if (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                return new AppErrorException(
                    AppErrorCategory.Timeout,
                    isRetryable: true,
                    safeMessageKey: "ErrorTimeout",
                    requestId: requestId,
                    innerException: exception);
            }

            return new AppErrorException(
                AppErrorCategory.Cancelled,
                isRetryable: false,
                safeMessageKey: "ErrorCancelled",
                requestId: requestId,
                innerException: exception);
        }

        if (exception is HttpRequestException httpEx)
        {
            if (httpEx.InnerException is SocketException)
            {
                return new AppErrorException(
                    AppErrorCategory.NetworkUnavailable,
                    isRetryable: true,
                    safeMessageKey: "ErrorNetworkUnavailable",
                    requestId: requestId,
                    innerException: exception);
            }

            return new AppErrorException(
                AppErrorCategory.NetworkUnavailable,
                isRetryable: true,
                safeMessageKey: "ErrorNetworkUnavailable",
                requestId: requestId,
                innerException: exception);
        }

        return new AppErrorException(
            AppErrorCategory.Unknown,
            isRetryable: false,
            safeMessageKey: "ErrorUnknown",
            requestId: requestId,
            innerException: exception);
    }

    private static AppErrorException ApiError(
        AppErrorCategory category,
        bool isRetryable,
        string safeMessageKey,
        int code,
        Guid? requestId) =>
        new(category, isRetryable, safeMessageKey, dsmCode: code, requestId: requestId);
}
