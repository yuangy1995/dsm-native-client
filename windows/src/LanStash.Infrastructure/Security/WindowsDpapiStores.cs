using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using LanStash.Domain.Auth;
using LanStash.Domain.Storage;

namespace LanStash.Infrastructure.Security;

/// <summary>
/// 封装 Windows 原生 DPAPI（CryptProtectData / CryptUnprotectData，CurrentUser 作用域），
/// 无需引入额外第三方依赖即可安全保护凭据、会话与恢复记录。
/// </summary>
public static class WindowsDpapiProtector
{
    private const uint CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string? description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        uint flags,
        out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        uint flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr handle);

    public static byte[] Protect(byte[] plaintext, byte[]? entropy = null)
    {
        var inBlob = AllocBlob(plaintext);
        var entropyBlob = entropy is { Length: > 0 } ? AllocBlob(entropy) : default;
        var outBlob = default(DataBlob);
        try
        {
            if (!CryptProtectData(ref inBlob, null, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                throw new InvalidOperationException($"DPAPI protect failed (Win32 {Marshal.GetLastWin32Error()}).");
            }

            var result = new byte[outBlob.Size];
            Marshal.Copy(outBlob.Data, result, 0, outBlob.Size);
            return result;
        }
        finally
        {
            FreeHGlobalBlob(inBlob);
            FreeHGlobalBlob(entropyBlob);
            if (outBlob.Data != IntPtr.Zero)
            {
                LocalFree(outBlob.Data);
            }
        }
    }

    public static byte[] Unprotect(byte[] ciphertext, byte[]? entropy = null)
    {
        var inBlob = AllocBlob(ciphertext);
        var entropyBlob = entropy is { Length: > 0 } ? AllocBlob(entropy) : default;
        var outBlob = default(DataBlob);
        try
        {
            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, ref entropyBlob, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                throw new InvalidOperationException($"DPAPI unprotect failed (Win32 {Marshal.GetLastWin32Error()}).");
            }

            var result = new byte[outBlob.Size];
            Marshal.Copy(outBlob.Data, result, 0, outBlob.Size);
            return result;
        }
        finally
        {
            FreeHGlobalBlob(inBlob);
            FreeHGlobalBlob(entropyBlob);
            if (outBlob.Data != IntPtr.Zero)
            {
                LocalFree(outBlob.Data);
            }
        }
    }

    private static DataBlob AllocBlob(byte[] bytes)
    {
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return new DataBlob { Size = bytes.Length, Data = ptr };
    }

    private static void FreeHGlobalBlob(DataBlob blob)
    {
        if (blob.Data != IntPtr.Zero)
        {
            Marshal.FreeHGlobal(blob.Data);
        }
    }
}

public sealed class DpapiSessionSecureStore(string directoryPath) : ISessionSecureStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LanStash.Session.v2");
    private static readonly byte[] DeviceIdEntropy = Encoding.UTF8.GetBytes("LanStash.DeviceId.v1");

    public Task SaveAsync(Guid profileId, AuthSession session, CancellationToken cancellationToken = default)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(session);
        var protectedBytes = WindowsDpapiProtector.Protect(json, Entropy);
        AtomicTextFile.WriteAllText(GetPath(profileId), Convert.ToBase64String(protectedBytes));
        return Task.CompletedTask;
    }

    public Task<AuthSession?> LoadAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        var path = GetPath(profileId);
        if (!File.Exists(path))
        {
            return Task.FromResult<AuthSession?>(null);
        }

        try
        {
            var raw = Convert.FromBase64String(File.ReadAllText(path).Trim());
            var json = WindowsDpapiProtector.Unprotect(raw, Entropy);
            return Task.FromResult(JsonSerializer.Deserialize<AuthSession>(json));
        }
        catch
        {
            return Task.FromResult<AuthSession?>(null);
        }
    }

    public Task RemoveAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        var path = GetPath(profileId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    public Task SaveDeviceIdAsync(Guid profileId, string deviceId, CancellationToken cancellationToken = default)
    {
        var trimmed = deviceId?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return Task.CompletedTask;
        }

        var bytes = Encoding.UTF8.GetBytes(trimmed);
        var protectedBytes = WindowsDpapiProtector.Protect(bytes, DeviceIdEntropy);
        AtomicTextFile.WriteAllText(GetDeviceIdPath(profileId), Convert.ToBase64String(protectedBytes));
        return Task.CompletedTask;
    }

    public Task<string?> LoadDeviceIdAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        var path = GetDeviceIdPath(profileId);
        if (!File.Exists(path))
        {
            return Task.FromResult<string?>(null);
        }

        try
        {
            var raw = Convert.FromBase64String(File.ReadAllText(path).Trim());
            var bytes = WindowsDpapiProtector.Unprotect(raw, DeviceIdEntropy);
            var did = Encoding.UTF8.GetString(bytes).Trim();
            return Task.FromResult<string?>(string.IsNullOrEmpty(did) ? null : did);
        }
        catch
        {
            return Task.FromResult<string?>(null);
        }
    }

    public Task RemoveDeviceIdAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        var path = GetDeviceIdPath(profileId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string GetPath(Guid profileId) => Path.Combine(directoryPath, $"session-{profileId:N}.dat");

    private string GetDeviceIdPath(Guid profileId) => Path.Combine(directoryPath, $"did-{profileId:N}.dat");
}

public sealed class DpapiPasswordSecureStore(string directoryPath) : IPasswordSecureStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LanStash.Password.v1");

    public Task SaveAsync(Guid profileId, string password, CancellationToken cancellationToken = default)
    {
        var bytes = Encoding.UTF8.GetBytes(password);
        var protectedBytes = WindowsDpapiProtector.Protect(bytes, Entropy);
        AtomicTextFile.WriteAllText(GetPath(profileId), Convert.ToBase64String(protectedBytes));
        return Task.CompletedTask;
    }

    public Task<string?> LoadAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        var path = GetPath(profileId);
        if (!File.Exists(path))
        {
            return Task.FromResult<string?>(null);
        }

        try
        {
            var raw = Convert.FromBase64String(File.ReadAllText(path).Trim());
            var bytes = WindowsDpapiProtector.Unprotect(raw, Entropy);
            return Task.FromResult<string?>(Encoding.UTF8.GetString(bytes));
        }
        catch
        {
            return Task.FromResult<string?>(null);
        }
    }

    public Task RemoveAsync(Guid profileId, CancellationToken cancellationToken = default)
    {
        var path = GetPath(profileId);
        if (File.Exists(path))
        {
            File.Delete(path);
        }

        return Task.CompletedTask;
    }

    private string GetPath(Guid profileId) => Path.Combine(directoryPath, $"pwd-{profileId:N}.dat");
}

public sealed class FileProfileStore(string filePath) : IProfileStore
{
    private sealed record ProfileDto(
        Guid Id,
        string DisplayName,
        string Host,
        int Port,
        int? PortOverride,
        string? UsernameHint,
        string? PinnedCertificateSha256,
        string? LastDsmBuild,
        bool AutoLoginEnabled = false,
        bool RememberDeviceEnabled = false);

    public Task<IReadOnlyList<NasProfile>> LoadAllAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
        {
            return Task.FromResult<IReadOnlyList<NasProfile>>([]);
        }

        try
        {
            var json = File.ReadAllText(filePath);
            var dtos = JsonSerializer.Deserialize<List<ProfileDto>>(json) ?? [];
            var list = new List<NasProfile>(dtos.Count);
            foreach (var dto in dtos)
            {
                list.Add(new NasProfile(
                    dto.Id,
                    dto.DisplayName,
                    dto.Host,
                    dto.Port,
                    dto.PortOverride,
                    dto.UsernameHint,
                    dto.PinnedCertificateSha256,
                    dto.LastDsmBuild,
                    dto.AutoLoginEnabled,
                    dto.RememberDeviceEnabled));
            }

            return Task.FromResult<IReadOnlyList<NasProfile>>(list);
        }
        catch
        {
            return Task.FromResult<IReadOnlyList<NasProfile>>([]);
        }
    }

    public Task SaveAllAsync(IReadOnlyList<NasProfile> profiles, CancellationToken cancellationToken = default)
    {
        var dtos = profiles.Select(static p => new ProfileDto(
            p.Id,
            p.DisplayName,
            p.Host,
            p.Port,
            p.PortOverride,
            p.UsernameHint,
            p.PinnedCertificateSha256,
            p.LastDsmBuild,
            p.AutoLoginEnabled,
            p.RememberDeviceEnabled)).ToList();
        var json = JsonSerializer.Serialize(dtos, new JsonSerializerOptions { WriteIndented = true });
        AtomicTextFile.WriteAllText(filePath, json);
        return Task.CompletedTask;
    }
}
