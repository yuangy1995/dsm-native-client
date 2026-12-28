using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using LanStash.Application.Session;
using LanStash.Application.Transfers;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;
using LanStash.Domain.Storage;
using LanStash.Infrastructure.Discovery;
using LanStash.Infrastructure.Features.Auth;
using LanStash.Infrastructure.Recovery;
using LanStash.Infrastructure.Security;
using LanStash.Infrastructure.Transport;
using Xunit;

namespace LanStash.Tests;

public sealed class CoreInfraUpgradeTests
{
    // =========================================================================
    // 1. AppPaths 隔离数据目录优先级与预览缓存清理
    // =========================================================================

    [Fact]
    public void AppPathsResolvesPriorityOrderAndParsesCliArgs()
    {
        var originalEnv = Environment.GetEnvironmentVariable(AppPaths.DataDirEnvironmentVariable);
        var tempRoot = CreateTempDirectory();
        var explicitDir = Path.Combine(tempRoot, "explicit");
        var cliDir = Path.Combine(tempRoot, "cli");
        var envDir = Path.Combine(tempRoot, "env");

        try
        {
            Assert.Equal(cliDir, AppPaths.ExtractDataDirArgument(["--foo", "--data-dir", cliDir]));
            Assert.Equal(cliDir, AppPaths.ExtractDataDirArgument([$"--data-dir={cliDir}"]));
            Assert.Null(AppPaths.ExtractDataDirArgument(["--data-dir"]));

            Environment.SetEnvironmentVariable(AppPaths.DataDirEnvironmentVariable, envDir);
            AppPaths.ConfigureExplicitOverride(null);
            Assert.Equal(Path.GetFullPath(envDir), AppPaths.ResolveDataDirectory());

            AppPaths.ConfigureExplicitOverride(cliDir);
            Assert.Equal(Path.GetFullPath(cliDir), AppPaths.ResolveDataDirectory());
            Assert.Equal(Path.GetFullPath(explicitDir), AppPaths.ResolveDataDirectory(explicitDir));

            Assert.Equal(Path.Combine(Path.GetFullPath(cliDir), "preview-cache"), AppPaths.PreviewCacheDirectory);
            Assert.Equal(Path.Combine(Path.GetFullPath(cliDir), "recovery"), AppPaths.RecoveryDirectory);
            Assert.Equal(Path.Combine(Path.GetFullPath(cliDir), "language.txt"), AppPaths.LanguagePreferencePath);
            Assert.Equal(Path.Combine(Path.GetFullPath(cliDir), "certificate-pins.json"), AppPaths.CertificatePinsPath);
            Assert.Equal(Path.Combine(Path.GetFullPath(cliDir), "profiles.json"), AppPaths.ProfilesPath);
            Assert.Equal(Path.Combine(Path.GetFullPath(cliDir), "appearance.json"), AppPaths.AppearancePath);
            Assert.Equal(Path.Combine(Path.GetFullPath(cliDir), "cloud-drive.json"), AppPaths.CloudDriveConfigPath);

            AppPaths.ConfigureExplicitOverride(null);
            Environment.SetEnvironmentVariable(AppPaths.DataDirEnvironmentVariable, null);
            var fallback = AppPaths.ResolveDataDirectory();
            Assert.EndsWith("LanStash", fallback, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            AppPaths.ConfigureExplicitOverride(null);
            Environment.SetEnvironmentVariable(AppPaths.DataDirEnvironmentVariable, originalEnv);
            SafeDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void AppPathsCleanupPreviewCacheEvictsOldestFilesFirst()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var cacheDir = AppPaths.GetPreviewCacheDirectory(tempRoot);
            Directory.CreateDirectory(cacheDir);

            var oldest = Path.Combine(cacheDir, "oldest.bin");
            var middle = Path.Combine(cacheDir, "middle.bin");
            var newest = Path.Combine(cacheDir, "newest.bin");

            File.WriteAllBytes(oldest, new byte[1000]);
            File.WriteAllBytes(middle, new byte[1000]);
            File.WriteAllBytes(newest, new byte[1000]);

            var now = DateTime.UtcNow;
            File.SetLastWriteTimeUtc(oldest, now.AddMinutes(-30));
            File.SetLastWriteTimeUtc(middle, now.AddMinutes(-15));
            File.SetLastWriteTimeUtc(newest, now.AddMinutes(-1));

            Assert.Equal(3000L, AppPaths.GetPreviewCacheSizeBytes(tempRoot));

            var deleted = AppPaths.CleanupPreviewCache(maxBytes: 1500, dataDirectory: tempRoot);
            Assert.Equal(2, deleted);
            Assert.False(File.Exists(oldest));
            Assert.False(File.Exists(middle));
            Assert.True(File.Exists(newest));
            Assert.Equal(1000L, AppPaths.GetPreviewCacheSizeBytes(tempRoot));

            var clearedAll = AppPaths.CleanupPreviewCache(maxBytes: 0, dataDirectory: tempRoot);
            Assert.Equal(1, clearedAll);
            Assert.Equal(0L, AppPaths.GetPreviewCacheSizeBytes(tempRoot));
        }
        finally
        {
            SafeDeleteDirectory(tempRoot);
        }
    }

    // =========================================================================
    // 2. DsmApiClient 池化复用、超时控制、Package.Installation 合并与 JSON 编码
    // =========================================================================

    [Fact]
    public void DsmApiClientPoolsHttpClientPerHostPortAndPinRevision()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var pinStore = new FileCertificatePinStore(Path.Combine(tempRoot, "pins.json"));
            var trustHandler = new WindowsCertificateTrustHandler(pinStore);
            var profile = new NasProfile(Guid.NewGuid(), "Home", "192.168.1.50", 5001);
            var otherPortProfile = new NasProfile(profile.Id, "Home", "192.168.1.50", 5006);

            using var client1 = new DsmApiClient(trustHandler, profile.Id, profile.EffectivePort);
            using var client2 = new DsmApiClient(trustHandler, profile.Id, profile.EffectivePort);

            var pooled1 = client1.ResolveHttpClient(profile);
            var pooled2 = client2.ResolveHttpClient(profile);
            var pooledOtherPort = client1.ResolveHttpClient(otherPortProfile);

            Assert.Same(pooled1, pooled2);
            Assert.NotSame(pooled1, pooledOtherPort);
            Assert.Equal(Timeout.InfiniteTimeSpan, pooled1.Timeout);

            // 更新证书钉扎后 Revision 递增，必须切换到全新 HttpClient 防止沿用旧 TLS 会话。
            pinStore.SetPinnedFingerprint(profile.Host, profile.EffectivePort, new string('A', 64));
            var pooledAfterPinChange = client1.ResolveHttpClient(profile);
            Assert.NotSame(pooled1, pooledAfterPinChange);
        }
        finally
        {
            SafeDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task DsmApiClientEnforcesJsonTimeoutButAllowsLongRunningMultipartUpload()
    {
        var profile = new NasProfile(Guid.NewGuid(), "Lab", "192.168.1.10");
        var session = new AuthSession("sid-1", "tok-1", null, false);

        // JSON 接口超过 JsonTimeout 应映射为可重试 Timeout。
        var slowJsonHandler = new AsyncStubHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using (var client = new DsmApiClient(slowJsonHandler) { JsonTimeout = TimeSpan.FromMilliseconds(80) })
        {
            var ex = await Assert.ThrowsAsync<AppErrorException>(() =>
                client.SendJsonAsync(profile, "entry.cgi", "SYNO.API.Info", "query", 1));
            Assert.Equal(AppErrorCategory.Timeout, ex.Category);
            Assert.True(ex.IsRetryable);
        }

        // Multipart 上传不受 45s/短 JsonTimeout 截断，且文件分片必须位于最后。
        string? capturedMultipartBody = null;
        var uploadHandler = new AsyncStubHandler(async (req, ct) =>
        {
            capturedMultipartBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"success":true}""", Encoding.UTF8, "application/json"),
            };
        });

        using (var client = new DsmApiClient(uploadHandler)
        {
            JsonTimeout = TimeSpan.FromMilliseconds(30),
            StreamTimeout = TimeSpan.FromSeconds(5),
        })
        {
            await using var slowStream = new ChunkedDelayedReadStream(
                Encoding.UTF8.GetBytes("hello-nas-multipart-payload"),
                chunkSize: 6,
                delayPerChunk: TimeSpan.FromMilliseconds(20));

            long lastReported = 0;
            var progress = new SyncProgress<long>(v => lastReported = v);

            var data = await client.SendMultipartAsync(
                profile,
                "entry.cgi",
                "SYNO.FileStation.Upload",
                "upload",
                2,
                new Dictionary<string, string> { ["path"] = "/docs", ["overwrite"] = "true" },
                "file",
                "demo.txt",
                slowStream,
                session,
                progress);

            Assert.Equal(JsonValueKind.Object, data.ValueKind);
            Assert.Equal(27L, lastReported);
            Assert.NotNull(capturedMultipartBody);

            var tokenIdx = capturedMultipartBody!.IndexOf("name=SynoToken", StringComparison.Ordinal);
            if (tokenIdx < 0)
            {
                tokenIdx = capturedMultipartBody.IndexOf("name=\"SynoToken\"", StringComparison.Ordinal);
            }

            var fileIdx = capturedMultipartBody.IndexOf("filename=demo.txt", StringComparison.Ordinal);
            if (fileIdx < 0)
            {
                fileIdx = capturedMultipartBody.IndexOf("filename=\"demo.txt\"", StringComparison.Ordinal);
            }

            Assert.True(tokenIdx >= 0 && fileIdx > tokenIdx, "File part must always be emitted last.");
        }
    }

    [Fact]
    public async Task DsmApiClientSendMultipartBytesPlacesFilePartLast()
    {
        var profile = new NasProfile(Guid.NewGuid(), "Lab", "192.168.1.10");
        var session = new AuthSession("sid-1", "tok-9", null, false);
        string? capturedBody = null;

        var handler = new AsyncStubHandler(async (req, ct) =>
        {
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"success":true,"taskid":"@SYNOPKG_UPLOAD_1"}""", Encoding.UTF8, "application/json"),
            };
        });

        using var client = new DsmApiClient(handler);
        var result = await client.SendMultipartBytesAsync(
            profile,
            "entry.cgi",
            DsmApiClient.PackageInstallationApiName,
            "upload",
            1,
            new Dictionary<string, string> { ["verify"] = "true" },
            "file",
            "pkg.spk",
            Encoding.UTF8.GetBytes("SPK-BYTES"),
            session);

        Assert.Equal("@SYNOPKG_UPLOAD_1", result.GetProperty("taskid").GetString());
        Assert.NotNull(capturedBody);
        var verifyIdx = capturedBody!.IndexOf("verify", StringComparison.Ordinal);
        var payloadIdx = capturedBody.IndexOf("SPK-BYTES", StringComparison.Ordinal);
        Assert.True(verifyIdx >= 0 && payloadIdx > verifyIdx);
    }

    [Fact]
    public void DsmApiClientParseEnvelopeMergesPackageInstallationTopLevelFields()
    {
        var requestId = Guid.NewGuid();

        // 1. 无 data 节点，顶层直接返回 taskid / progress / finished。
        var topOnlyBytes = Encoding.UTF8.GetBytes(
            """{"success":true,"taskid":"@SYNOPKG_INSTALL_1","progress":0.65,"finished":false}""");
        var topOnly = DsmApiClient.ParseDsmEnvelope(
            topOnlyBytes,
            DsmErrorContext.General,
            requestId,
            DsmApiClient.PackageInstallationApiName);

        Assert.Equal("@SYNOPKG_INSTALL_1", topOnly.GetProperty("taskid").GetString());
        Assert.Equal(0.65, topOnly.GetProperty("progress").GetDouble(), 2);
        Assert.False(topOnly.GetProperty("finished").GetBoolean());

        // 2. data 与顶层字段并存时合并两者，且 data 中已有字段优先不被顶层覆盖。
        var mergedBytes = Encoding.UTF8.GetBytes(
            """{"success":true,"data":{"username":"admin","progress":0.9},"taskid":"@SYNOPKG_INSTALL_2","progress":0.1,"finished":true}""");
        var merged = DsmApiClient.ParseDsmEnvelope(
            mergedBytes,
            DsmErrorContext.General,
            requestId,
            DsmApiClient.PackageInstallationApiName);

        Assert.Equal("admin", merged.GetProperty("username").GetString());
        Assert.Equal("@SYNOPKG_INSTALL_2", merged.GetProperty("taskid").GetString());
        Assert.Equal(0.9, merged.GetProperty("progress").GetDouble(), 2);
        Assert.True(merged.GetProperty("finished").GetBoolean());

        // 3. 普通接口空 data 成功信封返回空对象。
        var emptyBytes = Encoding.UTF8.GetBytes("""{"success":true}""");
        var empty = DsmApiClient.ParseDsmEnvelope(emptyBytes, DsmErrorContext.General, requestId);
        Assert.Equal(JsonValueKind.Object, empty.ValueKind);
    }

    [Fact]
    public void DsmApiClientEncodeJsonFormatValuePreservesQuotedStringIdsAndLeadingZeros()
    {
        Assert.Equal("\"12345\"", DsmApiClient.EncodeJsonFormatValue(DsmApiClient.QuoteJsonString("12345")));
        Assert.Equal("\"00123\"", DsmApiClient.EncodeJsonFormatValue("00123"));
        Assert.Equal("\"+42\"", DsmApiClient.EncodeJsonFormatValue("+42"));
        Assert.Equal("42", DsmApiClient.EncodeJsonFormatValue("42"));
        Assert.Equal("0", DsmApiClient.EncodeJsonFormatValue("0"));
        Assert.Equal("-15", DsmApiClient.EncodeJsonFormatValue("-15"));
        Assert.Equal("true", DsmApiClient.EncodeJsonFormatValue("true"));
        Assert.Equal("false", DsmApiClient.EncodeJsonFormatValue("false"));
        Assert.Equal("null", DsmApiClient.EncodeJsonFormatValue("null"));
        Assert.Equal("[\"/a\",\"/b\"]", DsmApiClient.EncodeJsonFormatValue("[\"/a\",\"/b\"]"));
        Assert.Equal("{\"k\":1}", DsmApiClient.EncodeJsonFormatValue("{\"k\":1}"));
        Assert.Equal("\"hello\"", DsmApiClient.EncodeJsonFormatValue("hello"));
        Assert.Equal("\"\\\"a\\\" and \\\"b\\\"\"", DsmApiClient.EncodeJsonFormatValue("\"a\" and \"b\""));
    }

    [Fact]
    public async Task DsmApiClientSendRangeStreamAndOwnedStreamDisposeSafely()
    {
        var profile = new NasProfile(Guid.NewGuid(), "Lab", "192.168.1.10");
        var session = new AuthSession("sid-1", "tok-1", null, false);
        RangeHeaderValue? capturedRange = null;
        var responseDisposed = false;

        var handler = new AsyncStubHandler((req, _) =>
        {
            capturedRange = req.Headers.Range;
            var payload = Encoding.UTF8.GetBytes("0123456789");
            var response = new HttpResponseMessage(HttpStatusCode.PartialContent)
            {
                Content = new DisposableTrackingContent(payload, () => responseDisposed = true),
            };
            response.Headers.AcceptRanges.Add("bytes");
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("video/mp4");
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(10, 19, 100);
            return Task.FromResult(response);
        });

        using var client = new DsmApiClient(handler);
        await using (var stream = await client.SendRangeStreamAsync(
            profile,
            "entry.cgi",
            "SYNO.FileStation.Download",
            "download",
            2,
            start: 10,
            end: 19,
            session: session))
        {
            Assert.NotNull(capturedRange);
            Assert.Single(capturedRange!.Ranges);
            Assert.Equal(10L, capturedRange.Ranges.First().From!.Value);
            Assert.Equal(19L, capturedRange.Ranges.First().To!.Value);
            Assert.True(stream.SupportsRanges);
            Assert.Equal("video/mp4", stream.ContentType);

            using var reader = new StreamReader(stream, Encoding.UTF8, leaveOpen: true);
            Assert.Equal("0123456789", await reader.ReadToEndAsync());
        }

        Assert.True(responseDisposed);

        // 若下载端点返回无 Content-Disposition 的 DSM JSON 错误信封，必须抛出对应 AppErrorException。
        var jsonErrorHandler = new AsyncStubHandler((_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"success":false,"error":{"code":408}}""", Encoding.UTF8, "application/json"),
            }));
        using var errorClient = new DsmApiClient(jsonErrorHandler);
        var errorEx = await Assert.ThrowsAsync<AppErrorException>(() =>
            errorClient.SendStreamOwnedAsync(profile, "entry.cgi", "SYNO.FileStation.Download", "download", 2, session: session));
        Assert.Equal(AppErrorCategory.NotFound, errorEx.Category);
    }

    // =========================================================================
    // 3. 证书指纹钉扎、不匹配阻断、跨线程上下文捕获与吊销管理
    // =========================================================================

    [Fact]
    public async Task CertificateTrustValidatesPinsBlocksMismatchCapturesAcrossThreadsAndRevokes()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var pinPath = Path.Combine(tempRoot, "certificate-pins.json");
            var pinStore = new FileCertificatePinStore(pinPath);
            var handler = new WindowsCertificateTrustHandler(pinStore);
            var profileId = Guid.NewGuid();

            using var certA = CreateSelfSignedCert("CN=nas-a.local");
            using var certB = CreateSelfSignedCert("CN=nas-b.local");
            var shaA = Convert.ToHexString(certA.GetCertHash(HashAlgorithmName.SHA256));
            var shaB = Convert.ToHexString(certB.GetCertHash(HashAlgorithmName.SHA256));

            // 未钉扎且存在链错误 -> UntrustedCertificate，且在线程池后台线程校验后主线程可稳定消费。
            var acceptedUntrusted = await Task.Run(() =>
                handler.ValidateServerCertificate(profileId, "192.168.1.99", 5001, certA, SslPolicyErrors.RemoteCertificateChainErrors));
            Assert.False(acceptedUntrusted);

            var untrustedPrompt = handler.ConsumeLastFailure("192.168.1.99", 5001);
            Assert.NotNull(untrustedPrompt);
            Assert.Equal(CertificateTrustFailureKind.UntrustedCertificate, untrustedPrompt!.FailureKind);
            Assert.Equal(shaA, untrustedPrompt.PresentedSha256);
            Assert.Null(handler.ConsumeLastFailure("192.168.1.99", 5001));

            // 钉扎证书 A 后，静态校验与实例校验均应通过。
            var revBefore = pinStore.Revision;
            pinStore.SetPinnedFingerprint("192.168.1.99", 5001, shaA);
            Assert.True(pinStore.Revision > revBefore);

            Assert.True(WindowsCertificateTrustHandler.ValidateServerCertificate(
                pinStore,
                profileId,
                "192.168.1.99",
                5001,
                certA,
                SslPolicyErrors.RemoteCertificateChainErrors,
                explicitPinnedSha256: null,
                out var noError));
            Assert.Null(noError);

            // 当服务端换用证书 B（即使系统链无错）也必须按 PinnedCertificateChanged 阻断。
            var acceptedMismatch = WindowsCertificateTrustHandler.ValidateServerCertificate(
                pinStore,
                profileId,
                "192.168.1.99",
                5001,
                certB,
                SslPolicyErrors.None,
                explicitPinnedSha256: null,
                out var mismatchPrompt);
            Assert.False(acceptedMismatch);
            Assert.NotNull(mismatchPrompt);
            Assert.Equal(CertificateTrustFailureKind.PinnedCertificateChanged, mismatchPrompt!.FailureKind);
            Assert.Equal(shaA, mismatchPrompt.ExpectedPinnedSha256);
            Assert.Equal(shaB, mismatchPrompt.PresentedSha256);

            // ListPinsAsync 与 RemovePinAsync 支持设置页检查与吊销。
            var listed = await pinStore.ListPinsAsync();
            Assert.Single(listed);
            Assert.Equal("192.168.1.99:5001", listed[0].HostPortKey);
            Assert.Equal(shaA, listed[0].FingerprintSha256);

            var revBeforeRemove = pinStore.Revision;
            Assert.True(await pinStore.RemovePinAsync("192.168.1.99:5001"));
            Assert.True(pinStore.Revision > revBeforeRemove);
            Assert.Empty(await pinStore.ListPinsAsync());

            var reloaded = new FileCertificatePinStore(pinPath);
            Assert.Empty(await reloaded.ListPinsAsync());
        }
        finally
        {
            SafeDeleteDirectory(tempRoot);
        }
    }

    // =========================================================================
    // 4. 认证 v7 / 2FA 信任设备 DID、会话协调、IsPrivateLanHost 与 WorkspaceSection
    // =========================================================================

    [Fact]
    public async Task AuthRepositorySupportsV7DeviceTrustAndRedactsAuthSessionToString()
    {
        var profile = new NasProfile(Guid.NewGuid(), "Lab", "192.168.1.10");
        string? capturedFormBody = null;
        var handler = new AsyncStubHandler(async (req, ct) =>
        {
            capturedFormBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"success":true,"data":{"sid":"super-secret-sid","synotoken":"super-secret-tok","did":"trusted-device-did","is_portal_port":false}}""",
                    Encoding.UTF8,
                    "application/json"),
            };
        });

        var caps = new CapabilitySet(new Dictionary<string, ApiCapability>
        {
            ["SYNO.API.Auth"] = new("SYNO.API.Auth", "entry.cgi", 1, 7, DsmRequestFormat.Form),
        });

        var repo = new DsmAuthRepository(_ => new DsmApiClient(handler));
        var session = await repo.LoginAsync(
            profile,
            caps,
            "alice",
            "pass123",
            otpCode: "123456",
            deviceId: "prev-did-001",
            deviceName: "Workstation-Win",
            enableDeviceToken: true);

        Assert.NotNull(capturedFormBody);
        Assert.Contains("version=7", capturedFormBody!, StringComparison.Ordinal);
        Assert.Contains("enable_syno_token=yes", capturedFormBody, StringComparison.Ordinal);
        Assert.Contains("enable_device_token=yes", capturedFormBody, StringComparison.Ordinal);
        Assert.Contains("device_id=prev-did-001", capturedFormBody, StringComparison.Ordinal);
        Assert.Contains("device_name=Workstation-Win", capturedFormBody, StringComparison.Ordinal);
        Assert.Contains("otp_code=123456", capturedFormBody, StringComparison.Ordinal);

        Assert.Equal("trusted-device-did", session.Did);
        var safeText = session.ToString();
        Assert.DoesNotContain("super-secret-sid", safeText, StringComparison.Ordinal);
        Assert.DoesNotContain("super-secret-tok", safeText, StringComparison.Ordinal);
        Assert.DoesNotContain("trusted-device-did", safeText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.10.20.30", true)]
    [InlineData("::1", true)]
    [InlineData("[::1]", true)]
    [InlineData("localhost", true)]
    [InlineData("diskstation.local", true)]
    [InlineData("10.0.0.1", true)]
    [InlineData("10.255.255.254", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.20.10.5", true)]
    [InlineData("172.31.255.254", true)]
    [InlineData("192.168.0.1", true)]
    [InlineData("192.168.255.254", true)]
    [InlineData("fc00::1", true)]
    [InlineData("fd12:3456:789a::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("::ffff:192.168.1.50", true)]
    [InlineData("172.15.255.255", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("203.0.113.10", false)]
    [InlineData("2001:4860:4860::8888", false)]
    [InlineData("nas.example.com", false)]
    [InlineData("", false)]
    public void IsPrivateLanHostRecognizesRfc1918LoopbackAndIpv6LocalRanges(string host, bool expected)
    {
        Assert.Equal(expected, AppSessionCoordinator.IsPrivateLanHost(host));
    }

    [Fact]
    public async Task AppSessionCoordinatorReportsStagesPersistsDidAndDisconnectsSingleNas()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var profileStore = new FileProfileStore(Path.Combine(tempRoot, "profiles.json"));
            var sessionStore = new DpapiSessionSecureStore(Path.Combine(tempRoot, "sessions"));
            var passwordStore = new DpapiPasswordSecureStore(Path.Combine(tempRoot, "credentials"));
            var pinStore = new FileCertificatePinStore(Path.Combine(tempRoot, "pins.json"));
            var fakeAuth = new FakeAuthRepository();
            using var qcResolver = new DsmQuickConnectResolver();

            var coordinator = new AppSessionCoordinator(
                profileStore,
                sessionStore,
                passwordStore,
                pinStore,
                fakeAuth,
                qcResolver);

            var observedStages = new List<ConnectionProgressStage>();
            coordinator.ConnectionProgressChanged += (_, e) => observedStages.Add(e.Stage);

            var nasA = new NasProfile(Guid.NewGuid(), "NAS A", "192.168.1.10");
            var nasB = new NasProfile(Guid.NewGuid(), "NAS B", "10.0.0.20");

            var ctxA = await coordinator.ConnectAsync(
                nasA,
                "alice",
                "pwA",
                otpCode: "654321",
                rememberPassword: false,
                autoLoginEnabled: false,
                rememberDevice: true);

            Assert.Contains(ConnectionProgressStage.ProbingLan, observedStages);
            Assert.Contains(ConnectionProgressStage.CheckingCertificate, observedStages);
            Assert.Contains(ConnectionProgressStage.DiscoveringCapabilities, observedStages);
            Assert.Contains(ConnectionProgressStage.Authenticating, observedStages);
            Assert.Contains(ConnectionProgressStage.LoadingPrivileges, observedStages);

            Assert.Equal("did-from-server", await sessionStore.LoadDeviceIdAsync(nasA.Id));

            var ctxB = await coordinator.ConnectAsync(nasB, "bob", "pwB");
            Assert.Equal(2, coordinator.ConnectedWorkspaces.Count);
            Assert.Equal(nasB.Id, coordinator.ActiveWorkspace!.SavedProfile.Id);

            // 仅断开 NAS B，NAS A 必须保持在线且自动成为活动工作区。
            await coordinator.DisconnectProfileAsync(nasB.Id);
            Assert.False(ctxB.Lease.IsCurrent);
            Assert.True(ctxA.Lease.IsCurrent);
            Assert.Single(coordinator.ConnectedWorkspaces);
            Assert.Equal(nasA.Id, coordinator.ActiveWorkspace!.SavedProfile.Id);

            // 断开后重连 NAS A 应自动携带已保存的 DID。
            await coordinator.DisconnectProfileAsync(nasA.Id);
            Assert.Equal("did-from-server", await sessionStore.LoadDeviceIdAsync(nasA.Id));
            await coordinator.ConnectAsync(nasA, "alice", "pwA");
            Assert.Equal("did-from-server", fakeAuth.LastSubmittedDeviceId);

            // 验证重命名与排序。
            await coordinator.RenameProfileAsync(nasA.Id, "NAS A Renamed");
            Assert.Equal("NAS A Renamed", coordinator.Profiles.First(p => p.Id == nasA.Id).DisplayName);
            await coordinator.MoveProfileAsync(nasB.Id, -1);
            Assert.Equal(nasB.Id, coordinator.Profiles[0].Id);
        }
        finally
        {
            SafeDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task AppSessionCoordinatorRevokeCertificatePinClearsStoreProfilesAndConnectedWorkspaces()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var profileStore = new FileProfileStore(Path.Combine(tempRoot, "profiles.json"));
            var sessionStore = new DpapiSessionSecureStore(Path.Combine(tempRoot, "sessions"));
            var passwordStore = new DpapiPasswordSecureStore(Path.Combine(tempRoot, "credentials"));
            var pinStore = new FileCertificatePinStore(Path.Combine(tempRoot, "pins.json"));
            var fakeAuth = new FakeAuthRepository();
            using var qcResolver = new DsmQuickConnectResolver();

            var pinnedFp = new string('B', 64);
            var unrelatedFp = new string('C', 64);
            var nasDirect = new NasProfile(Guid.NewGuid(), "Direct NAS", "192.168.1.88", 5001, pinnedCertificateSha256: pinnedFp);
            var nasQcSameCert = new NasProfile(Guid.NewGuid(), "QC Same Cert", "myquicknas", 5001, pinnedCertificateSha256: pinnedFp);
            var nasOther = new NasProfile(Guid.NewGuid(), "Other NAS", "192.168.1.99", 5001, pinnedCertificateSha256: unrelatedFp);

            await profileStore.SaveAllAsync([nasDirect, nasQcSameCert, nasOther]);
            pinStore.SetPinnedFingerprint("192.168.1.88", 5001, pinnedFp);
            pinStore.SetPinnedFingerprint("192.168.1.99", 5001, unrelatedFp);

            var coordinator = new AppSessionCoordinator(
                profileStore,
                sessionStore,
                passwordStore,
                pinStore,
                fakeAuth,
                qcResolver);
            await coordinator.InitializeAsync();
            var ctx = await coordinator.ConnectAsync(nasDirect, "alice", "pw");

            Assert.Equal(pinnedFp, pinStore.GetPinnedFingerprint("192.168.1.88", 5001));
            Assert.Equal(pinnedFp, ctx.SavedProfile.PinnedCertificateSha256);
            Assert.Equal(pinnedFp, ctx.ActiveConnectionProfile.PinnedCertificateSha256);

            var revoked = await coordinator.RevokeCertificatePinAsync("192.168.1.88:5001", pinnedFp);
            Assert.True(revoked);

            // 1. ICertificatePinStore 必须已删除目标指纹，且不影响无关主机。
            Assert.Null(pinStore.GetPinnedFingerprint("192.168.1.88", 5001));
            Assert.Equal(unrelatedFp, pinStore.GetPinnedFingerprint("192.168.1.99", 5001));

            // 2. 内存 Profiles 与在线工作区上下文（含 ActiveConnectionProfile）必须同步清空。
            Assert.Null(coordinator.Profiles.First(p => p.Id == nasDirect.Id).PinnedCertificateSha256);
            Assert.Null(coordinator.Profiles.First(p => p.Id == nasQcSameCert.Id).PinnedCertificateSha256);
            Assert.Equal(unrelatedFp, coordinator.Profiles.First(p => p.Id == nasOther.Id).PinnedCertificateSha256);
            Assert.Null(ctx.SavedProfile.PinnedCertificateSha256);
            Assert.Null(ctx.ActiveConnectionProfile.PinnedCertificateSha256);

            // 3. 持久化到磁盘的 profiles.json 也必须同步清除，防止重启后静默恢复信任。
            var persisted = await profileStore.LoadAllAsync();
            Assert.Null(persisted.First(p => p.Id == nasDirect.Id).PinnedCertificateSha256);
            Assert.Null(persisted.First(p => p.Id == nasQcSameCert.Id).PinnedCertificateSha256);
            Assert.Equal(unrelatedFp, persisted.First(p => p.Id == nasOther.Id).PinnedCertificateSha256);
        }
        finally
        {
            SafeDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public async Task AutoLoginSurvivesThrowingProgressSubscriber()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var profileStore = new FileProfileStore(Path.Combine(tempRoot, "profiles.json"));
            var sessionStore = new DpapiSessionSecureStore(Path.Combine(tempRoot, "sessions"));
            var passwordStore = new DpapiPasswordSecureStore(Path.Combine(tempRoot, "credentials"));
            var pinStore = new FileCertificatePinStore(Path.Combine(tempRoot, "pins.json"));
            var fakeAuth = new FakeAuthRepository();
            using var qcResolver = new DsmQuickConnectResolver();

            var nas = new NasProfile(
                Guid.NewGuid(),
                "AutoLogin NAS",
                "192.168.1.88",
                5001,
                usernameHint: "alice",
                autoLoginEnabled: true,
                rememberDeviceEnabled: true);
            await profileStore.SaveAllAsync([nas]);
            await sessionStore.SaveAsync(nas.Id, new AuthSession("sid_saved", "token_saved", "did_saved", false));
            await passwordStore.SaveAsync(nas.Id, "secret");

            var coordinator = new AppSessionCoordinator(
                profileStore,
                sessionStore,
                passwordStore,
                pinStore,
                fakeAuth,
                qcResolver);
            await coordinator.InitializeAsync();

            var callbackCount = 0;
            coordinator.ConnectionProgressChanged += (_, _) =>
            {
                callbackCount++;
                throw new InvalidOperationException("Call from invalid thread");
            };

            var connected = await coordinator.TryAutoLoginAsync();
            Assert.NotNull(connected);
            Assert.Equal(nas.Id, connected!.SavedProfile.Id);
            Assert.True(callbackCount > 0);
        }
        finally
        {
            SafeDeleteDirectory(tempRoot);
        }
    }

    [Fact]
    public void WorkspaceSectionCoversAllSubPagesAndTagParsing()
    {
        Assert.Equal(5, WorkspaceSection.FileSubSectionKinds.Count);
        Assert.Equal(8, WorkspaceSection.AllPhotoPages.Count);
        Assert.Equal(4, WorkspaceSection.AllContainerPanes.Count);
        Assert.Equal(5, WorkspaceSection.AllVirtualMachinePanes.Count);
        Assert.Equal(21, WorkspaceSection.AllNasAdminPanes.Count);

        var photoAlbums = WorkspaceSection.ParseTag("Photos:Albums");
        Assert.True(photoAlbums.BelongsToPhotosModule);
        Assert.Equal(PhotoWorkspacePage.Albums, photoAlbums.EffectivePhotoPage);

        var dockerImages = WorkspaceSection.ParseTag("Containers:Images");
        Assert.True(dockerImages.BelongsToContainerModule);
        Assert.Equal(ContainerManagerPane.Images, dockerImages.EffectiveContainerPane);

        var vmNetworks = WorkspaceSection.ParseTag("Vms:Networks");
        Assert.True(vmNetworks.BelongsToVmModule);
        Assert.Equal(VirtualMachineManagerPane.Networks, vmNetworks.EffectiveVmPane);

        var adminPackages = WorkspaceSection.ParseTag("NasAdmin:Packages");
        Assert.True(adminPackages.BelongsToNasAdminModule);
        Assert.Equal(NasAdminPane.Packages, adminPackages.EffectiveNasAdminPane);

        var recycle = WorkspaceSection.ParseTag("Recycle");
        Assert.Equal(WorkspaceSectionKind.Recycle, recycle.Kind);
        Assert.True(recycle.BelongsToFileModule);
    }

    // =========================================================================
    // 5. WindowsProtectedRecoveryStore DPAPI 往返、作用域隔离与损坏保留
    // =========================================================================

    [Fact]
    public async Task ProtectedRecoveryStoreRoundTripsIsolatesScopesAndPreservesCorruptFiles()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            var store = new WindowsProtectedRecoveryStore(tempRoot);
            var crossNasRecord = new SampleRecoveryRecord("task-001", "/volume1/src/file.bin", 42);
            var photoRecord = new SampleRecoveryRecord("photo-001", "IMG_0001.JPG", 1);

            await store.SaveAsync(RecoveryScope.CrossNas, "job-1", crossNasRecord);
            await store.SaveAsync(RecoveryScope.PhotosUpload, "job-1", photoRecord);

            // 磁盘上必须为加密密文，不得包含明文路径或标识。
            var diskPath = store.GetRecordFilePath(RecoveryScope.CrossNas, "job-1");
            var rawDiskText = Encoding.UTF8.GetString(await File.ReadAllBytesAsync(diskPath));
            Assert.DoesNotContain("/volume1/src/file.bin", rawDiskText, StringComparison.Ordinal);

            // 往返解密一致且各作用域互不串扰。
            Assert.Equal(crossNasRecord, await store.LoadAsync<SampleRecoveryRecord>(RecoveryScope.CrossNas, "job-1"));
            Assert.Equal(photoRecord, await store.LoadAsync<SampleRecoveryRecord>(RecoveryScope.PhotosUpload, "job-1"));
            Assert.Empty(await store.LoadAllAsync<SampleRecoveryRecord>(RecoveryScope.DownloadActions));

            // 写入损坏文件：读取必须抛出 RecoveryStoreCorruptException 且原样保留文件不删除。
            var corruptPath = store.GetRecordFilePath(RecoveryScope.NasManagement, "corrupt-job");
            Directory.CreateDirectory(Path.GetDirectoryName(corruptPath)!);
            var corruptBytes = Encoding.UTF8.GetBytes("NOT-VALID-DPAPI-CIPHERTEXT");
            await File.WriteAllBytesAsync(corruptPath, corruptBytes);

            var corruptEx = await Assert.ThrowsAsync<RecoveryStoreCorruptException>(() =>
                store.LoadAsync<SampleRecoveryRecord>(RecoveryScope.NasManagement, "corrupt-job"));
            Assert.Equal(RecoveryScope.NasManagement, corruptEx.Scope);
            Assert.Equal(corruptPath, corruptEx.PreservedFilePath);
            Assert.True(File.Exists(corruptPath));
            Assert.Equal(corruptBytes, await File.ReadAllBytesAsync(corruptPath));

            await Assert.ThrowsAsync<RecoveryStoreCorruptException>(() =>
                store.LoadAllAsync<SampleRecoveryRecord>(RecoveryScope.NasManagement));
            Assert.True(File.Exists(corruptPath));

            var inspection = await store.InspectScopeAsync(RecoveryScope.NasManagement);
            Assert.True(inspection.HasCorruptFiles);
            Assert.Contains(corruptPath, inspection.CorruptFilePaths);
            Assert.True(File.Exists(corruptPath));
        }
        finally
        {
            SafeDeleteDirectory(tempRoot);
        }
    }

    // =========================================================================
    // 6. TransferCenter 暂停/恢复、取消、重试、速率/ETA、并发限流与隔离
    // =========================================================================

    [Fact]
    public async Task TransferCenterSupportsPauseResumeCancelRetrySpeedEtaAndConcurrencyLimit()
    {
        var clock = new ManualTimeProvider(new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero));
        using var center = new TransferCenter(maxConcurrentTransfers: 2, timeProvider: clock);

        var profileA = Guid.NewGuid();
        var profileB = Guid.NewGuid();
        var ownerA = new WorkspaceOwner(profileA, "alice", 1);
        var ownerB = new WorkspaceOwner(profileB, "bob", 1);

        // 1. 速率与 ETA 平滑计算 + 摘要格式化。
        var (speedTask, _) = center.Enqueue(ownerA, TransferTaskKind.Download, "movie.mkv", "/video/movie.mkv", @"C:\dl\movie.mkv", 10_000);
        Assert.Equal(TransferCategory.Download, speedTask.Category);
        Assert.Equal(@"C:\dl\movie.mkv", speedTask.LocalTargetPath);

        clock.Advance(TimeSpan.FromSeconds(1));
        center.ReportProgress(speedTask.Id, 2_000, 10_000);
        var afterFirst = center.GetTask(speedTask.Id)!;
        Assert.Equal(20.0, afterFirst.ProgressPercent, 1);
        Assert.Equal(2_000L, afterFirst.BytesTransferred);
        Assert.Equal(2_000L, afterFirst.BytesPerSecond);
        Assert.NotNull(afterFirst.EstimatedSecondsRemaining);
        Assert.Equal(4.0, afterFirst.EstimatedSecondsRemaining!.Value, 1);
        Assert.NotEmpty(afterFirst.ProgressSummary);

        // 2. 暂停 / 恢复异步门控。
        Assert.True(center.Pause(speedTask.Id));
        Assert.True(center.GetTask(speedTask.Id)!.IsPaused);
        Assert.True(center.GetTask(speedTask.Id)!.CanResume);

        var gateWaitTask = center.WaitIfPausedAsync(speedTask.Id);
        Assert.False(gateWaitTask.IsCompleted);
        Assert.True(center.Resume(speedTask.Id));
        await gateWaitTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.Equal(TransferTaskState.Running, center.GetTask(speedTask.Id)!.State);

        // 3. 取消任务会触发 CancellationToken 并置 Cancelled，随后可通过 RetryAsync 重试成功。
        var retryRuns = 0;
        var (cancelTask, cancelToken) = center.Enqueue(ownerB, TransferTaskKind.Upload, "doc.pdf", @"C:\doc.pdf", "/docs", 500);
        center.RegisterRetryHandler(cancelTask.Id, ct =>
        {
            ct.ThrowIfCancellationRequested();
            Interlocked.Increment(ref retryRuns);
            center.ReportProgress(cancelTask.Id, 500, 500);
            return Task.CompletedTask;
        });

        Assert.Equal(2, center.TotalActiveCount);
        Assert.Equal(1, center.GetActiveCountForProfile(profileA));
        Assert.Equal(1, center.GetActiveCountForProfile(profileB));

        center.Cancel(cancelTask.Id);
        Assert.True(cancelToken.IsCancellationRequested);
        Assert.Equal(TransferTaskState.Cancelled, center.GetTask(cancelTask.Id)!.State);
        Assert.True(center.GetTask(cancelTask.Id)!.CanRetry);

        Assert.True(await center.RetryAsync(cancelTask.Id));
        Assert.Equal(1, retryRuns);
        Assert.Equal(TransferTaskState.Succeeded, center.GetTask(cancelTask.Id)!.State);

        // 4. ClearCompleted 按 profile 过滤及 RemoveTask。
        center.Complete(speedTask.Id, TransferTaskState.Succeeded);
        center.ClearCompleted(profileA);
        Assert.Empty(center.GetTasksForProfile(profileA));
        Assert.Single(center.GetTasksForProfile(profileB));

        Assert.True(center.RemoveTask(cancelTask.Id));
        Assert.Empty(center.GetAllTasks());

        // 5. 有界并发信号量（上限 2）：4 个并发任务同时执行数不得超过 2。
        var runningNow = 0;
        var maxObserved = 0;
        var boundedTasks = Enumerable.Range(0, 4).Select(i =>
        {
            var (t, _) = center.Enqueue(
                ownerA,
                TransferTaskKind.Download,
                $"file-{i}.bin",
                $"/src/{i}",
                $@"C:\dst\{i}",
                100,
                $@"C:\dst\{i}",
                startQueued: true);

            return center.RunBoundedAsync(t.Id, async ct =>
            {
                var current = Interlocked.Increment(ref runningNow);
                int prev;
                do
                {
                    prev = Volatile.Read(ref maxObserved);
                    if (current <= prev)
                    {
                        break;
                    }
                }
                while (Interlocked.CompareExchange(ref maxObserved, current, prev) != prev);

                await Task.Delay(40, ct);
                Interlocked.Decrement(ref runningNow);
            });
        }).ToArray();

        await Task.WhenAll(boundedTasks);
        Assert.InRange(maxObserved, 1, 2);
        Assert.Equal(0, center.TotalActiveCount);
    }

    // =========================================================================
    // 7. TransactionalDownloadWriter 原子落盘与取消清理
    // =========================================================================

    [Fact]
    public async Task TransactionalDownloadWriterCommitsAtomicallyAndCleansUpOnCancel()
    {
        var tempRoot = CreateTempDirectory();
        try
        {
            // 1. 正常提交：提交前仅存在 .lanstash.part，提交后目标完整落盘且临时文件移除。
            var destination = Path.Combine(tempRoot, "nested", "payload.bin");
            var payload = Encoding.UTF8.GetBytes("atomic-download-content-1234567890");
            string tempPartPath;

            await using (var writer = TransactionalDownloadWriter.Create(destination))
            {
                tempPartPath = writer.TempFilePath;
                Assert.EndsWith(TransactionalDownloadWriter.TempFileSuffix, tempPartPath, StringComparison.Ordinal);
                Assert.True(File.Exists(tempPartPath));
                Assert.False(File.Exists(destination));

                await using var source = new MemoryStream(payload);
                await writer.CopyFromAsync(source);
                Assert.Equal((long)payload.Length, writer.BytesWritten);

                await writer.CommitAsync();
                Assert.True(writer.IsCommitted);
            }

            Assert.True(File.Exists(destination));
            Assert.False(File.Exists(tempPartPath));
            Assert.Equal(payload, await File.ReadAllBytesAsync(destination));

            // 2. 取消/未提交释放：必须删除 .lanstash.part 临时文件且不破坏原有目标文件。
            var cancelledDestination = Path.Combine(tempRoot, "cancelled.bin");
            string cancelledTempPath;
            using var cts = new CancellationTokenSource();

            await using (var writer = TransactionalDownloadWriter.Create(cancelledDestination))
            {
                cancelledTempPath = writer.TempFilePath;
                await writer.WriteAsync(Encoding.UTF8.GetBytes("partial"), cts.Token);
                cts.Cancel();

                await using var source = new MemoryStream(payload);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    writer.CopyFromAsync(source, cancellationToken: cts.Token));
            }

            Assert.False(File.Exists(cancelledTempPath));
            Assert.False(File.Exists(cancelledDestination));
        }
        finally
        {
            SafeDeleteDirectory(tempRoot);
        }
    }

    // =========================================================================
    // 测试辅助类型
    // =========================================================================

    private sealed record SampleRecoveryRecord(string Id, string Path, int Attempt);

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lanstash-coreinfra-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void SafeDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }

    private static X509Certificate2 CreateSelfSignedCert(string subjectName)
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(subjectName, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private sealed class AsyncStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class DisposableTrackingContent(byte[] data, Action onDisposed) : ByteArrayContent(data)
    {
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            onDisposed();
        }
    }

    private sealed class SyncProgress<T>(Action<T> callback) : IProgress<T>
    {
        public void Report(T value) => callback(value);
    }

    private sealed class ChunkedDelayedReadStream(byte[] payload, int chunkSize, TimeSpan delayPerChunk) : Stream
    {
        private int _offset;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => payload.Length;
        public override long Position { get => _offset; set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_offset >= payload.Length)
            {
                return 0;
            }

            var toCopy = Math.Min(Math.Min(count, chunkSize), payload.Length - _offset);
            Buffer.BlockCopy(payload, _offset, buffer, offset, toCopy);
            _offset += toCopy;
            return toCopy;
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_offset >= payload.Length)
            {
                return 0;
            }

            await Task.Delay(delayPerChunk, cancellationToken).ConfigureAwait(false);
            var toCopy = Math.Min(Math.Min(buffer.Length, chunkSize), payload.Length - _offset);
            payload.AsMemory(_offset, toCopy).CopyTo(buffer);
            _offset += toCopy;
            return toCopy;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class FakeAuthRepository : IAuthRepository
    {
        public string? LastSubmittedDeviceId { get; private set; }

        public Task<CapabilitySet> DiscoverAsync(NasProfile profile, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CapabilitySet(new Dictionary<string, ApiCapability>
            {
                ["SYNO.API.Auth"] = new("SYNO.API.Auth", "entry.cgi", 1, 7, DsmRequestFormat.Form),
            }));

        public Task<AuthSession> LoginAsync(
            NasProfile profile,
            CapabilitySet capabilities,
            string account,
            string password,
            string? otpCode = null,
            CancellationToken cancellationToken = default) =>
            LoginAsync(profile, capabilities, account, password, otpCode, null, null, false, cancellationToken);

        public Task<AuthSession> LoginAsync(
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
            LastSubmittedDeviceId = deviceId;
            var effectiveDid = deviceId ?? (enableDeviceToken ? "did-from-server" : null);
            return Task.FromResult(new AuthSession("sid-test", "tok-test", effectiveDid, false));
        }

        public Task LogoutAsync(
            NasProfile profile,
            CapabilitySet capabilities,
            AuthSession session,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<DesktopAppPrivileges> ReadDesktopPrivilegesAsync(
            NasProfile profile,
            CapabilitySet capabilities,
            AuthSession session,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new DesktopAppPrivileges(true, true, true, true, true, true, true, true));
    }

    private sealed class ManualTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
