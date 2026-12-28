using System.ComponentModel;
using System.Globalization;
using LanStash.App.Localization;
using LanStash.Domain.Common;
using LanStash.Domain.Features.Downloads;

namespace LanStash.App.Features.Downloads;

/// <summary>下载任务表格排序列标识。</summary>
public enum DownloadSortColumn
{
    Name,
    Size,
    Progress,
    DownloadSpeed,
    UploadSpeed,
    ShareRatio,
    Eta,
}

/// <summary>下载任务状态归类辅助工具（对齐 DSM 公开与内部 v2 状态语义）。</summary>
internal static class DownloadTaskStatusClassifier
{
    public static string Normalize(string? rawStatus) => (rawStatus ?? string.Empty).Trim().ToLowerInvariant();

    public static bool IsDownloading(string status) => Normalize(status) is "downloading";

    public static bool IsSeeding(string status) => Normalize(status) is "seeding";

    public static bool IsFinished(string status) => Normalize(status) is "finished" or "downloaded";

    public static bool IsPaused(string status) => Normalize(status) is "paused";

    public static bool IsWaiting(string status) => Normalize(status) is "waiting" or "filehosting_waiting";

    public static bool IsError(string status)
    {
        var s = Normalize(status);
        return s is "error" or "captcha_needed" or "broken_link" || s.Contains("error", StringComparison.Ordinal);
    }

    public static bool IsActive(string status)
    {
        var s = Normalize(status);
        return s is "downloading" or "seeding" or "finishing" or "hash_checking"
            or "pre_seeding" or "extracting" or "preprocessing" or "preprocesspass" or "postprocessing";
    }

    public static bool MatchesCategory(DownloadTaskItem item, string filterKey) => filterKey switch
    {
        "all" => true,
        "active" => IsActive(item.Status),
        "downloading" => IsDownloading(item.Status),
        "seeding" => IsSeeding(item.Status),
        "finished" => IsFinished(item.Status),
        "paused" => IsPaused(item.Status),
        "waiting" => IsWaiting(item.Status),
        "error" => IsError(item.Status),
        _ => true,
    };

    public static string FormatLocalizedStatus(string status)
    {
        var l10n = LocalizationService.Current;
        return Normalize(status) switch
        {
            "downloading" => l10n.GetString("DownloadStatusDownloading"),
            "seeding" => l10n.GetString("DownloadStatusSeeding"),
            "finished" or "downloaded" => l10n.GetString("DownloadStatusFinished"),
            "paused" => l10n.GetString("DownloadStatusPaused"),
            "waiting" or "filehosting_waiting" => l10n.GetString("DownloadStatusWaiting"),
            "error" or "captcha_needed" or "broken_link" => l10n.GetString("DownloadStatusError"),
            "hash_checking" => l10n.GetString("DownloadStatusChecking"),
            "extracting" => l10n.GetString("DownloadStatusExtracting"),
            "finishing" or "postprocessing" => l10n.GetString("DownloadStatusFinishing"),
            _ when Normalize(status).Contains("error", StringComparison.Ordinal) => l10n.GetString("DownloadStatusError"),
            _ => l10n.GetString("DownloadStatusOther"),
        };
    }

    public static double? ComputeEtaSeconds(DownloadTaskItem item)
    {
        if (!IsDownloading(item.Status) || item.DownloadSpeedBytesPerSec <= 0 || item.SizeBytes <= 0)
        {
            return null;
        }

        var remaining = Math.Max(0, item.SizeBytes - item.DownloadedBytes);
        if (remaining == 0)
        {
            return 0;
        }

        return (double)remaining / item.DownloadSpeedBytesPerSec;
    }

    public static string FormatShareRatio(long downloadedBytes, long uploadedBytes)
    {
        if (downloadedBytes <= 0)
        {
            return uploadedBytes > 0 ? "∞" : "0.00";
        }

        var ratio = (double)uploadedBytes / downloadedBytes;
        return ratio.ToString("0.00", CultureInfo.CurrentCulture);
    }

    public static double ComputeShareRatioSortKey(long downloadedBytes, long uploadedBytes)
    {
        if (downloadedBytes <= 0)
        {
            return uploadedBytes > 0 ? double.MaxValue : 0.0;
        }

        return (double)uploadedBytes / downloadedBytes;
    }

    public static string FormatLocalizedTaskType(string? rawType)
    {
        var l10n = LocalizationService.Current;
        return (rawType ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "bt" or "bittorrent" or "magnet" => l10n.GetString("DownloadTypeBt"),
            "http" or "https" => l10n.GetString("DownloadTypeHttp"),
            "ftp" or "ftps" or "sftp" => l10n.GetString("DownloadTypeFtp"),
            "nzb" => l10n.GetString("DownloadTypeNzb"),
            "emule" => l10n.GetString("DownloadTypeEmule"),
            _ => l10n.GetString("DownloadTypeOther"),
        };
    }

    public static bool IsBitTorrentTask(string? rawType) =>
        (rawType ?? string.Empty).Trim().ToLowerInvariant() is "bt" or "bittorrent" or "magnet";

    public static string? FormatLocalizedErrorDetail(string? errorDetail)
    {
        if (string.IsNullOrWhiteSpace(errorDetail))
        {
            return null;
        }

        var l10n = LocalizationService.Current;
        var normalized = errorDetail.Trim().ToLowerInvariant();
        return normalized switch
        {
            "broken_link" or "brokenlink" => l10n.GetString("DownloadErrorBrokenLink"),
            "dest_not_exist" or "destination_not_exist" => l10n.GetString("DownloadErrorDestNotExist"),
            "disk_full" or "no_space" => l10n.GetString("DownloadErrorDiskFull"),
            "timeout" => l10n.GetString("DownloadErrorTimeout"),
            "file_not_exist" => l10n.GetString("DownloadErrorFileNotExist"),
            "not_enough_quota" => l10n.GetString("DownloadErrorNotEnoughQuota"),
            "required_account" or "account_required" => l10n.GetString("DownloadErrorRequiredAccount"),
            "try_it_later" => l10n.GetString("DownloadErrorTryItLater"),
            "encrypted_torrent" or "invalid_torrent" => l10n.GetString("DownloadErrorInvalidTorrent"),
            "not_supported_protocol" => l10n.GetString("DownloadErrorProtocolUnsupported"),
            "unreachable_network" => l10n.GetString("DownloadErrorUnreachableNetwork"),
            _ => l10n.Format("DownloadErrorWithReason", errorDetail.Trim().Replace('_', ' ')),
        };
    }
}

/// <summary>
/// 下载任务 8 列表格展示行（零冻结 IBrush，支持 INotifyPropertyChanged 就地差量刷新以保活选择与右键菜单）。
/// </summary>
public sealed class DownloadTaskRow : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public DownloadTaskItem Item { get; private set; }
    public string Id => Item.Id;
    public string Title => Item.Title;
    public long SizeBytes => Item.SizeBytes;
    public long DownloadedBytes => Item.DownloadedBytes;
    public long UploadedBytes => Item.UploadedBytes;
    public long DownloadSpeedBytesPerSec => Item.DownloadSpeedBytesPerSec;
    public long UploadSpeedBytesPerSec => Item.UploadSpeedBytesPerSec;
    public string StatusKey => DownloadTaskStatusClassifier.Normalize(Item.Status);
    public string? Destination => Item.Destination;
    public bool HasDestination => !string.IsNullOrWhiteSpace(Item.Destination);
    public string DestinationSubtitle => Item.Destination ?? string.Empty;
    public string TaskTypeBadge { get; private set; } = string.Empty;
    public string TitleTooltip { get; private set; } = string.Empty;

    public bool IsAlternateRow { get; private set; }
    public string LocalizedStatus { get; private set; } = string.Empty;
    public double Progress => Math.Clamp(Item.Progress * 100.0, 0.0, 100.0);
    public string PercentText => $"{Math.Round(Progress):0}%";
    public string FormattedSize => Item.SizeBytes > 0 ? DisplayFormatters.FormatBytes(Item.SizeBytes) : "—";
    public string FormattedTransferred =>
        Item.SizeBytes > 0
            ? $"{DisplayFormatters.FormatBytes(Item.DownloadedBytes)} / {DisplayFormatters.FormatBytes(Item.SizeBytes)}"
            : DisplayFormatters.FormatBytes(Item.DownloadedBytes);
    public bool HasDownloadSpeed => Item.DownloadSpeedBytesPerSec > 0;
    public string FormattedDownloadSpeed => Item.DownloadSpeedBytesPerSec > 0
        ? DisplayFormatters.FormatSpeed(Item.DownloadSpeedBytesPerSec)
        : "—";
    public string FormattedUploadSpeed => Item.UploadSpeedBytesPerSec > 0
        ? DisplayFormatters.FormatSpeed(Item.UploadSpeedBytesPerSec)
        : "—";
    public string FormattedShareRatio { get; private set; } = "—";
    public string FormattedSeedsPeers { get; private set; } = "—";
    public double? EtaSeconds { get; private set; }
    public string FormattedEta { get; private set; } = "—";

    public bool IsDownloading => DownloadTaskStatusClassifier.IsDownloading(Item.Status);
    public bool IsSeeding => DownloadTaskStatusClassifier.IsSeeding(Item.Status);
    public bool IsFinished => DownloadTaskStatusClassifier.IsFinished(Item.Status);
    public bool IsPaused => DownloadTaskStatusClassifier.IsPaused(Item.Status);
    public bool IsWaiting => DownloadTaskStatusClassifier.IsWaiting(Item.Status);
    public bool IsError => DownloadTaskStatusClassifier.IsError(Item.Status);
    public bool IsOtherStatus => !IsDownloading && !IsSeeding && !IsFinished && !IsPaused && !IsWaiting && !IsError;

    /// <summary>满足 macOS 1.0.20 结束做种前置条件（处于做种且已下载字节 > 0）。</summary>
    public bool CanFinishSeeding => IsSeeding && Item.DownloadedBytes > 0;

    public DownloadTaskRow(DownloadTaskItem item, bool isAlternateRow)
    {
        Item = item;
        UpdateFrom(item, isAlternateRow, notify: false);
    }

    public void UpdateFrom(DownloadTaskItem item, bool isAlternateRow, bool notify = true)
    {
        Item = item;
        IsAlternateRow = isAlternateRow;
        LocalizedStatus = DownloadTaskStatusClassifier.FormatLocalizedStatus(item.Status);
        TaskTypeBadge = DownloadTaskStatusClassifier.FormatLocalizedTaskType(item.TaskType);
        EtaSeconds = DownloadTaskStatusClassifier.ComputeEtaSeconds(item);
        FormattedEta = EtaSeconds is > 0 ? DisplayFormatters.FormatDuration(EtaSeconds) : "—";

        var isBt = DownloadTaskStatusClassifier.IsBitTorrentTask(item.TaskType);
        FormattedShareRatio = isBt || item.UploadedBytes > 0
            ? DownloadTaskStatusClassifier.FormatShareRatio(item.DownloadedBytes, item.UploadedBytes)
            : "—";

        var hasPeerTelemetry = item.ConnectedSeeders is not null ||
                               item.ConnectedLeechers is not null ||
                               item.ConnectedPeers is not null ||
                               item.TotalPeers is not null;
        if (isBt || hasPeerTelemetry)
        {
            var seeds = item.ConnectedSeeders ?? 0;
            var peers = item.ConnectedPeers
                ?? item.TotalPeers
                ?? (item.ConnectedSeeders is not null || item.ConnectedLeechers is not null
                    ? (item.ConnectedSeeders ?? 0) + (item.ConnectedLeechers ?? 0)
                    : (int?)null);
            FormattedSeedsPeers = peers is not null ? $"{seeds} / {peers}" : "—";
        }
        else
        {
            FormattedSeedsPeers = "—";
        }

        var tooltipLines = new List<string> { item.Title };
        if (!string.IsNullOrWhiteSpace(item.Destination))
        {
            tooltipLines.Add(item.Destination);
        }

        if (DownloadTaskStatusClassifier.FormatLocalizedErrorDetail(item.ErrorDetail) is { } errMsg)
        {
            tooltipLines.Add(errMsg);
        }

        TitleTooltip = string.Join(Environment.NewLine, tooltipLines);

        if (notify)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }
}

/// <summary>详情检查器：任务子文件展示行。</summary>
public sealed record DownloadTaskFileRow(
    string FileName,
    string FormattedSize,
    double ProgressPercent,
    string PercentText,
    string PriorityLabel,
    bool IsAlternateRow);

/// <summary>详情检查器：Tracker 展示行（已剥离 passkey）。</summary>
public sealed record DownloadTaskTrackerRow(
    string OriginUrl,
    string Status,
    string PeersSummary,
    bool IsAlternateRow);

/// <summary>详情检查器：Peer 节点展示行。</summary>
public sealed record DownloadTaskPeerRow(
    string Address,
    string Agent,
    string ProgressText,
    string DownloadSpeedText,
    string UploadSpeedText,
    bool IsAlternateRow)
{
    public bool HasDownloadSpeed => !string.Equals(DownloadSpeedText, "—", StringComparison.Ordinal);
}
