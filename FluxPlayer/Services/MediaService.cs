using FluxPlayer.Models;
using LibVLCSharp.Shared;
using System.IO;

namespace FluxPlayer.Services;

public partial class MediaService : IDisposable
{
    private readonly LibVLC _libVLC;
    private readonly string? _pluginDirectory;
    private readonly bool _hardwareDecoding;
    private readonly string _hardwareDecoder;
    private string? _videoOutputModule;
    private readonly bool _adaptiveCacheBySource;
    private readonly bool _ultraFastStartup;
    private readonly bool _enableDiagnosticLogging;
    private readonly bool _resumePlaybackPerFile;
    private readonly object _diagnosticLock = new();
    private readonly SemaphoreSlim _durationParseGate = new(1, 1);
    private int _recoveringProfile;
    private StreamWriter? _diagnosticWriter;
    private List<PlaybackProfile> _playbackProfiles;
    private int _activePlaybackProfileIndex;
    private string? _currentSourcePath;
    private Media? _currentMedia;
    private Equalizer? _equalizer;
    private readonly NativeDspBridge? _nativeDsp;
    private bool _usingExtendedEqualizer;
    private int _equalizerBandCount = 10;
    public bool SupportsExtendedEqualizer => _nativeDsp != null;
    public NativeDspStatus? ExtendedEqualizerStatus => _nativeDsp?.Status;
    private volatile bool _disposed;
    public bool IsDisposed => _disposed;
    private int _disposeStarted;
    public AppSettings PlaybackSettings { get; set; } = new();

    public MediaPlayer MediaPlayer { get; }

    public LibVLC LibVLC => _libVLC;
    public NativeSubtitleBridge? SubtitleBridge { get; }

    public event EventHandler<MediaPlayerTimeChangedEventArgs>? TimeChanged;
    public event EventHandler<MediaPlayerMediaChangedEventArgs>? MediaChanged;
    public event EventHandler? EndReached;
    public event EventHandler? Playing;
    public event EventHandler? Paused;
    public event EventHandler? Stopped;
    public event EventHandler<MediaPlayerLengthChangedEventArgs>? LengthChanged;
    public event EventHandler? EncounteredError;
    public event EventHandler<MediaPlayerVoutEventArgs>? VoutChanged;
    public event EventHandler? TracksChanged;

    private long _transportGeneration;
    /// <summary>
    /// Advances after the previous native source has stopped (Play/Stop). Native callbacks run before
    /// that stop returns, so a subscriber that captures this value inside the callback can recognize
    /// work that was queued for a source the user has since replaced or stopped.
    /// </summary>
    public long TransportGeneration => Interlocked.Read(ref _transportGeneration);

    public MediaService(
        bool hardwareDecoding = true,
        string? videoOutputModule = null,
        bool adaptiveCacheBySource = true,
        bool ultraFastStartup = false,
        bool enableDiagnosticLogging = true,
        bool resumePlaybackPerFile = false,
        SubtitleStyle? subtitleStyle = null,
        string hardwareDecoder = "any", bool wpfSubtitleComposition = false)
    {
        if (!GpuRenderPolicy.Backends.Contains(hardwareDecoder)) throw new ArgumentException("Unknown hardware decoder.");
        _hardwareDecoder = hardwareDecoder;
        _hardwareDecoding = hardwareDecoding;
        _videoOutputModule = string.IsNullOrWhiteSpace(videoOutputModule)
            ? null
            : videoOutputModule.Trim();
        _adaptiveCacheBySource = adaptiveCacheBySource;
        _ultraFastStartup = ultraFastStartup;
        _enableDiagnosticLogging = enableDiagnosticLogging;
        _resumePlaybackPerFile = resumePlaybackPerFile;
        _playbackProfiles = BuildPlaybackProfiles(_hardwareDecoding, _videoOutputModule);
        _activePlaybackProfileIndex = 0;
        var libVlcRuntimeDir = ResolveLibVlcRuntimeDirectory();
        var pluginDir = string.IsNullOrWhiteSpace(libVlcRuntimeDir)
            ? null
            : Path.Combine(libVlcRuntimeDir, "plugins");
        _pluginDirectory = pluginDir;

        if (!string.IsNullOrWhiteSpace(libVlcRuntimeDir))
            Core.Initialize(libVlcRuntimeDir);
        else
            Core.Initialize();

        if (!string.IsNullOrWhiteSpace(pluginDir) && Directory.Exists(pluginDir))
            Environment.SetEnvironmentVariable("VLC_PLUGIN_PATH", pluginDir);

        int localFileCaching = _ultraFastStartup ? 120 : 220;
        int networkCaching = _ultraFastStartup ? 300 : 650;
        int liveCaching = _ultraFastStartup ? 220 : 450;

        var vlcOptions = new List<string>
        {
            $"--file-caching={localFileCaching}",
            $"--network-caching={networkCaching}",
            $"--live-caching={liveCaching}",

            "--no-video-title-show",
            "--no-snapshot-preview",
            "--no-osd",
            "--no-lua",
            "--no-media-library",
            // Match the 31 Hz–16 kHz ISO centers displayed by the equalizer controls.
            "--no-equalizer-vlcfreqs"
        };
        // The text renderer inherits instance settings; per-media freetype options are ineffective here.
        vlcOptions.AddRange(SubtitleStyle.Normalize(subtitleStyle).NativeOptions().Select(option => "--" + option[1..]));
        if (wpfSubtitleComposition && libVlcRuntimeDir != null && File.Exists(Path.Combine(libVlcRuntimeDir, "plugins", "spu", "libfluxsub_plugin.dll")))
        {
            SubtitleBridge = new NativeSubtitleBridge(); vlcOptions.Add("--fluxsub-map=" + SubtitleBridge.Name); vlcOptions.Add("--sub-filter=fluxsub");
        }
        if (libVlcRuntimeDir != null && File.Exists(Path.Combine(libVlcRuntimeDir, "plugins", "audio_filter", "libfluxdsp_plugin.dll")))
        {
            _nativeDsp = new NativeDspBridge();
            vlcOptions.Add("--fluxdsp-map=" + _nativeDsp.Name);
        }

        // Generate a missing cache only in a writable plugin directory.
        if (ShouldBuildPluginCache(pluginDir))
            vlcOptions.Add("--reset-plugins-cache");

        try { _libVLC = new LibVLC(enableDebugLogs: _enableDiagnosticLogging, vlcOptions.ToArray()); }
        catch { _nativeDsp?.Dispose(); SubtitleBridge?.Dispose(); throw; }
        if (_enableDiagnosticLogging)
        {
            ConfigureLogging();
            _libVLC.Log += OnLibVlcLog;
        }

        MediaPlayer = new MediaPlayer(_libVLC);
        MediaPlayer.EnableHardwareDecoding = _hardwareDecoding;
        MediaPlayer.EnableKeyInput = false;
        MediaPlayer.EnableMouseInput = false;

        MediaPlayer.TimeChanged += (s, e) => TimeChanged?.Invoke(s, e);
        MediaPlayer.MediaChanged += (s, e) =>
        {
            WriteDiagnostic("MediaChanged");
            MediaChanged?.Invoke(s, e);
        };
        MediaPlayer.EndReached += (s, e) =>
        {
            if (Realtime != null) return;
            WriteDiagnostic("EndReached");
            EndReached?.Invoke(s, EventArgs.Empty);
        };
        MediaPlayer.Playing += (s, e) =>
        {
            WriteDiagnostic($"Playing | Profile={GetActivePlaybackProfileName()}");
            ReapplyPendingPause();
            ScheduleAudioChannelRouting();
            Playing?.Invoke(s, EventArgs.Empty);
        };
        MediaPlayer.Paused += (s, e) =>
        {
            WriteDiagnostic("Paused");
            Paused?.Invoke(s, EventArgs.Empty);
        };
        MediaPlayer.Stopped += (s, e) =>
        {
            WriteDiagnostic("Stopped");
            Stopped?.Invoke(s, EventArgs.Empty);
        };
        MediaPlayer.LengthChanged += (s, e) => LengthChanged?.Invoke(s, e);
        MediaPlayer.ESAdded += (s, _) => TracksChanged?.Invoke(s, EventArgs.Empty);
        MediaPlayer.ESDeleted += (s, _) => TracksChanged?.Invoke(s, EventArgs.Empty);
        MediaPlayer.ESSelected += (s, _) => TracksChanged?.Invoke(s, EventArgs.Empty);
        MediaPlayer.EncounteredError += (s, e) =>
        {
            WriteDiagnostic("EncounteredError");
            EncounteredError?.Invoke(s, EventArgs.Empty);
        };
        MediaPlayer.Vout += (s, e) =>
        {
            WriteDiagnostic($"VoutChanged | Count={e.Count}");
            VoutChanged?.Invoke(s, e);
        };

        WriteDiagnostic($"MediaService initialized | PreferredHw={_hardwareDecoding} | PreferredVout={_videoOutputModule ?? "auto"} | AdaptiveCache={_adaptiveCacheBySource} | UltraFast={_ultraFastStartup} | Logs={_enableDiagnosticLogging} | ResumePerFile={_resumePlaybackPerFile}");
    }

    public void PlayFile(string path)
    {
        StopRealtime();
        lock (_playbackStateLock)
        {
            if (_disposed) return;
            _pauseRequested = false;
            _sourceGeneration++; UsesSubtitleSoftwareFallback = false; _opaqueVideoSurface = false; _externalSubtitleSources.Clear(); _externalAudioSources.Clear(); SeedExternalSources(path);
            bool resetCrop = CurrentCrop != null;
            _presentation = _presentation with { View = new() };
            CurrentCrop = null;
            if (resetCrop) PresentationCropChanged?.Invoke(this, EventArgs.Empty);
            _subtitleTransition?.Cancel();
            Interlocked.Exchange(ref _recoveringProfile, 0);
            try
            {
                if (MediaPlayer.Media != null || MediaPlayer.IsPlaying)
                    StopNative();
            }
            catch
            {

            }
            Interlocked.Increment(ref _transportGeneration);

            _currentSourcePath = path;
            if (resetCrop && _memoryCropPresenters == 0) MediaPlayer.CropGeometry = "";
            _activePlaybackProfileIndex = 0;
            WriteDiagnostic($"PlayFile | Source={path}");
            PlayWithActiveProfile(path);
        }
    }

    private const int SubtitleStopSettleMs = 40, SubtitleStopPausedMs = 100, SubtitleStopLimitMs = 600;

    // VLC 3 tears the video output down before the subtitle decoder. A cue that is still being decoded then
    // waits about six seconds for an output that no longer exists, and Stop waits with it. This only happens
    // until the first cues have been presented, so the subtitle track is released first during that window.
    private void StopNative()
    {
        if (MediaPlayer.Spu >= 0 && MediaPlayer.VideoTrackCount > 0 && MediaPlayer.Time < 1000
            && MediaPlayer.State is VLCState.Opening or VLCState.Buffering or VLCState.Playing or VLCState.Paused)
        {
            MediaPlayer.SetSpu(-1);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < SubtitleStopSettleMs
                || MediaPlayer.Time <= 0 && MediaPlayer.State is not (VLCState.Stopped or VLCState.Ended or VLCState.Error)
                    && timer.ElapsedMilliseconds < (MediaPlayer.State == VLCState.Paused ? SubtitleStopPausedMs : SubtitleStopLimitMs))
                Thread.Sleep(5);
        }
        MediaPlayer.Stop();
    }
    private void PlayWithActiveProfile(string path)
    {
        // Replacing a running input also stops it, so it needs the same subtitle precaution.
        if (MediaPlayer.Media != null && MediaPlayer.State is VLCState.Opening or VLCState.Buffering or VLCState.Playing or VLCState.Paused)
            StopNative();
        var prev = _currentMedia;
        var profile = _playbackProfiles[_activePlaybackProfileIndex];
        WriteDiagnostic($"PlayWithActiveProfile | Name={profile.Name} | Hw={profile.HardwareDecoding} | Vout={profile.VideoOutputModule ?? "auto"}");

        bool isNetworkSource = IsNetworkSource(path);
        var uri = isNetworkSource
            ? new Uri(path)
            : new Uri(path, UriKind.Absolute);

        _currentMedia = new Media(_libVLC, uri);
        foreach (string audio in _externalAudioSources.Where(File.Exists)) _currentMedia.AddSlave(MediaSlaveType.Audio, 4, new Uri(audio));
        for (int index = 0; index < _externalSubtitleSources.Count; index++)
            if (File.Exists(_externalSubtitleSources[index]))
                _currentMedia.AddSlave(MediaSlaveType.Subtitle, index == _externalSubtitleSources.Count - 1 ? 4u : 2u,
                    new Uri(PrepareSubtitle(_externalSubtitleSources[index])));
        ApplyMediaOptions(_currentMedia);
        if (SubtitleBridgeDisabled) _currentMedia.AddOption(":sub-filter=none");
        MediaPlayer.EnableHardwareDecoding = profile.HardwareDecoding;
        _currentMedia.AddOption(profile.HardwareDecoding ? ":avcodec-hw=" + (_activePlaybackProfileIndex == 0 ? _hardwareDecoder : "any") : ":avcodec-hw=none");
        if (_adaptiveCacheBySource)
        {
            if (isNetworkSource)
                _currentMedia.AddOption(_ultraFastStartup ? ":network-caching=300" : ":network-caching=650");
            else
                _currentMedia.AddOption(_ultraFastStartup ? ":file-caching=120" : ":file-caching=220");
        }
        else
        {
            _currentMedia.AddOption(_ultraFastStartup ? ":file-caching=140" : ":file-caching=260");
            _currentMedia.AddOption(_ultraFastStartup ? ":network-caching=320" : ":network-caching=700");
        }
        if (!string.IsNullOrWhiteSpace(profile.VideoOutputModule))
            _currentMedia.AddOption($":vout={profile.VideoOutputModule}");
        if (!_resumePlaybackPerFile)
            _currentMedia.AddOption(":start-time=0");
        MediaPlayer.Play(_currentMedia);

        prev?.Dispose();
    }

    public bool TryRecoverVideoOutput()
    {
        if (Interlocked.Exchange(ref _recoveringProfile, 1) == 1)
            return false;

        if (string.IsNullOrWhiteSpace(_currentSourcePath))
        {
            Interlocked.Exchange(ref _recoveringProfile, 0);
            return false;
        }

        try
        {
            var nextIndex = _activePlaybackProfileIndex + 1;
            while (nextIndex < _playbackProfiles.Count && UsesSubtitleSoftwareFallback && _playbackProfiles[nextIndex].HardwareDecoding) nextIndex++;
            if (nextIndex >= _playbackProfiles.Count)
            {
                WriteDiagnostic("TryRecoverVideoOutput | No more profiles");
                return false;
            }

            bool noVideoOutputYet = MediaPlayer.VoutCount <= 0;
            var resumeTime = (!_resumePlaybackPerFile && noVideoOutputYet)
                ? 0
                : Math.Max(0, MediaPlayer.Time);
            _activePlaybackProfileIndex = nextIndex;
            PlayWithActiveProfile(_currentSourcePath);
            WriteDiagnostic($"TryRecoverVideoOutput | SwitchedProfile={GetActivePlaybackProfileName()} | ResumeTime={resumeTime}");

            if (resumeTime > 0)
                DeferForCurrentSource(() => SeekTo(resumeTime));

            return true;
        }
        finally
        {
            _ = Task.Run(async () =>
            {
                await Task.Delay(450);
                Interlocked.Exchange(ref _recoveringProfile, 0);
            });
        }
    }

    public int GetVoutCount() => (int)MediaPlayer.VoutCount;
    public int GetVideoTrackCount() => MediaPlayer.VideoTrackCount;
    public string GetActivePlaybackProfileName() => _playbackProfiles[_activePlaybackProfileIndex].Name;

    /// <summary>Runs short deferred work only if the source it was requested for is still the active one.</summary>
    private void DeferForCurrentSource(Action action)
    {
        long generation = Interlocked.Read(ref _sourceGeneration);
        _ = Task.Delay(120).ContinueWith(_ =>
        {
            lock (_playbackStateLock)
                if (!_disposed && generation == _sourceGeneration) action();
        });
    }

    private volatile bool _pauseRequested;

    // VLC 3 drops a pause that arrives while an input is opening and then reports Playing. The callback
    // must return before the player is commanded again, so the request is repeated from the thread pool.
    private void ReapplyPendingPause()
    {
        if (!_pauseRequested) return;
        long generation = Interlocked.Read(ref _sourceGeneration);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (_playbackStateLock)
                if (!_disposed && _pauseRequested && generation == _sourceGeneration) MediaPlayer.SetPause(true);
        });
    }

    public void Play()
    {
        _pauseRequested = false;
        if (Realtime is { } realtime) { realtime.Play(); Playing?.Invoke(this, EventArgs.Empty); return; }
        if (MediaPlayer.Media == null)
            return;

        try
        {

            MediaPlayer.SetPause(false);
        }
        catch
        {

        }

        if (!MediaPlayer.IsPlaying)
            MediaPlayer.Play();
    }

    public void Pause()
    {
        if (Realtime is { } realtime) { realtime.Pause(); Paused?.Invoke(this, EventArgs.Empty); return; }
        if (MediaPlayer.Media == null)
            return;

        _pauseRequested = MediaPlayer.State is not (VLCState.Stopped or VLCState.Ended or VLCState.Error);
        if (!MediaPlayer.IsPlaying)
            return;

        try
        {
            MediaPlayer.SetPause(true);
        }
        catch
        {
            MediaPlayer.Pause();
        }
    }

    public void TogglePlayPause()
    {
        if (IsPlaying)
            Pause();
        else
            Play();
    }

    public void Stop()
    {
        StopRealtime();
        lock (_playbackStateLock)
        {
            _pauseRequested = false;
            _sourceGeneration++;
            _subtitleTransition?.Cancel();
            Interlocked.Exchange(ref _recoveringProfile, 0);
            if (!_disposed && MediaPlayer.Media != null)
                StopNative();
            Interlocked.Increment(ref _transportGeneration);
        }
    }

    /// <summary>Plays the current media again from its start, keeping its attached subtitle and audio sources.</summary>
    public void Restart()
    {
        Stop();
        Play();
    }

    public bool IsPlaying => Realtime?.IsPlaying ?? MediaPlayer.IsPlaying;

    public long GetTime() => Realtime?.Position().PositionMs ?? MediaPlayer.Time;
    public long GetDuration() => Realtime?.Position().DurationMs ?? MediaPlayer.Length;

    public void SeekTo(long milliseconds)
    {
        if (Realtime != null) { RealtimeSeekRequested?.Invoke(milliseconds); return; }
        var length = MediaPlayer.Length;
        var clamped = Math.Max(0, milliseconds);
        if (length > 0)
            clamped = Math.Min(clamped, length);

        if (MediaPlayer.IsSeekable || length > 0)
            MediaPlayer.Time = clamped;
    }

    public void SeekRelative(long offsetMs)
    {
        long newTime = Math.Max(0, Math.Min(GetDuration(), GetTime() + offsetMs));
        SeekTo(newTime);
    }

    public void SeekToPercent(float percent)
    {
        if (Realtime != null) { SeekTo((long)(GetDuration() * Math.Clamp(percent, 0, 1))); return; }
        var clamped = Math.Clamp(percent, 0f, 1f);
        long length = MediaPlayer.Length;
        long targetTime = length > 0 ? (long)(length * clamped) : -1;
        bool seekApplied = false;

        if (targetTime >= 0)
        {
            try
            {
                MediaPlayer.Time = targetTime;
                seekApplied = true;
            }
            catch
            {

            }
        }

        if (!seekApplied && MediaPlayer.IsSeekable)
        {
            try
            {
                MediaPlayer.Position = clamped;
                seekApplied = true;
            }
            catch
            {

            }
        }

        if (!seekApplied)
        {
            DeferForCurrentSource(() =>
            {
                try
                {
                    long retryLength = MediaPlayer.Length;
                    if (retryLength > 0)
                        MediaPlayer.Time = (long)(retryLength * clamped);
                    else if (MediaPlayer.IsSeekable)
                        MediaPlayer.Position = clamped;
                }
                catch { }
            });
        }
    }

    public void SetVolume(int volume) { if (Realtime is { } realtime) { if (!realtime.Options.DirectPcm) realtime.Volume = Math.Clamp(volume, 0, 200) / 100f; return; } MediaPlayer.Volume = Math.Clamp(volume, 0, 200); }

    public void SetMute(bool mute) { if (Realtime is { } realtime) { if (!realtime.Options.DirectPcm) realtime.Muted = mute; return; } MediaPlayer.Mute = mute; }
    public int GetVolume() => Realtime is { } realtime ? (int)(realtime.Volume * 100) : MediaPlayer.Volume;

    public void SetRate(float rate) => MediaPlayer.SetRate(rate);

    public void NextFrame() => MediaPlayer.NextFrame();

    public long GetAudioDelay() => MediaPlayer.AudioDelay;
    public void SetAudioDelay(long microseconds) => MediaPlayer.SetAudioDelay(microseconds);
    public void SetSubtitleDelay(long microseconds) => MediaPlayer.SetSpuDelay(microseconds);

    public TrackInfo[] GetAudioTracks()
        => (MediaPlayer.AudioTrackDescription ?? Array.Empty<LibVLCSharp.Shared.Structures.TrackDescription>())
            .Select(t => new TrackInfo(t.Id, t.Name))
            .ToArray();

    public void SetAudioTrack(int id) => MediaPlayer.SetAudioTrack(id);
    public int GetAudioTrack() => MediaPlayer.AudioTrack;

    public TrackInfo[] GetVideoTracks()
        => (MediaPlayer.VideoTrackDescription ?? Array.Empty<LibVLCSharp.Shared.Structures.TrackDescription>())
            .Select(t => new TrackInfo(t.Id, t.Name))
            .ToArray();

    public void SetVideoTrack(int id) => MediaPlayer.SetVideoTrack(id);
    public int GetVideoTrack() => MediaPlayer.VideoTrack;

    public TrackInfo[] GetSubtitleTracks()
        => (MediaPlayer.SpuDescription ?? Array.Empty<LibVLCSharp.Shared.Structures.TrackDescription>())
            .Select(t => new TrackInfo(t.Id, t.Name))
            .ToArray();

    public void SetSubtitleTrack(int id) => MediaPlayer.SetSpu(id);

    public bool LoadSubtitle(string path)
    {
        lock (_playbackStateLock)
        {
            if (_disposed || MediaPlayer.Media == null || MediaFormats.IsNetwork(path) || !File.Exists(path)) return false;
            // AddSlave expects an MRL with a scheme, including for Windows paths and Unicode filenames.
            path = Path.GetFullPath(path);
            bool exists = _externalSubtitleSources.Contains(path, StringComparer.OrdinalIgnoreCase);
            if (!exists && _externalSubtitleSources.Count >= 16) return false;
            if (!MediaPlayer.AddSlave(MediaSlaveType.Subtitle, new Uri(PrepareSubtitle(path)).AbsoluteUri, true)) return false;
            _externalSubtitleSources.RemoveAll(source => string.Equals(source, path, StringComparison.OrdinalIgnoreCase));
            _externalSubtitleSources.Add(path); return true;
        }
    }

    public void ApplyEqualizer(float[] bands, float preamp = 0f, bool antiClip = false)
    {
        _requestedBands = (float[])bands.Clone(); _requestedPreamp = preamp; _requestedAntiClip = antiClip; _requestedEqEnabled = true;
        bool extended = bands.Length is 15 or 20 or 31 || PipelineEffects != AudioEffect.None;
        if (!EqualizerLayout.IsSupported(bands.Length)) throw new ArgumentException("Choose 10, 15, 20 or 31 bands.");
        if (extended && _nativeDsp == null) throw new InvalidOperationException("Build the native DSP module to use 15/20/31 bands.");
        _nativeDsp?.Publish(bands, preamp, true, antiClip);
        _equalizerBandCount = bands.Length;
        if (extended && _usingExtendedEqualizer && _equalizer != null) return;
        if (_equalizer != null && extended != _usingExtendedEqualizer) MediaPlayer.UnsetEqualizer();
        _usingExtendedEqualizer = extended;
        _equalizer?.Dispose();
        _equalizer = new Equalizer();
        _equalizer.SetPreamp(EqualizerPresets.NativePreamp(extended ? 0 : preamp));
        if (!extended) for (uint i = 0; i < 10u; i++) _equalizer.SetAmp(bands[i], i);
        MediaPlayer.SetEqualizer(_equalizer);
    }

    public void DisableEqualizer()
    {
        _requestedEqEnabled = false;
        if (PipelineEffects != AudioEffect.None)
        {
            _nativeDsp?.Publish(_requestedBands, 0, false, true);
            if (_equalizer != null && _usingExtendedEqualizer) return;
            if (_equalizer != null) MediaPlayer.UnsetEqualizer(); _equalizer?.Dispose();
            _usingExtendedEqualizer = true; _equalizer = new Equalizer(); _equalizer.SetPreamp(EqualizerPresets.NativePreamp(0)); MediaPlayer.SetEqualizer(_equalizer); return;
        }
        // Avoid native filter reconfiguration when the equalizer is already disabled.
        if (_equalizer == null) return;
        _nativeDsp?.Publish(new float[10], 0, false, true); _usingExtendedEqualizer = false;
        _equalizer?.Dispose();
        _equalizer = null;
        MediaPlayer.UnsetEqualizer();
    }

    private bool RequestNativePngSnapshot(string outputPath)
    {
        return MediaPlayer.TakeSnapshot(0, outputPath, 0, 0);
    }

    public string GetMediaInfo()
    {
        var lines = new List<string>();
        lock (_playbackStateLock)
        {
            if (_disposed) return "";
            try
            {
                if (_currentMedia != null) foreach (var track in _currentMedia.Tracks)
                {
                    if (track.TrackType == TrackType.Video)
                    {
                        lines.Add($"Video: {track.Data.Video.Width}x{track.Data.Video.Height}");
                        if (track.Data.Video.FrameRateNum > 0 && track.Data.Video.FrameRateDen > 0)
                        {
                            var fps = (double)track.Data.Video.FrameRateNum / track.Data.Video.FrameRateDen;
                            lines.Add($"FPS: {fps:0.##}");
                        }
                        if (track.Codec != 0)
                            lines.Add($"Video codec: {FourCCToString(track.Codec)}");
                    }
                    else if (track.TrackType == TrackType.Audio)
                    {
                        lines.Add($"Audio: {track.Data.Audio.Channels}ch {track.Data.Audio.Rate}Hz");
                        if (track.Codec != 0)
                            lines.Add($"Audio codec: {FourCCToString(track.Codec)}");
                    }
                }
            }
            catch (ObjectDisposedException) { }
            lines.Add("Channel routing: " + AudioChannelRouting.NativeLabel((int)MediaPlayer.Channel));
        }
        if (_equalizer == null) lines.Add("Equalizer: bypassed");
        else if (!_usingExtendedEqualizer) lines.Add("Equalizer: 10 native bands");
        else
        {
            var status = _nativeDsp?.Status;
            bool active = status is { Active: true, CurrentSettingsApplied: true, Error: 0 };
            lines.Add($"Equalizer: {_equalizerBandCount} independent native bands ({(active ? "active" : "awaiting processing")})");
            if (active) lines.Add($"DSP: {status!.SampleRate} Hz · {status.Channels} channels · effective preamp {status.EffectivePreamp:0.##} dB");
        }
        return string.Join("\n", lines);
    }

    private static string FourCCToString(uint fourcc)
    {
        var bytes = BitConverter.GetBytes(fourcc);
        var chars = bytes.Select(b => b >= 32 && b < 127 ? (char)b : '?').ToArray();
        return new string(chars).TrimEnd('\0', '?');
    }

    public void SetAspectRatio(string? ratio)
    {
        if (!string.IsNullOrEmpty(ratio)) ratio = CustomAspect.Parse(ratio);
        lock (_playbackStateLock) { _presentation = _presentation with { Aspect = ratio }; PresentationCropChanged?.Invoke(this, EventArgs.Empty); }
        MediaPlayer.AspectRatio = ratio;
    }

    public async Task<long> GetMediaDurationAsync(string path)
    {
        if (MediaFormats.IsNetwork(path))
            return -1;

        if (!File.Exists(path)) return -1;

        if (_disposed) return -1;
        await _durationParseGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return -1;

            using var media = new Media(_libVLC, new Uri(path, UriKind.Absolute));
            var result = await media.Parse(MediaParseOptions.ParseLocal, timeout: 5000).ConfigureAwait(false);
            await Task.Yield();
            return result == MediaParsedStatus.Done ? media.Duration : -1;
        }
        catch
        {
            return -1;
        }
        finally
        {
            _durationParseGate.Release();
        }
    }

    public void Dispose()
    {
        StopRealtime();
        if (Interlocked.Exchange(ref _disposeStarted, 1) != 0) return;
        _disposed = true;
        _subtitleCompositionLifetime.Cancel();
        _subtitleCompositionGate.Wait();
        StopSnapshotOperations();
        // No native media parse may outlive the LibVLC instance it belongs to.
        _durationParseGate.Wait();
        try { StopNative(); } catch { }
        lock (_playbackStateLock)
        {
            _currentMedia?.Dispose();
            _currentMedia = null;
        }
        _equalizer?.Dispose();
        MediaPlayer.Dispose();
        CleanupSnapshotTemporaryFiles();
        _snapshotLifetime.Dispose();
        if (_enableDiagnosticLogging)
            _libVLC.Log -= OnLibVlcLog;
        lock (_diagnosticLock)
        {
            try
            {
                _diagnosticWriter?.Flush();
                _diagnosticWriter?.Dispose();
            }
            catch { }
            _diagnosticWriter = null;
        }
        _libVLC.Dispose();
        _nativeDsp?.Dispose();
        SubtitleBridge?.Dispose();
        _subtitleCompositionLifetime.Dispose();
        _subtitleCompositionGate.Release();
        _durationParseGate.Release();

    }

    private static bool IsNetworkSource(string path)
    {
        return MediaFormats.IsNetwork(path);
    }

    private static string? ResolveLibVlcRuntimeDirectory()
    {
        var archDir = Environment.Is64BitProcess ? "win-x64" : "win-x86";
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "libvlc", archDir),
            Path.Combine(Directory.GetCurrentDirectory(), "libvlc", archDir)
        };

        return candidates.FirstOrDefault(Directory.Exists);
    }

    private static bool ShouldBuildPluginCache(string? pluginDir)
    {
        if (string.IsNullOrWhiteSpace(pluginDir) || !Directory.Exists(pluginDir))
            return false;
        string cache = Path.Combine(pluginDir, "plugins.dat");
        if (File.Exists(cache))
        {
            DateTime stamp = File.GetLastWriteTimeUtc(cache);
            var ownPlugins = new[] { Path.Combine(pluginDir, "audio_filter", "libfluxdsp_plugin.dll"), Path.Combine(pluginDir, "spu", "libfluxsub_plugin.dll") };
            if (!ownPlugins.Any(file => File.Exists(file) && File.GetLastWriteTimeUtc(file) > stamp)) return false;
        }

        try
        {
            var probe = Path.Combine(pluginDir, ".flux-write-probe");
            File.WriteAllText(probe, string.Empty);
            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool BuildPluginCacheAndExit()
    {
        try
        {
            var runtimeDir = ResolveLibVlcRuntimeDirectory();
            if (string.IsNullOrWhiteSpace(runtimeDir)) return false;
            var pluginDir = Path.Combine(runtimeDir, "plugins");
            Core.Initialize(runtimeDir);
            using var libVlc = new LibVLC(enableDebugLogs: false,
                "--reset-plugins-cache", "--no-lua", "--no-media-library");
            return File.Exists(Path.Combine(pluginDir, "plugins.dat"));
        }
        catch
        {
            return false;
        }
    }

    public void SetPreferredVideoOutput(string? videoOutputModule)
    {
        _videoOutputModule = string.IsNullOrWhiteSpace(videoOutputModule) ? null : videoOutputModule.Trim();
        _playbackProfiles = BuildPlaybackProfiles(_hardwareDecoding, _videoOutputModule);
        _activePlaybackProfileIndex = 0;
    }

    private static List<PlaybackProfile> BuildPlaybackProfiles(bool preferredHardwareDecoding, string? preferredVideoOutput)
    {
        var profiles = new List<PlaybackProfile>();

        void AddProfile(string name, bool hw, string? vout)
        {
            var normalizedVout = string.IsNullOrWhiteSpace(vout) ? null : vout.Trim();
            if (profiles.Any(p =>
                p.HardwareDecoding == hw &&
                string.Equals(p.VideoOutputModule, normalizedVout, StringComparison.OrdinalIgnoreCase)))
                return;

            profiles.Add(new PlaybackProfile(name, hw, normalizedVout));
        }

        AddProfile("Preferred", preferredHardwareDecoding, preferredVideoOutput);
        AddProfile("Auto SW", false, null);
        AddProfile("Direct3D11 SW", false, "direct3d11");
        AddProfile("Direct3D9 SW", false, "direct3d9");
        AddProfile("OpenGL Win32 SW", false, "glwin32");
        AddProfile("GDI SW", false, "wingdi");
        AddProfile("Auto HW", true, null);

        return profiles;
    }

    private void ConfigureLogging()
    {
        try
        {
            var logDir = Path.Combine(AppProfile.Current.DataDirectory, "logs");
            Directory.CreateDirectory(logDir);

            var logPath = Path.Combine(logDir, $"engine-{DateTime.Now:yyyyMMdd}.log");
            var stream = new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            _diagnosticWriter = new StreamWriter(stream) { AutoFlush = true };
            WriteDiagnostic("===== Session Start =====");
        }
        catch
        {

        }
    }

    private void OnLibVlcLog(object? sender, LogEventArgs e)
    {
        try
        {
            if (e.Level >= LogLevel.Warning)
                WriteDiagnostic($"[libvlc {e.Level}] {e.Module}: {e.Message}");
        }
        catch
        {

        }
    }

    private void WriteDiagnostic(string message)
    {
        if (!_enableDiagnosticLogging)
            return;

        lock (_diagnosticLock)
        {
            if (_diagnosticWriter == null)
                return;

            _diagnosticWriter.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | {message}");
        }
    }

    private sealed record PlaybackProfile(string Name, bool HardwareDecoding, string? VideoOutputModule);
}
