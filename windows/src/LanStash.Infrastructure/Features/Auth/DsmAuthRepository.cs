using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Infrastructure.Transport;

namespace LanStash.Infrastructure.Features.Auth;

/// <summary>
/// 认证、能力发现与桌面应用授权仓储，严格遵循 docs/api/reference/authentication.md。
/// </summary>
public sealed class DsmAuthRepository(Func<NasProfile, DsmApiClient> clientFactory) : IAuthRepository
{
    public const string ApiInfoName = "SYNO.API.Info";
    public const string ApiAuthName = "SYNO.API.Auth";
    public const string ApiInitdataName = "SYNO.Core.Desktop.Initdata";
    public const string ApiPhotosUserInfoName = "SYNO.Foto.UserInfo";
    public const string SessionScope = "FileStation";
    public const string DefaultDeviceName = "LanStash Windows";

    public async Task<CapabilitySet> DiscoverAsync(NasProfile profile, CancellationToken cancellationToken = default)
    {
        using var client = clientFactory(profile);
        var parameters = new Dictionary<string, string> { ["query"] = "all" };

        JsonElement data;
        try
        {
            data = await client.SendJsonAsync(
                profile,
                "entry.cgi",
                ApiInfoName,
                "query",
                1,
                DsmRequestFormat.Form,
                parameters,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (AppErrorException ex) when (ShouldFallbackToQueryCgi(ex))
        {
            data = await client.SendJsonAsync(
                profile,
                "query.cgi",
                ApiInfoName,
                "query",
                1,
                DsmRequestFormat.Form,
                parameters,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return ParseCapabilities(data);
    }

    public Task<AuthSession> LoginAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        string account,
        string password,
        string? otpCode = null,
        CancellationToken cancellationToken = default) =>
        LoginAsync(
            profile,
            capabilities,
            account,
            password,
            otpCode,
            deviceId: null,
            deviceName: null,
            enableDeviceToken: false,
            cancellationToken: cancellationToken);

    public async Task<AuthSession> LoginAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        string account,
        string password,
        string? otpCode,
        string? deviceId,
        string? deviceName = null,
        bool enableDeviceToken = false,
        CancellationToken cancellationToken = default)
    {
        var authCapability = capabilities.Require(ApiAuthName, 3, 7);
        var version = authCapability.SelectedVersion!.Value;
        var parameters = new Dictionary<string, string>
        {
            ["account"] = account.Trim(),
            ["passwd"] = password,
            ["session"] = SessionScope,
            ["format"] = "sid",
        };

        var normalizedDeviceId = string.IsNullOrWhiteSpace(deviceId) ? null : deviceId.Trim();
        if (version >= 6)
        {
            parameters["enable_syno_token"] = "yes";

            if (enableDeviceToken || normalizedDeviceId is not null)
            {
                parameters["device_name"] = string.IsNullOrWhiteSpace(deviceName)
                    ? DefaultDeviceName
                    : deviceName.Trim();
            }

            if (enableDeviceToken)
            {
                parameters["enable_device_token"] = "yes";
            }

            if (normalizedDeviceId is not null)
            {
                parameters["device_id"] = normalizedDeviceId;
            }
        }

        var trimmedOtp = otpCode?.Trim();
        var hasOtp = !string.IsNullOrEmpty(trimmedOtp);
        if (hasOtp)
        {
            parameters["otp_code"] = trimmedOtp!;
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile,
            authCapability.Path,
            ApiAuthName,
            "login",
            version,
            DsmRequestFormat.Form,
            parameters,
            errorContext: hasOtp ? DsmErrorContext.AuthenticationWithOtp : DsmErrorContext.Authentication,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        var parsed = ParseAuthSession(data);
        return parsed.Did is null && normalizedDeviceId is not null
            ? parsed with { Did = normalizedDeviceId }
            : parsed;
    }

    public async Task LogoutAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        AuthSession session,
        CancellationToken cancellationToken = default)
    {
        var authCapability = capabilities.TryFind(ApiAuthName, out var cap)
            ? cap.SelectVersion(3, 7)
            : new ApiCapability(ApiAuthName, "entry.cgi", 1, 7, DsmRequestFormat.Form, SelectedVersion: 6);

        using var client = clientFactory(profile);
        await client.SendJsonAsync(
            profile,
            authCapability.Path,
            ApiAuthName,
            "logout",
            authCapability.SelectedVersion!.Value,
            DsmRequestFormat.Form,
            new Dictionary<string, string> { ["session"] = SessionScope },
            session: session,
            cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 独立判断 Synology Photos 能力是否可用（Photos 不包含在 Initdata 的 6 项桌面权限白名单中）。
    /// </summary>
    public static bool IsPhotosAvailable(CapabilitySet capabilities) =>
        capabilities[ApiPhotosUserInfoName] is not null;

    public async Task<DesktopAppPrivileges> ReadDesktopPrivilegesAsync(
        NasProfile profile,
        CapabilitySet capabilities,
        AuthSession session,
        CancellationToken cancellationToken = default)
    {
        if (!capabilities.TryFind(ApiInitdataName, out var initCap))
        {
            return DesktopAppPrivileges.None;
        }

        using var client = clientFactory(profile);
        var data = await client.SendJsonAsync(
            profile,
            initCap.Path,
            ApiInitdataName,
            "get_user_service",
            1,
            DsmRequestFormat.Form,
            new Dictionary<string, string> { ["launch_app"] = "null" },
            session: session,
            httpMethod: HttpMethod.Get,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        return ParseDesktopPrivileges(data);
    }

    internal static bool ShouldFallbackToQueryCgi(AppErrorException error) =>
        error.HttpStatus is 404 or 410 || error.DsmCode is 102 or 103;

    internal static CapabilitySet ParseCapabilities(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            return CapabilitySet.Empty;
        }

        var map = new Dictionary<string, ApiCapability>(StringComparer.Ordinal);
        foreach (var prop in data.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (!prop.Value.TryGetProperty("path", out var pathProp) ||
                pathProp.GetString() is not { Length: > 0 } path ||
                path.StartsWith('/') ||
                path.Contains("..", StringComparison.Ordinal))
            {
                continue;
            }

            if (!prop.Value.TryGetProperty("minVersion", out var minProp) ||
                !minProp.TryGetInt32(out var minVersion) ||
                !prop.Value.TryGetProperty("maxVersion", out var maxProp) ||
                !maxProp.TryGetInt32(out var maxVersion) ||
                minVersion > maxVersion)
            {
                continue;
            }

            var format = prop.Value.TryGetProperty("requestFormat", out var formatProp) &&
                         string.Equals(formatProp.GetString(), "JSON", StringComparison.OrdinalIgnoreCase)
                ? DsmRequestFormat.Json
                : DsmRequestFormat.Form;

            map[prop.Name] = new ApiCapability(prop.Name, path, minVersion, maxVersion, format);
        }

        return new CapabilitySet(map);
    }

    internal static AuthSession ParseAuthSession(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty("sid", out var sidProp) ||
            sidProp.GetString() is not { Length: > 0 } sid)
        {
            throw new AppErrorException(AppErrorCategory.InvalidResponse, false, "ErrorInvalidResponse");
        }

        var synoToken = data.TryGetProperty("synotoken", out var tokenProp) ? tokenProp.GetString() : null;
        var did = data.TryGetProperty("did", out var didProp) ? didProp.GetString() : null;
        var isPortalPort = false;
        if (data.TryGetProperty("is_portal_port", out var portalProp))
        {
            isPortalPort = portalProp.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Number => portalProp.TryGetInt32(out var n) && n != 0,
                JsonValueKind.String => portalProp.GetString() is "1" or "true" or "TRUE",
                _ => false,
            };
        }

        return new AuthSession(sid, synoToken, did, isPortalPort);
    }

    internal static DesktopAppPrivileges ParseDesktopPrivileges(JsonElement data)
    {
        var isAdmin = false;
        var isLoggedIn = false;

        if (data.TryGetProperty("Session", out var sessionObj) && sessionObj.ValueKind == JsonValueKind.Object)
        {
            isAdmin = ReadBool(sessionObj, "is_admin");
            isLoggedIn = ReadBool(sessionObj, "isLogined");
        }

        if (!isLoggedIn)
        {
            throw new AppErrorException(AppErrorCategory.AuthenticationRequired, false, "ErrorSessionExpired");
        }

        var appPriv = data.TryGetProperty("AppPrivilege", out var privObj) && privObj.ValueKind == JsonValueKind.Object
            ? privObj
            : default;

        return new DesktopAppPrivileges(
            IsAdmin: isAdmin,
            IsLoggedIn: isLoggedIn,
            FileStation: ReadBool(appPriv, "SYNO.SDS.App.FileStation3.Instance"),
            Chat: ReadBool(appPriv, "SYNO.SDS.Chat.Application"),
            DownloadStation: ReadBool(appPriv, "SYNO.SDS.DownloadStation.Application"),
            ContainerManager: ReadBool(appPriv, "SYNO.SDS.ContainerManager.Application"),
            VirtualMachineManager: ReadBool(appPriv, "SYNO.SDS.Virtualization.Application"),
            AdminCenter: ReadBool(appPriv, "SYNO.SDS.AdminCenter.Application"));
    }

    private static bool ReadBool(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(propertyName, out var prop))
        {
            return false;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.Number => prop.TryGetInt32(out var n) && n != 0,
            JsonValueKind.String => prop.GetString() is "1" or "true" or "TRUE",
            _ => false,
        };
    }
}
