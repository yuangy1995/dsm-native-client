using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Storage;

namespace LanStash.Infrastructure.Security;

/// <summary>
/// 本机证书 SHA-256 指纹钉扎存储，按标准化 host:port 键原子落盘。
/// </summary>
public sealed class FileCertificatePinStore : ICertificatePinStore
{
    private readonly string _filePath;
    private readonly object _gate = new();
    private Dictionary<string, string> _pins;
    private long _revision;

    public FileCertificatePinStore(string filePath)
    {
        _filePath = filePath;
        _pins = LoadFromDisk(filePath);
    }

    public long Revision => Volatile.Read(ref _revision);

    public string? GetPinnedFingerprint(string host, int port)
    {
        var key = BuildKey(host, port);
        lock (_gate)
        {
            return _pins.TryGetValue(key, out var sha256) ? sha256 : null;
        }
    }

    public void SetPinnedFingerprint(string host, int port, string sha256)
    {
        var normalized = NasProfile.NormalizeFingerprint(sha256);
        if (normalized is null || !NasProfile.IsValidSha256Hex(normalized))
        {
            throw new ArgumentException("Invalid SHA-256 certificate fingerprint.", nameof(sha256));
        }

        var key = BuildKey(host, port);
        lock (_gate)
        {
            _pins[key] = normalized;
            SaveToDisk();
            Interlocked.Increment(ref _revision);
        }
    }

    public void RemovePinnedFingerprint(string host, int port)
    {
        var key = BuildKey(host, port);
        lock (_gate)
        {
            if (_pins.Remove(key))
            {
                SaveToDisk();
                Interlocked.Increment(ref _revision);
            }
        }
    }

    public Task<IReadOnlyList<CertificatePinEntry>> ListPinsAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var entries = new List<CertificatePinEntry>(_pins.Count);
            foreach (var pair in _pins.OrderBy(static p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                var (host, port) = ParseKey(pair.Key);
                entries.Add(new CertificatePinEntry(pair.Key, host, port, pair.Value));
            }

            return Task.FromResult<IReadOnlyList<CertificatePinEntry>>(entries);
        }
    }

    public Task<bool> RemovePinAsync(string hostPortKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(hostPortKey))
        {
            return Task.FromResult(false);
        }

        var normalizedKey = hostPortKey.Trim().ToLowerInvariant();
        lock (_gate)
        {
            if (_pins.Remove(normalizedKey))
            {
                SaveToDisk();
                Interlocked.Increment(ref _revision);
                return Task.FromResult(true);
            }

            return Task.FromResult(false);
        }
    }

    private static string BuildKey(string host, int port) =>
        $"{host.Trim().ToLowerInvariant()}:{port}";

    private static (string Host, int Port) ParseKey(string hostPortKey)
    {
        var lastColon = hostPortKey.LastIndexOf(':');
        if (lastColon > 0 &&
            int.TryParse(hostPortKey[(lastColon + 1)..], out var port) &&
            port is >= 1 and <= 65535)
        {
            return (hostPortKey[..lastColon], port);
        }

        return (hostPortKey, NasProfile.DefaultHttpsPort);
    }

    private static Dictionary<string, string> LoadFromDisk(string filePath)
    {
        if (!File.Exists(filePath))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var json = File.ReadAllText(filePath);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
            return parsed is null
                ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            // 损坏的钉扎记录不得静默覆盖，启动时以空内存表安全继续，待显式更新。
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private void SaveToDisk()
    {
        var json = JsonSerializer.Serialize(_pins, new JsonSerializerOptions { WriteIndented = true });
        AtomicTextFile.WriteAllText(_filePath, json);
    }
}
