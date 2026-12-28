using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LanStash.App.Localization;
using LanStash.Domain.Common;
using LanStash.Infrastructure.Transport;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace LanStash.App.Common;

/// <summary>
/// 基于 Windows 原生 WinRT MediaPlayer + LocalMediaStreamServer 的应用内流式音乐播放器：
/// - 零额外第三方依赖，原生支持 MP3 / AAC / M4A / WAV / FLAC / OGG / OPUS / WMA；
/// - 直接流式播放并支持进度拖拽、倍速、循环、音量调节，无需整文件下载和联动外部播放器。
/// </summary>
public sealed partial class InAppAudioPlayerControl : UserControl, IDisposable
{
    private static readonly double[] PlaybackRates = [0.75, 1.0, 1.25, 1.5, 2.0];

    private readonly DispatcherTimer _uiTimer;
    private MediaPlayer? _player;
    private MediaSource? _mediaSource;
    private LocalMediaStreamServer? _streamServer;
    private int _rateIndex = 1;
    private bool _isLooping;
    private bool _isDraggingSlider;
    private bool _suppressSliderCallback;
    private int _eqPhase;
    private Action? _externalFallbackAction;
    private bool _disposed;

    public InAppAudioPlayerControl()
    {
        InitializeComponent();
        CurrentTimeText.Text = "0:00";
        TotalTimeText.Text = "0:00";
        SpeedButton.Content = "1×";
        // Avalonia Slider 内部 Thumb/Track 会吞掉冒泡阶段的指针事件，必须以隧道 + handledEventsToo 监听拖拽起止。
        SeekSlider.AddHandler(PointerPressedEvent, SeekSlider_PointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        SeekSlider.AddHandler(PointerReleasedEvent, SeekSlider_PointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        SeekSlider.AddHandler(PointerCaptureLostEvent, SeekSlider_PointerCaptureLost, RoutingStrategies.Tunnel, handledEventsToo: true);
        _uiTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _uiTimer.Tick += UiTimer_Tick;
    }

    public void LoadRemoteStream(
        string title,
        string contentType,
        long? fileSizeBytes,
        LocalMediaStreamServer.RangeStreamOpener streamOpener,
        bool autoPlay = true,
        Action? externalFallback = null)
    {
        StopAndRelease();
        _externalFallbackAction = externalFallback;
        ConfigureHeader(title, fileSizeBytes);

        var server = LocalMediaStreamServer.StartForRemoteStream(streamOpener, contentType, fileSizeBytes);
        _streamServer = server;
        StartPlayback(server.MediaUri, autoPlay);
    }

    public void LoadLocalFile(
        string title,
        string localFilePath,
        string contentType,
        bool autoPlay = true,
        Action? externalFallback = null)
    {
        StopAndRelease();
        _externalFallbackAction = externalFallback;
        var size = File.Exists(localFilePath) ? new FileInfo(localFilePath).Length : (long?)null;
        ConfigureHeader(title, size);

        var server = LocalMediaStreamServer.StartForLocalFile(localFilePath, contentType);
        _streamServer = server;
        StartPlayback(server.MediaUri, autoPlay);
    }

    public void TogglePlayPause()
    {
        if (_player is null)
        {
            return;
        }

        if (_player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing)
        {
            _player.Pause();
        }
        else
        {
            _player.Play();
        }

        SyncPlaybackUi();
    }

    public void StopAndRelease()
    {
        _uiTimer.Stop();
        _isDraggingSlider = false;
        ErrorBanner.IsVisible = false;
        BufferingBar.IsVisible = false;
        SeekSlider.IsEnabled = false;
        _suppressSliderCallback = true;
        SeekSlider.Value = 0;
        _suppressSliderCallback = false;
        CurrentTimeText.Text = "0:00";
        TotalTimeText.Text = "0:00";
        SetPlayingVisual(false);

        if (_player is not null)
        {
            _player.MediaOpened -= Player_MediaOpened;
            _player.MediaFailed -= Player_MediaFailed;
            _player.MediaEnded -= Player_MediaEnded;
            _player.PlaybackSession.PlaybackStateChanged -= PlaybackSession_PlaybackStateChanged;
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

        if (_streamServer is not null)
        {
            _streamServer.Dispose();
            _streamServer = null;
        }
    }

    private void ConfigureHeader(string title, long? fileSizeBytes)
    {
        TrackTitleText.Text = title;
        var ext = Path.GetExtension(title).TrimStart('.').ToUpperInvariant();
        FormatBadgeText.Text = string.IsNullOrEmpty(ext)
            ? LocalizationService.Current.GetString("MediaTypeAudioLabel")
            : ext;
        TrackMetaText.Text = fileSizeBytes is > 0
            ? DisplayFormatters.FormatBytes(fileSizeBytes.Value)
            : LocalizationService.Current.GetString("MediaPlayerStreamingReady");
    }

    private void StartPlayback(Uri mediaUri, bool autoPlay)
    {
        BufferingBar.IsVisible = true;
        MediaPlayer? player = null;
        MediaSource? source = null;
        try
        {
            player = new MediaPlayer
            {
                AutoPlay = autoPlay,
                IsLoopingEnabled = _isLooping,
                Volume = Math.Clamp(VolumeSlider.Value / 100.0, 0.0, 1.0),
            };
            player.PlaybackSession.PlaybackRate = PlaybackRates[_rateIndex];
            player.MediaOpened += Player_MediaOpened;
            player.MediaFailed += Player_MediaFailed;
            player.MediaEnded += Player_MediaEnded;
            player.PlaybackSession.PlaybackStateChanged += PlaybackSession_PlaybackStateChanged;

            source = MediaSource.CreateFromUri(mediaUri);
            _player = player;
            _mediaSource = source;
            player.Source = source;
            _uiTimer.Start();
        }
        catch
        {
            source?.Dispose();
            player?.Dispose();
            if (_streamServer is not null)
            {
                _streamServer.Dispose();
                _streamServer = null;
            }

            BufferingBar.IsVisible = false;
            ErrorBannerText.Text = LocalizationService.Current.GetString("MediaPlayerAudioUnsupportedNotice");
            FallbackExternalButton.IsVisible = _externalFallbackAction is not null;
            ErrorBanner.IsVisible = true;
        }
    }

    private void Player_MediaOpened(MediaPlayer sender, object args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || !ReferenceEquals(_player, sender))
            {
                return;
            }

            BufferingBar.IsVisible = false;
            var duration = sender.PlaybackSession.NaturalDuration;
            if (duration.TotalSeconds > 0)
            {
                _suppressSliderCallback = true;
                SeekSlider.Maximum = duration.TotalSeconds;
                SeekSlider.IsEnabled = sender.PlaybackSession.CanSeek;
                _suppressSliderCallback = false;
                TotalTimeText.Text = FormatMediaTime(duration);
            }

            SyncPlaybackUi();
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

            BufferingBar.IsVisible = false;
            SetPlayingVisual(false);
            ErrorBannerText.Text = LocalizationService.Current.GetString("MediaPlayerAudioUnsupportedNotice");
            FallbackExternalButton.IsVisible = _externalFallbackAction is not null;
            ErrorBanner.IsVisible = true;
        });
    }

    private void Player_MediaEnded(MediaPlayer sender, object args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || !ReferenceEquals(_player, sender))
            {
                return;
            }

            if (!_isLooping)
            {
                _uiTimer.Stop();
                SetPlayingVisual(false);
            }
        });
    }

    private void PlaybackSession_PlaybackStateChanged(MediaPlaybackSession sender, object args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && _player is not null && ReferenceEquals(_player.PlaybackSession, sender))
            {
                SyncPlaybackUi();
            }
        });
    }

    private void UiTimer_Tick(object? sender, EventArgs e)
    {
        if (_player is null || _disposed)
        {
            return;
        }

        var session = _player.PlaybackSession;
        var pos = session.Position;
        var dur = session.NaturalDuration;
        if (dur.TotalSeconds > 0)
        {
            if (Math.Abs(SeekSlider.Maximum - dur.TotalSeconds) > 0.5)
            {
                _suppressSliderCallback = true;
                SeekSlider.Maximum = dur.TotalSeconds;
                SeekSlider.IsEnabled = session.CanSeek;
                _suppressSliderCallback = false;
                TotalTimeText.Text = FormatMediaTime(dur);
            }

            if (!_isDraggingSlider)
            {
                _suppressSliderCallback = true;
                SeekSlider.Value = Math.Clamp(pos.TotalSeconds, 0, SeekSlider.Maximum);
                _suppressSliderCallback = false;
            }
        }

        CurrentTimeText.Text = FormatMediaTime(pos);
        if (session.PlaybackState == MediaPlaybackState.Playing)
        {
            AnimateEqualizerBars();
        }
    }

    private void SyncPlaybackUi()
    {
        if (_player is null)
        {
            SetPlayingVisual(false);
            return;
        }

        var state = _player.PlaybackSession.PlaybackState;
        BufferingBar.IsVisible = state is MediaPlaybackState.Opening or MediaPlaybackState.Buffering;
        SetPlayingVisual(state == MediaPlaybackState.Playing);
    }

    private void SetPlayingVisual(bool isPlaying)
    {
        PlayPauseIcon.Data = MacIcons.Parse(isPlaying ? MacIcons.Pause : MacIcons.Play);
        EmblemIcon.IsVisible = !isPlaying;
        EqBarsPanel.IsVisible = isPlaying;
    }

    private void AnimateEqualizerBars()
    {
        _eqPhase = (_eqPhase + 1) % 6;
        double[] heights = _eqPhase switch
        {
            0 => [10, 24, 14, 28, 12],
            1 => [18, 12, 26, 16, 22],
            2 => [24, 20, 10, 26, 16],
            3 => [12, 28, 22, 14, 24],
            4 => [20, 16, 28, 20, 10],
            _ => [14, 22, 18, 24, 20],
        };

        EqBar1.Height = heights[0];
        EqBar2.Height = heights[1];
        EqBar3.Height = heights[2];
        EqBar4.Height = heights[3];
        EqBar5.Height = heights[4];
    }

    private void PlayPauseButton_Click(object? sender, RoutedEventArgs e) => TogglePlayPause();

    private void SkipBackButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_player is null || !_player.PlaybackSession.CanSeek)
        {
            return;
        }

        var next = _player.PlaybackSession.Position - TimeSpan.FromSeconds(15);
        _player.PlaybackSession.Position = next < TimeSpan.Zero ? TimeSpan.Zero : next;
    }

    private void SkipForwardButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_player is null || !_player.PlaybackSession.CanSeek)
        {
            return;
        }

        var dur = _player.PlaybackSession.NaturalDuration;
        var next = _player.PlaybackSession.Position + TimeSpan.FromSeconds(15);
        _player.PlaybackSession.Position = dur > TimeSpan.Zero && next > dur ? dur : next;
    }

    private void SpeedButton_Click(object? sender, RoutedEventArgs e)
    {
        _rateIndex = (_rateIndex + 1) % PlaybackRates.Length;
        var rate = PlaybackRates[_rateIndex];
        SpeedButton.Content = rate == Math.Floor(rate)
            ? string.Format(CultureInfo.InvariantCulture, "{0:0}×", rate)
            : string.Format(CultureInfo.InvariantCulture, "{0:0.##}×", rate);
        if (_player is not null)
        {
            _player.PlaybackSession.PlaybackRate = rate;
        }
    }

    private void LoopButton_Click(object? sender, RoutedEventArgs e)
    {
        _isLooping = !_isLooping;
        LoopButton.Classes.Set("active", _isLooping);
        if (_player is not null)
        {
            _player.IsLoopingEnabled = _isLooping;
        }
    }

    private void MuteButton_Click(object? sender, RoutedEventArgs e)
    {
        if (_player is null)
        {
            return;
        }

        _player.IsMuted = !_player.IsMuted;
        VolumeIcon.Data = MacIcons.Parse(_player.IsMuted || _player.Volume <= 0.001 ? MacIcons.VolumeMute : MacIcons.VolumeOn);
    }

    private void VolumeSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_player is null)
        {
            return;
        }

        var vol = Math.Clamp(e.NewValue / 100.0, 0.0, 1.0);
        _player.Volume = vol;
        if (vol > 0.001 && _player.IsMuted)
        {
            _player.IsMuted = false;
        }

        VolumeIcon.Data = MacIcons.Parse(_player.IsMuted || vol <= 0.001 ? MacIcons.VolumeMute : MacIcons.VolumeOn);
    }

    private void SeekSlider_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _isDraggingSlider = true;
    }

    private void SeekSlider_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isDraggingSlider)
        {
            return;
        }

        _isDraggingSlider = false;
        ApplySliderSeek();
    }

    private void SeekSlider_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (!_isDraggingSlider)
        {
            return;
        }

        _isDraggingSlider = false;
        ApplySliderSeek();
    }

    private void SeekSlider_ValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_suppressSliderCallback || _player is null)
        {
            return;
        }

        CurrentTimeText.Text = FormatMediaTime(TimeSpan.FromSeconds(Math.Max(0, e.NewValue)));
        if (!_isDraggingSlider)
        {
            ApplySliderSeek();
        }
    }

    private void ApplySliderSeek()
    {
        if (_player is null || !_player.PlaybackSession.CanSeek)
        {
            return;
        }

        _player.PlaybackSession.Position = TimeSpan.FromSeconds(Math.Max(0, SeekSlider.Value));
    }

    private void FallbackExternalButton_Click(object? sender, RoutedEventArgs e)
    {
        _externalFallbackAction?.Invoke();
    }

    private static string FormatMediaTime(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero)
        {
            ts = TimeSpan.Zero;
        }

        return ts.TotalHours >= 1
            ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:D2}:{2:D2}", (int)ts.TotalHours, ts.Minutes, ts.Seconds)
            : string.Format(CultureInfo.InvariantCulture, "{0}:{1:D2}", (int)ts.TotalMinutes, ts.Seconds);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _uiTimer.Tick -= UiTimer_Tick;
        StopAndRelease();
    }
}
