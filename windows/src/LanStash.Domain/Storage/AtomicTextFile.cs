namespace LanStash.Domain;

/// <summary>同目录临时文件原子替换写入辅助，避免各本地持久化存储重复样板。</summary>
public static class AtomicTextFile
{
    public static async Task WriteAllTextAsync(
        string path,
        string content,
        CancellationToken cancellationToken = default)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }
        var temporaryPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, content, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch (IOException)
            {
                // 临时文件名唯一，清理失败不覆盖已完成提交。
            }
            catch (UnauthorizedAccessException)
            {
                // 临时文件名唯一，清理失败不覆盖已完成提交。
            }
        }
    }
}
