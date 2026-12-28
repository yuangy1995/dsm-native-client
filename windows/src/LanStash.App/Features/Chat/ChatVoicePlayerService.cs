using System.Security.Cryptography;
using System.Text;
using Avalonia.Threading;
using LanStash.App.Localization;
using LanStash.App.Services;
using LanStash.Application.Session;
using LanStash.Domain.Common;
using LanStash.Domain.Storage;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace LanStash.App.Features.Chat;

/// <summary>
/// Chat 消息流内嵌语音条播放协调器（对齐 macOS ChatVoicePlayback + WhatsApp 交互）：
/// - 同一时刻仅播放一条语音消息，切换会话、切账号或离开页面时立即释放；
/// - 基于 Windows 原生 WinRT MediaPlayer 直接在应用内播放（支持 AAC / M4A / MP3 / OGG / OPUS / WAV），
///   无需跳转外部播放器；支持点击波形精准跳转与 1× / 1.5× / 2× 变速播放。
/// </summary>
internal sealed class ChatVoicePlayerService : IDisposable
{
    private static readonly double[] Speeds = [1.0, 1.5, 2.0];

    private readonly DispatcherTimer _progressTimer;
    private readonly Dictionary<string, string> _cachedFiles = new(StringComparer.Ordinal);
    private MediaPlayer? _player;
    private MediaSource? _mediaSource;
    private ChatAttachmentItem? _activeItem;
    private CancellationTokenSource? _loadCts;
    private int _loadGeneration;
    private bool _isLoading;
    private int _speedIndex;
    private bool _disposed;

    public ChatVoicePlayerService()
    {
        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _progressTimer.Tick += ProgressTimer_Tick;
    }

    public async Task ToggleAsync(ConnectedWorkspaceContext workspace, ChatAttachmentItem item)
    {
        if (_disposed)
        {
            return;
        }

        if (ReferenceEquals(_activeItem, item))
        {
            if (_isLoading && _player is null)
            {
                // 再次点击正在加载中的同一条语音，直接取消加载而不重复发起下载。
                Stop();
                return;
            }

            if (_player is not null)
            {
                if (_player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing)
                {
                    _player.Pause();
                    item.IsVoicePlaying = false;
                    _progressTimer.Stop();
                }
                else
                {
                    _player.Play();
                    item.IsVoicePlaying = true;
                    _progressTimer.Start();
                }

                return;
            }
        }

        Stop();
        var generation = Interlocked.Increment(ref _loadGeneration);
        _activeItem = item;
        _isLoading = true;
        item.IsVoiceLoading = true;
        item.IsVoicePlaying = false;

        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        try
        {
            var localPath = await EnsureAudioCachedAsync(workspace, item, ct);
            if (_disposed || ct.IsCancellationRequested || _loadGeneration != generation || _activeItem is not { } active)
            {
                return;
            }

            var player = new MediaPlayer
            {
                AutoPlay = true,
            };
            player.PlaybackSession.PlaybackRate = Speeds[_speedIndex];
            player.MediaOpened += Player_MediaOpened;
            player.MediaEnded += Player_MediaEnded;
            player.MediaFailed += Player_MediaFailed;

            var source = MediaSource.CreateFromUri(new Uri(localPath));
            _player = player;
            _mediaSource = source;
            player.Source = source;

            _isLoading = false;
            active.IsVoiceLoading = false;
            active.IsVoicePlaying = true;
            active.VoicePlaybackRate = Speeds[_speedIndex];
            _progressTimer.Start();
        }
        catch (Exception ex) when (ct.IsCancellationRequested ||
                                   ex is OperationCanceledException ||
                                   ex is AppErrorException { Category: AppErrorCategory.Cancelled } ||
                                   _loadGeneration != generation)
        {
            // 快速切换到另一条语音触发的取消绝不能调用 Stop() 杀掉新语音或弹出错误提示。
            item.IsVoiceLoading = false;
            item.IsVoicePlaying = false;
        }
        catch (Exception ex)
        {
            if (_loadGeneration == generation && _activeItem is not null)
            {
                Stop();
                AppRuntimeServices.Current.ShowToast(LocalizationService.Current.GetErrorMessage(ex), ToastKind.Error);
            }
        }
    }

    /// <summary>
    /// 实时刷新重建消息列表后，将当前正在加载或播放的语音重新绑定到新的视图项，保持进度、暂停与倍速同步。
    /// </summary>
    public void RebindActiveItem(IEnumerable<ChatPostItem> posts)
    {
        if (_disposed || _activeItem is null)
        {
            return;
        }

        var postId = _activeItem.PostId;
        var fileId = _activeItem.FileId;
        ChatAttachmentItem? replacement = null;
        foreach (var post in posts)
        {
            if (!string.Equals(post.PostId, postId, StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var att in post.Attachments)
            {
                if (string.Equals(att.FileId, fileId, StringComparison.Ordinal))
                {
                    replacement = att;
                    break;
                }
            }

            if (replacement is not null)
            {
                break;
            }
        }

        if (replacement is null)
        {
            Stop();
            return;
        }

        if (ReferenceEquals(replacement, _activeItem))
        {
            return;
        }

        var wasPlaying = _player?.PlaybackSession.PlaybackState == MediaPlaybackState.Playing;
        _activeItem = replacement;
        replacement.IsVoiceLoading = _isLoading;
        replacement.IsVoicePlaying = wasPlaying;
        replacement.VoicePlaybackRate = Speeds[_speedIndex];
        if (_player is not null)
        {
            var dur = _player.PlaybackSession.NaturalDuration.TotalSeconds;
            if (dur > 0)
            {
                replacement.UpdateVoiceProgress(_player.PlaybackSession.Position.TotalSeconds, dur);
            }
        }
    }

    public void Seek(ChatAttachmentItem item, double fraction)
    {
        if (_disposed || !ReferenceEquals(_activeItem, item) || _player is null)
        {
            return;
        }

        var dur = _player.PlaybackSession.NaturalDuration;
        if (dur.TotalSeconds <= 0)
        {
            return;
        }

        var clamped = Math.Clamp(fraction, 0.0, 1.0);
        var target = TimeSpan.FromSeconds(clamped * dur.TotalSeconds);
        _player.PlaybackSession.Position = target;
        item.UpdateVoiceProgress(target.TotalSeconds, dur.TotalSeconds);
    }

    public void CycleSpeed(ChatAttachmentItem item)
    {
        _speedIndex = (_speedIndex + 1) % Speeds.Length;
        var nextRate = Speeds[_speedIndex];
        item.VoicePlaybackRate = nextRate;
        if (ReferenceEquals(_activeItem, item) && _player is not null)
        {
            _player.PlaybackSession.PlaybackRate = nextRate;
        }
    }

    public void Stop()
    {
        Interlocked.Increment(ref _loadGeneration);
        _isLoading = false;
        _progressTimer.Stop();
        if (_loadCts is not null)
        {
            try
            {
                _loadCts.Cancel();
            }
            catch
            {
            }

            _loadCts.Dispose();
            _loadCts = null;
        }

        if (_player is not null)
        {
            _player.MediaOpened -= Player_MediaOpened;
            _player.MediaEnded -= Player_MediaEnded;
            _player.MediaFailed -= Player_MediaFailed;
            try
            {
                _player.Pause();
                _player.Source = null;
                _player.Dispose();
            }
            catch
            {
            }

            _player = null;
        }

        if (_mediaSource is not null)
        {
            try
            {
                _mediaSource.Dispose();
            }
            catch
            {
            }

            _mediaSource = null;
        }

        if (_activeItem is not null)
        {
            _activeItem.IsVoiceLoading = false;
            _activeItem.IsVoicePlaying = false;
            _activeItem.ResetVoiceProgress();
            _activeItem = null;
        }
    }

    private void Player_MediaOpened(MediaPlayer sender, object args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || !ReferenceEquals(_player, sender) || _activeItem is null)
            {
                return;
            }

            var dur = sender.PlaybackSession.NaturalDuration.TotalSeconds;
            if (dur > 0)
            {
                _activeItem.UpdateVoiceProgress(sender.PlaybackSession.Position.TotalSeconds, dur);
            }
        });
    }

    private void Player_MediaEnded(MediaPlayer sender, object args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || !ReferenceEquals(_player, sender) || _activeItem is null)
            {
                return;
            }

            _progressTimer.Stop();
            _activeItem.IsVoicePlaying = false;
            _activeItem.ResetVoiceProgress();
        });
    }

    private void Player_MediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || !ReferenceEquals(_player, sender))
            {
                return;
            }

            Stop();
            AppRuntimeServices.Current.ShowToast(
                LocalizationService.Current.GetString("MediaPlayerAudioUnsupportedNotice"),
                ToastKind.Warning);
        });
    }

    private void ProgressTimer_Tick(object? sender, EventArgs e)
    {
        if (_disposed || _player is null || _activeItem is null)
        {
            _progressTimer.Stop();
            return;
        }

        var session = _player.PlaybackSession;
        var dur = session.NaturalDuration.TotalSeconds;
        var pos = session.Position.TotalSeconds;
        if (dur > 0)
        {
            _activeItem.UpdateVoiceProgress(pos, dur);
        }
    }

    private async Task<string> EnsureAudioCachedAsync(
        ConnectedWorkspaceContext workspace,
        ChatAttachmentItem item,
        CancellationToken ct)
    {
        var cacheKey = $"{workspace.Owner.ProfileId:D}:{item.PostId}:{item.FileId}";
        if (_cachedFiles.TryGetValue(cacheKey, out var existing) && File.Exists(existing))
        {
            return existing;
        }

        var dir = AppPaths.PreviewCacheDirectory;
        Directory.CreateDirectory(dir);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(cacheKey)))[..16].ToLowerInvariant();
        var rawExt = Path.GetExtension(item.FileName);
        var sanitizedExt = SanitizeAudioExtension(rawExt);
        var targetPath = Path.Combine(dir, $"chat_voice_{hash}{sanitizedExt}");
        if (!File.Exists(targetPath) || new FileInfo(targetPath).Length == 0)
        {
            var tempPath = $"{targetPath}.{Guid.NewGuid():N}.part";
            try
            {
                await using var stream = await AppRuntimeServices.Current.ChatRepository.OpenAttachmentStreamAsync(
                    workspace.ActiveConnectionProfile,
                    workspace.Capabilities,
                    workspace.Session,
                    item.PostId,
                    item.FileId,
                    thumbnail: false,
                    ct: ct);
                await using (var fs = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 32768, useAsync: true))
                {
                    await stream.CopyToAsync(fs, ct);
                    await fs.FlushAsync(ct);
                }

                File.Move(tempPath, targetPath, overwrite: true);
            }
            catch
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch
                {
                }

                throw;
            }
            finally
            {
                AppPaths.CleanupPreviewCache();
            }
        }

        _cachedFiles[cacheKey] = targetPath;
        return targetPath;
    }

    private static string SanitizeAudioExtension(string? rawExt)
    {
        if (string.IsNullOrWhiteSpace(rawExt) || rawExt[0] != '.')
        {
            return ".aac";
        }

        var cleaned = new string(rawExt[1..].Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return cleaned.Length is >= 1 and <= 8 ? "." + cleaned : ".aac";
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _progressTimer.Tick -= ProgressTimer_Tick;
        Stop();
    }
}
