namespace LanStash.Domain.Storage;

/// <summary>
/// 统一本机数据目录与缓存路径解析工具：
/// 解析优先级：显式参数 / CLI --data-dir 覆盖 -&gt; 环境变量 LANSTASH_DATA_DIR -&gt; LocalApplicationData\LanStash。
/// </summary>
public static class AppPaths
{
    /// <summary>
    /// 隔离本机应用数据目录的环境变量名。
    /// </summary>
    public const string DataDirEnvironmentVariable = "LANSTASH_DATA_DIR";

    /// <summary>
    /// 预览缓存默认容量上限（256 MiB）。
    /// </summary>
    public const long DefaultMaxPreviewCacheBytes = 256L * 1024 * 1024;

    private static string? _configuredOverride;

    /// <summary>
    /// 配置进程级显式数据目录覆盖（例如从 CLI --data-dir 解析后在应用启动早期调用）。
    /// 传入 null 或空白字符串可清除覆盖。
    /// </summary>
    public static void ConfigureExplicitOverride(string? directoryPath)
    {
        var normalized = string.IsNullOrWhiteSpace(directoryPath) ? null : Path.GetFullPath(directoryPath.Trim());
        Volatile.Write(ref _configuredOverride, normalized);
    }

    /// <summary>
    /// 从命令行参数中提取 --data-dir 覆盖路径，支持 `--data-dir &lt;path&gt;` 与 `--data-dir=&lt;path&gt;` 两种写法。
    /// </summary>
    public static string? ExtractDataDirArgument(string[]? args)
    {
        if (args is null || args.Length == 0)
        {
            return null;
        }

        const string prefix = "--data-dir=";
        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.IsNullOrWhiteSpace(arg))
            {
                continue;
            }

            if (string.Equals(arg, "--data-dir", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 < args.Length && !string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    return args[i + 1].Trim();
                }

                return null;
            }

            if (arg.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var value = arg[prefix.Length..].Trim();
                return string.IsNullOrEmpty(value) ? null : value;
            }
        }

        return null;
    }

    /// <summary>
    /// 按“显式覆盖 -&gt; 进程配置覆盖 -&gt; LANSTASH_DATA_DIR -&gt; LocalApplicationData\LanStash”顺序解析应用数据根目录。
    /// </summary>
    public static string ResolveDataDirectory(string? explicitOverride = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitOverride))
        {
            return Path.GetFullPath(explicitOverride.Trim());
        }

        var configured = Volatile.Read(ref _configuredOverride);
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        var fromEnv = Environment.GetEnvironmentVariable(DataDirEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return Path.GetFullPath(fromEnv.Trim());
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.GetTempPath();
        }

        return Path.GetFullPath(Path.Combine(localAppData, "LanStash"));
    }

    /// <summary>预览缓存目录（当前生效数据目录下）。</summary>
    public static string PreviewCacheDirectory => GetPreviewCacheDirectory();

    /// <summary>受保护恢复记录根目录（当前生效数据目录下）。</summary>
    public static string RecoveryDirectory => GetRecoveryDirectory();

    /// <summary>受保护会话存储目录（当前生效数据目录下）。</summary>
    public static string SessionsDirectory => GetSessionsDirectory();

    /// <summary>受保护密码存储目录（当前生效数据目录下）。</summary>
    public static string CredentialsDirectory => GetCredentialsDirectory();

    /// <summary>应用语言偏好文件路径。</summary>
    public static string LanguagePreferencePath => GetLanguagePreferencePath();

    /// <summary>证书 SHA-256 指纹钉扎文件路径。</summary>
    public static string CertificatePinsPath => GetCertificatePinsPath();

    /// <summary>已保存 NAS 配置列表文件路径。</summary>
    public static string ProfilesPath => GetProfilesPath();

    /// <summary>本机外观与透明度偏好文件路径。</summary>
    public static string AppearancePath => GetAppearancePath();

    /// <summary>Windows 云盘配置与权限文件路径。</summary>
    public static string CloudDriveConfigPath => GetCloudDriveConfigPath();

    public static string GetPreviewCacheDirectory(string? dataDirectory = null) =>
        Path.Combine(ResolveOrUse(dataDirectory), "preview-cache");

    public static string GetRecoveryDirectory(string? dataDirectory = null) =>
        Path.Combine(ResolveOrUse(dataDirectory), "recovery");

    public static string GetSessionsDirectory(string? dataDirectory = null) =>
        Path.Combine(ResolveOrUse(dataDirectory), "sessions");

    public static string GetCredentialsDirectory(string? dataDirectory = null) =>
        Path.Combine(ResolveOrUse(dataDirectory), "credentials");

    public static string GetLanguagePreferencePath(string? dataDirectory = null) =>
        Path.Combine(ResolveOrUse(dataDirectory), "language.txt");

    public static string GetCertificatePinsPath(string? dataDirectory = null) =>
        Path.Combine(ResolveOrUse(dataDirectory), "certificate-pins.json");

    public static string GetProfilesPath(string? dataDirectory = null) =>
        Path.Combine(ResolveOrUse(dataDirectory), "profiles.json");

    public static string GetAppearancePath(string? dataDirectory = null) =>
        Path.Combine(ResolveOrUse(dataDirectory), "appearance.json");

    public static string GetCloudDriveConfigPath(string? dataDirectory = null) =>
        Path.Combine(ResolveOrUse(dataDirectory), "cloud-drive.json");

    /// <summary>
    /// 统计预览缓存目录当前占用的总字节数。
    /// </summary>
    public static long GetPreviewCacheSizeBytes(string? dataDirectory = null)
    {
        var cacheDir = GetPreviewCacheDirectory(dataDirectory);
        if (!Directory.Exists(cacheDir))
        {
            return 0;
        }

        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(cacheDir, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch
                {
                    // 忽略已被并发移除或暂时不可访问的缓存条目。
                }
            }
        }
        catch
        {
            return total;
        }

        return total;
    }

    /// <summary>
    /// 按最近写入时间（最旧优先）清理预览缓存，使总占用不超过 maxBytes。
    /// 当 maxBytes &lt;= 0 时清空全部可删除的缓存文件；返回成功删除的文件数。
    /// </summary>
    public static int CleanupPreviewCache(long maxBytes = DefaultMaxPreviewCacheBytes, string? dataDirectory = null)
    {
        var cacheDir = GetPreviewCacheDirectory(dataDirectory);
        if (!Directory.Exists(cacheDir))
        {
            return 0;
        }

        var entries = new List<FileInfo>();
        long totalBytes = 0;
        try
        {
            foreach (var path in Directory.EnumerateFiles(cacheDir, "*", SearchOption.AllDirectories))
            {
                try
                {
                    var info = new FileInfo(path);
                    if (!info.Exists)
                    {
                        continue;
                    }

                    entries.Add(info);
                    totalBytes += info.Length;
                }
                catch
                {
                    // 跳过无法访问的条目。
                }
            }
        }
        catch
        {
            return 0;
        }

        var limit = Math.Max(0, maxBytes);
        if (limit > 0 && totalBytes <= limit)
        {
            return 0;
        }

        entries.Sort(static (left, right) => left.LastWriteTimeUtc.CompareTo(right.LastWriteTimeUtc));

        var deleted = 0;
        foreach (var entry in entries)
        {
            if (limit > 0 && totalBytes <= limit)
            {
                break;
            }

            try
            {
                var length = entry.Length;
                entry.Delete();
                totalBytes = Math.Max(0, totalBytes - length);
                deleted++;
            }
            catch
            {
                // 正在被预览窗口占用的文件跳过，不影响其余缓存清理。
            }
        }

        return deleted;
    }

    private static string ResolveOrUse(string? dataDirectory) =>
        string.IsNullOrWhiteSpace(dataDirectory)
            ? ResolveDataDirectory()
            : Path.GetFullPath(dataDirectory.Trim());
}
