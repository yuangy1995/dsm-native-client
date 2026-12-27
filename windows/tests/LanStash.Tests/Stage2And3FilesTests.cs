using System.Text.Json;
using LanStash.Application.Clipboard;
using LanStash.Application.Features.Files;
using LanStash.Application.Transfers;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Files;
using LanStash.Infrastructure.Features.Files;
using Xunit;

namespace LanStash.Tests;

public sealed class Stage2And3FilesTests
{
    [Fact]
    public void ParseFileListHandlesStringSizesAndEmptyMountPointType()
    {
        const string json = """
        {
          "files": [
            {
              "name": "IMG_6326.HEIC",
              "path": "/photos/IMG_6326.HEIC",
              "isdir": false,
              "additional": {
                "real_path": "/volume1/photos/IMG_6326.HEIC",
                "size": "2457600",
                "type": "heic",
                "mount_point_type": "",
                "owner": { "user": "alice", "group": "users", "uid": 1026, "gid": 100 },
                "time": { "atime": 1700000000, "mtime": 1700000010, "ctime": 1700000010, "crtime": 1700000000 }
              }
            }
          ]
        }
        """;

        using var doc = JsonDocument.Parse(json);
        var items = DsmFileRepository.ParseFileList(doc.RootElement, "files");

        Assert.Single(items);
        var item = items[0];
        Assert.Equal(2457600, item.Size);
        Assert.Null(item.MountPointType);
        Assert.True(item.IsImage);
        Assert.True(item.SupportsThumbnail);
        Assert.Equal("/volume1/photos/IMG_6326.HEIC", item.RealPath);
    }

    [Fact]
    public void ClipboardDetectsDuplicateNamesCaseInsensitively()
    {
        var clipboard = new FileClipboardService();
        var owner = new WorkspaceOwner(Guid.NewGuid(), "alice", 1);
        clipboard.Copy(owner, [new FileItem("Report.docx", "/docs/Report.docx", false)]);

        var conflicts = clipboard.FindConflictingNames([new FileItem("report.docx", "/dest/report.docx", false)]);
        Assert.Single(conflicts);
        Assert.Equal("Report.docx", conflicts[0]);
    }

    [Fact]
    public void TransferCenterIsolatesTasksByProfile()
    {
        var center = new TransferCenter();
        var p1 = Guid.NewGuid();
        var p2 = Guid.NewGuid();
        var (t1, _) = center.Enqueue(new WorkspaceOwner(p1, "alice", 1), TransferTaskKind.Download, "a.zip", "/a.zip", "C:\\a.zip", 100);
        center.Enqueue(new WorkspaceOwner(p2, "bob", 1), TransferTaskKind.Upload, "b.zip", "C:\\b.zip", "/b.zip", 200);

        Assert.Single(center.GetTasksForProfile(p1));
        Assert.Single(center.GetTasksForProfile(p2));

        center.ReportProgress(t1.Id, 50, 100);
        Assert.Equal(0.5, center.GetTasksForProfile(p1)[0].Progress, 2);

        center.Complete(t1.Id, TransferTaskState.Succeeded);
        Assert.Equal(0, center.GetActiveCountForProfile(p1));
    }

    [Fact]
    public void CloudDriveCoordinatorRequiresExplicitEnableAndSeparatePermissions()
    {
        var path = Path.Combine(Path.GetTempPath(), $"lanstash-cd-{Guid.NewGuid():N}.json");
        try
        {
            var coordinator = new CloudDriveCoordinator(path);
            Assert.False(coordinator.Current.FeatureEnabled);
            Assert.Throws<InvalidOperationException>(() =>
                coordinator.AddMapping(Guid.NewGuid(), "alice", "/docs", Path.GetTempPath()));

            coordinator.SetFeatureEnabled(true);
            var mapping = coordinator.AddMapping(Guid.NewGuid(), "alice", "/docs", Path.GetTempPath());
            Assert.False(mapping.AllowEditing);
            Assert.False(mapping.AllowDeletion);

            coordinator.UpdatePermissions(mapping.Id, allowEditing: true, allowDeletion: false);
            var reloaded = new CloudDriveCoordinator(path);
            Assert.Single(reloaded.Current.Mappings);
            Assert.True(reloaded.Current.Mappings[0].AllowEditing);
            Assert.False(reloaded.Current.Mappings[0].AllowDeletion);
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
