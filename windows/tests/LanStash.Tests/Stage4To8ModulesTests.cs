using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Features.Photos;
using LanStash.Infrastructure.Features.Chat;
using LanStash.Infrastructure.Features.Containers;
using LanStash.Infrastructure.Features.Downloads;
using LanStash.Infrastructure.Features.Photos;
using LanStash.Infrastructure.Features.VirtualMachines;
using Xunit;

namespace LanStash.Tests;

public sealed class Stage4To8ModulesTests
{
    [Fact]
    public void PhotosParsesUnixSecondsAndUnixMillisecondsAccurately()
    {
        const string json = """
        {
          "list": [
            {
              "id": 12345,
              "filename": "IMG_5609.MOV",
              "filesize": 18432000,
              "time": 1760688000,
              "indexed_time": 1760688001500,
              "owner_user_id": 1026,
              "folder_id": 42,
              "type": "video"
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var items = DsmPhotosRepository.ParsePhotoItems(doc.RootElement, PhotoSpace.Personal);

        Assert.Single(items);
        Assert.Equal(1760688000, items[0].TimeUnixSeconds);
        Assert.Equal(1760688001500, items[0].IndexedTimeUnixMilliseconds);
        Assert.Equal(500, items[0].IndexedAt.Millisecond);
        Assert.True(items[0].IsVideo);
    }

    [Fact]
    public void ChatRealtimeBuildsWssUriWithoutCredentials()
    {
        var profile = new NasProfile(Guid.NewGuid(), "Lab", "192.168.1.30", 5001);
        var uri = DsmChatRealtimeClient.BuildSocketUri(profile, eioVersion: 4);

        Assert.Equal("wss", uri.Scheme);
        Assert.Equal("/sc/socket.io/", uri.AbsolutePath);
        Assert.DoesNotContain("sid", uri.Query, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1_048_576, DsmChatRealtimeClient.MaxFrameBytes);
    }

    [Fact]
    public void DownloadStationFallbackV2HandlesSingularTaskKeyAndNumericStatus()
    {
        const string json = """
        {
          "offset": 0,
          "total": 1,
          "task": [
            {
              "id": "dbid_1",
              "title": "ubuntu.iso",
              "size": 1000,
              "status": 2,
              "type": "http",
              "username": "alice",
              "additional": {
                "transfer": { "size_downloaded": 400, "size_uploaded": 0, "speed_download": 1024, "speed_upload": 0 }
              }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var tasks = DsmDownloadRepository.ParseFallbackV2Tasks(doc.RootElement);

        Assert.Single(tasks);
        Assert.Equal("downloading", tasks[0].Status);
        Assert.Equal(0.4, tasks[0].Progress, 2);
    }

    [Fact]
    public void ContainerRepositoryHandlesSingularNetworkAndNullProjects()
    {
        using var netDoc = JsonDocument.Parse("""{"network":[{"id":"n1","name":"bridge","driver":"bridge","subnet":"172.17.0.0/16","gateway":"172.17.0.1","enable_ipv6":false,"containers":["web"]}]}""");
        var networks = DsmContainerRepository.ParseNetworks(netDoc.RootElement);
        Assert.Single(networks);
        Assert.Equal("bridge", networks[0].Name);

        using var nullProjDoc = JsonDocument.Parse("null");
        var projects = DsmContainerRepository.ParseProjects(nullProjDoc.RootElement);
        Assert.Empty(projects);
    }

    [Fact]
    public void VmProtectionPlanHandlesEmptyProtectIdsArray()
    {
        using var doc = JsonDocument.Parse("""{"protect_ids":[]}""");
        var ids = DsmVirtualMachineRepository.ParseProtectionIds(doc.RootElement);
        Assert.Empty(ids);

        using var nonEmpty = JsonDocument.Parse("""{"protect_ids":["plan-1","plan-2"]}""");
        var populated = DsmVirtualMachineRepository.ParseProtectionIds(nonEmpty.RootElement);
        Assert.Equal(["plan-1", "plan-2"], populated);
    }
}
