using System.Text;
using LanStash.App.Features.Files.Preview;
using LanStash.Domain;

namespace LanStash.Tests.Files.Office;

public sealed class OfficePreviewArtifactTests
{
    [Fact]
    public async Task UnpackagedClientCanPrepareAndDeleteItsLocalOfficePreview()
    {
        var bytes = Encoding.UTF8.GetBytes("Synthetic office document");
        var repo = new StubRangeReader(bytes);
        var item = new FileItem("/sample/Quarterly plan.docx", "Quarterly plan.docx", false, bytes.Length,
            DateTimeOffset.UnixEpoch, null, false, false);
        var artifact = await new FilePreviewArtifactStore().PrepareAsync(repo, item, null, default);
        var path = artifact.Path;
        try
        {
            Assert.Equal(".docx", Path.GetExtension(path));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
            Assert.NotNull(artifact.File);
        }
        finally { await artifact.DisposeAsync(); }
        Assert.False(File.Exists(path)); Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    private sealed class StubRangeReader(byte[] bytes) : IFileRangeReader
    {
        public Task<FileRangeReadResult> ReadFileRangeResultAsync(
            string remotePath,
            long offset,
            long length,
            string? expectedContentVersion = null,
            long? expectedTotalLength = null,
            CancellationToken cancellationToken = default)
        {
            var slice = bytes.AsSpan((int)offset, (int)Math.Min(length, bytes.Length - offset)).ToArray();
            return Task.FromResult(new FileRangeReadResult(
                206, offset, length, offset, slice.Length, bytes.Length, slice.Length, slice, "\"synthetic-office-v1\"", true));
        }
    }
}
