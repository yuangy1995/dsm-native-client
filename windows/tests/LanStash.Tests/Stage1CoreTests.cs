using System.Net;
using System.Text;
using System.Text.Json;
using LanStash.Application.Appearance;
using LanStash.Domain.Auth;
using LanStash.Domain.Common;
using LanStash.Infrastructure.Discovery;
using LanStash.Infrastructure.Features.Auth;
using LanStash.Infrastructure.Security;
using LanStash.Infrastructure.Transport;
using Xunit;

namespace LanStash.Tests;

public sealed class Stage1CoreTests
{
    [Fact]
    public void NasProfileValidatesHostPortAndFingerprint()
    {
        var fingerprint = new string('a', 64);
        var profile = new NasProfile(Guid.NewGuid(), "Home NAS", "192.168.1.10", 5001, pinnedCertificateSha256: fingerprint);
        Assert.Equal(fingerprint.ToUpperInvariant(), profile.PinnedCertificateSha256);
        Assert.False(profile.IsQuickConnectCandidate);

        var qcProfile = new NasProfile(Guid.NewGuid(), "QC", "my-nas-id");
        Assert.True(qcProfile.IsQuickConnectCandidate);

        Assert.Throws<NasProfileValidationException>(() => new NasProfile(Guid.NewGuid(), " ", "192.168.1.10"));
        Assert.Throws<NasProfileValidationException>(() => new NasProfile(Guid.NewGuid(), "Bad", "https://192.168.1.10"));
        Assert.Throws<NasProfileValidationException>(() => new NasProfile(Guid.NewGuid(), "Bad", "192.168.1.10", 70000));
        Assert.Throws<NasProfileValidationException>(() => new NasProfile(Guid.NewGuid(), "Bad", "192.168.1.10", pinnedCertificateSha256: "short"));
    }

    [Fact]
    public void MutationResultEnforcesExplicitStateInvariants()
    {
        var unknown = new MutationResult(
            MutationResultStatus.SubmittedButUnverified,
            "file.delete",
            submitted: true,
            requiresRefresh: true,
            new MutationResultCounts(0, 0, 1));
        Assert.True(unknown.RequiresReadOnlyVerification);
        Assert.False(unknown.CanSafelyRetry);

        Assert.Throws<InvalidOperationException>(() => new MutationResult(
            MutationResultStatus.SubmittedButUnverified,
            "file.delete",
            submitted: true,
            requiresRefresh: false,
            new MutationResultCounts(0, 0, 1)));
    }

    [Fact]
    public void WorkspaceOwnerLeaseRevokesWhenGenerationChanges()
    {
        var owner1 = new WorkspaceOwner(Guid.NewGuid(), "alice", 1);
        var owner2 = owner1 with { Generation = 2 };
        WorkspaceOwner? current = owner1;

        var lease = new WorkspaceOwnerLease(owner1, () => current);
        Assert.True(lease.IsCurrent);

        current = owner2;
        Assert.False(lease.IsCurrent);
    }

    [Fact]
    public void AppearanceOverlayOpacityMatchesMacFormula()
    {
        var prefs = AppearancePreferences.Default;
        Assert.Equal(0.96 - 0.72 * 0.80, prefs.ComputeGlassOverlayOpacity(isDark: false, reducesTransparency: false), 4);
        Assert.Equal(0.96 - 0.60 * 0.80, prefs.ComputeGlassOverlayOpacity(isDark: true, reducesTransparency: false), 4);
        Assert.Equal(1.0, prefs.ComputeGlassOverlayOpacity(isDark: false, reducesTransparency: true), 4);
    }

    [Fact]
    public void DsmErrorMapperMapsAuthAndGeneralCodes()
    {
        var otp = DsmErrorMapper.MapDsmCode(403, DsmErrorContext.Authentication);
        Assert.Equal(AppErrorCategory.OtpRequired, otp.Category);

        var otpInvalid = DsmErrorMapper.MapDsmCode(404, DsmErrorContext.AuthenticationWithOtp);
        Assert.Equal(AppErrorCategory.OtpRequired, otpInvalid.Category);
        Assert.Equal("ErrorOtpInvalid", otpInvalid.SafeMessageKey);

        var expired = DsmErrorMapper.MapDsmCode(119);
        Assert.Equal(AppErrorCategory.AuthenticationRequired, expired.Category);
    }

    [Fact]
    public async Task AuthRepositoryFallsBackToQueryCgiOnlyOn404Or102()
    {
        var calls = new List<string>();
        var handler = new StubHttpMessageHandler(req =>
        {
            calls.Add(req.RequestUri!.AbsolutePath);
            if (req.RequestUri.AbsolutePath.EndsWith("entry.cgi", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            const string body = """{"success":true,"data":{"SYNO.API.Auth":{"path":"entry.cgi","minVersion":1,"maxVersion":7,"requestFormat":"JSON"}}}""";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        });

        var repo = new DsmAuthRepository(_ => new DsmApiClient(handler));
        var profile = new NasProfile(Guid.NewGuid(), "Lab", "192.168.1.20");
        var caps = await repo.DiscoverAsync(profile);

        Assert.Equal(["/webapi/entry.cgi", "/webapi/query.cgi"], calls);
        Assert.NotNull(caps["SYNO.API.Auth"]);
        Assert.Equal(DsmRequestFormat.Json, caps["SYNO.API.Auth"]!.RequestFormat);
    }

    [Fact]
    public void DesktopPrivilegesRejectsUnauthenticatedPayload()
    {
        using var doc = JsonDocument.Parse("""{"Session":{"is_admin":true,"isLogined":false},"AppPrivilege":{"SYNO.SDS.App.FileStation3.Instance":true}}""");
        Assert.Throws<AppErrorException>(() => DsmAuthRepository.ParseDesktopPrivileges(doc.RootElement));
    }

    [Fact]
    public async Task DpapiStoresRoundTripSessionAndPassword()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"lanstash-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var profileId = Guid.NewGuid();
            var sessionStore = new DpapiSessionSecureStore(tempDir);
            var passwordStore = new DpapiPasswordSecureStore(tempDir);
            var session = new AuthSession("sid-123", "tok-456", "did-789", IsPortalPort: false);

            await sessionStore.SaveAsync(profileId, session);
            await passwordStore.SaveAsync(profileId, "secret-value");

            Assert.Equal(session, await sessionStore.LoadAsync(profileId));
            Assert.Equal("secret-value", await passwordStore.LoadAsync(profileId));

            await sessionStore.RemoveAsync(profileId);
            await passwordStore.RemoveAsync(profileId);

            Assert.Null(await sessionStore.LoadAsync(profileId));
            Assert.Null(await passwordStore.LoadAsync(profileId));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void QuickConnectControlHostAllowlistBlocksUntrustedDomains()
    {
        Assert.True(DsmQuickConnectResolver.IsAllowedControlHost("us.quickconnect.to"));
        Assert.True(DsmQuickConnectResolver.IsAllowedControlHost("cn.quickconnect.cn"));
        Assert.False(DsmQuickConnectResolver.IsAllowedControlHost("evil.example.com"));
    }

    [Fact]
    public void QuickConnectDecodesCnRelayHostUsingRegionAndControlDomain()
    {
        const string json = """
        [
          {
            "errno": 0,
            "server": { "serverID": "srv-123", "pingpong_path": "/webman/pingpong.cgi?action=cors&quickconnect=true" },
            "service": { "relay_ip": "1.2.3.4", "relay_port": 443 },
            "env": { "relay_region": "cn2", "control_host": "cnc.quickconnect.cn" }
          }
        ]
        """;

        var desc = DsmQuickConnectResolver.DecodeRelayDescriptor(json, "MyNas");
        Assert.NotNull(desc);
        Assert.Equal("mynas.cn2.quickconnect.cn", desc!.Value.Host);
        Assert.Equal("srv-123", desc.Value.ServerId);
    }

    [Fact]
    public void NasAddressParserHandlesUrlsPortsAndQuickConnectLinks()
    {
        var fromUrl = NasAddressParser.Parse("https://192.168.1.10:5006");
        Assert.Equal("192.168.1.10", fromUrl.Host);
        Assert.Equal(5006, fromUrl.Port);
        Assert.False(fromUrl.IsQuickConnect);

        var fromQcUrl = NasAddressParser.Parse("https://quickconnect.cn/MyHomeNas");
        Assert.Equal("MyHomeNas", fromQcUrl.Host);
        Assert.True(fromQcUrl.IsQuickConnect);

        var fromHostPort = NasAddressParser.Parse("nas.example.com:8443");
        Assert.Equal("nas.example.com", fromHostPort.Host);
        Assert.Equal(8443, fromHostPort.Port);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }
}
