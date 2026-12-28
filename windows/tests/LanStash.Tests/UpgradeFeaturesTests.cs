using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Chat;
using LanStash.Domain.Features.VirtualMachines;
using LanStash.Infrastructure.Features.Chat;
using LanStash.Infrastructure.Features.VirtualMachines;
using LanStash.Infrastructure.Transport;
using Xunit;

namespace LanStash.Tests;

/// <summary>
/// 针对应用内流式媒体代理、VMM 隔离远程桌面控制台桥接与 Chat 空系统通知过滤的聚焦单测。
/// </summary>
public sealed class UpgradeFeaturesTests
{
    [Fact]
    public async Task LocalMediaStreamServer_ServesLocalFileWithRangeAndTokenIsolation()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"lanstash_media_test_{Guid.NewGuid():N}.bin");
        var payload = Enumerable.Range(0, 64).Select(static i => (byte)i).ToArray();
        await File.WriteAllBytesAsync(tempFile, payload);

        try
        {
            using var server = LocalMediaStreamServer.StartForLocalFile(tempFile, "video/mp4");
            using var http = new HttpClient();

            // 1. 合法令牌完整读取
            using var fullResp = await http.GetAsync(server.MediaUri);
            Assert.Equal(HttpStatusCode.OK, fullResp.StatusCode);
            Assert.Equal("video/mp4", fullResp.Content.Headers.ContentType?.MediaType);
            Assert.Equal(payload, await fullResp.Content.ReadAsByteArrayAsync());

            // 2. 合法令牌 HTTP Range 局部读取
            using var rangeReq = new HttpRequestMessage(HttpMethod.Get, server.MediaUri);
            rangeReq.Headers.Range = new RangeHeaderValue(10, 25);
            using var rangeResp = await http.SendAsync(rangeReq);
            Assert.Equal(HttpStatusCode.PartialContent, rangeResp.StatusCode);
            Assert.Equal(16, rangeResp.Content.Headers.ContentLength);
            Assert.Equal(payload[10..26], await rangeResp.Content.ReadAsByteArrayAsync());

            // 3. 越界 Range 返回 416
            using var oobReq = new HttpRequestMessage(HttpMethod.Get, server.MediaUri);
            oobReq.Headers.Range = new RangeHeaderValue(999, 1024);
            using var oobResp = await http.SendAsync(oobReq);
            Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, oobResp.StatusCode);

            // 4. 错误令牌拒绝访问（403）
            var bogusUri = new Uri($"http://127.0.0.1:{server.Port}/invalid-token");
            using var deniedResp = await http.GetAsync(bogusUri);
            Assert.Equal(HttpStatusCode.Forbidden, deniedResp.StatusCode);

            // 5. 同源静态页面资产附带严苛 CSP
            var htmlUri = server.RegisterStaticAsset(
                Encoding.UTF8.GetBytes("<html></html>"),
                "text/html; charset=utf-8",
                "default-src 'none'; media-src 'self'");
            using var htmlResp = await http.GetAsync(htmlUri);
            Assert.Equal(HttpStatusCode.OK, htmlResp.StatusCode);
            Assert.Contains("default-src 'none'", string.Join(",", htmlResp.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public async Task LocalMediaStreamServer_ProxiesRemoteRangeStream()
    {
        var remoteData = Encoding.ASCII.GetBytes("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ");
        using var server = LocalMediaStreamServer.StartForRemoteStream(
            (rangeStart, rangeEnd, _) =>
            {
                var start = rangeStart ?? 0;
                var end = rangeEnd.HasValue ? Math.Min(rangeEnd.Value, remoteData.Length - 1) : remoteData.Length - 1;
                var slice = remoteData[(int)start..((int)end + 1)];
                var response = new HttpResponseMessage(rangeStart is not null ? HttpStatusCode.PartialContent : HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(slice),
                };
                response.Content.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg");
                response.Content.Headers.ContentLength = slice.Length;
                if (rangeStart is not null)
                {
                    response.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, end, remoteData.Length);
                }

                Stream owned = new OwnedHttpResponseStream(new MemoryStream(slice, writable: false), response);
                return Task.FromResult(owned);
            },
            "audio/mpeg",
            remoteData.Length);

        using var http = new HttpClient();
        using var req = new HttpRequestMessage(HttpMethod.Get, server.MediaUri);
        req.Headers.Range = new RangeHeaderValue(10, 15);
        using var resp = await http.SendAsync(req);

        Assert.Equal(HttpStatusCode.PartialContent, resp.StatusCode);
        Assert.Equal("ABCDEF", await resp.Content.ReadAsStringAsync());
    }

    [Fact]
    public void VmmConsoleBridgeScript_GeneratesHardenedScriptAndRfbCtrlAltDel()
    {
        var origin = new Uri("https://nas.example.local:5001");
        var windowId = Guid.NewGuid();
        var navUri = VmmConsoleSecurityRules.CreateNavigationUri(origin, "guest-1", "Ubuntu VM", "en-us", windowId);
        var wsUri = VmmConsoleSecurityRules.CreateSocketUri(origin, "guest-1", windowId);
        var session = new VmmConsoleSession(
            ProfileId: Guid.NewGuid(),
            GuestId: "guest-1",
            GuestName: "Ubuntu VM",
            KeyboardLayout: "en-us",
            WindowId: windowId,
            NavigationUri: navUri,
            SocketUri: wsUri,
            ManagedCspHeader: VmmConsoleSecurityRules.ManagedContentSecurityPolicy,
            DirectCspHeader: VmmConsoleSecurityRules.BuildDirectContentSecurityPolicy(origin));

        var script = VmmConsoleBridgeScript.BuildWebView2InitScript(session);
        Assert.Contains(wsUri.AbsoluteUri, script, StringComparison.Ordinal);
        Assert.Contains("app/locale/", script, StringComparison.Ordinal);
        Assert.Contains("window.chrome.webview", script, StringComparison.Ordinal);
        Assert.DoesNotContain("Cookie", script, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("base-uri 'none'", VmmConsoleSecurityRules.ManagedContentSecurityPolicy, StringComparison.Ordinal);

        var rfb = VmmConsoleBridgeScript.BuildRfbCtrlAltDeletePayload();
        Assert.Equal(48, rfb.Length);
        // 第 1 帧为按下 Control_L (0xFFE3)，第 6 帧为抬起 Control_L (0xFFE3)
        Assert.Equal(4, rfb[0]);
        Assert.Equal(1, rfb[1]);
        Assert.Equal(0xFF, rfb[6]);
        Assert.Equal(0xE3, rfb[7]);
        Assert.Equal(4, rfb[40]);
        Assert.Equal(0, rfb[41]);
        Assert.Equal(0xFF, rfb[46]);
        Assert.Equal(0xE3, rfb[47]);
    }

    [Fact]
    public void VmmConsoleTransport_ValidatesStrictAndSynologyEquivalentMimeTypes()
    {
        Assert.True(VmmConsoleTransport.IsAcceptedMimeType("text/javascript", "application/javascript"));
        Assert.True(VmmConsoleTransport.IsAcceptedMimeType("audio/ogg", "application/octet-stream"));
        Assert.True(VmmConsoleTransport.IsAcceptedMimeType("audio/mpeg", "audio/mp3"));
        Assert.True(VmmConsoleTransport.IsAcceptedMimeType("font/woff2", "application/octet-stream"));
        Assert.False(VmmConsoleTransport.IsAcceptedMimeType("text/javascript", "text/html"));
        Assert.False(VmmConsoleTransport.IsAcceptedMimeType("application/json", "text/plain"));
    }

    [Fact]
    public void ChatPostParsing_FiltersEmptyAuxiliarySynobotRecordsAndClassifiesRealSystemNotices()
    {
        const string json = """
        {
          "posts": [
            {
              "post_id": "1001",
              "channel_id": "10",
              "creator_id": 1,
              "message": "",
              "type": "normal",
              "create_at": 1730000000000
            },
            {
              "post_id": "1002",
              "channel_id": "10",
              "creator_id": 2,
              "message": "Hello WhatsApp style",
              "type": "normal",
              "create_at": 1730000001000
            },
            {
              "post_id": "1003",
              "channel_id": "10",
              "creator_id": 99,
              "message": "",
              "type": "system",
              "create_at": 1730000002000,
              "props": {
                "system_message": "User pinned a message"
              }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var posts = DsmChatRepository.ParsePosts(doc.RootElement, "posts", "10");

        // 空辅助记录 1001 被过滤，不再渲染“（系统或机器人通知）”占位气泡
        Assert.Equal(2, posts.Count);
        Assert.DoesNotContain(posts, static p => p.PostId == "1001");

        var regular = posts.Single(static p => p.PostId == "1002");
        Assert.True(ChatPostDisplayRules.ShouldDisplayPost(regular));
        Assert.False(ChatPostDisplayRules.IsSystemOrBotNotice(regular, "alice"));

        var sysNotice = posts.Single(static p => p.PostId == "1003");
        Assert.True(ChatPostDisplayRules.ShouldDisplayPost(sysNotice));
        Assert.True(ChatPostDisplayRules.IsSystemOrBotNotice(sysNotice, "synobot"));
        Assert.Equal("User pinned a message", sysNotice.Message);

        var syntheticEmpty = new ChatPost("9999", "10", 99, string.Empty, "normal", 1730000000, null, null, false, false, 0, null);
        Assert.False(ChatPostDisplayRules.ShouldDisplayPost(syntheticEmpty));
    }

    [Fact]
    public async Task LocalMediaStreamServer_UnknownLengthUpstream200DoesNotCorruptStreamAndMaps416()
    {
        var fullBytes = Encoding.ASCII.GetBytes("HELLOWORLD123456");

        // 1. 上游忽略 Range 且总长度未知时，不得跳过前缀后伪装 200 OK，应完整从字节 0 返回
        using (var server = LocalMediaStreamServer.StartForRemoteStream(
            (_, _, _) =>
            {
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(fullBytes),
                };
                resp.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
                resp.Content.Headers.ContentLength = null;
                Stream owned = new OwnedHttpResponseStream(new MemoryStream(fullBytes, writable: false), resp);
                return Task.FromResult(owned);
            },
            "video/mp4",
            knownLength: null))
        {
            using var http = new HttpClient();
            using var req = new HttpRequestMessage(HttpMethod.Get, server.MediaUri);
            req.Headers.Range = new RangeHeaderValue(5, 10);
            using var resp = await http.SendAsync(req);

            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            Assert.Equal("HELLOWORLD123456", await resp.Content.ReadAsStringAsync());
        }

        // 2. 上游抛出 HTTP 416 时应准确映射为 416 Range Not Satisfiable，而非 502 Bad Gateway
        using (var server416 = LocalMediaStreamServer.StartForRemoteStream(
            (_, _, _) => throw new AppErrorException(
                AppErrorCategory.InvalidResponse,
                false,
                "ErrorInvalidResponse",
                httpStatus: (int)HttpStatusCode.RequestedRangeNotSatisfiable),
            "video/mp4",
            knownLength: null))
        {
            using var http = new HttpClient();
            using var req = new HttpRequestMessage(HttpMethod.Get, server416.MediaUri);
            req.Headers.Range = new RangeHeaderValue(999, null);
            using var resp = await http.SendAsync(req);

            Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, resp.StatusCode);
        }
    }

    [Fact]
    public async Task DsmApiClient_SendConsoleResourceGetAsync_RejectsNonHttpsOrMismatchedAuthority()
    {
        var profile = new NasProfile(Guid.NewGuid(), "Lab", "nas.example.local", 5001);
        var session = new AuthSession("sid-test", "token-test", "did-test", false);
        using var client = new DsmApiClient(new HttpClientHandler());

        var exHttp = await Assert.ThrowsAsync<AppErrorException>(() =>
            client.SendConsoleResourceGetAsync(profile, new Uri("http://nas.example.local:5001/webman/3rdparty/Virtualization/noVNC/vnc.html"), session, "text/html"));
        Assert.Equal(AppErrorCategory.PermissionDenied, exHttp.Category);

        var exHost = await Assert.ThrowsAsync<AppErrorException>(() =>
            client.SendConsoleResourceGetAsync(profile, new Uri("https://evil.example.local:5001/webman/3rdparty/Virtualization/noVNC/vnc.html"), session, "text/html"));
        Assert.Equal(AppErrorCategory.PermissionDenied, exHost.Category);

        var exPort = await Assert.ThrowsAsync<AppErrorException>(() =>
            client.SendConsoleResourceGetAsync(profile, new Uri("https://nas.example.local:5000/webman/3rdparty/Virtualization/noVNC/vnc.html"), session, "text/html"));
        Assert.Equal(AppErrorCategory.PermissionDenied, exPort.Category);
    }
}
