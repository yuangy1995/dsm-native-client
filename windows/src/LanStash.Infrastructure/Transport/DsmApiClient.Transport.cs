using System.Net;
using System.Net.Http;
using System.Text.Json.Nodes;
using LanStash.Domain;

namespace LanStash.Infrastructure;

public sealed partial class DsmApiClient
{
    private const string HttpStatusFailureMarker = "dsm.transport.http-status";

    // HTTP 失败可能出现在写入完成之后，不能与 success=false 的 DSM 明确拒绝混为一谈。
    // 使用现有异常的内部元数据，不改变公开异常结构，也不附带请求或响应内容。
    internal static bool IsExplicitApiRejection(DsmException error) =>
        error.Code is not null && !error.Data.Contains(HttpStatusFailureMarker);

    // 与 macOS DsmRequestBuilder 一致：POST 表单和 Header 均携带会话令牌，GET 不使用此入口。
    private static FormUrlEncodedContent CreateSessionFormContent(
        IReadOnlyDictionary<string, string> parameters, DsmSession? session)
    {
        var values = new Dictionary<string, string>(parameters, StringComparer.Ordinal);
        if (session is not null)
        {
            values["_sid"] = session.Sid;
            if (!string.IsNullOrWhiteSpace(session.SynoToken)) values["SynoToken"] = session.SynoToken;
        }
        return new FormUrlEncodedContent(values);
    }

    private Task<JsonObject> PostAsync(
        NasProfile profile,
        string path,
        IReadOnlyDictionary<string, string> parameters,
        DsmSession? session,
        CancellationToken cancellationToken) =>
        PostAsync(
            profile,
            path,
            parameters,
            session,
            DsmConnectionSource.DirectAddress,
            cancellationToken);

    private async Task<JsonObject> PostAsync(
        NasProfile profile,
        string path,
        IReadOnlyDictionary<string, string> parameters,
        DsmSession? session,
        DsmConnectionSource source,
        CancellationToken cancellationToken)
    {
        var values = new Dictionary<string, string>(parameters, StringComparer.Ordinal);
        if (session is not null)
        {
            values["_sid"] = session.Sid;
        }
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(GetBaseUri(profile), path))
        {
            Content = CreateSessionFormContent(values, session),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("LanStash-Windows/0.1");
        WindowsCertificateTrustHandler.SetConnectionContext(
            request,
            profile.Id,
            source);
        if (session is not null)
        {
            request.Headers.TryAddWithoutValidation("Cookie", $"id={session.Sid}");
            if (!string.IsNullOrWhiteSpace(session.SynoToken))
            {
                request.Headers.TryAddWithoutValidation("X-SYNO-TOKEN", session.SynoToken);
            }
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new DsmException(
                UserText.Key("WinShared5a870c4775a4ef6b"),
                UserText.Key("WinShared199c5367bae9682d"));
        }
        catch (HttpRequestException)
        {
            throw new DsmException(
                UserText.Key("WinSharedf91eef8a1cf7b01c"),
                UserText.Key("WinShared79c4d60046afa3ff"));
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var error = new DsmException(
                    UserText.Key("WinSharedf91eef8a1cf7b01c"),
                    UserText.Key("WinShared79c4d60046afa3ff"),
                    (int)response.StatusCode,
                    response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
                error.Data[HttpStatusFailureMarker] = true;
                throw error;
            }
            await using var stream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            var envelope = await JsonNode.ParseAsync(
                stream,
                cancellationToken: cancellationToken).ConfigureAwait(false) as JsonObject
                ?? throw new DsmException(
                    UserText.Key("WinShared9cb9ec075b03b6cb"),
                    UserText.Key("WinShared09f262a53ad074ca"));
            if (!TryGetNativeBoolean(envelope, "success", out var success)) throw InvalidReadEnvelope();
            if (success)
            {
                if (parameters.TryGetValue("api", out var succeededApi) &&
                    string.Equals(succeededApi, "SYNO.Core.Package.Installation", StringComparison.Ordinal))
                {
                    // 真实 DSM 套件安装接口可能在顶层直接返回 taskid/progress/finished 而无 data 包裹，或与 data 并存。
                    if (!envelope.ContainsKey("data"))
                    {
                        return (JsonObject)envelope.DeepClone();
                    }
                    if (envelope["data"] is JsonObject packageData)
                    {
                        var merged = (JsonObject)packageData.DeepClone();
                        foreach (var pair in envelope)
                        {
                            if (pair.Key is "data" or "success" || merged.ContainsKey(pair.Key))
                            {
                                continue;
                            }
                            merged[pair.Key] = pair.Value?.DeepClone();
                        }
                        return merged;
                    }
                }
                return envelope["data"] switch
                {
                    JsonObject dataObject => dataObject,
                    JsonArray dataArray => new JsonObject
                    {
                        [DsmApiResponseKeys.RootArray] = dataArray.DeepClone(),
                    },
                    _ => [],
                };
            }
            var code = envelope["error"]?["code"]?.GetValue<int>();
            var isAuthenticationApi = parameters.TryGetValue("api", out var apiName) &&
                string.Equals(apiName, "SYNO.API.Auth", StringComparison.OrdinalIgnoreCase);
            var otpSubmitted = parameters.TryGetValue("otp_code", out var otpCode) &&
                !string.IsNullOrWhiteSpace(otpCode);
            throw MapFailure(code, isAuthenticationApi, otpSubmitted);
        }
    }

    private static DsmException MapFailure(
        int? code,
        bool isAuthenticationApi = false,
        bool otpSubmitted = false) => code switch
    {
        102 or 103 => new(UserText.Key("WinShared11a208e43c34b77c"), UserText.Key("WinShared371d84f48836296f"), code),
        104 => new(UserText.Key("WinShared189ee06b7da78f3f"), UserText.Key("WinSharedb5641013fbf13d8b"), code),
        105 => new(UserText.Key("WinShared12188668a1d4cff1"), UserText.Key("WinShared4a1330714c58b25d"), code),
        106 or 107 or 119 or 150 => new(UserText.Key("WinSharedd727aa9e0a8cff65"), UserText.Key("WinSharedc144a2dc9ace5c1f"), code, true),
        109 or 110 or 111 or 117 or 118 => new(UserText.Key("WinShared0addf7c060c570ce"), UserText.Key("WinSharedefc81ced18eb3bb0"), code),
        403 or 406 when isAuthenticationApi => new(UserText.Key("WinShared3cd43f3a371513e2"), UserText.Key("WinShared46e3e4901826eb40"), code, true),
        404 when isAuthenticationApi && otpSubmitted => new(UserText.Key("WinSharedef0eed96e1f28ed8"), UserText.Key("WinShared2ad42c7573d49cbc"), code, true),
        407 when isAuthenticationApi => new(UserText.Key("WinShared12188668a1d4cff1"), UserText.Key("WinShared4a1330714c58b25d"), code, true),
        400 or 401 or 402 or 404 when isAuthenticationApi =>
            new(UserText.Key("WinShared78eee40d2f30576e"), UserText.Key("WinShared2f7ffa8e29481728"), code, true),
        _ => new(UserText.Key("WinShared0addf7c060c570ce"), UserText.Key("WinShared5448ceb91a80e260"), code),
    };
}
