using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LanStash.Domain.Storage;
using LanStash.Infrastructure.Security;

namespace LanStash.Infrastructure.Recovery;

/// <summary>
/// Windows DPAPI 受保护恢复记录存储（遵循 WINDOWS_DEVELOPMENT_GUIDE_ZH.md §5.3）：
/// - 按 RecoveryScope 严格隔离目录与 DPAPI 熵，不与凭据或云盘日志共用文件格式；
/// - 仅原子落盘加密密文（临时 .pending 文件刷盘后 File.Move 替换），绝不写明文中间文件；
/// - 遇到损坏、无法解密、格式非法或符号链接文件时原样保留并抛出 RecoveryStoreCorruptException，绝不静默清空。
/// </summary>
public sealed partial class WindowsProtectedRecoveryStore : IProtectedRecoveryStore
{
    public const int MaximumRecordBytes = 32 * 1024 * 1024;
    private const string RecordExtension = ".rec";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _rootDirectory;
    private readonly ConcurrentDictionary<RecoveryScope, SemaphoreSlim> _scopeGates = new();

    public string RootDirectory => _rootDirectory;

    public WindowsProtectedRecoveryStore(string? rootDirectory = null)
    {
        _rootDirectory = Path.GetFullPath(
            string.IsNullOrWhiteSpace(rootDirectory) ? AppPaths.RecoveryDirectory : rootDirectory.Trim());
    }

    public async Task SaveAsync<T>(
        RecoveryScope scope,
        string recordKey,
        T record,
        CancellationToken cancellationToken = default)
        where T : notnull
    {
        ArgumentNullException.ThrowIfNull(record);
        var normalizedKey = ValidateRecordKey(recordKey);
        var gate = GetScopeGate(scope);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string? tempPath = null;
        byte[]? plaintext = null;
        try
        {
            var scopeDir = EnsureScopeDirectory(scope);
            var targetPath = Path.Combine(scopeDir, $"{normalizedKey}{RecordExtension}");
            EnsureNotReparsePoint(targetPath, isDirectory: false);

            plaintext = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);
            if (plaintext.Length > MaximumRecordBytes)
            {
                throw new InvalidOperationException($"Recovery record exceeds maximum allowed size ({MaximumRecordBytes} bytes).");
            }

            var encrypted = WindowsDpapiProtector.Protect(plaintext, GetScopeEntropy(scope));
            tempPath = Path.Combine(scopeDir, $"{normalizedKey}.{Guid.NewGuid():N}.pending");

            await using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4096,
                FileOptions.WriteThrough | FileOptions.Asynchronous))
            {
                await stream.WriteAsync(encrypted, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, targetPath, overwrite: true);
            tempPath = null;
        }
        finally
        {
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }

            if (tempPath is not null)
            {
                TryDeleteTempFile(tempPath);
            }

            gate.Release();
        }
    }

    public async Task<T?> LoadAsync<T>(
        RecoveryScope scope,
        string recordKey,
        CancellationToken cancellationToken = default)
    {
        var normalizedKey = ValidateRecordKey(recordKey);
        var gate = GetScopeGate(scope);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var scopeDir = GetScopeDirectory(scope);
            if (!Directory.Exists(scopeDir))
            {
                return default;
            }

            EnsureNotReparsePoint(scopeDir, isDirectory: true);
            var filePath = Path.Combine(scopeDir, $"{normalizedKey}{RecordExtension}");
            if (!File.Exists(filePath))
            {
                return default;
            }

            return await ReadAndDecryptAsync<T>(scope, normalizedKey, filePath, cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<IReadOnlyDictionary<string, T>> LoadAllAsync<T>(
        RecoveryScope scope,
        CancellationToken cancellationToken = default)
    {
        var gate = GetScopeGate(scope);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var scopeDir = GetScopeDirectory(scope);
            if (!Directory.Exists(scopeDir))
            {
                return new Dictionary<string, T>(StringComparer.Ordinal);
            }

            EnsureNotReparsePoint(scopeDir, isDirectory: true);
            var results = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (var filePath in Directory.EnumerateFiles(scopeDir, $"*{RecordExtension}"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var key = Path.GetFileNameWithoutExtension(filePath);
                if (!IsValidRecordKey(key))
                {
                    throw new RecoveryStoreCorruptException(
                        scope,
                        key,
                        filePath,
                        "Recovery file name is invalid; file preserved without modification.");
                }

                var value = await ReadAndDecryptAsync<T>(scope, key, filePath, cancellationToken)
                    .ConfigureAwait(false);
                if (value is null)
                {
                    throw new RecoveryStoreCorruptException(
                        scope,
                        key,
                        filePath,
                        "Recovery record deserialized to null; file preserved without modification.");
                }

                results[key] = value;
            }

            return results;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task DeleteAsync(
        RecoveryScope scope,
        string recordKey,
        CancellationToken cancellationToken = default)
    {
        var normalizedKey = ValidateRecordKey(recordKey);
        var gate = GetScopeGate(scope);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var filePath = Path.Combine(GetScopeDirectory(scope), $"{normalizedKey}{RecordExtension}");
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<IReadOnlyList<string>> ListKeysAsync(
        RecoveryScope scope,
        CancellationToken cancellationToken = default)
    {
        var gate = GetScopeGate(scope);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var scopeDir = GetScopeDirectory(scope);
            if (!Directory.Exists(scopeDir))
            {
                return [];
            }

            var keys = new List<string>();
            foreach (var filePath in Directory.EnumerateFiles(scopeDir, $"*{RecordExtension}"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                keys.Add(Path.GetFileNameWithoutExtension(filePath));
            }

            keys.Sort(StringComparer.Ordinal);
            return keys;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<RecoveryScopeInspection> InspectScopeAsync(
        RecoveryScope scope,
        CancellationToken cancellationToken = default)
    {
        var gate = GetScopeGate(scope);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var scopeDir = GetScopeDirectory(scope);
            if (!Directory.Exists(scopeDir))
            {
                return new RecoveryScopeInspection(scope, [], []);
            }

            var validKeys = new List<string>();
            var corruptPaths = new List<string>();
            foreach (var filePath in Directory.EnumerateFiles(scopeDir, $"*{RecordExtension}"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var key = Path.GetFileNameWithoutExtension(filePath);
                if (!IsValidRecordKey(key))
                {
                    corruptPaths.Add(filePath);
                    continue;
                }

                try
                {
                    await ValidateEncryptedJsonRecordAsync(scope, key, filePath, cancellationToken)
                        .ConfigureAwait(false);
                    validKeys.Add(key);
                }
                catch (RecoveryStoreCorruptException)
                {
                    corruptPaths.Add(filePath);
                }
            }

            validKeys.Sort(StringComparer.Ordinal);
            corruptPaths.Sort(StringComparer.OrdinalIgnoreCase);
            return new RecoveryScopeInspection(scope, validKeys, corruptPaths);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// 返回指定恢复作用域对应的磁盘子目录路径（便于诊断与单测定位）。
    /// </summary>
    public string GetScopeDirectory(RecoveryScope scope) =>
        Path.Combine(_rootDirectory, GetScopeFolderName(scope));

    /// <summary>
    /// 返回指定恢复记录对应的磁盘路径（便于诊断与单测定位）。
    /// </summary>
    public string GetRecordFilePath(RecoveryScope scope, string recordKey) =>
        Path.Combine(GetScopeDirectory(scope), $"{ValidateRecordKey(recordKey)}{RecordExtension}");

    private async Task<T> ReadAndDecryptAsync<T>(
        RecoveryScope scope,
        string recordKey,
        string filePath,
        CancellationToken cancellationToken)
    {
        byte[]? plaintext = null;
        try
        {
            var fileInfo = new FileInfo(filePath);
            if ((fileInfo.Attributes & FileAttributes.ReparsePoint) != 0 ||
                fileInfo.Length <= 0 ||
                fileInfo.Length > MaximumRecordBytes)
            {
                throw new RecoveryStoreCorruptException(
                    scope,
                    recordKey,
                    filePath,
                    "Recovery record file failed integrity preconditions; file preserved.");
            }

            var encrypted = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
            plaintext = WindowsDpapiProtector.Unprotect(encrypted, GetScopeEntropy(scope));

            var deserialized = JsonSerializer.Deserialize<T>(plaintext, JsonOptions);
            if (deserialized is null)
            {
                throw new RecoveryStoreCorruptException(
                    scope,
                    recordKey,
                    filePath,
                    "Recovery record decoded to null; file preserved.");
            }

            return deserialized;
        }
        catch (RecoveryStoreCorruptException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new RecoveryStoreCorruptException(
                scope,
                recordKey,
                filePath,
                "Recovery record is unreadable or corrupt; file preserved without modification.",
                ex);
        }
        finally
        {
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    private async Task ValidateEncryptedJsonRecordAsync(
        RecoveryScope scope,
        string recordKey,
        string filePath,
        CancellationToken cancellationToken)
    {
        byte[]? plaintext = null;
        try
        {
            var fileInfo = new FileInfo(filePath);
            if ((fileInfo.Attributes & FileAttributes.ReparsePoint) != 0 ||
                fileInfo.Length <= 0 ||
                fileInfo.Length > MaximumRecordBytes)
            {
                throw new RecoveryStoreCorruptException(scope, recordKey, filePath, "Invalid file attributes or size.");
            }

            var encrypted = await File.ReadAllBytesAsync(filePath, cancellationToken).ConfigureAwait(false);
            plaintext = WindowsDpapiProtector.Unprotect(encrypted, GetScopeEntropy(scope));
            using var doc = JsonDocument.Parse(plaintext);
            if (doc.RootElement.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                throw new RecoveryStoreCorruptException(scope, recordKey, filePath, "Invalid JSON payload.");
            }
        }
        catch (RecoveryStoreCorruptException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new RecoveryStoreCorruptException(scope, recordKey, filePath, "Corrupt recovery record.", ex);
        }
        finally
        {
            if (plaintext is not null)
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    private SemaphoreSlim GetScopeGate(RecoveryScope scope) =>
        _scopeGates.GetOrAdd(scope, static _ => new SemaphoreSlim(1, 1));

    private string EnsureScopeDirectory(RecoveryScope scope)
    {
        Directory.CreateDirectory(_rootDirectory);
        EnsureNotReparsePoint(_rootDirectory, isDirectory: true);

        var scopeDir = GetScopeDirectory(scope);
        Directory.CreateDirectory(scopeDir);
        EnsureNotReparsePoint(scopeDir, isDirectory: true);
        return scopeDir;
    }

    private static void EnsureNotReparsePoint(string path, bool isDirectory)
    {
        var exists = isDirectory ? Directory.Exists(path) : File.Exists(path);
        if (!exists)
        {
            return;
        }

        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new IOException("Recovery storage refuses to operate on reparse points.");
        }
    }

    private static string GetScopeFolderName(RecoveryScope scope) => scope switch
    {
        RecoveryScope.CrossNas => "CrossNas-v1",
        RecoveryScope.PhotosUpload => "PhotosUpload-v1",
        RecoveryScope.PhotosManagement => "PhotosManagement-v1",
        RecoveryScope.DownloadActions => "DownloadActions-v1",
        RecoveryScope.NasManagement => "NasManagement-v1",
        _ => throw new ArgumentOutOfRangeException(nameof(scope)),
    };

    private static byte[] GetScopeEntropy(RecoveryScope scope) =>
        Encoding.UTF8.GetBytes($"LanStash.Recovery.{scope}.v1");

    private static string ValidateRecordKey(string recordKey)
    {
        var normalized = recordKey?.Trim() ?? string.Empty;
        if (!IsValidRecordKey(normalized))
        {
            throw new ArgumentException("Invalid recovery record key.", nameof(recordKey));
        }

        return normalized;
    }

    private static bool IsValidRecordKey(string key) =>
        key.Length is >= 1 and <= 128 &&
        key is not "." and not ".." &&
        SafeRecordKeyPattern().IsMatch(key);

    private static void TryDeleteTempFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 临时文件清理失败不得掩盖主异常。
        }
    }

    [GeneratedRegex("^[A-Za-z0-9._-]+$")]
    private static partial Regex SafeRecordKeyPattern();
}
