using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using LanStash.App.Localization;

namespace LanStash.App.Services;

public sealed record MountedDriveEntry(string DriveLetter, string RemotePath);

/// <summary>
/// Windows 原生网络驱动器映射服务：
/// 全部使用 mpr.dll Win32 P/Invoke（WNetGetConnectionW / WNetAddConnection2W / WNetCancelConnection2W），
/// 彻底避免 net.exe 命令行传递明文密码的风险。
/// </summary>
public static class WindowsNetworkDriveService
{
    private const int ResourceTypeDisk = 0x00000001;
    private const int ConnectUpdateProfile = 0x00000001;

    private const int ErrorSuccess = 0;
    private const int ErrorAccessDenied = 5;
    private const int ErrorBadNetPath = 53;
    private const int ErrorBadNetName = 67;
    private const int ErrorAlreadyAssigned = 85;
    private const int ErrorInvalidPassword = 86;
    private const int ErrorSessionCredentialConflict = 1219;
    private const int ErrorLogonFailure = 1326;
    private const int ErrorNotConnected = 2250;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NetResource
    {
        public int Scope;
        public int Type;
        public int DisplayType;
        public int Usage;
        public string? LocalName;
        public string? RemoteName;
        public string? Comment;
        public string? Provider;
    }

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, EntryPoint = "WNetGetConnectionW")]
    private static extern int WNetGetConnection(string localName, StringBuilder remoteName, ref int length);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, EntryPoint = "WNetAddConnection2W")]
    private static extern int WNetAddConnection2(
        ref NetResource netResource,
        string? password,
        string? username,
        int flags);

    [DllImport("mpr.dll", CharSet = CharSet.Unicode, EntryPoint = "WNetCancelConnection2W")]
    private static extern int WNetCancelConnection2(
        string name,
        int flags,
        [MarshalAs(UnmanagedType.Bool)] bool force);

    /// <summary>
    /// 枚举当前未被系统与网络映射占用的可用盘符（Z: 至 E:）。
    /// </summary>
    public static IReadOnlyList<string> GetAvailableDriveLetters()
    {
        var used = DriveInfo.GetDrives()
            .Select(static d => char.ToUpperInvariant(d.Name[0]))
            .ToHashSet();

        foreach (var mounted in ListMountedDrives())
        {
            if (mounted.DriveLetter.Length > 0)
            {
                used.Add(char.ToUpperInvariant(mounted.DriveLetter[0]));
            }
        }

        var available = new List<string>();
        for (var c = 'Z'; c >= 'E'; c--)
        {
            if (!used.Contains(c))
            {
                available.Add($"{c}:");
            }
        }

        return available;
    }

    public static IReadOnlyList<MountedDriveEntry> ListMountedDrives()
    {
        var result = new List<MountedDriveEntry>();
        for (var c = 'A'; c <= 'Z'; c++)
        {
            var drive = $"{c}:";
            var sb = new StringBuilder(1024);
            var len = sb.Capacity;
            if (WNetGetConnection(drive, sb, ref len) == ErrorSuccess && sb.Length > 0)
            {
                result.Add(new MountedDriveEntry(drive, sb.ToString()));
            }
        }

        return result;
    }

    /// <summary>
    /// 通过 Win32 WNetAddConnection2W 安全挂载 SMB 共享，凭据仅在进程内传递给系统 API，绝不暴露到命令行。
    /// </summary>
    public static Task<(bool Success, string Output)> MountShareAsync(
        string driveLetter,
        string host,
        string shareName,
        string? username,
        string? password)
    {
        var normalizedLetter = NormalizeDriveLetter(driveLetter);
        var sanitizedHost = (host ?? string.Empty).Trim();
        var sanitizedShare = (shareName ?? string.Empty).Trim().TrimStart('\\', '/');
        if (string.IsNullOrEmpty(normalizedLetter) ||
            string.IsNullOrEmpty(sanitizedHost) ||
            string.IsNullOrEmpty(sanitizedShare))
        {
            return Task.FromResult((false, LocalizationService.Current.GetString("ErrorInvalidRequest")));
        }

        var unc = $@"\\{sanitizedHost}\{sanitizedShare}";
        var userArg = string.IsNullOrWhiteSpace(username) ? null : username.Trim();
        var passArg = string.IsNullOrEmpty(userArg) ? null : password;

        return Task.Run(() =>
        {
            var resource = new NetResource
            {
                Type = ResourceTypeDisk,
                LocalName = normalizedLetter,
                RemoteName = unc,
            };

            var result = WNetAddConnection2(ref resource, passArg, userArg, ConnectUpdateProfile);
            if (result == ErrorSuccess)
            {
                return (true, string.Empty);
            }

            return (false, MapWin32NetworkError(result));
        });
    }

    /// <summary>
    /// 通过 Win32 WNetCancelConnection2W 安全断开已映射的网络驱动器。
    /// </summary>
    public static Task<(bool Success, string Output)> UnmountDriveAsync(string driveLetter)
    {
        var normalizedLetter = NormalizeDriveLetter(driveLetter);
        if (string.IsNullOrEmpty(normalizedLetter))
        {
            return Task.FromResult((false, LocalizationService.Current.GetString("ErrorInvalidRequest")));
        }

        return Task.Run(() =>
        {
            var result = WNetCancelConnection2(normalizedLetter, ConnectUpdateProfile, force: true);
            if (result == ErrorSuccess || result == ErrorNotConnected)
            {
                return (true, string.Empty);
            }

            return (false, MapWin32NetworkError(result));
        });
    }

    public static void OpenInExplorer(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch
        {
            // 忽略外部资源管理器拉起异常。
        }
    }

    /// <summary>
    /// 在 Windows 资源管理器中定位并选中指定文件；若目标为目录则直接打开该目录。
    /// </summary>
    public static void RevealFileInExplorer(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
            }
            else if (Directory.Exists(path))
            {
                OpenInExplorer(path);
            }
            else
            {
                var parent = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    OpenInExplorer(parent);
                }
            }
        }
        catch
        {
            // 忽略外部资源管理器拉起异常。
        }
    }

    private static string NormalizeDriveLetter(string? driveLetter)
    {
        if (string.IsNullOrWhiteSpace(driveLetter))
        {
            return string.Empty;
        }

        var trimmed = driveLetter.Trim();
        var letter = char.ToUpperInvariant(trimmed[0]);
        return letter is >= 'A' and <= 'Z' ? $"{letter}:" : string.Empty;
    }

    private static string MapWin32NetworkError(int errorCode) => errorCode switch
    {
        ErrorAccessDenied => LocalizationService.Current.GetString("ErrorPermissionDenied"),
        ErrorInvalidPassword or ErrorLogonFailure => LocalizationService.Current.GetString("ErrorInvalidCredentials"),
        ErrorBadNetPath or ErrorBadNetName => LocalizationService.Current.GetString("CloudDriveErrorUnreachable"),
        ErrorAlreadyAssigned => LocalizationService.Current.GetString("CloudDriveErrorLetterInUse"),
        ErrorSessionCredentialConflict => LocalizationService.Current.GetString("CloudDriveErrorSessionConflict"),
        _ => LocalizationService.Current.GetString("CloudDriveErrorGeneric"),
    };
}
