using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LanStash.Domain;

namespace LanStash.Infrastructure;

public sealed partial class DsmApiClient(HttpClient httpClient) : IDsmApiClient
{
    private readonly HttpClient _http = httpClient;

    public Uri GetBaseUri(NasProfile profile)
    {
        var input = profile.Host.Trim();
        if (!input.Contains("://", StringComparison.Ordinal))
        {
            input = $"https://{input}";
        }

        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) ||
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new DsmException(
                UserText.Key("WinShared23ac67f1f673dd23"),
                UserText.Key("WinShareddcac071c2cf16346"));
        }

        var builder = new UriBuilder(uri);
        if (profile.Port is not null)
        {
            builder.Port = profile.Port.Value;
        }
        builder.Path = builder.Path.TrimEnd('/');
        return builder.Uri;
    }

    public static string ResolveApiPath(ApiCapability capability) =>
        capability.Path.StartsWith('/') ? capability.Path : $"/webapi/{capability.Path}";

    public static bool UsesJsonRequestFormat(ApiCapability capability) =>
        string.Equals(capability.RequestFormat, "JSON", StringComparison.OrdinalIgnoreCase);

    public static string EncodeParameter(ApiCapability capability, string value) =>
        UsesJsonRequestFormat(capability) ? JsonSerializer.Serialize(value) : value;

    public static int ResolveVersion(ApiCapability capability, int? maxSupportedVersion = null)
    {
        if (maxSupportedVersion is null)
        {
            return capability.MaxVersion;
        }
        return Math.Clamp(Math.Min(capability.MaxVersion, maxSupportedVersion.Value), capability.MinVersion, capability.MaxVersion);
    }

    public Task<JsonObject> CallAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string method,
        IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken cancellationToken = default) =>
        CallAsync(
            profile,
            session,
            capability,
            method,
            parameters,
            maxSupportedVersion: null,
            encodeParametersForRequestFormat: false,
            cancellationToken: cancellationToken);

    public Task<JsonObject> CallAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string method,
        IReadOnlyDictionary<string, string>? parameters,
        int? maxSupportedVersion,
        bool encodeParametersForRequestFormat = false,
        CancellationToken cancellationToken = default)
    {
        var values = new Dictionary<string, string>
        {
            ["api"] = capability.Name,
            ["version"] = ResolveVersion(capability, maxSupportedVersion).ToString(CultureInfo.InvariantCulture),
            ["method"] = method,
        };
        if (parameters is not null)
        {
            foreach (var (key, value) in parameters)
            {
                values[key] = encodeParametersForRequestFormat ? EncodeParameter(capability, value) : value;
            }
        }
        return PostAsync(profile, ResolveApiPath(capability), values, session, cancellationToken);
    }

    public async Task<JsonObject> CallReadJsonObjectAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        int requiredVersion,
        string method,
        IReadOnlyDictionary<string, string>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        ArgumentException.ThrowIfNullOrWhiteSpace(capability.Name);
        // 内部权限摘要只使用已记录的 GET 契约；凭据仍只在 Cookie/Header 中。
        var desktopPrivileges = capability.Name == "SYNO.Core.Desktop.Initdata" && requiredVersion == 1 &&
            method == "get_user_service" && parameters is { Count: 1 } &&
            parameters.TryGetValue("launch_app", out var launchApp) && launchApp == "null";
        if (capability.Name == "SYNO.Core.Desktop.Initdata" && !desktopPrivileges)
            throw new ArgumentException("file.access.invalid-contract", nameof(parameters));
        var regionZones = capability.Name == "SYNO.Core.Region.NTP" && requiredVersion == 1 &&
            method == "listzone" && (parameters is null || parameters.Count == 0);
        var ledStatic = capability.Name == "SYNO.Core.Hardware.Led.Brightness" && requiredVersion == 1 &&
            method == "get_static_data" && (parameters is null || parameters.Count == 0);
        var taskRead = IsScheduledTaskRead(capability, requiredVersion, method, parameters);
        var fileInfoRead = IsFileInfoRead(capability, requiredVersion, method, parameters);
        var diskRead = IsDiskTestRead(capability, requiredVersion, method, parameters);
        var diskOverview = capability.Name == "SYNO.Storage.CGI.Storage" && requiredVersion == 1 && method == "load_info" && (parameters is null || parameters.Count == 0);
        var remoteAccessRead = (parameters is null || parameters.Count == 0) &&
            (capability.Name == "SYNO.Core.QuickConnect" && requiredVersion == 3 && method == "get_misc_config" ||
                capability.Name == "SYNO.Core.QuickConnect.Upnp" && requiredVersion == 1 && method == "get");
        var powerScheduleRead = capability.Name == "SYNO.Core.Hardware.PowerSchedule" && requiredVersion == 1 && method == "load" && (parameters is null || parameters.Count == 0);
        var externalStorageApi = capability.Name is "SYNO.Core.ExternalDevice.Storage.USB" or "SYNO.Core.ExternalDevice.Storage.eSATA";
        var externalStorageRead = externalStorageApi && requiredVersion == 1 && method == "list" && (parameters is null || parameters.Count == 0);
        var zramRead = capability.Name == "SYNO.Core.Hardware.ZRAM" && requiredVersion == 1 && method == "get" && (parameters is null || parameters.Count == 0);
        var rebootRequiredRead = capability.Name == "SYNO.Core.Hardware.NeedReboot" && requiredVersion == 1 && method == "get" && (parameters is null || parameters.Count == 0);
        if (capability.Name == "SYNO.Core.Hardware.NeedReboot" && !rebootRequiredRead)
            throw new ArgumentException("nas.reboot-marker.invalid-read", nameof(parameters));
        if (capability.Name == "SYNO.Core.Hardware.ZRAM" && !zramRead)
            throw new ArgumentException("The memory compression read does not match its fixed method contract.", nameof(parameters));
        if (externalStorageApi && !externalStorageRead)
            throw new ArgumentException("The external storage read does not match its fixed method contract.", nameof(parameters));
        if (capability.Name == "SYNO.Core.Hardware.PowerSchedule" && !powerScheduleRead)
            throw new ArgumentException("The power schedule read does not match its fixed method contract.", nameof(parameters));
        if (capability.Name is "SYNO.Core.QuickConnect" or "SYNO.Core.QuickConnect.Upnp" && !remoteAccessRead)
            throw new ArgumentException("The remote access read does not match its fixed method contract.", nameof(parameters));
        if (capability.Name == "SYNO.Core.Storage.Disk" && !diskRead)
            throw new ArgumentException("The disk read does not match its fixed method contract.", nameof(parameters));
        if (capability.Name is "SYNO.Core.TaskScheduler" or "SYNO.Core.EventScheduler" && !taskRead)
            throw new ArgumentException("The task read does not match its fixed method contract.", nameof(parameters));
        if (method is not ("get" or "list" or "list_share" or "info" or "load_info" or "check") && !desktopPrivileges && !fileInfoRead && !regionZones && !ledStatic && !taskRead && !diskRead && !remoteAccessRead && !powerScheduleRead)
        {
            throw new ArgumentException("The fixed-version read method is not allowed.", nameof(method));
        }
        if (method is "info" or "load_info" && parameters is { Count: > 0 })
        {
            throw new ArgumentException(
                "The fixed-version overview method does not accept caller parameters.",
                nameof(parameters));
        }
        if (method is "check" && !IsSystemUpdateCheck(capability, requiredVersion, parameters))
        {
            throw new ArgumentException(
                "The fixed-version update check must match the recorded read-only contract.",
                nameof(parameters));
        }
        ArgumentOutOfRangeException.ThrowIfLessThan(requiredVersion, 1);
        if (session.ProfileId != profile.Id)
        {
            throw new ArgumentException("The session does not belong to the requested profile.", nameof(session));
        }
        if (string.IsNullOrWhiteSpace(session.Sid))
        {
            throw new ArgumentException("The session is missing its identifier.", nameof(session));
        }
        if (requiredVersion < capability.MinVersion || requiredVersion > capability.MaxVersion)
        {
            throw new NotSupportedException("The required fixed API version is unavailable.");
        }
        // 已记录的 Chat 成员 v1 是 JSON 业务字段；复用严格读取与同源校验，不放开其他未知 JSON 请求。
        var jsonChatMembers = capability.Name == "SYNO.Chat.Channel.Member" && requiredVersion == 1 &&
            method == "get" && capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase) &&
            parameters is { Count: 1 } && parameters.ContainsKey("channel_id");
        var jsonFavoriteList = capability.Name == "SYNO.FileStation.Favorite" && requiredVersion == 2 && method == "list" &&
            capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase) && parameters is { Count: 2 } &&
            parameters.TryGetValue("offset", out var favoriteOffset) && int.TryParse(favoriteOffset, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedFavoriteOffset) && parsedFavoriteOffset >= 0 &&
            parameters.TryGetValue("limit", out var favoriteLimit) && int.TryParse(favoriteLimit, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedFavoriteLimit) && parsedFavoriteLimit > 0;
        var jsonSystemLogs = capability.Name == "SYNO.Core.SyslogClient.Log" && requiredVersion == 1 && method == "list" &&
            capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase) && parameters is { Count: 2 } &&
            parameters.TryGetValue("offset", out var logOffset) && int.TryParse(logOffset, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedLogOffset) && parsedLogOffset >= 0 &&
            parameters.TryGetValue("limit", out var logLimit) && int.TryParse(logLimit, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedLogLimit) && parsedLogLimit is >= 1 and <= 500;
        var jsonRemoteMountInventory = capability.Name == "SYNO.FileStation.Mount.List" && requiredVersion == 1 && method == "get" &&
            capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase) && (parameters is null || parameters.Count == 0);
        var jsonFileBackground = capability.Name == "SYNO.FileStation.BackgroundTask" && requiredVersion == 3 && method == "list" &&
            capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase) && parameters is { Count: 5 } &&
            parameters.ContainsKey("offset") && parameters.ContainsKey("limit") && parameters.ContainsKey("sort_by") &&
            parameters.ContainsKey("sort_direction") && parameters.ContainsKey("api_filter");
        var ethernetList = capability.Name == "SYNO.Core.Network.Ethernet" && requiredVersion == 2 &&
            method == "list" && (parameters is null || parameters.Count == 0);
        var ethernetDetail = capability.Name == "SYNO.Core.Network.Ethernet" && requiredVersion == 1 &&
            method == "get" && parameters is { Count: 1 } && parameters.ContainsKey("ifname");
        var dosRead = capability.Name == "SYNO.Core.Security.DoS" && requiredVersion == 2 &&
            method == "get" && parameters is { Count: 1 } && parameters.ContainsKey("configs");
        var ddnsList = capability.Name is "SYNO.Core.DDNS.Provider" or "SYNO.Core.DDNS.Record" &&
            requiredVersion == 1 && method == "list" && (parameters is null || parameters.Count == 0);
        var packageList = capability.Name == "SYNO.Core.Package" && requiredVersion == 2 && method == "list" &&
            parameters is { Count: 3 } && parameters.ContainsKey("offset") && parameters.ContainsKey("limit") && parameters.ContainsKey("additional");
        var directoryList = capability.Name is "SYNO.Core.User" or "SYNO.Core.Group" && requiredVersion == 1 && method == "list" &&
            parameters is { Count: 3 } && parameters.ContainsKey("offset") && parameters.ContainsKey("limit") && parameters.ContainsKey("additional");
        var powerInfo = capability.Name == "SYNO.Core.System" && requiredVersion == 3 && method == "info" && (parameters is null || parameters.Count == 0);
        var connectionList = capability.Name == "SYNO.Core.CurrentConnection" && requiredVersion == 1 && method == "list" &&
            parameters is { Count: 4 } && parameters.ContainsKey("start") && parameters.ContainsKey("limit") && parameters.ContainsKey("sort_by") && parameters.ContainsKey("sort_direction");
        // 已记录的 NAS 设置 get 无业务参数；JSON 声明不改变表单封装，不放开带参数或写方法。
        var jsonNasServiceRead = method == "get" && (parameters is null || parameters.Count == 0) &&
            capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase) &&
            (capability.Name switch
            {
                "SYNO.Core.Terminal" or "SYNO.Core.FileServ.SMB" or "SYNO.Core.FileServ.NFS" => requiredVersion is >= 1 and <= 3,
                "SYNO.Core.Network.Proxy" or "SYNO.Core.FileServ.FTP" or "SYNO.Core.FileServ.FTP.SFTP" or
                    "SYNO.Core.FileServ.ServiceDiscovery" => requiredVersion == 1,
                "SYNO.Core.Web.DSM" => requiredVersion == 2,
                "SYNO.Core.Region.NTP" => requiredVersion == 3,
                "SYNO.Core.Security.AutoBlock" or "SYNO.Core.Security.Firewall" or "SYNO.Core.Security.Firewall.Conf" => requiredVersion == 1,
                "SYNO.Core.Hardware.PowerRecovery" or "SYNO.Core.Hardware.Led.Brightness" or "SYNO.Core.Hardware.FanSpeed" or
                    "SYNO.Core.Hardware.BeepControl" or "SYNO.Core.Hardware.Hibernation" or "SYNO.Core.ExternalDevice.UPS" => requiredVersion == 1,
                _ => false,
            });
        var jsonNasDetailsAndFiles = capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase) &&
            (capability.Name == "SYNO.FileStation.List" && requiredVersion == 2 && method is "list" or "list_share" ||
                capability.Name == "SYNO.FileStation.Info" && requiredVersion == 2 && method == "get" ||
                capability.Name == "SYNO.FileStation.VirtualFolder" && requiredVersion == 2 && method == "list" ||
                capability.Name == "SYNO.Core.Upgrade.Server" && requiredVersion == 3 && method == "check" ||
                capability.Name == "SYNO.Core.System.Utilization" && requiredVersion == 1 && method == "get" ||
                capability.Name is "SYNO.Core.System.Process" or "SYNO.Core.System.ProcessGroup" && requiredVersion == 1 && method == "list" ||
                capability.Name == "SYNO.LogCenter.History" && requiredVersion == 1 && method == "list");
        if (!string.Equals(capability.RequestFormat, "FORM", StringComparison.OrdinalIgnoreCase) &&
            !(desktopPrivileges && capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase)) &&
            !(fileInfoRead && capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase)) &&
            !jsonSystemLogs && !jsonRemoteMountInventory && !jsonFavoriteList && !jsonFileBackground && !jsonChatMembers && !jsonNasServiceRead && !jsonNasDetailsAndFiles && !(taskRead && capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase)) &&
            !((ethernetList || ethernetDetail || dosRead || ddnsList || packageList || directoryList || powerInfo || connectionList) && capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase)) &&
            !((regionZones || ledStatic || diskRead || diskOverview || remoteAccessRead || powerScheduleRead || externalStorageRead || zramRead || rebootRequiredRead) && capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase)))
        {
            throw new NotSupportedException("The fixed-version read contract requires FORM requests.");
        }
        if (parameters?.Keys.Any(IsReservedReadParameter) == true)
        {
            throw new ArgumentException("Reserved or authentication parameters are not allowed.", nameof(parameters));
        }

        var requestUri = ResolveSafeApiUri(profile, capability.Path);
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = requiredVersion.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["method"] = method,
        };
        if (parameters is not null)
        {
            foreach (var (key, value) in parameters)
            {
                values[key] = value;
            }
        }
        if (!desktopPrivileges) values["_sid"] = session.Sid;
        using var request = desktopPrivileges
            ? new HttpRequestMessage(HttpMethod.Get, new UriBuilder(requestUri)
            {
                Query = string.Join("&", values.Select(value =>
                    Uri.EscapeDataString(value.Key) + "=" + Uri.EscapeDataString(value.Value))),
            }.Uri)
            : new HttpRequestMessage(HttpMethod.Post, requestUri)
            {
                Content = CreateSessionFormContent(values, session),
            };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("LanStash-Windows/0.1");
        request.Headers.TryAddWithoutValidation("Cookie", $"id={session.Sid}");
        if (!string.IsNullOrWhiteSpace(session.SynoToken))
        {
            request.Headers.TryAddWithoutValidation("X-SYNO-TOKEN", session.SynoToken);
        }

        SetNasConnectionContext(request, profile);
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
                UserText.Key("WinShared199c5367bae9682d"), kind: DsmErrorKind.RequestTimeout);
        }
        catch (HttpRequestException)
        {
            throw new DsmException(
                UserText.Key("WinSharedf91eef8a1cf7b01c"),
                UserText.Key("WinShared79c4d60046afa3ff"), kind: DsmErrorKind.NetworkUnavailable);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new DsmException(
                    UserText.Key("WinSharedf91eef8a1cf7b01c"),
                    UserText.Key("WinShared79c4d60046afa3ff"),
                    (int)response.StatusCode,
                    response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden);
            }
            await using var stream = await response.Content
                .ReadAsStreamAsync(cancellationToken)
                .ConfigureAwait(false);
            JsonObject envelope;
            try
            {
                envelope = await JsonNode.ParseAsync(
                    stream,
                    cancellationToken: cancellationToken).ConfigureAwait(false) as JsonObject
                    ?? throw new JsonException();
            }
            catch (JsonException)
            {
                throw InvalidReadEnvelope();
            }
            cancellationToken.ThrowIfCancellationRequested();

            if (!TryGetNativeBoolean(envelope, "success", out var success))
            {
                throw InvalidReadEnvelope();
            }
            if (!success)
            {
                if (envelope["error"] is not JsonObject error ||
                    !TryGetNativeInt32(error, "code", out var code) || code < 0)
                {
                    throw InvalidReadEnvelope();
                }
                throw MapFailure(code);
            }
            // 仅按已记录的端点封装直接数组；其他读取仍要求对象，不能静默包裹。
            if (ethernetList && envelope["data"] is JsonArray interfaces)
                return new JsonObject { ["interfaces"] = interfaces.DeepClone() };
            if (dosRead && envelope["data"] is JsonArray dosConfigs)
                return new JsonObject { ["configs"] = dosConfigs.DeepClone() };
            if (taskRead && capability.Name == "SYNO.Core.EventScheduler" && method == "result_list" && envelope["data"] is JsonArray taskResults)
                return new JsonObject { ["results"] = taskResults.DeepClone() };
            return envelope["data"] as JsonObject ?? throw InvalidReadEnvelope();
        }
    }

    private static bool IsDiskTestRead(ApiCapability capability, int version, string method, IReadOnlyDictionary<string, string>? parameters)
    {
        if (capability.Name != "SYNO.Core.Storage.Disk" || version != 1 || parameters is null || !parameters.ContainsKey("device")) return false;
        if (method == "get_smart_test_log") return parameters.Count == 1;
        string Text(string value) => capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase) ? JsonSerializer.Serialize(value) : value;
        return method == "disk_test_log_get" && parameters.Count == 6 &&
            parameters.GetValueOrDefault("offset") == "0" && parameters.GetValueOrDefault("limit") == "100" &&
            parameters.GetValueOrDefault("sort_by") == Text("time") && parameters.GetValueOrDefault("sort_direction") == Text("DESC") &&
            parameters.GetValueOrDefault("type") == Text("smart");
    }

    private static bool IsScheduledTaskRead(ApiCapability capability, int version, string method, IReadOnlyDictionary<string, string>? parameters)
    {
        if (parameters is null) return false;
        if (capability.Name == "SYNO.Core.TaskScheduler")
        {
            if (method == "list" && version == 3) return parameters.Count == 2 && parameters.ContainsKey("start") && parameters.ContainsKey("limit");
            if (method != "get" || version != 4 || !parameters.TryGetValue("id", out var id) ||
                parameters.Keys.Any(key => key is not ("id" or "real_owner" or "type"))) return false;
            if (id == "-1") return parameters.TryGetValue("type", out var type) && type ==
                (capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase) ? "\"script\"" : "script");
            return !parameters.ContainsKey("type") && int.TryParse(id, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed) && parsed >= 0;
        }
        return capability.Name == "SYNO.Core.EventScheduler" && version == 1 && parameters.ContainsKey("task_name") &&
            (method == "result_list" && parameters.Count == 1 || method == "result_get_file" && parameters.Count == 2 && parameters.ContainsKey("result_id"));
    }

    private static bool IsSystemUpdateCheck(
        ApiCapability capability,
        int requiredVersion,
        IReadOnlyDictionary<string, string>? parameters) =>
        string.Equals(capability.Name, "SYNO.Core.Upgrade.Server", StringComparison.Ordinal) &&
        requiredVersion == 3 &&
        parameters is { Count: 3 } &&
        parameters.TryGetValue("user_reading", out var userReading) &&
        userReading == "true" &&
        parameters.TryGetValue("need_auto_smallupdate", out var smallUpdate) &&
        smallUpdate == "true" &&
        parameters.TryGetValue("need_promotion", out var promotion) &&
        promotion == "false";

    public async Task<FilePermissionTransportResult> CheckFileMutationPermissionAsync(
        NasProfile profile, DsmSession session, ApiCapability capability,
        string folderPath, string name,
        CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.CheckPermission", 3, allowJson: true) ||
            !ValidMutationPath(folderPath, allowSharedRoot: false) ||
            !ValidMutationName(name))
        {
            return new(FilePermissionTransportStatus.Unsupported,
                MutationErrorCategory.Unsupported, "file.mutation.permission.unsupported");
        }
        var result = await SendFileMutationFormAsync(profile, session, capability, 3, "write",
            new Dictionary<string, string>
            {
                ["path"] = capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase) ? JsonSerializer.Serialize(folderPath) : folderPath,
                ["filename"] = capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase) ? JsonSerializer.Serialize(name) : name,
                ["create_only"] = "true",
            }, cancellationToken, permissionProbe: true).ConfigureAwait(false);
        return result.Status switch
        {
            FileMutationTransportStatus.ResponseReceived => new(FilePermissionTransportStatus.Allowed),
            FileMutationTransportStatus.ConfirmedFailure when result.ErrorCategory == MutationErrorCategory.Permission =>
                new(FilePermissionTransportStatus.Denied, result.ErrorCategory, result.DiagnosticTag),
            FileMutationTransportStatus.CancelledBeforeSubmission or
                FileMutationTransportStatus.CancellationRequestedAfterSubmission =>
                new(FilePermissionTransportStatus.Cancelled, result.ErrorCategory, result.DiagnosticTag),
            FileMutationTransportStatus.Unsupported => new(FilePermissionTransportStatus.Unsupported,
                result.ErrorCategory, result.DiagnosticTag),
            _ => new(FilePermissionTransportStatus.Failed, result.ErrorCategory, result.DiagnosticTag),
        };
    }

    public Task<FileMutationTransportResult> CreateFolderMutationAsync(
        NasProfile profile, DsmSession session, ApiCapability capability,
        string parentPath, string name,
        CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.CreateFolder", 2, allowJson: true) ||
            !ValidMutationPath(parentPath, allowSharedRoot: false) || !ValidMutationName(name))
        {
            return Task.FromResult(new FileMutationTransportResult(
                FileMutationTransportStatus.Unsupported, MutationErrorCategory.Unsupported,
                "file.create-folder.unsupported"));
        }
        return SendFileMutationFormAsync(profile, session, capability, 2, "create",
            new Dictionary<string, string>
            {
                ["folder_path"] = EncodeParameter(capability, parentPath),
                ["name"] = EncodeParameter(capability, name),
                ["force_parent"] = "false",
            }, cancellationToken, permissionProbe: false);
    }

    public Task<FileMutationTransportResult> RenameFileMutationAsync(
        NasProfile profile, DsmSession session, ApiCapability capability,
        string path, string newName,
        CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.Rename", 2, allowJson: true) ||
            !ValidMutationPath(path, allowSharedRoot: false) || !ValidMutationName(newName))
        {
            return Task.FromResult(new FileMutationTransportResult(
                FileMutationTransportStatus.Unsupported, MutationErrorCategory.Unsupported,
                "file.rename.unsupported"));
        }
        return SendFileMutationFormAsync(profile, session, capability, 2, "rename",
            new Dictionary<string, string>
            {
                ["path"] = JsonSerializer.Serialize(new[] { path }),
                ["name"] = JsonSerializer.Serialize(new[] { newName }),
            }, cancellationToken, permissionProbe: false);
    }

    public Task<FileCopyMoveStartTransportResult> StartFileCopyMoveAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string sourcePath,
        string destinationDirectoryPath,
        bool removeSource,
        CancellationToken cancellationToken = default) =>
        StartFileCopyMoveAsync(profile, session, capability, sourcePath, destinationDirectoryPath, removeSource, false, cancellationToken);

    public async Task<FileCopyMoveStartTransportResult> StartFileCopyMoveAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string sourcePath,
        string destinationDirectoryPath,
        bool removeSource,
        bool overwrite,
        CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.CopyMove", 3, allowJson: true) ||
            !ValidMutationPath(sourcePath, allowSharedRoot: false) ||
            !ValidMutationPath(destinationDirectoryPath, allowSharedRoot: false))
        {
            return new(FileMutationTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Unsupported,
                DiagnosticTag: "file.copy-move.unsupported");
        }
        if (cancellationToken.IsCancellationRequested)
        {
            return new(FileMutationTransportStatus.CancelledBeforeSubmission,
                DiagnosticTag: "file.copy-move.cancelled-before-submit");
        }
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "3",
            ["method"] = "start",
            ["path"] = JsonSerializer.Serialize(new[] { sourcePath }),
            ["dest_folder_path"] = EncodeParameter(capability, destinationDirectoryPath),
            ["remove_src"] = removeSource ? "true" : "false",
            ["overwrite"] = overwrite ? "true" : "false",
            ["accurate_progress"] = "true",
            ["_sid"] = session.Sid,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            ResolveSafeApiUri(profile, capability.Path))
        { Content = CreateSessionFormContent(values, session) };
        AddMutationRequestHeaders(request, profile, session);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new(FileMutationTransportStatus.CancellationRequestedAfterSubmission,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.copy-move.cancelled-after-submit");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            return new(FileMutationTransportStatus.SubmittedButUnverified,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.copy-move.network-unverified");
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    ErrorCategory: response.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized => MutationErrorCategory.Authentication,
                        HttpStatusCode.Forbidden => MutationErrorCategory.Permission,
                        _ => MutationErrorCategory.Server,
                    },
                    DiagnosticTag: "file.copy-move.http-unverified");
            }
            try
            {
                var envelope = await ReadMutationEnvelopeAsync(response, cancellationToken)
                    .ConfigureAwait(false);
                if (!TryGetNativeBoolean(envelope, "success", out var success))
                    throw new JsonException();
                if (!success)
                {
                    var code = MutationErrorCode(envelope);
                    return new(FileMutationTransportStatus.ConfirmedFailure,
                        ErrorCategory: MutationCategory(code),
                        DiagnosticTag: "file.copy-move.dsm-failure");
                }
                if (envelope["data"] is not JsonObject data ||
                    data["taskid"] is not JsonValue taskNode ||
                    !taskNode.TryGetValue<string>(out var taskId) ||
                    !ValidCopyMoveTaskId(taskId))
                    throw new JsonException();
                return new(FileMutationTransportStatus.ResponseReceived, taskId);
            }
            catch (OperationCanceledException)
            {
                return new(FileMutationTransportStatus.CancellationRequestedAfterSubmission,
                    ErrorCategory: MutationErrorCategory.Network,
                    DiagnosticTag: "file.copy-move.cancelled-after-submit");
            }
            catch (Exception error) when (error is JsonException or IOException or HttpRequestException)
            {
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    ErrorCategory: MutationErrorCategory.Server,
                    DiagnosticTag: "file.copy-move.response-unverified");
            }
        }
    }

    public async Task<FileCopyMoveTaskTransportResult> ReadFileCopyMoveStatusAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string taskId,
        CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.CopyMove", 3, allowJson: true) || !ValidCopyMoveTaskId(taskId))
            return new(FileCopyMoveTaskTransportStatus.Unsupported,
                MutationErrorCategory.Unsupported, "file.copy-move.status-unsupported");
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "3",
            ["method"] = "status",
            ["taskid"] = EncodeParameter(capability, taskId),
            ["_sid"] = session.Sid,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            ResolveSafeApiUri(profile, capability.Path))
        { Content = CreateSessionFormContent(values, session) };
        AddMutationRequestHeaders(request, profile, session);
        using var response = await _http.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new DsmException(UserText.Key("WinSharedf91eef8a1cf7b01c"),
                UserText.Key("WinShared79c4d60046afa3ff"), (int)response.StatusCode,
                response.StatusCode == HttpStatusCode.Unauthorized);
        var envelope = await ReadMutationEnvelopeAsync(response, cancellationToken)
            .ConfigureAwait(false);
        if (!TryGetNativeBoolean(envelope, "success", out var success))
            throw InvalidReadEnvelope();
        if (!success) throw CopyMoveStatusFailure(MutationErrorCode(envelope));
        if (envelope["data"] is not JsonObject data ||
            !TryGetNativeBoolean(data, "finished", out var finished))
            throw InvalidReadEnvelope();
        ValidateOptionalNonNegativeNumber(data, "progress");
        ValidateOptionalTaskTotal(data);
        ValidateOptionalNonNegativeInt64(data, "processed_size");
        return new(finished ? FileCopyMoveTaskTransportStatus.Finished :
            FileCopyMoveTaskTransportStatus.Running);
    }

    public Task<FileRecycleStartTransportResult> StartMoveToRecycleAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string sourcePath,
        CancellationToken cancellationToken = default) =>
        StartFileDeleteCoreAsync(profile, session, capability, sourcePath, recursive: true, cancellationToken);

    public Task<FileRecycleStartTransportResult> StartNonRecursiveFileDeleteAsync(
        NasProfile profile, DsmSession session, ApiCapability capability, string sourcePath,
        CancellationToken cancellationToken = default) =>
        StartFileDeleteCoreAsync(profile, session, capability, sourcePath, recursive: false, cancellationToken);

    private async Task<FileRecycleStartTransportResult> StartFileDeleteCoreAsync(
        NasProfile profile, DsmSession session, ApiCapability capability, string sourcePath, bool recursive,
        CancellationToken cancellationToken)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.Delete", 2, allowJson: true) ||
            !ValidMutationPath(sourcePath, allowSharedRoot: false))
        {
            return new(FileMutationTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Unsupported,
                DiagnosticTag: "file.recycle.move.unsupported");
        }
        if (cancellationToken.IsCancellationRequested)
        {
            return new(FileMutationTransportStatus.CancelledBeforeSubmission,
                DiagnosticTag: "file.recycle.move.cancelled-before-submit");
        }
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "2",
            ["method"] = "start",
            ["path"] = JsonSerializer.Serialize(new[] { sourcePath }),
            ["recursive"] = recursive ? "true" : "false",
            ["accurate_progress"] = "true",
            ["_sid"] = session.Sid,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            ResolveSafeApiUri(profile, capability.Path))
        { Content = CreateSessionFormContent(values, session) };
        AddMutationRequestHeaders(request, profile, session);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new(FileMutationTransportStatus.CancellationRequestedAfterSubmission,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.recycle.move.cancelled-after-submit");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            return new(FileMutationTransportStatus.SubmittedButUnverified,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.recycle.move.network-unverified");
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    ErrorCategory: response.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized => MutationErrorCategory.Authentication,
                        HttpStatusCode.Forbidden => MutationErrorCategory.Permission,
                        _ => MutationErrorCategory.Server,
                    },
                    DiagnosticTag: "file.recycle.move.http-unverified");
            }
            try
            {
                var envelope = await ReadMutationEnvelopeAsync(response, cancellationToken)
                    .ConfigureAwait(false);
                if (!TryGetNativeBoolean(envelope, "success", out var success))
                    throw new JsonException();
                if (!success)
                {
                    var code = MutationErrorCode(envelope);
                    return new(FileMutationTransportStatus.ConfirmedFailure,
                        ErrorCategory: MutationCategory(code),
                        DiagnosticTag: "file.recycle.move.dsm-failure");
                }
                if (envelope["data"] is not JsonObject data ||
                    data["taskid"] is not JsonValue taskNode ||
                    !taskNode.TryGetValue<string>(out var taskId) ||
                    !ValidCopyMoveTaskId(taskId))
                    throw new JsonException();
                return new(FileMutationTransportStatus.ResponseReceived, taskId);
            }
            catch (OperationCanceledException)
            {
                return new(FileMutationTransportStatus.CancellationRequestedAfterSubmission,
                    ErrorCategory: MutationErrorCategory.Network,
                    DiagnosticTag: "file.recycle.move.cancelled-after-submit");
            }
            catch (Exception error) when (error is JsonException or IOException or HttpRequestException)
            {
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    ErrorCategory: MutationErrorCategory.Server,
                    DiagnosticTag: "file.recycle.move.response-unverified");
            }
        }
    }

    public async Task<FileRecycleTaskTransportResult> ReadFileRecycleStatusAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string taskId,
        CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.Delete", 2, allowJson: true) || !ValidCopyMoveTaskId(taskId))
            return new(FileRecycleTaskTransportStatus.Unsupported,
                MutationErrorCategory.Unsupported, "file.recycle.status-unsupported");
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "2",
            ["method"] = "status",
            ["taskid"] = EncodeParameter(capability, taskId),
            ["_sid"] = session.Sid,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            ResolveSafeApiUri(profile, capability.Path))
        { Content = CreateSessionFormContent(values, session) };
        AddMutationRequestHeaders(request, profile, session);
        using var response = await _http.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new DsmException(UserText.Key("WinSharedf91eef8a1cf7b01c"),
                UserText.Key("WinShared79c4d60046afa3ff"), (int)response.StatusCode,
                response.StatusCode == HttpStatusCode.Unauthorized);
        var envelope = await ReadMutationEnvelopeAsync(response, cancellationToken)
            .ConfigureAwait(false);
        if (!TryGetNativeBoolean(envelope, "success", out var success))
            throw InvalidReadEnvelope();
        if (!success) throw CopyMoveStatusFailure(MutationErrorCode(envelope));
        if (envelope["data"] is not JsonObject data ||
            !TryGetNativeBoolean(data, "finished", out var finished))
            throw InvalidReadEnvelope();
        ValidateOptionalNonNegativeNumber(data, "progress");
        ValidateOptionalTaskTotal(data);
        ValidateOptionalNonNegativeInt64(data, "processed_num");
        return new(finished ? FileRecycleTaskTransportStatus.Finished :
            FileRecycleTaskTransportStatus.Running);
    }

    public Task<FileArchiveCompressionStartTransportResult> StartFileArchiveCompressionAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        IReadOnlyList<string> sourcePaths,
        string destinationPath,
        CancellationToken cancellationToken = default) =>
        StartFileArchiveCompressionAsync(profile, session, capability, sourcePaths, destinationPath,
            new FileArchiveCompressionOptions(), cancellationToken);

    public async Task<FileArchiveCompressionStartTransportResult> StartFileArchiveCompressionAsync(
        NasProfile profile, DsmSession session, ApiCapability capability,
        IReadOnlyList<string> sourcePaths, string destinationPath, FileArchiveCompressionOptions options,
        CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.Compress", 3, allowJson: true) ||
            options is null || !options.IsValid ||
            sourcePaths is null || sourcePaths.Count == 0 ||
            sourcePaths.Any(path => !ValidMutationPath(path, allowSharedRoot: false)) ||
            !ValidMutationPath(destinationPath, allowSharedRoot: false))
        {
            return new(FileMutationTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Unsupported,
                DiagnosticTag: "file.archive-compression.unsupported");
        }
        if (cancellationToken.IsCancellationRequested)
        {
            return new(FileMutationTransportStatus.CancelledBeforeSubmission,
                DiagnosticTag: "file.archive-compression.cancelled-before-submit");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "3",
            ["method"] = "start",
            ["path"] = JsonSerializer.Serialize(sourcePaths),
            ["dest_file_path"] = EncodeParameter(capability, destinationPath),
            ["format"] = EncodeParameter(capability, options.FormatValue),
            ["level"] = EncodeParameter(capability, options.LevelValue),
            ["mode"] = EncodeParameter(capability, "add"),
            ["_sid"] = session.Sid,
        };
        if (!string.IsNullOrEmpty(options.Password)) values["password"] = EncodeParameter(capability, options.Password);
        using var request = new HttpRequestMessage(HttpMethod.Post,
            ResolveSafeApiUri(profile, capability.Path))
        { Content = CreateSessionFormContent(values, session) };
        AddMutationRequestHeaders(request, profile, session);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new(FileMutationTransportStatus.CancellationRequestedAfterSubmission,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.archive-compression.cancelled-after-submit");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            return new(FileMutationTransportStatus.SubmittedButUnverified,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.archive-compression.network-unverified");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    ErrorCategory: response.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized => MutationErrorCategory.Authentication,
                        HttpStatusCode.Forbidden => MutationErrorCategory.Permission,
                        _ => MutationErrorCategory.Server,
                    },
                    DiagnosticTag: "file.archive-compression.http-unverified");
            }
            try
            {
                var envelope = await ReadMutationEnvelopeAsync(response, cancellationToken)
                    .ConfigureAwait(false);
                if (!TryGetNativeBoolean(envelope, "success", out var success))
                    throw new JsonException();
                if (!success)
                {
                    var code = MutationErrorCode(envelope);
                    return new(FileMutationTransportStatus.ConfirmedFailure,
                        ErrorCategory: MutationCategory(code),
                        DiagnosticTag: "file.archive-compression.dsm-failure");
                }
                if (envelope["data"] is not JsonObject data ||
                    data["taskid"] is not JsonValue taskNode ||
                    !taskNode.TryGetValue<string>(out var taskId) ||
                    !ValidArchiveCompressionTaskId(taskId))
                    throw new JsonException();
                return new(FileMutationTransportStatus.ResponseReceived, taskId);
            }
            catch (OperationCanceledException)
            {
                return new(FileMutationTransportStatus.CancellationRequestedAfterSubmission,
                    ErrorCategory: MutationErrorCategory.Network,
                    DiagnosticTag: "file.archive-compression.cancelled-after-submit");
            }
            catch (Exception error) when (error is JsonException or IOException or HttpRequestException)
            {
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    ErrorCategory: MutationErrorCategory.Server,
                    DiagnosticTag: "file.archive-compression.response-unverified");
            }
        }
    }

    public async Task<FileArchiveCompressionTaskTransportResult>
        ReadFileArchiveCompressionStatusAsync(
            NasProfile profile,
            DsmSession session,
            ApiCapability capability,
            string taskId,
            CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.Compress", 3, allowJson: true) || !ValidArchiveCompressionTaskId(taskId))
        {
            return new(FileArchiveCompressionTaskTransportStatus.Unsupported,
                MutationErrorCategory.Unsupported,
                "file.archive-compression.status-unsupported");
        }
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "3",
            ["method"] = "status",
            ["taskid"] = EncodeParameter(capability, taskId),
            ["_sid"] = session.Sid,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            ResolveSafeApiUri(profile, capability.Path))
        { Content = CreateSessionFormContent(values, session) };
        AddMutationRequestHeaders(request, profile, session);
        using var response = await _http.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new DsmException(UserText.Key("WinSharedf91eef8a1cf7b01c"),
                UserText.Key("WinShared79c4d60046afa3ff"), (int)response.StatusCode,
                response.StatusCode == HttpStatusCode.Unauthorized);
        var envelope = await ReadMutationEnvelopeAsync(response, cancellationToken)
            .ConfigureAwait(false);
        if (!TryGetNativeBoolean(envelope, "success", out var success))
            throw InvalidReadEnvelope();
        if (!success)
        {
            var code = MutationErrorCode(envelope);
            if (code is 106 or 107 or 119 or 401)
                throw new DsmException(UserText.Key("WinSharedf91eef8a1cf7b01c"),
                    UserText.Key("WinShared79c4d60046afa3ff"), code, true);
            return new(FileArchiveCompressionTaskTransportStatus.ConfirmedFailure,
                MutationCategory(code), "file.archive-compression.status-failure");
        }
        if (envelope["data"] is not JsonObject data ||
            !TryGetNativeBoolean(data, "finished", out var finished))
            throw InvalidReadEnvelope();
        return new(finished ? FileArchiveCompressionTaskTransportStatus.Finished :
            FileArchiveCompressionTaskTransportStatus.Running);
    }

    public async Task<FileArchiveCompressionStopTransportResult> StopFileArchiveCompressionAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string taskId,
        CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.Compress", 3, allowJson: true) || !ValidArchiveCompressionTaskId(taskId))
        {
            return new(FileMutationTransportStatus.Unsupported,
                MutationErrorCategory.Unsupported,
                "file.archive-compression.stop-unsupported");
        }
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "3",
            ["method"] = "stop",
            ["taskid"] = EncodeParameter(capability, taskId),
            ["_sid"] = session.Sid,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            ResolveSafeApiUri(profile, capability.Path))
        { Content = CreateSessionFormContent(values, session) };
        AddMutationRequestHeaders(request, profile, session);
        try
        {
            using var response = await _http.SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    response.StatusCode == HttpStatusCode.Unauthorized
                        ? MutationErrorCategory.Authentication
                        : MutationErrorCategory.Network,
                    "file.archive-compression.stop-unverified");
            var envelope = await ReadMutationEnvelopeAsync(response, cancellationToken)
                .ConfigureAwait(false);
            if (!TryGetNativeBoolean(envelope, "success", out var success))
                throw new JsonException();
            if (success)
                return new(FileMutationTransportStatus.ResponseReceived);
            var code = MutationErrorCode(envelope);
            return new(FileMutationTransportStatus.ConfirmedFailure,
                MutationCategory(code), "file.archive-compression.stop-failure");
        }
        catch (OperationCanceledException)
        {
            return new(FileMutationTransportStatus.SubmittedButUnverified,
                MutationErrorCategory.Network, "file.archive-compression.stop-unverified");
        }
        catch (Exception error) when (error is JsonException or IOException or HttpRequestException)
        {
            return new(FileMutationTransportStatus.SubmittedButUnverified,
                MutationErrorCategory.Network, "file.archive-compression.stop-unverified");
        }
    }

    public Task<IReadOnlyList<FileArchiveExtractionListedItem>>
        ListFileArchiveExtractionItemsAsync(
            NasProfile profile,
            DsmSession session,
            ApiCapability capability,
            string sourcePath,
            CancellationToken cancellationToken = default) =>
        ListFileArchiveExtractionItemsAsync(profile, session, capability, sourcePath, new FileArchiveExtractionOptions(), cancellationToken);

    public async Task<IReadOnlyList<FileArchiveExtractionListedItem>> ListFileArchiveExtractionItemsAsync(
        NasProfile profile, DsmSession session, ApiCapability capability, string sourcePath,
        FileArchiveExtractionOptions options, CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.Extract", 2, allowJson: true) ||
            options is null || !options.IsValid ||
            !ValidMutationPath(sourcePath, allowSharedRoot: false))
            throw new NotSupportedException("file.archive-extraction.list-unsupported");

        var result = new List<FileArchiveExtractionListedItem>();
        var folders = new Queue<(int Id, string Path)>();
        folders.Enqueue((-1, string.Empty));
        var entryIds = new HashSet<int>();
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (folders.TryDequeue(out var folder))
        {
            var offset = 0;
            int? total = null;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var values = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["api"] = capability.Name, ["version"] = "2", ["method"] = "list", ["file_path"] = EncodeParameter(capability, sourcePath),
                    ["item_id"] = folder.Id.ToString(CultureInfo.InvariantCulture),
                    ["offset"] = offset.ToString(CultureInfo.InvariantCulture), ["limit"] = "200",
                    ["sort_by"] = EncodeParameter(capability, "name"), ["sort_direction"] = EncodeParameter(capability, "asc"), ["_sid"] = session.Sid,
                };
                if (!string.IsNullOrEmpty(options.Password)) values["password"] = EncodeParameter(capability, options.Password);
                if (options.Codepage is not null) values["codepage"] = EncodeParameter(capability, options.Codepage);
                using var request = new HttpRequestMessage(HttpMethod.Post, ResolveSafeApiUri(profile, capability.Path))
                { Content = CreateSessionFormContent(values, session) };
                AddMutationRequestHeaders(request, profile, session);
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                    throw new DsmException(UserText.Key("WinSharedf91eef8a1cf7b01c"), UserText.Key("WinShared79c4d60046afa3ff"),
                        (int)response.StatusCode, response.StatusCode == HttpStatusCode.Unauthorized);
                var envelope = await ReadMutationEnvelopeAsync(response, cancellationToken).ConfigureAwait(false);
                if (!TryGetNativeBoolean(envelope, "success", out var success)) throw InvalidReadEnvelope();
                if (!success) throw ArchiveExtractionFailure(MutationErrorCode(envelope));
                if (envelope["data"] is not JsonObject data || data["items"] is not JsonArray items || items.Count > 200)
                    throw InvalidReadEnvelope();
                if (data.ContainsKey("offset") && (!TryGetNativeInt32(data, "offset", out var returnedOffset) || returnedOffset != offset)) throw InvalidReadEnvelope();
                if (data.ContainsKey("total"))
                {
                    if (!TryGetNativeInt32(data, "total", out var returnedTotal) || returnedTotal < 0 || total is { } known && known != returnedTotal) throw InvalidReadEnvelope();
                    total = returnedTotal;
                }
                foreach (var node in items)
                {
                    if (node is not JsonObject item || item["name"] is not JsonValue nameNode ||
                        !nameNode.TryGetValue<string>(out var name) || !ValidMutationName(name) || name.Any(char.IsControl) ||
                        !TryGetNativeBoolean(item, "is_dir", out var isDirectory)) throw InvalidReadEnvelope();
                    var relativePath = folder.Path.Length == 0 ? name : folder.Path + "/" + name;
                    if (!paths.Add(relativePath)) throw InvalidReadEnvelope();
                    if (item.ContainsKey("path"))
                    {
                        if (item["path"] is not JsonValue pathNode || !pathNode.TryGetValue<string>(out var rawPath) ||
                            (isDirectory && rawPath.EndsWith('/') ? rawPath[..^1] : rawPath) != relativePath) throw InvalidReadEnvelope();
                    }
                    long? size = null;
                    if (item.ContainsKey("size"))
                    {
                        if (item["size"] is not JsonValue sizeNode || !sizeNode.TryGetValue<long>(out var bytes) || bytes < 0) throw InvalidReadEnvelope();
                        size = bytes;
                    }
                    var hasId = TryGetNativeInt32(item, "itemid", out var id);
                    var hasAlias = TryGetNativeInt32(item, "item_id", out var alias);
                    if (hasId && hasAlias && id != alias ||
                        item.ContainsKey("itemid") && !hasId || item.ContainsKey("item_id") && !hasAlias)
                        throw InvalidReadEnvelope();
                    int? entryId = hasId ? id : hasAlias ? alias : null;
                    if (entryId is { } presentId && (presentId < 0 || !entryIds.Add(presentId))) throw InvalidReadEnvelope();
                    if (isDirectory)
                    {
                        if (entryId is not { } folderId) throw InvalidReadEnvelope();
                        folders.Enqueue((folderId, relativePath));
                    }
                    result.Add(new FileArchiveExtractionListedItem(name, isDirectory)
                        { Id = entryId, RelativePath = relativePath, Size = size });
                }
                offset = checked(offset + items.Count);
                if (total is { } expected)
                {
                    if (offset > expected || items.Count == 0 && offset < expected) throw InvalidReadEnvelope();
                    if (offset == expected) break;
                }
                else if (items.Count < 200) break;
            }
        }
        return result;
    }

    public Task<FileArchiveExtractionStartTransportResult>
        StartFileArchiveExtractionAsync(
            NasProfile profile,
            DsmSession session,
            ApiCapability capability,
            string sourcePath,
            string destinationFolder,
            CancellationToken cancellationToken = default) =>
        StartFileArchiveExtractionAsync(profile, session, capability, sourcePath, destinationFolder, new FileArchiveExtractionOptions(), cancellationToken);

    public async Task<FileArchiveExtractionStartTransportResult> StartFileArchiveExtractionAsync(
        NasProfile profile, DsmSession session, ApiCapability capability, string sourcePath, string destinationFolder,
        FileArchiveExtractionOptions options, CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.Extract", 2, allowJson: true) ||
            options is null || !options.IsValid ||
            !ValidMutationPath(sourcePath, allowSharedRoot: false) ||
            !ValidMutationPath(destinationFolder, allowSharedRoot: false))
        {
            return new(FileMutationTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Unsupported,
                DiagnosticTag: "file.archive-extraction.unsupported");
        }
        if (cancellationToken.IsCancellationRequested)
        {
            return new(FileMutationTransportStatus.CancelledBeforeSubmission,
                DiagnosticTag: "file.archive-extraction.cancelled-before-submit");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "2",
            ["method"] = "start",
            ["file_path"] = EncodeParameter(capability, sourcePath),
            ["dest_folder_path"] = EncodeParameter(capability, destinationFolder),
            ["overwrite"] = options.Overwrite ? "true" : "false",
            ["keep_dir"] = options.KeepDirectoryStructure ? "true" : "false",
            ["create_subfolder"] = options.CreateSubfolder ? "true" : "false",
            ["_sid"] = session.Sid,
        };
        if (!string.IsNullOrEmpty(options.Password)) values["password"] = EncodeParameter(capability, options.Password);
        if (options.Codepage is not null) values["codepage"] = EncodeParameter(capability, options.Codepage);
        if (options.SelectedItems is { } selected)
            values["item_id"] = EncodeParameter(capability, string.Join(",", selected.Select(item => item.Id!.Value.ToString(CultureInfo.InvariantCulture))));
        using var request = new HttpRequestMessage(HttpMethod.Post,
            ResolveSafeApiUri(profile, capability.Path))
        { Content = CreateSessionFormContent(values, session) };
        AddMutationRequestHeaders(request, profile, session);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new(FileMutationTransportStatus.CancellationRequestedAfterSubmission,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.archive-extraction.cancelled-after-submit");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            return new(FileMutationTransportStatus.SubmittedButUnverified,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.archive-extraction.network-unverified");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    ErrorCategory: response.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized => MutationErrorCategory.Authentication,
                        HttpStatusCode.Forbidden => MutationErrorCategory.Permission,
                        _ => MutationErrorCategory.Server,
                    },
                    DiagnosticTag: "file.archive-extraction.http-unverified");
            }
            try
            {
                var envelope = await ReadMutationEnvelopeAsync(response, cancellationToken)
                    .ConfigureAwait(false);
                if (!TryGetNativeBoolean(envelope, "success", out var success))
                    throw new JsonException();
                if (!success)
                {
                    var code = MutationErrorCode(envelope);
                    return new(FileMutationTransportStatus.ConfirmedFailure,
                        ErrorCategory: MutationCategory(code),
                        DiagnosticTag: "file.archive-extraction.dsm-failure");
                }
                if (envelope["data"] is not JsonObject data ||
                    data["taskid"] is not JsonValue taskNode ||
                    !taskNode.TryGetValue<string>(out var taskId) ||
                    !ValidArchiveCompressionTaskId(taskId))
                    throw new JsonException();
                return new(FileMutationTransportStatus.ResponseReceived, taskId);
            }
            catch (OperationCanceledException)
            {
                return new(FileMutationTransportStatus.CancellationRequestedAfterSubmission,
                    ErrorCategory: MutationErrorCategory.Network,
                    DiagnosticTag: "file.archive-extraction.cancelled-after-submit");
            }
            catch (Exception error) when (error is JsonException or IOException or HttpRequestException)
            {
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    ErrorCategory: MutationErrorCategory.Server,
                    DiagnosticTag: "file.archive-extraction.response-unverified");
            }
        }
    }

    public async Task<FileArchiveExtractionTaskTransportResult>
        ReadFileArchiveExtractionStatusAsync(
            NasProfile profile,
            DsmSession session,
            ApiCapability capability,
            string taskId,
            CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.Extract", 2, allowJson: true) || !ValidArchiveCompressionTaskId(taskId))
        {
            return new(FileArchiveExtractionTaskTransportStatus.Unsupported,
                MutationErrorCategory.Unsupported,
                "file.archive-extraction.status-unsupported");
        }
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "2",
            ["method"] = "status",
            ["taskid"] = EncodeParameter(capability, taskId),
            ["_sid"] = session.Sid,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            ResolveSafeApiUri(profile, capability.Path))
        { Content = CreateSessionFormContent(values, session) };
        AddMutationRequestHeaders(request, profile, session);
        using var response = await _http.SendAsync(request,
            HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new DsmException(UserText.Key("WinSharedf91eef8a1cf7b01c"),
                UserText.Key("WinShared79c4d60046afa3ff"), (int)response.StatusCode,
                response.StatusCode == HttpStatusCode.Unauthorized);
        var envelope = await ReadMutationEnvelopeAsync(response, cancellationToken)
            .ConfigureAwait(false);
        if (!TryGetNativeBoolean(envelope, "success", out var success))
            throw InvalidReadEnvelope();
        if (!success)
        {
            var code = MutationErrorCode(envelope);
            if (code is 106 or 107 or 119 or 401)
                throw ArchiveExtractionFailure(code);
            return new(FileArchiveExtractionTaskTransportStatus.ConfirmedFailure,
                MutationCategory(code), "file.archive-extraction.status-failure");
        }
        if (envelope["data"] is not JsonObject data ||
            !TryGetNativeBoolean(data, "finished", out var finished))
            throw InvalidReadEnvelope();
        return new(finished ? FileArchiveExtractionTaskTransportStatus.Finished :
            FileArchiveExtractionTaskTransportStatus.Running);
    }

    public async Task<FileArchiveExtractionStopTransportResult>
        StopFileArchiveExtractionAsync(
            NasProfile profile,
            DsmSession session,
            ApiCapability capability,
            string taskId,
            CancellationToken cancellationToken = default)
    {
        if (!ValidMutationCapability(profile, session, capability,
                "SYNO.FileStation.Extract", 2, allowJson: true) || !ValidArchiveCompressionTaskId(taskId))
        {
            return new(FileMutationTransportStatus.Unsupported,
                MutationErrorCategory.Unsupported,
                "file.archive-extraction.stop-unsupported");
        }
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "2",
            ["method"] = "stop",
            ["taskid"] = EncodeParameter(capability, taskId),
            ["_sid"] = session.Sid,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            ResolveSafeApiUri(profile, capability.Path))
        { Content = CreateSessionFormContent(values, session) };
        AddMutationRequestHeaders(request, profile, session);
        try
        {
            using var response = await _http.SendAsync(request,
                HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    response.StatusCode == HttpStatusCode.Unauthorized
                        ? MutationErrorCategory.Authentication
                        : MutationErrorCategory.Network,
                    "file.archive-extraction.stop-unverified");
            var envelope = await ReadMutationEnvelopeAsync(response, cancellationToken)
                .ConfigureAwait(false);
            if (!TryGetNativeBoolean(envelope, "success", out var success))
                throw new JsonException();
            if (success)
                return new(FileMutationTransportStatus.ResponseReceived);
            var code = MutationErrorCode(envelope);
            return new(FileMutationTransportStatus.ConfirmedFailure,
                MutationCategory(code), "file.archive-extraction.stop-failure");
        }
        catch (OperationCanceledException)
        {
            return new(FileMutationTransportStatus.SubmittedButUnverified,
                MutationErrorCategory.Network, "file.archive-extraction.stop-unverified");
        }
        catch (Exception error) when (error is JsonException or IOException or HttpRequestException)
        {
            return new(FileMutationTransportStatus.SubmittedButUnverified,
                MutationErrorCategory.Network, "file.archive-extraction.stop-unverified");
        }
    }

    private static DsmException ArchiveExtractionFailure(int? code) => new(
        UserText.Key("WinSharedf91eef8a1cf7b01c"),
        UserText.Key("WinShared79c4d60046afa3ff"),
        code,
        code is 106 or 107 or 119 or 401);

    private static bool ValidCopyMoveTaskId(string? taskId) =>
        !string.IsNullOrWhiteSpace(taskId) && taskId == taskId.Trim() &&
        taskId.Length <= 256 && taskId.IndexOfAny(['\r', '\n', '\0']) < 0;

    private static bool ValidArchiveCompressionTaskId(string? taskId) =>
        !string.IsNullOrWhiteSpace(taskId) && taskId == taskId.Trim() &&
        taskId.Length <= 256 && taskId.All(character =>
            character is >= 'a' and <= 'z' or
                >= 'A' and <= 'Z' or
                >= '0' and <= '9' or '_' or '-' or '.');

    private static void ValidateOptionalTaskTotal(JsonObject data)
    {
        // 官方 CopyMove/Delete 在统计期间返回 -1，其他负值或非整数仍拒绝。
        if (data["total"] is not null && (data["total"] is not JsonValue value ||
            !value.TryGetValue<long>(out var total) || total < -1)) throw InvalidReadEnvelope();
    }

    private static void ValidateOptionalNonNegativeInt64(JsonObject data, string key)
    {
        if (data[key] is null) return;
        if (data[key] is not JsonValue value || !value.TryGetValue<long>(out var result) || result < 0)
            throw InvalidReadEnvelope();
    }

    private static void ValidateOptionalNonNegativeNumber(JsonObject data, string key)
    {
        if (data[key] is null) return;
        if (data[key] is not JsonValue value ||
            !(value.TryGetValue<long>(out var integer) && integer >= 0) &&
            !(value.TryGetValue<double>(out var number) && double.IsFinite(number) && number >= 0))
            throw InvalidReadEnvelope();
    }

    private static DsmException CopyMoveStatusFailure(int code) => new(
        UserText.Key("WinShared0addf7c060c570ce"),
        UserText.Key("WinShared5448ceb91a80e260"),
        code,
        code is 106 or 107 or 119 or 401);

    private static void AddMutationRequestHeaders(HttpRequestMessage request,
        NasProfile profile, DsmSession session)
    {
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("LanStash-Windows/0.1");
        request.Headers.TryAddWithoutValidation("Cookie", $"id={session.Sid}");
        if (!string.IsNullOrWhiteSpace(session.SynoToken))
            request.Headers.TryAddWithoutValidation("X-SYNO-TOKEN", session.SynoToken);
        SetNasConnectionContext(request, profile);
    }

    private async Task<FileMutationTransportResult> SendFileMutationFormAsync(
        NasProfile profile, DsmSession session, ApiCapability capability, int version,
        string method, IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken, bool permissionProbe)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return new(FileMutationTransportStatus.CancelledBeforeSubmission,
                DiagnosticTag: "file.mutation.cancelled-before-submit");
        }
        var values = new Dictionary<string, string>(parameters, StringComparer.Ordinal)
        {
            ["api"] = capability.Name, ["version"] = version.ToString(
                System.Globalization.CultureInfo.InvariantCulture),
            ["method"] = method, ["_sid"] = session.Sid,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post,
            ResolveSafeApiUri(profile, capability.Path))
        { Content = CreateSessionFormContent(values, session) };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("LanStash-Windows/0.1");
        request.Headers.TryAddWithoutValidation("Cookie", $"id={session.Sid}");
        if (!string.IsNullOrWhiteSpace(session.SynoToken))
            request.Headers.TryAddWithoutValidation("X-SYNO-TOKEN", session.SynoToken);
        SetNasConnectionContext(request, profile);
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new(FileMutationTransportStatus.CancellationRequestedAfterSubmission,
                MutationErrorCategory.Network, "file.mutation.cancelled-after-submit");
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            return new(FileMutationTransportStatus.SubmittedButUnverified,
                MutationErrorCategory.Network, "file.mutation.network-unverified");
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var category = response.StatusCode switch
                {
                    System.Net.HttpStatusCode.Unauthorized => MutationErrorCategory.Authentication,
                    System.Net.HttpStatusCode.Forbidden => MutationErrorCategory.Permission,
                    _ => MutationErrorCategory.Server,
                };
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    category, "file.mutation.http-unverified");
            }
            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken)
                    .ConfigureAwait(false);
                var envelope = await JsonNode.ParseAsync(stream, cancellationToken: cancellationToken)
                    .ConfigureAwait(false) as JsonObject;
                if (envelope is null || !TryGetNativeBoolean(envelope, "success", out var success))
                    return new(FileMutationTransportStatus.SubmittedButUnverified,
                        MutationErrorCategory.Server, "file.mutation.response-unverified");
                if (success) return new(FileMutationTransportStatus.ResponseReceived);
                if (envelope["error"] is not JsonObject error ||
                    !TryGetNativeInt32(error, "code", out var code) || code < 0)
                    return new(FileMutationTransportStatus.SubmittedButUnverified,
                        MutationErrorCategory.Server, "file.mutation.response-unverified");
                var category = code switch
                {
                    105 => MutationErrorCategory.Permission,
                    106 or 107 or 119 or 401 => MutationErrorCategory.Authentication,
                    _ => MutationErrorCategory.Server,
                };
                return new(FileMutationTransportStatus.ConfirmedFailure, category,
                    permissionProbe ? "file.mutation.permission-denied" : "file.mutation.dsm-failure");
            }
            catch (OperationCanceledException)
            {
                return new(FileMutationTransportStatus.CancellationRequestedAfterSubmission,
                    MutationErrorCategory.Network, "file.mutation.cancelled-after-submit");
            }
            catch (Exception error) when (error is JsonException or IOException or HttpRequestException)
            {
                return new(FileMutationTransportStatus.SubmittedButUnverified,
                    MutationErrorCategory.Server, "file.mutation.response-unverified");
            }
        }
    }

    private bool ValidMutationCapability(NasProfile profile, DsmSession session,
        ApiCapability capability, string name, int version, bool allowJson = false) =>
        profile.Id == session.ProfileId && !string.IsNullOrWhiteSpace(session.Sid) &&
        string.Equals(capability.Name, name, StringComparison.Ordinal) &&
        version >= capability.MinVersion && version <= capability.MaxVersion &&
        (string.Equals(capability.RequestFormat, "FORM", StringComparison.OrdinalIgnoreCase) ||
            allowJson && string.Equals(capability.RequestFormat, "JSON", StringComparison.OrdinalIgnoreCase)) &&
        IsSafeWebApiPath(capability.Path);

    private static bool ValidMutationName(string value) =>
        !string.IsNullOrWhiteSpace(value) && value == value.Trim() && value is not ("." or "..") &&
        value.IndexOfAny(['/', '\\', '\r', '\n', '\0']) < 0;

    private static bool ValidMutationPath(string value, bool allowSharedRoot) =>
        !string.IsNullOrWhiteSpace(value) && value.StartsWith('/') &&
        (allowSharedRoot || value != "/") && !value.EndsWith('/') &&
        !value.Contains("//", StringComparison.Ordinal) && !value.Contains('\\') &&
        value.IndexOfAny(['\r', '\n', '\0']) < 0 &&
        !value.Split('/').Any(segment => segment is "." or "..");

    private static void SetNasConnectionContext(
        HttpRequestMessage request,
        NasProfile profile) =>
        WindowsCertificateTrustHandler.SetConnectionContext(
            request,
            profile.Id,
            DsmConnectionSource.DirectAddress);

    private static bool IsReservedReadParameter(string name) =>
        name.Equals("api", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("version", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("method", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("cookie", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("did", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("password", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("passwd", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("token", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("_syno_token", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("credential", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("authorization", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("otp", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("otp_code", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("device_id", StringComparison.OrdinalIgnoreCase) ||
        IsAuthenticationParameter(name);

    private Uri ResolveSafeApiUri(NasProfile profile, string path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            Uri.TryCreate(path, UriKind.Absolute, out _) ||
            path.StartsWith("//", StringComparison.Ordinal) ||
            path.StartsWith('\\') ||
            path.Contains('\\') ||
            path.Contains('%') ||
            path.Contains("//", StringComparison.Ordinal) ||
            path.Contains('?') ||
            path.Contains('#'))
        {
            throw new ArgumentException("The API capability path is invalid.", nameof(path));
        }
        var trimmed = path.TrimStart('/');
        var segments = trimmed.Split('/');
        if (segments.Length == 0 || segments.Any(segment => segment is "." or ".."))
        {
            throw new ArgumentException("The API capability path is invalid.", nameof(path));
        }
        var relative = trimmed.StartsWith("webapi/", StringComparison.OrdinalIgnoreCase)
            ? $"/{trimmed}"
            : $"/webapi/{trimmed}";
        var baseUri = GetBaseUri(profile);
        var requestUri = new Uri(baseUri, relative);
        if (!string.Equals(requestUri.Scheme, baseUri.Scheme, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(requestUri.Host, baseUri.Host, StringComparison.OrdinalIgnoreCase) ||
            requestUri.Port != baseUri.Port ||
            !string.IsNullOrEmpty(requestUri.UserInfo))
        {
            throw new ArgumentException("The API capability path changes the NAS authority.", nameof(path));
        }
        return requestUri;
    }

    public async Task<byte[]> ReadFileRangeAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string remotePath,
        long offset,
        long length,
        CancellationToken cancellationToken = default)
    {
        var result = await ReadFileRangeResultAsync(
            profile,
            session,
            capability,
            remotePath,
            offset,
            length,
            expectedContentVersion: null,
            expectedTotalLength: null,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (result.RequestedStart != 0 || result.RequestedLength != result.TotalLength)
        {
            throw new FileRangeContractException(
                FileRangeContractFailure.UnsafeSegmentedRead,
                "The byte-array compatibility API cannot prove consistency across multiple ranges.",
                result.StatusCode);
        }
        return result.Bytes;
    }

    public async Task<FileRangeReadResult> ReadFileRangeResultAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string remotePath,
        long offset,
        long length,
        string? expectedContentVersion = null,
        long? expectedTotalLength = null,
        CancellationToken cancellationToken = default)
    {
        if (offset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(offset));
        }
        if (length <= 0 || length > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(length));
        }
        var requestedEnd = length - 1 > long.MaxValue - offset
            ? throw new ArgumentOutOfRangeException(
                nameof(length),
                "The requested byte range exceeds the supported offset range.")
            : offset + length - 1;
        if (expectedTotalLength is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(expectedTotalLength));
        }
        if (expectedTotalLength is { } knownTotalLength &&
            (offset >= knownTotalLength || length > knownTotalLength - offset))
        {
            throw new ArgumentOutOfRangeException(
                nameof(length),
                "The requested byte range exceeds the expected total length.");
        }

        EntityTagHeaderValue? expectedEntityTag = null;
        if (expectedContentVersion is not null &&
            (!EntityTagHeaderValue.TryParse(expectedContentVersion, out expectedEntityTag) ||
             expectedEntityTag is null ||
             expectedEntityTag.IsWeak))
        {
            throw new ArgumentException(
                "Expected content version must be a strong HTTP entity tag.",
                nameof(expectedContentVersion));
        }

        if (profile.Id != session.ProfileId || string.IsNullOrWhiteSpace(session.Sid) ||
            session.Sid.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is ';' or ',') ||
            session.SynoToken?.Any(char.IsControl) == true)
            throw new ArgumentException("file.range.invalid-session");
        if (capability.Name != "SYNO.FileStation.Download" || capability.MinVersion > 2 || capability.MaxVersion < 2)
            throw new NotSupportedException("file.range.unsupported-version");
        var endpoint = ResolveSafeApiUri(profile, capability.Path);
        var parameters = new Dictionary<string, string>
        {
            ["api"] = capability.Name,
            ["version"] = "2",
            ["method"] = "download",
            ["path"] = JsonSerializer.Serialize(new[] { remotePath }),
            ["mode"] = EncodeParameter(capability, "download"),
        };
        var query = string.Join(
            "&",
            parameters.Select(pair =>
                $"{Uri.EscapeDataString(pair.Key)}={Uri.EscapeDataString(pair.Value)}"));
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new UriBuilder(endpoint) { Query = query }.Uri);
        request.Headers.Add("Cookie", $"id={session.Sid}");
        request.Headers.Range = new RangeHeaderValue(offset, requestedEnd);
        request.Headers.UserAgent.ParseAdd("LanStash-Windows/0.1");
        if (expectedEntityTag is not null)
        {
            request.Headers.IfMatch.Add(expectedEntityTag);
        }
        if (!string.IsNullOrWhiteSpace(session.SynoToken))
        {
            request.Headers.TryAddWithoutValidation("X-SYNO-TOKEN", session.SynoToken);
        }
        SetNasConnectionContext(request, profile);
        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);

        if (response.StatusCode != HttpStatusCode.PartialContent)
        {
            var failure = expectedEntityTag is not null &&
                          response.StatusCode == HttpStatusCode.PreconditionFailed
                ? FileRangeContractFailure.ContentVersionMismatch
                : FileRangeContractFailure.UnexpectedStatus;
            throw new FileRangeContractException(
                failure,
                $"Expected HTTP 206 for a range response, received {(int)response.StatusCode}.",
                (int)response.StatusCode);
        }

        var contentRange = response.Content.Headers.ContentRange;
        if (contentRange is null ||
            !string.Equals(contentRange.Unit, "bytes", StringComparison.OrdinalIgnoreCase) ||
            !contentRange.HasRange ||
            !contentRange.HasLength)
        {
            throw new FileRangeContractException(
                FileRangeContractFailure.MissingContentRange,
                "The 206 response does not include a complete byte Content-Range header.",
                (int)response.StatusCode);
        }

        var responseStart = contentRange.From!.Value;
        var responseEnd = contentRange.To!.Value;
        var totalLength = contentRange.Length!.Value;
        if (responseStart != offset)
        {
            throw new FileRangeContractException(
                FileRangeContractFailure.UnexpectedRangeStart,
                $"Expected range start {offset}, received {responseStart}.",
                (int)response.StatusCode);
        }

        var responseLength = checked(responseEnd - responseStart + 1);
        if (responseLength != length)
        {
            throw new FileRangeContractException(
                FileRangeContractFailure.UnexpectedRangeLength,
                $"Expected range length {length}, received {responseLength}.",
                (int)response.StatusCode);
        }
        if (totalLength <= responseEnd ||
            expectedTotalLength is not null && totalLength != expectedTotalLength.Value)
        {
            throw new FileRangeContractException(
                FileRangeContractFailure.UnexpectedTotalLength,
                expectedTotalLength is null
                    ? $"Content-Range total length {totalLength} does not contain byte {responseEnd}."
                    : $"Expected total length {expectedTotalLength.Value}, received {totalLength}.",
                (int)response.StatusCode);
        }
        if (response.Content.Headers.ContentLength is { } contentLength &&
            contentLength != responseLength)
        {
            throw new FileRangeContractException(
                FileRangeContractFailure.UnexpectedContentLength,
                $"Content-Length {contentLength} does not match range length {responseLength}.",
                (int)response.StatusCode);
        }

        var responseEntityTag = response.Headers.ETag;
        if (expectedEntityTag is not null && responseEntityTag?.IsWeak == true)
        {
            throw new FileRangeContractException(
                FileRangeContractFailure.ContentVersionMismatch,
                "The response returned a weak content version where a strong version was required.",
                (int)response.StatusCode);
        }
        if (responseEntityTag?.IsWeak == true)
        {
            responseEntityTag = null;
        }
        if (expectedEntityTag is not null &&
            responseEntityTag is not null &&
            !string.Equals(
                responseEntityTag.Tag,
                expectedEntityTag.Tag,
                StringComparison.Ordinal))
        {
            throw new FileRangeContractException(
                FileRangeContractFailure.ContentVersionMismatch,
                "The response content version differs from the requested version.",
                (int)response.StatusCode);
        }

        await using var source = await response.Content.ReadAsStreamAsync(
            cancellationToken).ConfigureAwait(false);
        var bytes = new byte[checked((int)responseLength)];
        var actualByteCount = 0;
        while (actualByteCount < bytes.Length)
        {
            var read = await source.ReadAsync(
                bytes.AsMemory(actualByteCount),
                cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new FileRangeContractException(
                    FileRangeContractFailure.UnexpectedBodyLength,
                    $"Expected {responseLength} response bytes, received {actualByteCount}.",
                    (int)response.StatusCode);
            }
            actualByteCount += read;
        }
        var trailingByte = new byte[1];
        if (await source.ReadAsync(trailingByte, cancellationToken).ConfigureAwait(false) != 0)
        {
            throw new FileRangeContractException(
                FileRangeContractFailure.UnexpectedBodyLength,
                $"The response body contains more than the expected {responseLength} bytes.",
                (int)response.StatusCode);
        }

        var serverContentVersion = responseEntityTag?.Tag ?? expectedEntityTag?.Tag;
        return new FileRangeReadResult(
            (int)response.StatusCode,
            offset,
            length,
            responseStart,
            responseLength,
            totalLength,
            actualByteCount,
            bytes,
            serverContentVersion,
            serverContentVersion is not null);
    }

    public async Task<FileUploadTransportResult> UploadFileAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        FileUploadRequest upload,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (profile.Id != session.ProfileId ||
            string.IsNullOrWhiteSpace(session.Sid) ||
            !string.Equals(
                capability.Name,
                "SYNO.FileStation.Upload",
                StringComparison.Ordinal) ||
            capability.MinVersion > 2 ||
            capability.MaxVersion < 2 ||
            !(string.Equals(capability.RequestFormat, "MULTIPART", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(capability.RequestFormat, "JSON", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(capability.RequestFormat, "FORM", StringComparison.OrdinalIgnoreCase)) ||
            !IsSafeWebApiPath(capability.Path))
        {
            return new FileUploadTransportResult(
                FileUploadTransportStatus.Unsupported,
                MutationErrorCategory.Unsupported,
                "file.upload.unsupported");
        }

        var boundary = $"LanStash-{Guid.NewGuid():N}";
        var fields = new List<KeyValuePair<string, string>>
        {
            new("api", capability.Name),
            new("version", capability.SelectVersion(2).ToString(
                System.Globalization.CultureInfo.InvariantCulture)),
            new("method", "upload"),
            new("_sid", session.Sid),
            new("path", upload.FolderPath),
            new("create_parents", "false"),
            new("overwrite", upload.Overwrite ? "true" : "false"),
        };
        if (!string.IsNullOrWhiteSpace(session.SynoToken)) fields.Add(new("SynoToken", session.SynoToken));
        using var content = new ExactLengthMultipartUploadContent(
            boundary,
            fields,
            upload.FileName,
            upload.Content,
            upload.Length,
            progress);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(
                GetBaseUri(profile),
                capability.Path.StartsWith('/')
                    ? capability.Path
                    : $"/webapi/{capability.Path}"))
        {
            Content = content,
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("LanStash-Windows/0.1");
        request.Headers.TryAddWithoutValidation("Cookie", $"id={session.Sid}");
        if (!string.IsNullOrWhiteSpace(session.SynoToken))
        {
            request.Headers.TryAddWithoutValidation("X-SYNO-TOKEN", session.SynoToken);
        }

        SetNasConnectionContext(request, profile);
        if (cancellationToken.IsCancellationRequested)
        {
            return new FileUploadTransportResult(
                FileUploadTransportStatus.CancelledBeforeSubmission);
        }

        HttpResponseMessage response;
        try
        {
            // 调用 SendAsync 是上传的提交边界；跨过此点后任何不确定结果都禁止重放。
            response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new FileUploadTransportResult(
                FileUploadTransportStatus.CancellationRequestedAfterSubmission,
                MutationErrorCategory.Network,
                "file.upload.cancelled-after-submit");
        }
        catch (HttpRequestException)
        {
            return new FileUploadTransportResult(
                FileUploadTransportStatus.SubmittedButUnverified,
                MutationErrorCategory.Network,
                "file.upload.network-unverified");
        }
        catch (IOException)
        {
            return new FileUploadTransportResult(
                FileUploadTransportStatus.SubmittedButUnverified,
                MutationErrorCategory.Network,
                "file.upload.stream-unverified");
        }
        catch (InvalidOperationException)
        {
            return new FileUploadTransportResult(
                FileUploadTransportStatus.SubmittedButUnverified,
                MutationErrorCategory.Network,
                "file.upload.replay-blocked");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return new FileUploadTransportResult(
                    FileUploadTransportStatus.SubmittedButUnverified,
                    response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                        ? MutationErrorCategory.Authentication
                        : MutationErrorCategory.Server,
                    "file.upload.http-unverified");
            }

            JsonObject? envelope;
            try
            {
                await using var responseStream = await response.Content
                    .ReadAsStreamAsync(cancellationToken)
                    .ConfigureAwait(false);
                envelope = await JsonNode.ParseAsync(
                    responseStream,
                    cancellationToken: cancellationToken).ConfigureAwait(false) as JsonObject;
            }
            catch (OperationCanceledException)
            {
                return new FileUploadTransportResult(
                    FileUploadTransportStatus.CancellationRequestedAfterSubmission,
                    MutationErrorCategory.Network,
                    "file.upload.cancelled-after-submit");
            }
            catch (JsonException)
            {
                return new FileUploadTransportResult(
                    FileUploadTransportStatus.SubmittedButUnverified,
                    MutationErrorCategory.Server,
                    "file.upload.response-unverified");
            }
            catch (HttpRequestException)
            {
                return new FileUploadTransportResult(
                    FileUploadTransportStatus.SubmittedButUnverified,
                    MutationErrorCategory.Network,
                    "file.upload.response-unverified");
            }
            catch (IOException)
            {
                return new FileUploadTransportResult(
                    FileUploadTransportStatus.SubmittedButUnverified,
                    MutationErrorCategory.Network,
                    "file.upload.response-unverified");
            }

            if (envelope is null)
            {
                return new FileUploadTransportResult(
                    FileUploadTransportStatus.SubmittedButUnverified,
                    MutationErrorCategory.Server,
                    "file.upload.response-unverified");
            }
            try
            {
                if (envelope["success"]?.GetValue<bool>() == true)
                {
                    return new FileUploadTransportResult(FileUploadTransportStatus.Accepted);
                }
                if (envelope["success"]?.GetValue<bool>() == false)
                {
                    var code = envelope["error"]?["code"]?.GetValue<int>();
                    return ConfirmedUploadFailure(code);
                }
            }
            catch (InvalidOperationException)
            {
                // 响应形状不符合公开 envelope，提交结果保持未知。
            }

            return new FileUploadTransportResult(
                FileUploadTransportStatus.SubmittedButUnverified,
                MutationErrorCategory.Server,
                "file.upload.response-unverified");
        }
    }

    public async Task<DownloadTaskFileCreateTransportResult> CreateDownloadTaskFromFileAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        DownloadTaskFileCreateRequest upload,
        IProgress<long>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var requiredVersion = upload.Destination is null ? 1 : 2;
        if (!string.Equals(
                capability.Name,
                "SYNO.DownloadStation.Task",
                StringComparison.Ordinal) ||
            capability.MinVersion > requiredVersion ||
            capability.MaxVersion < requiredVersion ||
            !string.Equals(capability.RequestFormat, "FORM", StringComparison.OrdinalIgnoreCase) ||
            !IsSafeWebApiPath(capability.Path) ||
            profile.Id != session.ProfileId ||
            upload.ProfileId != profile.Id)
        {
            return new DownloadTaskFileCreateTransportResult(
                DownloadTaskFileCreateTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Unsupported,
                DiagnosticTag: "download-station.create.file.unsupported");
        }

        var fields = new List<KeyValuePair<string, string>>
        {
            new("api", capability.Name),
            new("version", requiredVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("method", "create"),
            new("_sid", session.Sid),
        };
        if (!string.IsNullOrWhiteSpace(session.SynoToken)) fields.Add(new("SynoToken", session.SynoToken));
        if (upload.Destination is not null)
        {
            fields.Add(new("destination", upload.Destination));
        }
        if (upload.UnzipPassword is not null) fields.Add(new("unzip_password", upload.UnzipPassword));

        var boundary = $"LanStashDownload-{Guid.NewGuid():N}";
        Uri requestUri;
        try { requestUri = ResolveSafeApiUri(profile, capability.Path); }
        catch (Exception error) when (error is ArgumentException or DsmException)
        {
            return new DownloadTaskFileCreateTransportResult(DownloadTaskFileCreateTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Validation, DiagnosticTag: "download-station.create.file.invalid-path");
        }
        using var content = new ExactLengthMultipartUploadContent(
            boundary,
            fields,
            upload.FileName,
            upload.Content,
            upload.Length,
            progress);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            requestUri)
        {
            Content = content,
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("LanStash-Windows/0.1");
        request.Headers.TryAddWithoutValidation("Cookie", $"id={session.Sid}");
        if (!string.IsNullOrWhiteSpace(session.SynoToken))
        {
            request.Headers.TryAddWithoutValidation("X-SYNO-TOKEN", session.SynoToken);
        }

        SetNasConnectionContext(request, profile);
        if (cancellationToken.IsCancellationRequested)
        {
            return new DownloadTaskFileCreateTransportResult(
                DownloadTaskFileCreateTransportStatus.CancelledBeforeSubmission,
                DiagnosticTag: "download-station.create.file.cancelled-before-submit");
        }

        HttpResponseMessage response;
        try
        {
            // SendAsync 是任务文件创建的唯一提交边界；跨过此点后任何不确定结果都禁止重放。
            response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new DownloadTaskFileCreateTransportResult(
                DownloadTaskFileCreateTransportStatus.CancellationRequestedAfterSubmission,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "download-station.create.file.cancelled-after-submit");
        }
        catch (Exception error) when (
            error is HttpRequestException or IOException or InvalidOperationException)
        {
            return new DownloadTaskFileCreateTransportResult(
                DownloadTaskFileCreateTransportStatus.SubmittedButUnverified,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "download-station.create.file.network-unverified");
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                return new DownloadTaskFileCreateTransportResult(
                    DownloadTaskFileCreateTransportStatus.SubmittedButUnverified,
                    ErrorCategory: response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                        ? MutationErrorCategory.Authentication
                        : MutationErrorCategory.Server,
                    DiagnosticTag: "download-station.create.file.http-unverified");
            }

            JsonObject? envelope;
            try
            {
                await using var responseStream = await response.Content
                    .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                envelope = await JsonNode.ParseAsync(
                    responseStream,
                    cancellationToken: cancellationToken).ConfigureAwait(false) as JsonObject;
            }
            catch (OperationCanceledException)
            {
                return new DownloadTaskFileCreateTransportResult(
                    DownloadTaskFileCreateTransportStatus.CancellationRequestedAfterSubmission,
                    ErrorCategory: MutationErrorCategory.Network,
                    DiagnosticTag: "download-station.create.file.cancelled-after-submit");
            }
            catch (Exception error) when (
                error is JsonException or HttpRequestException or IOException)
            {
                return new DownloadTaskFileCreateTransportResult(
                    DownloadTaskFileCreateTransportStatus.SubmittedButUnverified,
                    ErrorCategory: MutationErrorCategory.Server,
                    DiagnosticTag: "download-station.create.file.response-unverified");
            }

            var success = StrictNativeBool(envelope, "success");
            if (success == true)
            {
                var taskId = StableJsonString(
                    envelope?["data"]?["taskid"] ??
                    envelope?["data"]?["task_id"] ??
                    envelope?["data"]?["taskId"] ??
                    envelope?["data"]?["id"]);
                return new DownloadTaskFileCreateTransportResult(
                    DownloadTaskFileCreateTransportStatus.Accepted,
                    TaskId: taskId,
                    DiagnosticTag: "download-station.create.file.accepted");
            }

            var code = StrictNativeInt(envelope?["error"] as JsonObject, "code");
            if (success != false || code is null)
            {
                return new DownloadTaskFileCreateTransportResult(
                    DownloadTaskFileCreateTransportStatus.SubmittedButUnverified,
                    ErrorCategory: MutationErrorCategory.Server,
                    DiagnosticTag: "download-station.create.file.response-unverified");
            }
            return ConfirmedDownloadTaskFileCreateFailure(code);
        }
    }

    public async Task<FileShareLinkTransportResult> CreateFileShareLinkAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(capability.Name, "SYNO.FileStation.Sharing", StringComparison.Ordinal) ||
            capability.MinVersion != 3 ||
            capability.MaxVersion != 3 ||
            !(string.Equals(capability.RequestFormat, "FORM", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(capability.RequestFormat, "JSON", StringComparison.OrdinalIgnoreCase)) ||
            !IsSafeWebApiPath(capability.Path) ||
            profile.Id != session.ProfileId ||
            !ValidFileShareParameters(parameters))
        {
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Unsupported,
                DiagnosticTag: "file.share.create.unsupported");
        }
        if (cancellationToken.IsCancellationRequested)
        {
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.CancelledBeforeSubmission,
                DiagnosticTag: "file.share.create.cancelled-before-submit");
        }

        Uri baseUri;
        try
        {
            baseUri = GetBaseUri(profile);
        }
        catch (DsmException)
        {
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Validation,
                DiagnosticTag: "file.share.create.invalid-endpoint");
        }

        var values = new Dictionary<string, string>(parameters, StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "3",
            ["method"] = "create",
            ["_sid"] = session.Sid,
        };
        if (capability.RequestFormat.Equals("JSON", StringComparison.OrdinalIgnoreCase))
            foreach (var key in new[] { "password", "date_available", "date_expired", "request_name", "request_info" })
                if (values.TryGetValue(key, out var value)) values[key] = JsonSerializer.Serialize(value);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(
                baseUri,
                capability.Path.StartsWith('/')
                    ? capability.Path
                    : $"/webapi/{capability.Path}"))
        {
            Content = CreateSessionFormContent(values, session),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("LanStash-Windows/0.1");
        request.Headers.TryAddWithoutValidation("Cookie", $"id={session.Sid}");
        if (!string.IsNullOrWhiteSpace(session.SynoToken))
        {
            request.Headers.TryAddWithoutValidation("X-SYNO-TOKEN", session.SynoToken);
        }

        SetNasConnectionContext(request, profile);
        HttpResponseMessage response;
        try
        {
            // SendAsync 是唯一提交边界；进入调用后任何不确定结果均禁止重放。
            response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.CancellationRequestedAfterSubmission,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.share.create.cancelled-after-submit");
        }
        catch (Exception error) when (
            error is HttpRequestException or IOException or InvalidOperationException)
        {
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.SubmittedButUnverified,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.share.create.network-unverified");
        }

        using (response)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.CancellationRequestedAfterSubmission,
                    ErrorCategory: MutationErrorCategory.Network,
                    DiagnosticTag: "file.share.create.cancelled-after-submit");
            }
            if (!response.IsSuccessStatusCode)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.SubmittedButUnverified,
                    ErrorCategory: response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                        ? MutationErrorCategory.Authentication
                        : MutationErrorCategory.Server,
                    DiagnosticTag: "file.share.create.http-unverified");
            }

            JsonObject? envelope;
            try
            {
                await using var stream = await response.Content
                    .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                envelope = await JsonNode.ParseAsync(
                    stream,
                    cancellationToken: cancellationToken).ConfigureAwait(false) as JsonObject;
            }
            catch (OperationCanceledException)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.CancellationRequestedAfterSubmission,
                    ErrorCategory: MutationErrorCategory.Network,
                    DiagnosticTag: "file.share.create.cancelled-after-submit");
            }
            catch (Exception error) when (
                error is JsonException or HttpRequestException or IOException)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.SubmittedButUnverified,
                    ErrorCategory: MutationErrorCategory.Server,
                    DiagnosticTag: "file.share.create.response-unverified");
            }

            var success = StrictNativeBool(envelope, "success");
            if (success == true)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.ResponseReceived,
                    envelope?["data"]?.DeepClone());
            }
            var code = StrictNativeInt(envelope?["error"] as JsonObject, "code");
            if (success != false || code is null)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.SubmittedButUnverified,
                    ErrorCategory: MutationErrorCategory.Server,
                    DiagnosticTag: "file.share.create.response-unverified");
            }
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.ConfirmedFailure,
                ErrorCategory: code switch
                {
                    105 => MutationErrorCategory.Permission,
                    _ => MutationErrorCategory.Server,
                },
                DiagnosticTag: code is >= 100 and <= 9999
                    ? $"file.share.create.dsm-{code}"
                    : "file.share.create.dsm-failure");
        }
    }

    public async Task<FileShareLinkTransportResult> DeleteFileShareLinkAsync(
        NasProfile profile,
        DsmSession session,
        ApiCapability capability,
        string id,
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(capability.Name, "SYNO.FileStation.Sharing", StringComparison.Ordinal) ||
            capability.MinVersion != 3 || capability.MaxVersion != 3 ||
            !(string.Equals(capability.RequestFormat, "FORM", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(capability.RequestFormat, "JSON", StringComparison.OrdinalIgnoreCase)) ||
            !IsSafeWebApiPath(capability.Path) || profile.Id != session.ProfileId ||
            string.IsNullOrWhiteSpace(id) || id.Length > 512 ||
            !string.Equals(id, id.Trim(), StringComparison.Ordinal))
        {
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Unsupported,
                DiagnosticTag: "file.share.delete.unsupported");
        }
        if (cancellationToken.IsCancellationRequested)
        {
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.CancelledBeforeSubmission,
                DiagnosticTag: "file.share.delete.cancelled-before-submit");
        }

        Uri baseUri;
        try
        {
            baseUri = GetBaseUri(profile);
        }
        catch (DsmException)
        {
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.Unsupported,
                ErrorCategory: MutationErrorCategory.Validation,
                DiagnosticTag: "file.share.delete.invalid-endpoint");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["api"] = capability.Name,
            ["version"] = "3",
            ["method"] = "delete",
            ["id"] = JsonSerializer.Serialize(new[] { id }),
            ["_sid"] = session.Sid,
        };
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(baseUri, capability.Path.StartsWith('/')
                ? capability.Path
                : $"/webapi/{capability.Path}"))
        {
            Content = CreateSessionFormContent(values, session),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("LanStash-Windows/0.1");
        request.Headers.TryAddWithoutValidation("Cookie", $"id={session.Sid}");
        if (!string.IsNullOrWhiteSpace(session.SynoToken))
        {
            request.Headers.TryAddWithoutValidation("X-SYNO-TOKEN", session.SynoToken);
        }

        SetNasConnectionContext(request, profile);
        HttpResponseMessage response;
        try
        {
            // SendAsync 是唯一提交边界；进入调用后任何不确定结果均禁止重放。
            response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.CancellationRequestedAfterSubmission,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.share.delete.cancelled-after-submit");
        }
        catch (Exception error) when (
            error is HttpRequestException or IOException or InvalidOperationException)
        {
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.SubmittedButUnverified,
                ErrorCategory: MutationErrorCategory.Network,
                DiagnosticTag: "file.share.delete.network-unverified");
        }

        using (response)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.CancellationRequestedAfterSubmission,
                    ErrorCategory: MutationErrorCategory.Network,
                    DiagnosticTag: "file.share.delete.cancelled-after-submit");
            }
            if (!response.IsSuccessStatusCode)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.SubmittedButUnverified,
                    ErrorCategory: response.StatusCode is HttpStatusCode.Unauthorized or
                        HttpStatusCode.Forbidden
                            ? MutationErrorCategory.Authentication
                            : MutationErrorCategory.Server,
                    DiagnosticTag: "file.share.delete.http-unverified");
            }

            JsonObject? envelope;
            try
            {
                await using var stream = await response.Content
                    .ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                envelope = await JsonNode.ParseAsync(
                    stream,
                    cancellationToken: cancellationToken).ConfigureAwait(false) as JsonObject;
            }
            catch (OperationCanceledException)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.CancellationRequestedAfterSubmission,
                    ErrorCategory: MutationErrorCategory.Network,
                    DiagnosticTag: "file.share.delete.cancelled-after-submit");
            }
            catch (Exception error) when (
                error is JsonException or HttpRequestException or IOException)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.SubmittedButUnverified,
                    ErrorCategory: MutationErrorCategory.Server,
                    DiagnosticTag: "file.share.delete.response-unverified");
            }

            var success = StrictNativeBool(envelope, "success");
            if (success == true)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.ResponseReceived,
                    envelope?["data"]?.DeepClone());
            }
            var code = StrictNativeInt(envelope?["error"] as JsonObject, "code");
            if (success != false || code is null)
            {
                return new FileShareLinkTransportResult(
                    FileShareLinkTransportStatus.SubmittedButUnverified,
                    ErrorCategory: MutationErrorCategory.Server,
                    DiagnosticTag: "file.share.delete.response-unverified");
            }
            return new FileShareLinkTransportResult(
                FileShareLinkTransportStatus.ConfirmedFailure,
                ErrorCategory: code == 105
                    ? MutationErrorCategory.Permission
                    : MutationErrorCategory.Server,
                DiagnosticTag: code is >= 100 and <= 9999
                    ? $"file.share.delete.dsm-{code}"
                    : "file.share.delete.dsm-failure");
        }
    }

    private static bool? StrictNativeBool(JsonObject? item, string key) =>
        item?[key] is JsonValue value && value.TryGetValue<bool>(out var result)
            ? result
            : null;

    private static int? StrictNativeInt(JsonObject? item, string key) =>
        item?[key] is JsonValue value && value.TryGetValue<int>(out var result)
            ? result
            : null;

    private static string? StableJsonString(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }
        if (value.TryGetValue<string>(out var text))
        {
            var trimmed = text.Trim();
            return trimmed.Length == 0 ? null : trimmed;
        }
        if (value.TryGetValue<long>(out var longValue))
        {
            return longValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if (value.TryGetValue<int>(out var intValue))
        {
            return intValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return null;
    }

    private static bool IsSafeWebApiPath(string path) =>
        !string.IsNullOrWhiteSpace(path) &&
        !Uri.TryCreate(path, UriKind.Absolute, out _) &&
        !path.StartsWith("//", StringComparison.Ordinal) &&
        !path.StartsWith('\\') &&
        !path.Contains('\\') &&
        !path.Contains("..", StringComparison.Ordinal) &&
        !path.Contains('?') &&
        !path.Contains('#');

    private static bool ValidFileShareParameters(IReadOnlyDictionary<string, string> parameters)
    {
        if (parameters.Keys.Any(key => key is not ("path" or "password" or "date_expired" or
                "date_available" or "file_request" or "request_name" or "request_info")) ||
            !parameters.TryGetValue("path", out var encodedPath))
        {
            return false;
        }
        try
        {
            if (JsonNode.Parse(encodedPath) is not JsonArray { Count: 1 } paths ||
                paths[0] is not JsonValue pathNode ||
                !pathNode.TryGetValue<string>(out var path) ||
                string.IsNullOrEmpty(path) ||
                path.Length <= 1 ||
                !path.StartsWith('/') ||
                path.EndsWith('/') ||
                path.Contains("//", StringComparison.Ordinal) ||
                path.Contains('\\') ||
                path.Split('/').Any(component => component is "." or ".."))
            {
                return false;
            }
        }
        catch (JsonException)
        {
            return false;
        }
        if (parameters.TryGetValue("password", out var password) &&
            (password.Length == 0 || new System.Globalization.StringInfo(password).LengthInTextElements > 16))
        {
            return false;
        }
        foreach (var key in new[] { "date_available", "date_expired" })
            if (parameters.TryGetValue(key, out var date) &&
                !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out _)) return false;
        if (parameters.TryGetValue("file_request", out var collection))
            return collection == "true" && parameters.TryGetValue("request_name", out var name) &&
                !string.IsNullOrWhiteSpace(name) && parameters.ContainsKey("request_info");
        return !parameters.ContainsKey("request_name") && !parameters.ContainsKey("request_info");
    }

    private static FileUploadTransportResult ConfirmedUploadFailure(int? code)
    {
        var category = code switch
        {
            105 or 115 => MutationErrorCategory.Permission,
            106 or 107 or 119 => MutationErrorCategory.Authentication,
            1805 => MutationErrorCategory.Conflict,
            _ => MutationErrorCategory.Server,
        };
        var diagnostic = code is >= 100 and <= 9999
            ? $"file.upload.dsm-{code}"
            : "file.upload.dsm-failure";
        return new FileUploadTransportResult(
            FileUploadTransportStatus.ConfirmedFailure,
            category,
            diagnostic);
    }

    private static DownloadTaskFileCreateTransportResult ConfirmedDownloadTaskFileCreateFailure(int? code)
    {
        if (!DownloadStationErrors.IsKnownRejection(code))
            return new(DownloadTaskFileCreateTransportStatus.SubmittedButUnverified, ErrorCategory: MutationErrorCategory.Unknown,
                DiagnosticTag: "download-station.create.file.unknown-error");
        var category = DownloadStationErrors.Category(code);
        var diagnostic = code is >= 100 and <= 9999
            ? $"download-station.create.file.dsm-{code}"
            : "download-station.create.file.dsm-failure";
        return new DownloadTaskFileCreateTransportResult(
            DownloadTaskFileCreateTransportStatus.ConfirmedFailure,
            ErrorCategory: category,
            DiagnosticTag: diagnostic);
    }

}

internal static class DsmApiResponseKeys
{
    public const string RootArray = "$root";
}
