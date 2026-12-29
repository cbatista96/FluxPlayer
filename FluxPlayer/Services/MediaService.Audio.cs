using System.Collections.Immutable;
using FluxPlayer.Models;
using LibVLCSharp.Shared;
using System.Globalization;
using System.IO;

namespace FluxPlayer.Services;

public partial class MediaService
{
    private void ApplyMediaOptions(Media media)
    {
        var s = PlaybackSettings;
        media.AddOption($":audio-replay-gain-mode={s.ReplayGainMode}");
        media.AddOption($":audio-replay-gain-preamp={s.ReplayGainPreamp.ToString(CultureInfo.InvariantCulture)}");
        media.AddOption(s.ReplayGainPeakProtection ? ":audio-replay-gain-peak-protection" : ":no-audio-replay-gain-peak-protection");
        if (!string.IsNullOrWhiteSpace(s.PreferredAudioLanguage)) media.AddOption($":audio-language={s.PreferredAudioLanguage}");
        media.AddOption(":sub-language=" + SubtitleLanguages(s));
        // When embedded subtitles are ignored, sidecar files are found and attached by SeedExternalSources instead of by VLC.
        if (!s.AutoLoadSubtitles || s.IgnoreEmbeddedSubtitles) media.AddOption(":no-sub-autodetect-file");
        if (s.DeinterlaceEnabled) media.AddOption($":deinterlace=1");
        int scaler = PlaybackPreferences.ScalerMode(s.VideoScaler);
        if (scaler > 0) media.AddOption($":swscale-mode={scaler}");
        string? encoding = PlaybackPreferences.SubtitleDecoderEncoding(s.SubtitleEncoding);
        if (encoding != null) media.AddOption($":subsdec-encoding={encoding}");
    }

    public static string SubtitleLanguages(AppSettings settings)
    {
        if (!settings.ShowSubtitlesByDefault || settings.IgnoreEmbeddedSubtitles) return "none";
        var languages = (settings.PreferredSubtitleLanguage ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(language => language.Length <= 80 && !language.Any(char.IsControl))
            .Select(language => language.ToLowerInvariant()).Distinct().Take(16).ToList();
        // Prefer the requested languages, then allow a track without language metadata.
        // An explicit 'none' remains a deliberate stop condition in VLC's language list.
        // "Only the preferred languages" leaves the list closed, so a video with none of them starts without subtitles.
        if (!settings.OnlyPreferredSubtitleLanguages && !languages.Contains("any") && !languages.Contains("none")) languages.Add("any");
        if (languages.Count == 0) return "none";
        return string.Join(',', languages);
    }

    public AudioDevice[] GetAudioDevices()
    {
        try
        {
            return new[] { new AudioDevice("Default", "System default") }
                .Concat(MediaPlayer.AudioOutputDeviceEnum.Select(d => new AudioDevice(d.DeviceIdentifier, d.Description)))
                .Where(device => AudioOutputProfile.ValidDeviceId(device.Id))
                .DistinctBy(d => d.Id).ToArray();
        }
        catch { return new[] { new AudioDevice("Default", "System default") }; }
    }

    public void SelectAudioDevice(string id)
    {
        MediaPlayer.SetOutputDevice(id == "Default" ? null! : id);
        ScheduleAudioChannelRouting();
    }

    private int _audioRoutingRevision;

    public bool ApplyAudioChannelRouting()
    {
        bool applied;
        lock (_playbackStateLock)
        {
            if (_disposed) return false;
            applied = ApplyAudioChannelRoutingLocked(AudioChannelRouting.NativeValue(PlaybackSettings.AudioChannels));
        }
        ScheduleAudioChannelRouting();
        return applied;
    }

    private bool ApplyAudioChannelRoutingLocked(int channel)
    {
        if ((int)MediaPlayer.Channel == channel) return true;
        // Mono (7) and Original (0) are present in the pinned native SDK;
        // LibVLCSharp's older enum omits their names but passes the integer.
        return MediaPlayer.SetChannel((AudioOutputChannel)channel);
    }

    private void ScheduleAudioChannelRouting()
    {
        if (_disposed) return;
        int revision = Interlocked.Increment(ref _audioRoutingRevision);
        long generation = Interlocked.Read(ref _sourceGeneration);
        int requested = AudioChannelRouting.NativeValue(PlaybackSettings.AudioChannels);
        // Playing can precede creation of the decoded audio output. A bounded
        // deferred pass survives that initialization race without an idle poll.
        _ = Task.Run(async () =>
        {
            foreach (int delay in new[] { 100, 250, 650 })
            {
                await Task.Delay(delay).ConfigureAwait(false);
                lock (_playbackStateLock)
                {
                    if (_disposed || generation != _sourceGeneration || revision != _audioRoutingRevision) return;
                    if (MediaPlayer.State is not (VLCState.Playing or VLCState.Paused)) continue;
                    ApplyAudioChannelRoutingLocked(requested);
                    // Original may resolve to a source-specific native choice.
                    if (requested == 0) return;
                }
            }
        });
    }

    /// <summary>Deinterlace modes LibVLC 3 offers, as (setting value, filter name). "Auto" picks yadif.</summary>
    public static readonly (string Id, string Filter)[] DeinterlaceModes =
    [
        ("Auto", "yadif"), ("Yadif", "yadif"), ("Yadif2x", "yadif2x"), ("Bob", "bob"), ("Blend", "blend"), ("Discard", "discard"),
        ("Linear", "linear"), ("Mean", "mean"), ("X", "x"), ("Phosphor", "phosphor"), ("Ivtc", "ivtc")
    ];

    public static string NormalizeDeinterlaceMode(string? mode) => DeinterlaceModes.FirstOrDefault(m => string.Equals(m.Id, mode, StringComparison.OrdinalIgnoreCase)).Id ?? "Auto";

    public static string DeinterlaceFilter(string? mode) => DeinterlaceModes.First(m => m.Id == NormalizeDeinterlaceMode(mode)).Filter;

    public void ApplyPlaybackSettings()
    {
        var s = PlaybackSettings;
        MediaPlayer.SetRate(s.PlaybackRate);
        MediaPlayer.SetAudioDelay(s.AudioDelay * 1000L);
        MediaPlayer.SetSpuDelay(s.SubtitleDelay * 1000L);
        if (s.AudioOutputDevice != "Default") SelectAudioDevice(s.AudioOutputDevice);
        ApplyAudioChannelRouting();
        MediaPlayer.SetDeinterlace(s.DeinterlaceEnabled ? DeinterlaceFilter(s.DeinterlaceMode) : null!);
    }

    public MediaMetadata? ReadCurrentMetadata()
    {
        lock (_playbackStateLock)
        {
            if (_disposed || _currentMedia == null) return null;
            return ReadMetadata(_currentMedia);
        }
    }

    public async Task<MediaMetadata?> ReadMetadataAsync(string path, CancellationToken token = default)
    {
        if (_disposed || !File.Exists(path)) return null;
        await _durationParseGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_disposed || token.IsCancellationRequested) return null;
            using var media = new Media(_libVLC, new Uri(path));
            var status = await media.Parse(MediaParseOptions.ParseLocal, timeout: 3000).ConfigureAwait(false);
            // LibVLCSharp 3 can complete Parse inline on the native event thread.
            // Never read/dispose a media object from inside that callback.
            await Task.Yield();
            if (status != MediaParsedStatus.Done) return null;
            return ReadMetadata(media);
        }
        finally { _durationParseGate.Release(); }
    }

    private static MediaMetadata ReadMetadata(Media media)
    {
        var tracks = media.Tracks;
        bool video = tracks.Any(t => t.TrackType == TrackType.Video &&
            !(IsCoverCodec(t.Codec) && t.Data.Video.FrameRateNum <= t.Data.Video.FrameRateDen));
        var audio = tracks.Where(t => t.TrackType == TrackType.Audio).ToArray();
        string technical = string.Join(" · ", audio.Select(t =>
            $"{FourCCToString(t.Codec).ToUpperInvariant()} · {t.Data.Audio.Rate / 1000.0:0.###} kHz · {t.Data.Audio.Channels} ch"));
        string date = media.Meta(MetadataType.Date) ?? "";
        int year = date.Length >= 4 && int.TryParse(date.AsSpan(0, 4), out int parsed) ? Math.Clamp(parsed, 0, 9999) : 0;
        return new(media.Meta(MetadataType.Title) ?? "", media.Meta(MetadataType.Artist) ?? "",
            media.Meta(MetadataType.Album) ?? "", media.Meta(MetadataType.Genre) ?? "",
            media.Meta(MetadataType.ArtworkURL) ?? "", media.Duration, audio.Length > 0, video, technical, year, int.TryParse((media.Meta(MetadataType.TrackNumber) ?? "").Split('/')[0], out int trackNumber) ? Math.Clamp(trackNumber, 0, 65535) : 0);
    }

    private static bool IsCoverCodec(uint codec) => FourCCToString(codec).ToLowerInvariant().Trim() is "jpeg" or "png" or "mjpg";

    public ChapterInfo[] GetChapters()
    {
        if (_disposed) return Array.Empty<ChapterInfo>();
        try
        {
            return MediaPlayer.FullChapterDescriptions(Math.Max(MediaPlayer.Title, 0))
                .Select((c, i) => new ChapterInfo(i, string.IsNullOrWhiteSpace(c.Name) ? $"Chapter {i + 1}" : c.Name, c.TimeOffset)).ToArray();
        }
        catch { return Array.Empty<ChapterInfo>(); }
    }

    public bool IsSourceInUse(string path) => !_disposed
        && string.Equals(path, _currentSourcePath, StringComparison.OrdinalIgnoreCase)
        && MediaPlayer.State is VLCState.Opening or VLCState.Buffering or VLCState.Playing or VLCState.Paused;

    public Task<bool> SaveTagsAsync(string path, string title, string artist, string album, string genre) =>
        SaveMetadataPatchAsync(path, new MetadataPatch(title, artist, album, genre));

    public Task<bool> SaveMetadataPatchAsync(string path, MetadataPatch patch, CancellationToken token = default)
    {
        patch.Validate();
        return Task.Run(async () =>
        {
            if (_disposed || MediaFormats.IsNetwork(path) || !File.Exists(path)) return false;
            path = Path.GetFullPath(path);
            if (IsSourceInUse(path)) return false;
            await _durationParseGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (_disposed || IsSourceInUse(path)) return false;
                token.ThrowIfCancellationRequested();
                return WriteMetadataPatch(path, patch, token);
            }
            finally { _durationParseGate.Release(); }
        }, token);
    }

    // TagLib is loaded only for explicit edits. LibVLC's writer cannot reliably clear empty fields.
    private bool WriteMetadataPatch(string path, MetadataPatch patch, CancellationToken token)
    {
        try
        {
            using (var file = TagLib.File.Create(path, TagLib.ReadStyle.None | TagLib.ReadStyle.PictureLazy))
            {
                token.ThrowIfCancellationRequested();
                if (IsSourceInUse(path)) return false;
                if (patch.Custom?.Count > 0 && !EmbeddedCustomTags.Supports(file)) return false;
                if (patch.Title != null) file.Tag.Title = patch.Title;
                if (patch.Artist != null) file.Tag.Performers = patch.Artist.Length == 0 ? Array.Empty<string>() : new[] { patch.Artist };
                if (patch.Album != null) file.Tag.Album = patch.Album;
                if (patch.Genre != null) file.Tag.Genres = patch.Genre.Length == 0 ? Array.Empty<string>() : new[] { patch.Genre };
                foreach (var pair in patch.Extra ?? System.Collections.Immutable.ImmutableDictionary<string, string>.Empty)
                {
                    var field = AdvancedTagFields.Get(pair.Key); field.Write(file.Tag, field.Normalize(pair.Value));
                }
                if (patch.Custom?.Count > 0) EmbeddedCustomTags.Apply(file, patch.Custom);
                // Once started, a file save finishes before cancellation is observed.
                file.Save();
            }
            using var saved = TagLib.File.Create(path, TagLib.ReadStyle.None | TagLib.ReadStyle.PictureLazy);
            foreach (var pair in patch.Extra ?? System.Collections.Immutable.ImmutableDictionary<string, string>.Empty)
            {
                var field = AdvancedTagFields.Get(pair.Key);
                if (field.Read(saved.Tag) != field.Normalize(pair.Value)) return false;
            }
            if (patch.Custom?.Count > 0)
            {
                var custom = EmbeddedCustomTags.Read(saved);
                if (patch.Custom.Any(pair => custom.GetValueOrDefault(pair.Key, "") != pair.Value)) return false;
            }
            return (patch.Title == null || (saved.Tag.Title ?? "") == patch.Title)
                && (patch.Artist == null || string.Join("; ", saved.Tag.Performers) == patch.Artist)
                && (patch.Album == null || (saved.Tag.Album ?? "") == patch.Album)
                && (patch.Genre == null || string.Join("; ", saved.Tag.Genres) == patch.Genre);
        }
        catch (Exception ex) when (ex is TagLib.UnsupportedFormatException or TagLib.CorruptFileException)
        { return false; }
    }

    public async Task<MetadataPatch?> ReadTagDetailsAsync(string path, CancellationToken token = default)
    {
        if (_disposed || MediaFormats.IsNetwork(path) || !File.Exists(path)) return null;
        await _durationParseGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                using var file = TagLib.File.Create(path, TagLib.ReadStyle.None | TagLib.ReadStyle.PictureLazy);
                var tag = file.Tag;
                return new MetadataPatch(tag.Title ?? "", string.Join("; ", tag.Performers), tag.Album ?? "", string.Join("; ", tag.Genres),
                    AdvancedTagFields.All.ToImmutableDictionary(field => field.Key, field => field.Read(tag)), EmbeddedCustomTags.Read(file));
            }, token).ConfigureAwait(false);
        }
        catch (Exception e) when (e is TagLib.UnsupportedFormatException or TagLib.CorruptFileException) { return null; }
        finally { _durationParseGate.Release(); }
    }
}
