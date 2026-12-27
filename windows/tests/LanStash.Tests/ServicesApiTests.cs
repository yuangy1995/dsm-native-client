using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Web;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Chat;
using LanStash.Domain.Features.Containers;
using LanStash.Domain.Features.Downloads;
using LanStash.Domain.Features.NasAdmin;
using LanStash.Domain.Features.VirtualMachines;
using LanStash.Infrastructure.Features.Chat;
using LanStash.Infrastructure.Features.Containers;
using LanStash.Infrastructure.Features.Downloads;
using LanStash.Infrastructure.Features.NasAdmin;
using LanStash.Infrastructure.Features.VirtualMachines;
using LanStash.Infrastructure.Transport;
using Xunit;

namespace LanStash.Tests;

/// <summary>
/// 覆盖 Wave 1C 五大服务后端（Chat、Download Station、Container Manager、VMM、NAS 管理）协议编解码、
/// 安全门禁与 cc30b2e3 修复项的聚焦自动化测试。
/// </summary>
public sealed class ServicesApiTests
{
    private static readonly NasProfile TestProfile = new(Guid.NewGuid(), "Lab", "192.168.1.30", 5001, usernameHint: "alice");
    private static readonly AuthSession TestSession = new("sid-token-123", "syno-token-456", "did-789", IsPortalPort: false);

    // =========================================================================
    // 1. Synology Chat 测试
    // =========================================================================

    [Fact]
    public void ChatRealtime_ValidatesPinnedSelfSignedCertAndBlocksMismatch()
    {
        using var rsa = RSA.Create(2048);
        var certReq = new CertificateRequest("CN=lanstash-lab.local", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = certReq.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        var sha256 = Convert.ToHexString(cert.GetCertHash(HashAlgorithmName.SHA256));

        var pinStore = new InMemoryPinStore();
        var client = new DsmChatRealtimeClient(pinStore);

        // 未钉扎自签名证书（存在链错误）应拒绝
        Assert.False(client.ValidateServerCertificate(TestProfile, cert, null, SslPolicyErrors.RemoteCertificateChainErrors));

        // 未钉扎且系统 CA 验证无误应放行
        Assert.True(client.ValidateServerCertificate(TestProfile, cert, null, SslPolicyErrors.None));

        // 钉扎一致指纹后即使自签名链错误也放行
        pinStore.SetPinnedFingerprint(TestProfile.Host, TestProfile.EffectivePort, sha256);
        Assert.True(client.ValidateServerCertificate(TestProfile, cert, null, SslPolicyErrors.RemoteCertificateChainErrors));

        // 指纹变更（不匹配）必须严格阻断
        pinStore.SetPinnedFingerprint(TestProfile.Host, TestProfile.EffectivePort, new string('A', 64));
        Assert.False(client.ValidateServerCertificate(TestProfile, cert, null, SslPolicyErrors.None));
    }

    [Fact]
    public async Task ChatRealtime_CoalescesBurstEventsWithinWindow()
    {
        var client = new DsmChatRealtimeClient(certificatePinStore: null, coalesceWindow: TimeSpan.FromMilliseconds(40));
        var fired = 0;
        client.EventReceived += (_, kind) =>
        {
            if (kind == ChatRealtimeEventKind.ContentChanged)
            {
                Interlocked.Increment(ref fired);
            }
        };

        for (var i = 0; i < 6; i++)
        {
            client.EnqueueCoalescedContentChange(CancellationToken.None);
        }

        await Task.Delay(150);
        Assert.Equal(1, Volatile.Read(ref fired));
    }

    [Fact]
    public async Task ChatRealtime_FallsBackToHttpPollingWhenWssDisconnectsAndCapsBackoff()
    {
        Assert.Equal(2, DsmChatRealtimeClient.ComputeNextBackoffSeconds(1));
        Assert.Equal(30, DsmChatRealtimeClient.ComputeNextBackoffSeconds(16));
        Assert.Equal(30, DsmChatRealtimeClient.ComputeNextBackoffSeconds(30));

        var states = new List<ChatRealtimeConnectionState>();
        var pollingTicks = 0;
        var client = new DsmChatRealtimeClient(
            certificatePinStore: null,
            coalesceWindow: TimeSpan.FromMilliseconds(10),
            pollingFallbackInterval: TimeSpan.FromMilliseconds(50))
        {
            CustomSocketConnector = (_, _, _, _) => throw new InvalidOperationException("simulated wss failure"),
        };

        client.ConnectionStateChanged += (_, state) =>
        {
            lock (states) states.Add(state);
        };
        client.EventReceived += (_, kind) =>
        {
            if (kind == ChatRealtimeEventKind.ContentChanged)
            {
                Interlocked.Increment(ref pollingTicks);
            }
        };

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(260));
        await client.RunAsync(TestProfile, TestSession, cts.Token);

        Assert.Contains(ChatRealtimeConnectionState.PollingFallback, states);
        Assert.True(Volatile.Read(ref pollingTicks) >= 1);
        Assert.Equal(ChatRealtimeConnectionState.Disconnected, client.ConnectionState);
    }

    [Fact]
    public void ChatPosts_ParsesStructuredAttachmentsIncludingJfifPollReactionsAndEditTime()
    {
        const string json = """
        {
          "posts": [
            {
              "post_id": "1001",
              "channel_id": "27",
              "creator_id": 5,
              "message": "Photo attached",
              "type": "file",
              "create_at": 1760000000000,
              "update_at": 1760000060000,
              "is_sticky": true,
              "reply_count": 4,
              "reminder_id": "rem-9",
              "file_props": {
                "file_id": "f-jfif-1",
                "name": "vacation.jfif",
                "size": 204800,
                "extension": "jfif"
              },
              "reactions": [
                { "reaction": "thumbsup", "count": 2, "selected": true }
              ],
              "props": {
                "vote": {
                  "vote_id": "v-1",
                  "message": "Lunch?",
                  "state": "open",
                  "options": { "multiple": true, "anonymous": false, "expire_at": 0 },
                  "choices": [
                    { "id": "c1", "text": "Ramen", "count": 3, "selected": true },
                    { "id": "c2", "text": "Sushi", "count": 1, "selected": false }
                  ]
                }
              }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var posts = DsmChatRepository.ParsePosts(doc.RootElement, "posts");

        var post = Assert.Single(posts);
        Assert.True(post.IsEdited);
        Assert.Equal(1760000060000, post.EditedAt);
        Assert.True(post.IsPinned);
        Assert.Equal(4, post.ThreadReplyCount);
        Assert.Equal("rem-9", post.ReminderId);

        var attachment = Assert.Single(post.Attachments);
        Assert.Equal("f-jfif-1", attachment.FileId);
        Assert.Equal("vacation.jfif", attachment.FileName);
        Assert.Equal(204800, attachment.FileSize);
        Assert.Equal(ChatAttachmentKind.Image, attachment.Kind);
        Assert.NotNull(attachment.ThumbnailUrl);
        Assert.Equal("1001", attachment.DownloadParams!["post_id"]);

        var reaction = Assert.Single(post.Reactions);
        Assert.Equal("thumbsup", reaction.Emoji);
        Assert.Equal(2, reaction.Count);
        Assert.True(reaction.SelectedByMe);

        Assert.NotNull(post.Poll);
        Assert.Equal("Lunch?", post.Poll!.Question);
        Assert.True(post.Poll.AllowsMultipleSelection);
        Assert.Equal(2, post.Poll.Choices.Count);
    }

    [Fact]
    public async Task ChatRepository_CoversChannelsMembersHistoryThreadsPollsRemindersSchedulesAndAttachmentStream()
    {
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var api = form.GetValueOrDefault("api") ?? string.Empty;
            var method = form.GetValueOrDefault("method") ?? string.Empty;

            return (api, method) switch
            {
                ("SYNO.Chat.Channel", "list") => JsonOk("""{"channels":[{"channel_id":"42","name":"Dev","type":"private","members":[1,2]}]}"""),
                ("SYNO.Chat.Channel.Anonymous", "initiate") => JsonOk("""{"channel_id":"42"}"""),
                ("SYNO.Chat.Channel.Named", "create") => JsonOk("""{"channel_id":"99"}"""),
                ("SYNO.Chat.Channel.Named", "join") => JsonOk("{}"),
                ("SYNO.Chat.Channel.Named", "invite") => JsonOk("{}"),
                ("SYNO.Chat.Channel.Member", "get") => JsonOk("""{"user_ids":[1,2,3],"broken_user_ids":[3]}"""),
                ("SYNO.Chat.Post", "list") => JsonOk("""{"posts":[{"post_id":"50","channel_id":"42","creator_id":1,"message":"older","create_at":100},{"post_id":"51","channel_id":"42","creator_id":1,"message":"anchor","create_at":200}]}"""),
                ("SYNO.Chat.Post", "create") => JsonOk("""{"post_id":"60"}"""),
                ("SYNO.Chat.Post", "search") => JsonOk("""{"search_results":[{"post_id":"70","channel_id":"42","creator_id":1,"message":"pinned","create_at":300}]}"""),
                ("SYNO.Chat.Post.Reaction", "set") or ("SYNO.Chat.Post.Reaction", "delete") => JsonOk("{}"),
                ("SYNO.Chat.Post.Vote", "create") => JsonOk("""{"post_id":"80"}"""),
                ("SYNO.Chat.Post.Reminder", "list") => JsonOk("""{"reminders":[{"post_id":"50","channel_id":"42","remind_at":1800000000000,"message":"ping"}]}"""),
                ("SYNO.Chat.Post.Reminder", "set") or ("SYNO.Chat.Post.Reminder", "delete") => JsonOk("{}"),
                ("SYNO.Chat.Post.Schedule", "list") => JsonOk("""{"schedules":[{"cronjob_id":"cj-1","channel_id":"42","message":"later","send_at":1800000000000}]}"""),
                ("SYNO.Chat.Post.Schedule", "create") => JsonOk("""{"cronjob_id":"cj-2"}"""),
                ("SYNO.Chat.Post.Schedule", "delete") => JsonOk("{}"),
                ("SYNO.Chat.Post.File", "get") => BinaryOk("image/jpeg", [0xFF, 0xD8, 0xFF, 0xE0]),
                _ => throw new InvalidOperationException($"Unexpected Chat call: {api}.{method}"),
            };
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Chat.Channel", "entry.cgi", 1, 5),
            ("SYNO.Chat.Channel.Anonymous", "entry.cgi", 1, 2),
            ("SYNO.Chat.Channel.Named", "entry.cgi", 1, 1),
            ("SYNO.Chat.Channel.Member", "entry.cgi", 1, 1),
            ("SYNO.Chat.Post", "entry.cgi", 1, 8),
            ("SYNO.Chat.Post.File", "entry.cgi", 1, 2),
            ("SYNO.Chat.Post.Reaction", "entry.cgi", 1, 1),
            ("SYNO.Chat.Post.Vote", "entry.cgi", 1, 1),
            ("SYNO.Chat.Post.Reminder", "entry.cgi", 1, 1),
            ("SYNO.Chat.Post.Schedule", "entry.cgi", 1, 1));

        var repo = new DsmChatRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var (dm, dmRes) = await repo.CreateDirectChannelAsync(TestProfile, caps, TestSession, 9);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, dmRes.Status);
        Assert.NotNull(dm);

        var (grp, grpRes) = await repo.CreatePrivateGroupAsync(TestProfile, caps, TestSession, "Team", [2, 3]);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, grpRes.Status);
        Assert.Equal("99", grp!.ChannelId);

        var members = await repo.ListChannelMembersAsync(TestProfile, caps, TestSession, "42");
        Assert.Equal([1, 2], members);

        var history = await repo.ListPostsBeforeAsync(TestProfile, caps, TestSession, "42", "51", prevCount: 25);
        Assert.Single(history);
        Assert.Equal("50", history[0].PostId);

        var (replyId, replyRes) = await repo.ReplyThreadAsync(TestProfile, caps, TestSession, "42", "50", "reply body");
        Assert.Equal("60", replyId);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, replyRes.Status);

        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.AddReactionAsync(TestProfile, caps, TestSession, "50", "heart")).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.RemoveReactionAsync(TestProfile, caps, TestSession, "50", "heart")).Status);

        var (pollPostId, pollRes) = await repo.CreatePollAsync(TestProfile, caps, TestSession, "42", "Best OS?", ["Linux", "BSD"], multiSelect: true);
        Assert.Equal("80", pollPostId);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, pollRes.Status);

        var pinned = await repo.ListPinnedPostsAsync(TestProfile, caps, TestSession, "42");
        Assert.Single(pinned);
        Assert.True(pinned[0].IsPinned);

        Assert.Single(await repo.ListRemindersAsync(TestProfile, caps, TestSession, "42"));
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.CreateReminderAsync(TestProfile, caps, TestSession, "50", 1800000000000)).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.DeleteReminderAsync(TestProfile, caps, TestSession, "50")).Status);

        Assert.Single(await repo.ListScheduledMessagesAsync(TestProfile, caps, TestSession, "42"));
        var (jobId, schedRes) = await repo.CreateScheduledMessageAsync(TestProfile, caps, TestSession, "42", "hi", 1800000000000);
        Assert.Equal("cj-2", jobId);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, schedRes.Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.DeleteScheduledMessageAsync(TestProfile, caps, TestSession, "cj-2")).Status);

        await using var stream = await repo.OpenAttachmentStreamAsync(TestProfile, caps, TestSession, "50", "f1");
        using var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, ms.ToArray());
    }

    // =========================================================================
    // 2. Download Station 测试
    // =========================================================================

    [Fact]
    public async Task DownloadFinishSeeding_ExecutesStartStatusStopAndVerifiesFinished()
    {
        var listCall = 0;
        var statusPoll = 0;
        var methods = new List<string>();

        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var api = form["api"];
            var method = form["method"];
            methods.Add($"{api}.{method}");

            if (api == "SYNO.DownloadStation.Task" && method == "list")
            {
                listCall++;
                var status = listCall == 1 ? "seeding" : "finished";
                return JsonOk($$"""
                {"tasks":[{"id":"dbid_1","title":"ubuntu.iso","size":1000,"status":"{{status}}","type":"bt","username":"alice",
                  "additional":{"transfer":{"size_downloaded":1000,"size_uploaded":500,"speed_download":0,"speed_upload":128 } } } ] }
                """);
            }

            if (api == "SYNO.DownloadStation2.Task.Complete")
            {
                if (method == "start")
                {
                    Assert.Equal("""["dbid_1"]""", form["id"]);
                    return JsonOk("""{"task_id":"complete-99"}""");
                }

                if (method == "status")
                {
                    statusPoll++;
                    return statusPoll == 1
                        ? JsonOk("""{"finish":false}""")
                        : JsonOk("""{"finish":true,"success":true}""");
                }

                if (method == "stop")
                {
                    return JsonOk("{}");
                }
            }

            throw new InvalidOperationException($"Unexpected call: {api}.{method}");
        });

        var caps = BuildCaps(DsmRequestFormat.Form,
            ("SYNO.DownloadStation.Task", "DownloadStation/task.cgi", 1, 3));
        var mergedCaps = new CapabilitySet(new Dictionary<string, ApiCapability>(
            caps.All.ToDictionary(static c => c.Name))
        {
            ["SYNO.DownloadStation2.Task.Complete"] = new("SYNO.DownloadStation2.Task.Complete", "entry.cgi", 1, 1, DsmRequestFormat.Json),
        });

        var repo = new DsmDownloadRepository(_ => new DsmApiClient(handler, disposeHandler: false))
        {
            CompletePollInterval = TimeSpan.Zero,
        };

        var result = await repo.FinishSeedingAsync(TestProfile, mergedCaps, TestSession, "dbid_1");
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, result.Status);
        Assert.Contains("SYNO.DownloadStation2.Task.Complete.start", methods);
        Assert.Contains("SYNO.DownloadStation2.Task.Complete.status", methods);
        Assert.Contains("SYNO.DownloadStation2.Task.Complete.stop", methods);
        Assert.Equal(2, listCall);
    }

    [Fact]
    public async Task DownloadFinishSeeding_RejectsWhenDownloadedBytesIsZero()
    {
        var completeCalled = false;
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            if (form["api"] == "SYNO.DownloadStation2.Task.Complete")
            {
                completeCalled = true;
            }

            return JsonOk("""
            {"tasks":[{"id":"dbid_zero","title":"empty.torrent","size":1000,"status":"seeding","type":"bt","username":"alice",
              "additional":{"transfer":{"size_downloaded":0,"size_uploaded":0,"speed_download":0,"speed_upload":0}}}]}
            """);
        });

        var caps = new CapabilitySet(new Dictionary<string, ApiCapability>
        {
            ["SYNO.DownloadStation.Task"] = new("SYNO.DownloadStation.Task", "DownloadStation/task.cgi", 1, 3, DsmRequestFormat.Form),
            ["SYNO.DownloadStation2.Task.Complete"] = new("SYNO.DownloadStation2.Task.Complete", "entry.cgi", 1, 1, DsmRequestFormat.Json),
        });

        var repo = new DsmDownloadRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var result = await repo.FinishSeedingAsync(TestProfile, caps, TestSession, "dbid_zero");

        Assert.Equal(MutationResultStatus.ConfirmedFailure, result.Status);
        Assert.Equal(MutationErrorCategory.Conflict, result.ErrorCategory);
        Assert.False(completeCalled);
    }

    [Fact]
    public async Task DownloadDetailsFileUploadBtSearchRssAndSettings_WorkEndToEnd()
    {
        var seenMethods = new List<string>();
        var handler = new RecordingHandler(req =>
        {
            if (req.Content is MultipartFormDataContent)
            {
                seenMethods.Add("multipart.create");
                return JsonOk("{}");
            }

            var form = ParseRequestParams(req);
            var api = form["api"];
            var method = form["method"];
            seenMethods.Add($"{api}.{method}");

            return (api, method) switch
            {
                ("SYNO.DownloadStation.Task", "getinfo") => JsonOk("""
                {"tasks":[{"id":"dbid_7","title":"linux.iso","size":4096,"status":"downloading","type":"bt","username":"alice",
                  "additional":{
                    "detail":{"destination":"downloads","priority":"high","uri":"magnet:?xt=urn:btih:abc","create_time":1700000000,"started_time":1700000010,"completed_time":0,"seedelapsed":120},
                    "transfer":{"size_downloaded":2048,"size_uploaded":512,"speed_download":1024,"speed_upload":256},
                    "file":[{"filename":"linux.iso","size":4096,"size_downloaded":2048,"priority":"normal","wanted":true}],
                    "tracker":[{"url":"https://tracker.example.com:8443/announce?passkey=SECRET123","status":"Success","seeds":10,"peers":5,"update_timer":60}],
                    "peer":[{"address":"203.0.113.10","agent":"Transmission","progress":0.75,"speed_download":512,"speed_upload":128}]
                  }}]}
                """),
                ("SYNO.DownloadStation.BTSearch", "getModule") => JsonOk("""{"modules":[{"id":"m1","title":"OpenTracker","enabled":true}]}"""),
                ("SYNO.DownloadStation.BTSearch", "start") => JsonOk("""{"taskid":"bt-task-1"}"""),
                ("SYNO.DownloadStation.BTSearch", "list") => JsonOk("""{"finished":true,"items":[{"title":"Debian ISO","download_uri":"magnet:?xt=urn:btih:def","size":1024000,"seeds":42,"leechs":7}]}"""),
                ("SYNO.DownloadStation.BTSearch", "clean") => JsonOk("{}"),
                ("SYNO.DownloadStation.RSS.Site", "refresh") => JsonOk("{}"),
                ("SYNO.DownloadStation.Task", "create") => JsonOk("{}"),
                ("SYNO.DownloadStation.Info", "setserverconfig") => JsonOk("{}"),
                ("SYNO.DownloadStation.Schedule", "setconfig") => JsonOk("{}"),
                ("SYNO.DownloadStation.Info", "getconfig") => JsonOk("""{"bt_max_download":500,"bt_max_upload":100,"default_destination":"downloads","emule_enabled":false,"unzip_service_enabled":true}"""),
                ("SYNO.DownloadStation.Schedule", "getconfig") => JsonOk("""{"enabled":true}"""),
                _ => throw new InvalidOperationException($"Unexpected call: {api}.{method}"),
            };
        });

        var caps = BuildCaps(DsmRequestFormat.Form,
            ("SYNO.DownloadStation.Task", "DownloadStation/task.cgi", 1, 3),
            ("SYNO.DownloadStation.BTSearch", "DownloadStation/btsearch.cgi", 1, 1),
            ("SYNO.DownloadStation.RSS.Site", "DownloadStation/RSSsite.cgi", 1, 1),
            ("SYNO.DownloadStation.Info", "DownloadStation/info.cgi", 1, 2),
            ("SYNO.DownloadStation.Schedule", "DownloadStation/schedule.cgi", 1, 1));

        var repo = new DsmDownloadRepository(_ => new DsmApiClient(handler, disposeHandler: false))
        {
            BtSearchPollInterval = TimeSpan.Zero,
        };

        var details = await repo.GetTaskDetailsAsync(TestProfile, caps, TestSession, "dbid_7");
        Assert.Equal("downloads", details.Destination);
        Assert.Equal("high", details.Priority);
        Assert.Equal(120, details.SeedElapsedSeconds);
        Assert.Single(details.Files);
        var tracker = Assert.Single(details.Trackers);
        // 严禁泄露 tracker 查询串中的 passkey
        Assert.Equal("https://tracker.example.com:8443", tracker.OriginUrl);
        Assert.DoesNotContain("SECRET123", tracker.OriginUrl, StringComparison.Ordinal);
        Assert.Single(details.Peers);

        var fileRes = await repo.CreateTaskFromFileAsync(TestProfile, caps, TestSession, "sample.torrent", [1, 2, 3, 4], destination: "/downloads", unzipPassword: "pass with space");
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, fileRes.Status);
        Assert.Contains("multipart.create", seenMethods);

        var modules = await repo.ListBtSearchModulesAsync(TestProfile, caps, TestSession);
        Assert.Single(modules);
        var btItems = await repo.SearchBtAsync(TestProfile, caps, TestSession, "debian");
        Assert.Single(btItems);
        Assert.Contains("SYNO.DownloadStation.BTSearch.clean", seenMethods);

        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.RefreshRssSiteAsync(TestProfile, caps, TestSession, 1)).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.CreateTaskFromRssFeedAsync(TestProfile, caps, TestSession, new DownloadRssFeedItem("Feed", "https://example.com/a.torrent", 10, null))).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.UpdateSettingsAsync(TestProfile, caps, TestSession, new DownloadSettingsUpdate(BtMaxDownloadKb: 500, DefaultDestination: "downloads", ScheduleEnabled: true))).Status);
    }

    [Fact]
    public void DownloadTaskDetails_HtmlDecodesMagnetUriEntities()
    {
        const string json = """
        {
          "tasks": [
            {
              "id": "dbid_magnet",
              "title": "linux.iso",
              "size": 1024,
              "status": "finished",
              "type": "bt",
              "username": "alice",
              "additional": {
                "detail": {
                  "destination": "downloads",
                  "uri": "magnet:?xt=urn:btih:0123456789abcdef&amp;dn=Linux+ISO&amp;tr=https%3A%2F%2Ftracker.example.com"
                },
                "transfer": { "size_downloaded": 1024, "size_uploaded": 0, "speed_download": 0, "speed_upload": 0 }
              }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var details = DsmDownloadRepository.ParseTaskDetails(doc.RootElement, "dbid_magnet");
        Assert.Equal(
            "magnet:?xt=urn:btih:0123456789abcdef&dn=Linux+ISO&tr=https%3A%2F%2Ftracker.example.com",
            details.Uri);
        Assert.DoesNotContain("&amp;", details.Uri!, StringComparison.Ordinal);
    }

    // =========================================================================
    // 3. Container Manager 测试
    // =========================================================================

    [Fact]
    public async Task ContainerRepository_CoversDetailsLogsEventLogsNetworkCrudAndPull1202()
    {
        var networks = new List<string> { "bridge" };
        var lastEventLogParams = new Dictionary<string, string>();
        string? deleteNetworksPayload = null;

        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var api = form["api"];
            var method = form["method"];

            if (api == "SYNO.Docker.Container" && method == "list")
            {
                return JsonOk("""{"containers":[{"id":"c-1","name":"nginx","image":"nginx:latest","status":"Up 2 hours","created":1700000000}]}""");
            }

            if (api == "SYNO.Docker.Container" && method == "get")
            {
                return JsonOk("""
                {
                  "details":{"Id":"c-1","Name":"/nginx","State":{"Running":true},"HostConfig":{"RestartPolicy":{"Name":"unless-stopped"}}},
                  "profile":{
                    "name":"nginx","image":"nginx:latest",
                    "port_bindings":[{"host_port":8080,"container_port":80,"type":"tcp"}],
                    "env_variables":[{"key":"TZ","value":"UTC"}],
                    "volume_bindings":[{"host_volume_file":"/docker/nginx","mount_point":"/etc/nginx","type":"ro"}],
                    "network":[{"name":"bridge"}]
                  }
                }
                """);
            }

            if (api == "SYNO.Docker.Container.Log" && method == "get")
            {
                return JsonOk("""{"logs":[{"created":"2026-12-26T00:00:00Z","stream":"stdout","text":"server started"}]}""");
            }

            if (api == "SYNO.Docker.Log" && method == "list")
            {
                lastEventLogParams = new Dictionary<string, string>(form);
                return JsonOk("""{"logs":[{"time":"2026-12-26 01:00:00","level":"info","user":"alice","event":"Started container nginx"}]}""");
            }

            if (api == "SYNO.Docker.Network" && method == "list")
            {
                var items = networks.Select(n => $$"""{"id":"id-{{n}}","name":"{{n}}","driver":"bridge","subnet":"172.18.0.0/16","gateway":"172.18.0.1","enable_ipv6":false,"containers":[]}""");
                return JsonOk($$"""{"network":[{{string.Join(',', items)}}]}""");
            }

            if (api == "SYNO.Docker.Network" && method == "create")
            {
                networks.Add("app-net");
                return JsonOk("{}");
            }

            if (api == "SYNO.Docker.Network" && method == "remove")
            {
                deleteNetworksPayload = form["networks"];
                networks.Remove("app-net");
                return JsonOk("{}");
            }

            if (api == "SYNO.Docker.Image" && method == "pull_start")
            {
                return JsonOk("""{"task_id":"pull-42"}""");
            }

            if (api == "SYNO.Docker.Image" && method == "pull_status")
            {
                return JsonError(1202);
            }

            if (api == "SYNO.Docker.Project" && method == "list")
            {
                return JsonRaw("""{"success":true,"data":null}""");
            }

            throw new InvalidOperationException($"Unexpected Docker call: {api}.{method}");
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Docker.Container", "entry.cgi", 1, 1),
            ("SYNO.Docker.Container.Log", "entry.cgi", 1, 1),
            ("SYNO.Docker.Log", "entry.cgi", 1, 1),
            ("SYNO.Docker.Network", "entry.cgi", 1, 1),
            ("SYNO.Docker.Image", "entry.cgi", 1, 1),
            ("SYNO.Docker.Project", "entry.cgi", 1, 1));

        var repo = new DsmContainerRepository(_ => new DsmApiClient(handler, disposeHandler: false))
        {
            PullPollInterval = TimeSpan.Zero,
        };

        var details = await repo.GetContainerDetailsAsync(TestProfile, caps, TestSession, "c-1");
        Assert.Equal("nginx", details.Name);
        Assert.Equal("unless-stopped", details.RestartPolicy);
        Assert.Single(details.Ports);
        Assert.Single(details.Environment);
        Assert.Single(details.Mounts);
        Assert.Single(details.Networks);

        var cLogs = await repo.GetContainerLogsAsync(TestProfile, caps, TestSession, "c-1", limit: 50);
        Assert.Single(cLogs);
        Assert.Equal("server started", cLogs[0].Message);

        var eventLogs = await repo.ListEventLogsAsync(TestProfile, caps, TestSession, limit: 100);
        Assert.Single(eventLogs);
        Assert.Equal("\"load\"", lastEventLogParams["action"]);
        Assert.Contains("filter_content", lastEventLogParams.Keys);
        Assert.Contains("datefrom", lastEventLogParams.Keys);
        Assert.Contains("dateto", lastEventLogParams.Keys);

        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.CreateNetworkAsync(TestProfile, caps, TestSession, new DockerNetworkCreateRequest("app-net", Subnet: "172.20.0.0/16"))).Status);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, (await repo.DeleteNetworkAsync(TestProfile, caps, TestSession, "app-net")).Status);
        Assert.NotNull(deleteNetworksPayload);
        Assert.Contains("\"_key\":\"id-app-net\"", deleteNetworksPayload, StringComparison.Ordinal);

        // DSM 1202 视为明确拉取失败终态
        var pullResult = await repo.PullImageAsync(TestProfile, caps, TestSession, "library/nonexistent", "latest");
        Assert.Equal(MutationResultStatus.ConfirmedFailure, pullResult.Status);

        // Project.list 返回 data: null 视为空列表
        Assert.Empty(await repo.ListProjectsAsync(TestProfile, caps, TestSession));
    }

    [Fact]
    public async Task ContainerLogs_FallsBackCleanlyAcrossRealDsmWireVariantsWithoutOpaqueError()
    {
        // 场景 A：Container.Log get 带 from=0 报 101，精简 get 成功返回真实容器日志
        var minimalGetCalls = 0;
        var minimalHandler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var api = form["api"];
            var method = form["method"];
            if (api == "SYNO.Docker.Container" && method == "list")
            {
                return JsonOk("""{"containers":[{"id":"c-1","name":"app-web","image":"nginx","status":"Up 2h","created":1700000000}]}""");
            }

            if (api == "SYNO.Docker.Container.Log" && method == "get")
            {
                if (form.ContainsKey("from"))
                {
                    return JsonError(101);
                }

                minimalGetCalls++;
                return JsonOk("""{"logs":[{"created":"2026-12-26 12:00:00","stream":"stdout","text":"listening on :80"}]}""");
            }

            throw new InvalidOperationException($"Unexpected call: {api}.{method}");
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Docker.Container", "entry.cgi", 1, 1),
            ("SYNO.Docker.Container.Log", "entry.cgi", 1, 1),
            ("SYNO.Docker.Log", "entry.cgi", 1, 1));

        var minimalRepo = new DsmContainerRepository(_ => new DsmApiClient(minimalHandler, disposeHandler: false));
        var minimalLogs = await minimalRepo.GetContainerLogsAsync(TestProfile, caps, TestSession, "c-1", limit: 100);
        Assert.Equal(1, minimalGetCalls);
        var minimalEntry = Assert.Single(minimalLogs);
        Assert.Equal("listening on :80", minimalEntry.Message);

        // 场景 B：Container.Log 全部返回 1202/102 时，平滑回退至 read-verified 的 SYNO.Docker.Log 按容器名过滤
        string? fallbackFilter = null;
        var fallbackHandler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var api = form["api"];
            var method = form["method"];
            if (api == "SYNO.Docker.Container" && method == "list")
            {
                return JsonOk("""{"containers":[{"id":"c-2","name":"media-svc","image":"jellyfin","status":"Up 5d","created":1700000000}]}""");
            }

            if (api == "SYNO.Docker.Container.Log")
            {
                return JsonError(1202);
            }

            if (api == "SYNO.Docker.Log" && method == "list")
            {
                fallbackFilter = form.GetValueOrDefault("filter_content");
                return JsonOk("""{"logs":[{"time":"2026/12/26 10:00:00","level":"info","user":"SYSTEM","event":"Container media-svc started"}]}""");
            }

            throw new InvalidOperationException($"Unexpected call: {api}.{method}");
        });

        var fallbackRepo = new DsmContainerRepository(_ => new DsmApiClient(fallbackHandler, disposeHandler: false));
        var fallbackLogs = await fallbackRepo.GetContainerLogsAsync(TestProfile, caps, TestSession, "c-2", limit: 100);
        Assert.Equal("\"media-svc\"", fallbackFilter);
        var fallbackEntry = Assert.Single(fallbackLogs);
        Assert.Contains("media-svc", fallbackEntry.Message, StringComparison.Ordinal);
    }

    // =========================================================================
    // 4. Virtual Machine Manager 测试
    // =========================================================================

    [Fact]
    public async Task VmmGuestSettings_ReadsKiBAndWritesMiBUsingStrictV1()
    {
        var getSettingVersion = 0;
        var writtenVramSize = 0L;

        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var api = form["api"];
            var method = form["method"];
            var version = int.Parse(form["version"]);

            if (api == "SYNO.Virtualization.Guest" && method == "get_setting")
            {
                getSettingVersion = version;
                var kib = writtenVramSize > 0 ? writtenVramSize * 1024 : 4_194_304;
                return JsonOk($$"""
                {"guest_id":"vm-1","name":"Ubuntu","desc":"dev","autorun":1,"vcpu_num":4,"cpu_weight":100,"vram_size":{{kib}},"kb_layout":"en-us","video_card":"vga","use_ovmf":true}
                """);
            }

            if (api == "SYNO.Virtualization.Guest" && method == "set")
            {
                writtenVramSize = long.Parse(form["vram_size"]);
                return JsonOk("{}");
            }

            throw new InvalidOperationException($"Unexpected VMM call: {api}.{method}");
        });

        // 即使服务端声明支持 v1..v2，get_setting 也必须严格固定 v1
        var caps = BuildCaps(DsmRequestFormat.Json, ("SYNO.Virtualization.Guest", "entry.cgi", 1, 2));
        var repo = new DsmVirtualMachineRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        var settings = await repo.GetGuestSettingsAsync(TestProfile, caps, TestSession, "vm-1");
        Assert.Equal(1, getSettingVersion);
        Assert.Equal(4_194_304, settings.VramSizeKiB);
        Assert.Equal(4096, settings.VramSizeMiB);

        var editResult = await repo.UpdateGuestSettingsAsync(
            TestProfile, caps, TestSession,
            new VirtualMachineEditRequest("vm-1", "Ubuntu", "dev", 1, 4, 100, VramSizeMiB: 8192, "en-us"));
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, editResult.Status);
        Assert.Equal(8192, writtenVramSize);
    }

    [Fact]
    public async Task VmmStoragesProtectIdsAndConsoleSecurityRules_WorkCorrectly()
    {
        // 验证内部 Repo.list 数字字符串容量解析与 protect_ids=[] 兼容
        using var repoDoc = JsonDocument.Parse("""{"repos":[{"repo_id":"r1","name":"Storage1","size":"1099511627776","used":"219902325555","allocated_size":50000,"status":"healthy","volume_path":"/volume1"}]}""");
        var storages = DsmVirtualMachineRepository.ParseStorages(repoDoc.RootElement, isInternalRepo: true);
        var storage = Assert.Single(storages);
        Assert.Equal(1099511627776L, storage.SizeBytes);
        Assert.Equal(219902325555L, storage.UsedBytes);

        using var emptyProtect = JsonDocument.Parse("""{"protect_ids":[]}""");
        Assert.Empty(DsmVirtualMachineRepository.ParseProtectionIds(emptyProtect.RootElement));

        // 验证 VMM 控制台安全策略：CSP、大小上限、cc30b2e3 MIME 白名单（bell.mp3 & fonts）
        Assert.Equal(4 * 1024 * 1024, VmmConsoleSecurityRules.MaxHtmlBytes);
        Assert.Equal(8 * 1024 * 1024, VmmConsoleSecurityRules.MaxStaticAssetBytes);
        Assert.Equal(1 * 1024 * 1024, VmmConsoleSecurityRules.MaxLocaleBytes);
        Assert.Contains("connect-src 'none'", VmmConsoleSecurityRules.ManagedContentSecurityPolicy, StringComparison.Ordinal);
        Assert.Contains("frame-src 'none'", VmmConsoleSecurityRules.ManagedContentSecurityPolicy, StringComparison.Ordinal);
        Assert.Contains("worker-src 'none'", VmmConsoleSecurityRules.ManagedContentSecurityPolicy, StringComparison.Ordinal);

        var origin = TestProfile.BuildBaseUri();
        Assert.Equal("audio/mpeg", VmmConsoleSecurityRules.ResolveAllowedAssetMimeType(origin, new Uri(origin, "/webman/3rdparty/Virtualization/noVNC/app/sounds/bell.mp3")));
        Assert.Equal("audio/ogg", VmmConsoleSecurityRules.ResolveAllowedAssetMimeType(origin, new Uri(origin, "/webman/3rdparty/Virtualization/noVNC/app/sounds/bell.oga")));
        Assert.Equal("font/woff2", VmmConsoleSecurityRules.ResolveAllowedAssetMimeType(origin, new Uri(origin, "/webman/3rdparty/Virtualization/noVNC/app/styles/Orbitron.woff2")));
        Assert.Equal("font/woff", VmmConsoleSecurityRules.ResolveAllowedAssetMimeType(origin, new Uri(origin, "/webman/3rdparty/Virtualization/noVNC/app/styles/Orbitron.woff")));
        Assert.Equal("font/ttf", VmmConsoleSecurityRules.ResolveAllowedAssetMimeType(origin, new Uri(origin, "/webman/3rdparty/Virtualization/noVNC/app/styles/Orbitron.ttf")));
        Assert.Equal("application/json", VmmConsoleSecurityRules.ResolveAllowedAssetMimeType(origin, new Uri(origin, "/webman/3rdparty/Virtualization/noVNC/app/locale/zh_CN.json")));
        // 禁止 CGI / 跨源 / 路径穿越
        Assert.Null(VmmConsoleSecurityRules.ResolveAllowedAssetMimeType(origin, new Uri(origin, "/webapi/entry.cgi")));
        Assert.Null(VmmConsoleSecurityRules.ResolveAllowedAssetMimeType(origin, new Uri("https://evil.example.com:5001/webman/3rdparty/Virtualization/noVNC/app/sounds/bell.mp3")));

        // 验证 GetConsoleSessionAsync 解析 Default 键盘布局并生成同源 WSS
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            return form["api"] switch
            {
                "SYNO.Virtualization.Guest" => JsonOk("""{"guest_id":"vm-1","name":"Win11","status":"running","is_online":true,"kb_layout":"Default"}"""),
                "SYNO.Virtualization.Setting.General" => JsonOk("""{"kb_layout":"en-us"}"""),
                _ => throw new InvalidOperationException(),
            };
        });
        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Virtualization.Guest", "entry.cgi", 1, 2),
            ("SYNO.Virtualization.Setting.General", "entry.cgi", 1, 1));
        var repo = new DsmVirtualMachineRepository(_ => new DsmApiClient(handler, disposeHandler: false));
        var console = await repo.GetConsoleSessionAsync(TestProfile, caps, TestSession, "vm-1");
        Assert.Equal("en-us", console.KeyboardLayout);
        Assert.Equal("wss", console.SocketUri.Scheme);
        Assert.Contains("reconnect=false", console.NavigationUri.Query, StringComparison.Ordinal);
        Assert.DoesNotContain("reconnect=true", console.NavigationUri.Query, StringComparison.Ordinal);
        Assert.True(VmmConsoleSecurityRules.AllowsNavigation(console.NavigationUri, console.NavigationUri));
    }

    [Fact]
    public async Task VmmConsoleSession_RealDsmGuestGetV2WithoutStatusFieldSucceedsAndReconnectIsFalse()
    {
        // 真实 DSM 7.2.1：API.Guest.get 返回 status=running，而内部 Guest.get v2 仅返回 { guest_id, name, is_online, kb_layout }（无 status 字段）！
        var runningHandler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            return (form["api"], form["method"]) switch
            {
                ("SYNO.Virtualization.API.Guest", "get") => JsonOk("""{"guest_id":"vm-real-1","guest_name":"Win11","status":"running"}"""),
                ("SYNO.Virtualization.Guest", "get") => JsonOk("""{"guest_id":"vm-real-1","name":"Win11","is_online":true,"kb_layout":"en-us"}"""),
                _ => throw new InvalidOperationException($"Unexpected VMM call: {form["api"]}.{form["method"]}"),
            };
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Virtualization.API.Guest", "entry.cgi", 1, 1),
            ("SYNO.Virtualization.Guest", "entry.cgi", 1, 2));
        var repo = new DsmVirtualMachineRepository(_ => new DsmApiClient(runningHandler, disposeHandler: false));

        var session = await repo.GetConsoleSessionAsync(TestProfile, caps, TestSession, "vm-real-1");
        Assert.Equal("Win11", session.GuestName);
        Assert.Equal("en-us", session.KeyboardLayout);
        Assert.Contains("reconnect=false", session.NavigationUri.Query, StringComparison.Ordinal);

        // 当 Guest.get v2 返回 is_online=false 时，即使省略 status 也必须拒绝打开控制台
        var offlineHandler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            return (form["api"], form["method"]) switch
            {
                ("SYNO.Virtualization.API.Guest", "get") => JsonOk("""{"guest_id":"vm-real-1","status":"running"}"""),
                ("SYNO.Virtualization.Guest", "get") => JsonOk("""{"guest_id":"vm-real-1","name":"Win11","is_online":false,"kb_layout":"en-us"}"""),
                _ => throw new InvalidOperationException(),
            };
        });
        var offlineRepo = new DsmVirtualMachineRepository(_ => new DsmApiClient(offlineHandler, disposeHandler: false));
        var offlineEx = await Assert.ThrowsAsync<AppErrorException>(() =>
            offlineRepo.GetConsoleSessionAsync(TestProfile, caps, TestSession, "vm-real-1"));
        Assert.Equal("ErrorVmConsoleRequiresRunning", offlineEx.SafeMessageKey);

        // 当公开 API.Guest.get 报告 shutdown 时直接拒绝
        var stoppedHandler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            return (form["api"], form["method"]) switch
            {
                ("SYNO.Virtualization.API.Guest", "get") => JsonOk("""{"guest_id":"vm-real-1","status":"shutdown"}"""),
                _ => throw new InvalidOperationException("Stopped VM should not reach Guest.get v2"),
            };
        });
        var stoppedRepo = new DsmVirtualMachineRepository(_ => new DsmApiClient(stoppedHandler, disposeHandler: false));
        var stoppedEx = await Assert.ThrowsAsync<AppErrorException>(() =>
            stoppedRepo.GetConsoleSessionAsync(TestProfile, caps, TestSession, "vm-real-1"));
        Assert.Equal("ErrorVmConsoleRequiresRunning", stoppedEx.SafeMessageKey);
    }

    [Fact]
    public void VmmStorages_PublicApiConvertsMiBToBytesAndDiskDecodersAreStrictlySeparated()
    {
        // 公开 SYNO.Virtualization.API.Storage v1：4194304 MiB == 4 TiB（4,398,046,511,104 字节），绝非 4 MB！
        using var publicStorageDoc = JsonDocument.Parse("""
        {"storages":[{"storage_id":"st-1","storage_name":"VM Storage","host_id":"h-1","host_name":"nas","size":4194304,"used":2097152,"status":"healthy","volume_path":"/volume1"}]}
        """);
        var publicStorages = DsmVirtualMachineRepository.ParseStorages(publicStorageDoc.RootElement, isInternalRepo: false);
        var pubSt = Assert.Single(publicStorages);
        Assert.Equal(4_194_304L * 1024L * 1024L, pubSt.SizeBytes);
        Assert.Equal(2_097_152L * 1024L * 1024L, pubSt.UsedBytes);

        // 公开与内部磁盘解码器严格分离，且缺失控制器绝不静默伪造为 "VirtIO"
        using var publicGuestDoc = JsonDocument.Parse("""
        {"vdisks":[
          {"vdisk_id":"d-1","vdisk_size":204800,"controller":2,"unmap":false},
          {"vdisk_id":"d-2","vdisk_size":1024}
        ]}
        """);
        var pubDisks = DsmVirtualMachineRepository.ParsePublicVirtualDisks(publicGuestDoc.RootElement);
        Assert.Equal(2, pubDisks.Count);
        Assert.Equal(204_800L * 1024L * 1024L, pubDisks[0].SizeBytes);
        Assert.Equal("IDE", pubDisks[0].Controller);
        Assert.Equal(1_024L * 1024L * 1024L, pubDisks[1].SizeBytes);
        Assert.Equal(string.Empty, pubDisks[1].Controller);

        // 内部 get_setting：size 为字节字符串；若缺失 size 而含内部 vdisk_size 则按内部 GiB（而非公开 MiB）换算；均缺失返回 -1 且不伪造 VirtIO
        using var internalSettingsDoc = JsonDocument.Parse("""
        {"vdisks":[
          {"vdisk_id":"d-1","size":"214748364800","vdisk_mode":2,"unmap":false},
          {"vdisk_id":"d-2","vdisk_size":1},
          {"vdisk_id":"d-3"}
        ]}
        """);
        var intDisks = DsmVirtualMachineRepository.ParseInternalSettingsVirtualDisks(internalSettingsDoc.RootElement);
        Assert.Equal(3, intDisks.Count);
        Assert.Equal(214_748_364_800L, intDisks[0].SizeBytes);
        Assert.Equal("IDE", intDisks[0].Controller);
        Assert.Equal(1024L * 1024L * 1024L, intDisks[1].SizeBytes);
        Assert.Equal(string.Empty, intDisks[1].Controller);
        Assert.Equal(-1L, intDisks[2].SizeBytes);
        Assert.Equal(string.Empty, intDisks[2].Controller);

        // 合并检查器磁盘列表时，若内部条目省略容量或控制器，须保留同 VdiskId 公开条目的有效容量与控制器
        var merged = VirtualMachineClusterAggregator.MergeVirtualDisks(
            [new VmVirtualDiskItem("d-1", -1L, string.Empty, true)],
            [new VmVirtualDiskItem("d-1", 204_800L * 1024L * 1024L, "IDE", false)]);
        var mergedDisk = Assert.Single(merged);
        Assert.Equal(204_800L * 1024L * 1024L, mergedDisk.SizeBytes);
        Assert.Equal("IDE", mergedDisk.Controller);
        Assert.True(mergedDisk.Unmap);
    }

    // =========================================================================
    // 5. NAS Administration 测试
    // =========================================================================

    [Fact]
    public void NasProcessesAndGroups_SupportMultiShapeAndExtractExecutableBasename()
    {
        Assert.Equal("synoscgi", DsmNasAdminRepository.ExtractExecutableBasename("/usr/syno/sbin/synoscgi -D --port 5000"));
        Assert.Equal("smbd", DsmNasAdminRepository.ExtractExecutableBasename("/usr/sbin/smbd -F --no-process-group"));

        using var procDoc = JsonDocument.Parse("""
        {"processes":[{"pid":42,"command":"/usr/syno/bin/synodsmnotify --flag arg","cpu":125,"mem":4096,"group_id":"sys"}]}
        """);
        var procs = DsmNasAdminRepository.ParseProcesses(procDoc.RootElement);
        var proc = Assert.Single(procs);
        Assert.Equal("synodsmnotify", proc.Command);
        Assert.Equal(12.5, proc.CpuPercent, 1);

        using var slicesDoc = JsonDocument.Parse("""{"slices":[{"id":"docker","display_name":"Container Manager","status":"running","process_count":5}]}""");
        var groups = DsmNasAdminRepository.ParseProcessGroups(slicesDoc.RootElement);
        var grp = Assert.Single(groups);
        Assert.Equal("docker", grp.Id);
        Assert.Equal(5, grp.ProcessCount);
    }

    [Fact]
    public void NasEthernetRules_AcceptsEthAndOvsEthInterfaces()
    {
        Assert.True(NasEthernetSettingsRules.SafeId("eth0"));
        Assert.True(NasEthernetSettingsRules.SafeId("ovs_eth0"));
        Assert.True(NasEthernetSettingsRules.SafeId("ovs_eth1_0"));
        Assert.False(NasEthernetSettingsRules.SafeId("wlan0"));
        Assert.False(NasEthernetSettingsRules.SafeId("eth0;rm"));

        var ovsIface = new NasEthernetInterface(
            "ovs_eth0", "192.168.1.30", "255.255.255.0", "192.168.1.1",
            "00:11:32:AA:BB:CC", 1000, DhcpEnabled: false, IsDefaultGateway: true,
            Mtu: 1500, VlanEnabled: false, VlanId: null, Dns: "192.168.1.1", Status: "connected");
        Assert.True(NasEthernetSettingsRules.IsValid(ovsIface));
    }

    [Fact]
    public async Task NasTaskScheduler_UsesV2ObjectArraysAndTopLevelHistoryArray()
    {
        string? deletePayload = null, enablePayload = null, runPayload = null;
        int deleteVer = 0, enableVer = 0, runVer = 0;

        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            var api = form["api"];
            var method = form["method"];
            var ver = int.Parse(form["version"]);

            if (api == "SYNO.Core.TaskScheduler")
            {
                switch (method)
                {
                    case "delete":
                        deleteVer = ver;
                        deletePayload = form["tasks"];
                        return JsonOk("{}");
                    case "set_enable":
                        enableVer = ver;
                        enablePayload = form["status"];
                        return JsonOk("{}");
                    case "run":
                        runVer = ver;
                        runPayload = form["tasks"];
                        return JsonOk("{}");
                    case "get_history_status_list":
                        return JsonRaw("""{"success":true,"data":[{"exit_code":0,"exit_type":"normal","start_time":"2026-12-26 00:00:00","stop_time":"2026-12-26 00:00:02","timestamp":1766707200}]}""");
                }
            }

            if (api == "SYNO.Core.EventScheduler" && method == "result_get_file")
            {
                return JsonOk("""{"script_out":"hello stdout","script_in":"stderr text"}""");
            }

            throw new InvalidOperationException($"Unexpected Task call: {api}.{method}");
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Core.TaskScheduler", "entry.cgi", 1, 4),
            ("SYNO.Core.EventScheduler", "entry.cgi", 1, 1));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        await repo.DeleteTasksAsync(TestProfile, caps, TestSession, [new NasTaskTarget(12, "alice")]);
        Assert.Equal(2, deleteVer);
        Assert.Equal("""[{"id":12,"real_owner":"alice"}]""", deletePayload);

        await repo.SetTaskEnabledAsync(TestProfile, caps, TestSession, [new NasTaskEnableTarget(12, "alice", true)]);
        Assert.Equal(2, enableVer);
        Assert.Equal("""[{"id":12,"real_owner":"alice","enable":true}]""", enablePayload);

        await repo.RunTasksAsync(TestProfile, caps, TestSession, [new NasTaskTarget(12, "alice")]);
        Assert.Equal(2, runVer);
        Assert.Equal("""[{"id":12,"real_owner":"alice"}]""", runPayload);

        var history = await repo.GetTaskHistoryAsync(TestProfile, caps, TestSession, 12, "alice");
        var entry = Assert.Single(history);
        Assert.Equal(0, entry.ExitCode);
        Assert.Equal("normal", entry.ExitType);

        var output = await repo.GetTaskOutputAsync(TestProfile, caps, TestSession, "Backup", "1766707200");
        Assert.Equal("hello stdout", output.Stdout);
        Assert.Equal("stderr text", output.Stderr);
    }

    [Fact]
    public async Task NasPackageInstallation_MergesTopLevelEnvelopeAndHandles4501()
    {
        // 顶层 taskid/progress/finished 无 data 包装
        var topOnly = DsmNasAdminRepository.ParsePackageInstallationEnvelope(
            Encoding.UTF8.GetBytes("""{"success":true,"taskid":"@PKG1","progress":0.5,"finished":false,"blqinst":true}"""));
        Assert.Equal("@PKG1", topOnly.TaskId);
        Assert.Equal(0.5, topOnly.Progress);
        Assert.False(topOnly.Finished);
        Assert.True(topOnly.QuickInstall);

        // 顶层与 data 混合
        var merged = DsmNasAdminRepository.ParsePackageInstallationEnvelope(
            Encoding.UTF8.GetBytes("""{"success":true,"taskid":"@PKG2","data":{"progress":1.0,"finished":true}}"""));
        Assert.Equal("@PKG2", merged.TaskId);
        Assert.True(merged.Finished);

        // DSM 4501 未配置默认安装卷
        var err4501 = Assert.Throws<AppErrorException>(() =>
            DsmNasAdminRepository.ParsePackageInstallationEnvelope(
                Encoding.UTF8.GetBytes("""{"success":false,"error":{"code":4501}}""")));
        Assert.Equal(4501, err4501.DsmCode);
        Assert.Equal("ErrorPackageNoDefaultVolume", err4501.SafeMessageKey);

        // Package Center Settings 对 4501 降级为 HasDefaultVolume = false，不抛致命异常
        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            return (form["api"], form["method"]) switch
            {
                ("SYNO.Core.Package.Setting", "get") => JsonOk("""{"enable_autoupdate":true,"autoupdateall":false,"autoupdateimportant":true,"update_channel":false,"trust_level":1,"enable_email":false,"volume_list":[{"mount_point":"/volume1","display":"Volume 1","size_free":"1000","size_total":"2000"}]}"""),
                ("SYNO.Core.Package.Setting.Volume", "get") => JsonError(4501),
                ("SYNO.Core.Package.Installation", "install") => JsonRaw("""{"success":true,"taskid":"@INST1","finished":false,"blqinst":true}"""),
                ("SYNO.Core.Package.Installation", "status") => JsonRaw("""{"success":true,"taskid":"@INST1","progress":1.0,"finished":true}"""),
                _ => throw new InvalidOperationException(),
            };
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Core.Package.Setting", "entry.cgi", 1, 1),
            ("SYNO.Core.Package.Setting.Volume", "entry.cgi", 1, 1),
            ("SYNO.Core.Package.Installation", "entry.cgi", 1, 2));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false))
        {
            PackageInstallPollInterval = TimeSpan.Zero,
        };

        var pkgSettings = await repo.GetPackageCenterSettingsAsync(TestProfile, caps, TestSession);
        Assert.False(pkgSettings.HasDefaultVolume);
        Assert.Null(pkgSettings.DefaultVolumePath);
        Assert.Single(pkgSettings.AvailableVolumes);

        var installResult = await repo.InstallPackageAsync(TestProfile, caps, TestSession, new NasPackageInstallRequest("Docker", "/volume1", QuickInstall: true));
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, installResult.Status);
    }

    [Fact]
    public async Task NasDdnsHardwareZramAccountsAndLegacyKv_EnforceSafetyAndZeroHardcodedEnglish()
    {
        // DDNS 状态分类器覆盖所有 macOS 1.0.20 状态
        Assert.Equal(DdnsStatusKind.Normal, DdnsStatusClassifier.Classify("service_ddns_normal"));
        Assert.Equal(DdnsStatusKind.Updating, DdnsStatusClassifier.Classify("service_ddns_loading"));
        Assert.Equal(DdnsStatusKind.Disabled, DdnsStatusClassifier.Classify("service_ddns_disabled"));
        Assert.Equal(DdnsStatusKind.AuthError, DdnsStatusClassifier.Classify("service_ddns_error_auth_failed"));
        Assert.Equal(DdnsStatusKind.NetworkError, DdnsStatusClassifier.Classify("service_ddns_connect_timeout"));
        Assert.Equal(DdnsStatusKind.HostnameError, DdnsStatusClassifier.Classify("service_ddns_fqdn_invalid"));
        Assert.Equal(DdnsStatusKind.Error, DdnsStatusClassifier.Classify("error"));

        string? sataDeepParam = null;
        string? eunitDeepParam = null;
        string? zramParam = null;
        string? expiredParam = null;

        var handler = new RecordingHandler(req =>
        {
            var form = ParseRequestParams(req);
            return (form["api"], form["method"]) switch
            {
                ("SYNO.Core.Hardware.Hibernation", "set") => Capture(() =>
                {
                    sataDeepParam = form["sata_deep_sleep"];
                    eunitDeepParam = form["eunit_deep_sleep"];
                }, JsonOk("{}")),
                ("SYNO.Core.Hardware.Hibernation", "get") => JsonOk("""{"sata_deep_sleep":1,"eunit_deep_sleep":0,"internal_hd_idletime":20}"""),
                ("SYNO.Core.Hardware.ZRAM", "set") => Capture(() => zramParam = form["enable_zram"], JsonOk("{}")),
                ("SYNO.Core.Hardware.ZRAM", "get") => JsonOk("""{"enable_zram":true,"algorithm":"lz4"}"""),
                ("SYNO.Core.User", "set") => Capture(() => expiredParam = form["expired"], JsonOk("{}")),
                ("SYNO.Core.FileServ.SMB", "get") => JsonOk("""{"enable_smb":true,"workgroup":"WORKGROUP"}"""),
                ("SYNO.Core.Terminal", "get") => JsonOk("""{"enable_ssh":true,"ssh_port":22,"enable_telnet":false}"""),
                ("SYNO.Core.Network", "get") => JsonOk("""{"server_name":"nas-lab","gateway":"192.168.1.1","dns_primary":"1.1.1.1"}"""),
                ("SYNO.Core.Network.Ethernet", "list") => JsonRaw("""{"success":true,"data":[{"ifname":"ovs_eth0","ip":"192.168.1.30","mac":"00:11:32:00:00:01","speed":1000}]}"""),
                _ => JsonOk("{}"),
            };
        });

        var caps = BuildCaps(DsmRequestFormat.Json,
            ("SYNO.Core.Hardware.Hibernation", "entry.cgi", 1, 1),
            ("SYNO.Core.Hardware.ZRAM", "entry.cgi", 1, 1),
            ("SYNO.Core.User", "entry.cgi", 1, 1),
            ("SYNO.Core.FileServ.SMB", "entry.cgi", 1, 3),
            ("SYNO.Core.Terminal", "entry.cgi", 1, 3),
            ("SYNO.Core.Network", "entry.cgi", 1, 1),
            ("SYNO.Core.Network.Ethernet", "entry.cgi", 1, 2));
        var repo = new DsmNasAdminRepository(_ => new DsmApiClient(handler, disposeHandler: false));

        // Hibernation 深度休眠必须编码为 0/1 整型而非布尔
        await repo.SaveHardwarePowerSettingsAsync(TestProfile, caps, TestSession, new NasHardwarePowerUpdate(SataDeepSleep: true, EunitDeepSleep: false));
        Assert.Equal("1", sataDeepParam);
        Assert.Equal("0", eunitDeepParam);

        // ZRAM 保存并回读确认
        var zramRes = await repo.SaveZramSettingsAsync(TestProfile, caps, TestSession, enableZram: true);
        Assert.Equal(MutationResultStatus.ConfirmedSuccess, zramRes.Status);
        Assert.Equal("true", zramParam);

        // 删除保留账号与当前登录账号均须拒绝（PermissionDenied）
        Assert.Equal(MutationResultStatus.PermissionDenied, (await repo.DeleteUserAsync(TestProfile, caps, TestSession, "admin")).Status);
        Assert.Equal(MutationResultStatus.PermissionDenied, (await repo.DeleteUserAsync(TestProfile, caps, TestSession, "alice")).Status);

        // 用户三态 expired 编码
        await repo.UpdateUserAsync(TestProfile, caps, TestSession, new NasUserUpsertRequest("bob", "desc", "bob@example.com", NasUserExpiryState.ScheduledDate, "2027-06-01"));
        Assert.Equal("\"2027-06-01\"", expiredParam);

        // 验证所有兼容 KV 接口绝不包含硬编码英文展示文本
        var allKv = (await repo.ListFileServicesAsync(TestProfile, caps, TestSession))
            .Concat(await repo.ListTerminalInfoAsync(TestProfile, caps, TestSession))
            .Concat(await repo.ListNetworkInfoAsync(TestProfile, caps, TestSession))
            .ToArray();
        foreach (var kv in allKv)
        {
            Assert.NotEqual("ON", kv.Value);
            Assert.NotEqual("OFF", kv.Value);
            Assert.NotEqual("Hostname", kv.Title);
            Assert.DoesNotContain("Port ", kv.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("GW:", kv.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain("DNS:", kv.Detail, StringComparison.Ordinal);
        }
    }

    // =========================================================================
    // 测试辅助桩
    // =========================================================================

    private static CapabilitySet BuildCaps(DsmRequestFormat format, params (string Name, string Path, int Min, int Max)[] items)
    {
        var dict = new Dictionary<string, ApiCapability>(StringComparer.Ordinal);
        foreach (var (name, path, min, max) in items)
        {
            dict[name] = new ApiCapability(name, path, min, max, format);
        }

        return new CapabilitySet(dict);
    }

    private static HttpResponseMessage JsonOk(string dataJson) =>
        JsonRaw("{\"success\":true,\"data\":" + dataJson + "}");

    private static HttpResponseMessage JsonError(int code) =>
        JsonRaw("{\"success\":false,\"error\":{\"code\":" + code + "}}");

    private static HttpResponseMessage JsonRaw(string rawJson) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(rawJson, Encoding.UTF8, "application/json"),
        };

    private static HttpResponseMessage BinaryOk(string mediaType, byte[] bytes)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private static HttpResponseMessage Capture(Action action, HttpResponseMessage response)
    {
        action();
        return response;
    }

    private static Dictionary<string, string> ParseRequestParams(HttpRequestMessage request)
    {
        var raw = request.Method == HttpMethod.Get
            ? request.RequestUri?.Query.TrimStart('?') ?? string.Empty
            : request.Content?.ReadAsStringAsync().GetAwaiter().GetResult() ?? string.Empty;

        var parsed = HttpUtility.ParseQueryString(raw);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string? key in parsed.AllKeys)
        {
            if (key is not null)
            {
                result[key] = parsed[key] ?? string.Empty;
            }
        }

        return result;
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class InMemoryPinStore : ICertificatePinStore
    {
        private readonly Dictionary<string, string> _pins = new(StringComparer.OrdinalIgnoreCase);

        public string? GetPinnedFingerprint(string host, int port) =>
            _pins.TryGetValue($"{host}:{port}", out var value) ? value : null;

        public void SetPinnedFingerprint(string host, int port, string sha256) =>
            _pins[$"{host}:{port}"] = NasProfile.NormalizeFingerprint(sha256) ?? sha256;

        public void RemovePinnedFingerprint(string host, int port) =>
            _pins.Remove($"{host}:{port}");
    }
}
