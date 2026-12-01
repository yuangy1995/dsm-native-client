using System.Text.Json.Nodes;
using LanStash.Domain;

namespace LanStash.Infrastructure;

public sealed partial class DsmApiClient
{
    public async Task<DsmSession> LoginAsync(
        NasProfile profile,
        string password,
        string? otp,
        CancellationToken cancellationToken = default) =>
        await LoginAsync(
            profile,
            password,
            otp,
            DsmConnectionSource.DirectAddress,
            cancellationToken).ConfigureAwait(false);

    public async Task<DsmSession> LoginAsync(
        NasProfile profile,
        string password,
        string? otp,
        DsmConnectionSource source,
        CancellationToken cancellationToken = default) =>
        await LoginAsync(
            profile,
            password,
            otp,
            source,
            authCapability: null,
            deviceId: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);

    public async Task<DsmSession> LoginAsync(
        NasProfile profile,
        string password,
        string? otp,
        DsmConnectionSource source,
        ApiCapability? authCapability,
        string? deviceId = null,
        CancellationToken cancellationToken = default)
    {
        var version = ResolveAuthVersion(authCapability);
        var path = authCapability is null ? "/webapi/auth.cgi" : ResolveApiPath(authCapability);
        var parameters = new Dictionary<string, string>
        {
            ["api"] = "SYNO.API.Auth",
            ["version"] = version.ToString(),
            ["method"] = "login",
            ["account"] = profile.Username,
            ["passwd"] = password,
            ["session"] = "FileStation",
            ["format"] = "sid",
        };
        if (version >= 6)
        {
            parameters["enable_syno_token"] = "yes";
            parameters["enable_device_token"] = "yes";
            parameters["device_name"] = "LanStash Windows";
            if (!string.IsNullOrWhiteSpace(deviceId))
            {
                parameters["device_id"] = deviceId.Trim();
            }
        }
        if (!string.IsNullOrWhiteSpace(otp))
        {
            parameters["otp_code"] = otp.Trim();
        }
        var data = await PostAsync(
            profile,
            path,
            parameters,
            session: null,
            source: source,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var sid = data["sid"]?.GetValue<string>();
        if (string.IsNullOrWhiteSpace(sid))
        {
            throw new DsmException(
                UserText.Key("WinSharedab4ce8cd180797fc"),
                UserText.Key("WinSharedc144a2dc9ace5c1f"),
                authenticationFailure: true);
        }
        return new DsmSession(
            profile.Id,
            sid,
            data["synotoken"]?.GetValue<string>(),
            data["did"]?.GetValue<string>() ?? deviceId);
    }

    public Task LogoutAsync(
        NasProfile profile,
        DsmSession session,
        CancellationToken cancellationToken = default) =>
        LogoutAsync(profile, session, authCapability: null, cancellationToken);

    public async Task LogoutAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability? authCapability,
        CancellationToken cancellationToken = default)
    {
        var version = ResolveAuthVersion(authCapability);
        var path = authCapability is null ? "/webapi/auth.cgi" : ResolveApiPath(authCapability);
        try
        {
            await PostAsync(
                profile,
                path,
                new Dictionary<string, string>
                {
                    ["api"] = "SYNO.API.Auth",
                    ["version"] = version.ToString(),
                    ["method"] = "logout",
                    ["session"] = "FileStation",
                },
                session,
                cancellationToken).ConfigureAwait(false);
        }
        catch (DsmException)
        {
            // 本机仍应清除会话，远端退出失败不阻塞用户。
        }
    }

    private static int ResolveAuthVersion(ApiCapability? authCapability)
    {
        if (authCapability is null)
        {
            return 7;
        }
        var candidate = Math.Min(authCapability.MaxVersion, 7);
        return Math.Clamp(candidate, Math.Max(authCapability.MinVersion, 3), 7);
    }
}
