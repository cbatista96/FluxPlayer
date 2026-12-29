using FluxPlayer.Models;
using FluxPlayer.Services;
using FluxPlayer.ViewModels;
using LibVLCSharp.Shared;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

/// <summary>Real-engine checks that the most recent transport command wins over work deferred for an earlier one.</summary>
internal static class TransportOrderChecks
{
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private static async Task Until(Func<bool> predicate, string message, int timeout = 5000)
    {
        var timer = Stopwatch.StartNew();
        while (!predicate()) { if (timer.ElapsedMilliseconds > timeout) throw new TimeoutException(message); await Task.Delay(10); }
    }

    private sealed class Player : IAsyncDisposable
    {
        public MediaService Engine { get; }
        public MainViewModel View { get; }
        private readonly LibraryService _library;
        private readonly Window? _window;
        private readonly VlcWpfRenderer? _renderer;

        public Player(string root, string[] files, Action<AppSettings>? configure = null, bool hardware = false, bool resume = false)
        {
            string folder = Path.Combine(root, "transport-order-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
            Engine = new MediaService(hardwareDecoding: hardware, hardwareDecoder: hardware ? "d3d11va" : "any", enableDiagnosticLogging: false, resumePlaybackPerFile: resume);
            _library = new LibraryService(Path.Combine(folder, "library"));
            var settings = new AppSettings { Volume = 0, AutoPlay = true, RememberPlaylist = false, ResumeLastPosition = false, DefaultPlaybackOnEnd = "Stop", FileOpenBehavior = "OpenOnlyOne" };
            configure?.Invoke(settings);
            View = new MainViewModel(Engine, new SettingsService(Path.Combine(folder, "settings")), settings, _library);
            if (hardware)
            {
                var image = new Image(); var panel = new Grid(); panel.Children.Add(image);
                _window = new Window { Width = 480, Height = 300, Content = panel, ShowActivated = false, ShowInTaskbar = false };
                _renderer = new VlcWpfRenderer(Engine, image); _window.Show();
            }
            View.AddFilesToPlaylist(files, true);
        }

        public async ValueTask DisposeAsync()
        {
            View.StopCommand.Execute(null); await View.ShutdownAsync();
            _renderer?.Dispose(); _window?.Close(); await _library.DisposeAsync(); Engine.Dispose();
        }
    }

    private static string[] Copies(string root, string wav, params string[] names)
    {
        string folder = Path.Combine(root, "transport-order-media-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        return names.Select(name => { string path = Path.Combine(folder, name + ".wav"); File.Copy(wav, path); return path; }).ToArray();
    }

    public static async Task PlaylistRemoval(string root, string wav)
    {
        await using var player = new Player(root, Copies(root, wav, "a", "b", "c", "d"));
        var view = player.View;
        view.PlayAt(1);
        view.RemoveFromPlaylistCommand.Execute(view.Playlist[0]);
        Check(view.CurrentItem?.Title == "b" && view.CurrentIndex == 0, $"Removing an earlier row keeps the playing item: {view.CurrentItem?.Title}, index {view.CurrentIndex}");
        view.NextCommand.Execute(null);
        Check(view.CurrentItem?.Title == "c", $"Next continues with the following row instead of skipping it: {view.CurrentItem?.Title}");
        view.RemoveFromPlaylistCommand.Execute(view.Playlist[2]);
        Check(view.CurrentIndex == 1 && view.CurrentItem?.Title == "c", "Removing a later row leaves the position alone");
        view.RemoveFromPlaylistCommand.Execute(view.CurrentItem);
        Check(view.Playlist.Count == 1 && view.CurrentIndex == 0 && view.CurrentItem?.Title == "b", "Removing the playing last row falls back to a valid row");
    }

    public static async Task PauseWhileOpening(string root, string wav)
    {
        string[] files = Copies(root, wav, "a", "b");
        await using var player = new Player(root, files);
        for (int i = 0; i < 9; i++)
        {
            player.View.PlayAt(i % 2);
            if (i % 3 != 0) await Task.Delay(i % 3 * 15);
            player.Engine.Pause();
            await Until(() => player.Engine.MediaPlayer.State == VLCState.Paused, $"Pause {i} was not honored while opening: {player.Engine.MediaPlayer.State}", 3000);
            await Task.Delay(150);
            Check(player.Engine.MediaPlayer.State == VLCState.Paused, "The pause holds once the source is open");
        }
        player.Engine.Play();
        await Until(() => player.Engine.IsPlaying && player.Engine.GetTime() > 50, "Play resumes after a deferred pause");
        player.View.PlayAt(0); player.Engine.Pause(); player.Engine.Play();
        await Until(() => player.Engine.IsPlaying && player.Engine.GetTime() > 50, "A newer Play cancels the deferred pause");
    }

    public static async Task DeferredRecoverySeek(string root, string wav)
    {
        string[] files = Copies(root, wav, "a", "b");
        // Only a source that keeps its position, or one with video output, schedules a recovery seek.
        await using var player = new Player(root, files, resume: true);
        await Until(() => player.Engine.GetTime() > 50, "First source plays");
        player.Engine.SeekTo(6000); await Until(() => player.Engine.GetTime() > 6000, "First source seeks");
        Check(player.Engine.TryRecoverVideoOutput(), "A fallback profile is available");
        player.View.PlayAt(1); await Task.Delay(600);
        Check(player.Engine.IsPlaying && player.Engine.GetTime() < 2500, $"The recovery position of the previous source must not move the new one: {player.Engine.GetTime()} ms, {player.Engine.MediaPlayer.State}");
    }

    public static async Task SectionRepeat(string root, string wav)
    {
        string[] files = Copies(root, wav, "a", "b");
        await using (var player = new Player(root, files, settings => settings.AbLoopDelayMs = 400))
        {
            foreach (bool stop in new[] { true, false })
            {
                player.View.PlayAt(0); await Until(() => player.Engine.GetTime() > 50, "Section source plays");
                player.View.LoopA = 200; player.View.LoopB = 900;
                await Until(() => player.Engine.MediaPlayer.State == VLCState.Paused, "The repeat gap pauses playback");
                if (stop) { player.View.StopCommand.Execute(null); await Task.Delay(700); Check(!player.Engine.IsPlaying, "Stop during the repeat gap must not restart playback"); }
                else { player.View.PlayAt(1); player.Engine.Pause(); await Task.Delay(900); Check(player.Engine.MediaPlayer.State == VLCState.Paused, $"A finished gap must not resume a different, paused track: {player.Engine.MediaPlayer.State}"); }
            }
        }
        await using (var player = new Player(root, files, settings => settings.AbLoopRepeatCount = 2))
        {
            int ends = 0; player.Engine.EndReached += (_, _) => Interlocked.Increment(ref ends);
            await Until(() => player.Engine.GetDuration() > 0 && player.Engine.GetTime() > 50, "Section source plays");
            long length = player.Engine.GetDuration();
            player.View.SeekToMs(length - 900); player.View.LoopA = length - 900; player.View.LoopB = length - 5;
            await Until(() => player.View.LoopA < 0, "The section repeats the requested number of times", 9000);
            await Until(() => player.Engine.MediaPlayer.State is VLCState.Stopped or VLCState.Ended, "Playback ends normally after the last repeat");
            Check(player.View.CurrentItem?.Title == "a" && ends == 3, $"A section that reaches the end of the file repeats instead of ending: {ends} passes");
        }
    }

    /// <summary>Without the optional subtitle module the engine reopens the source with software decoding.</summary>
    public static async Task EmbeddedSubtitleFallback(string root)
    {
        string video = await SubtitledVideo(root);
        for (int i = 0; i < 6; i++)
        {
            await using var player = new Player(root, [video], hardware: true);
            await Until(() => player.Engine.GetTime() > 500, $"Video with an embedded subtitle never started (attempt {i}, {player.Engine.MediaPlayer.State}, fallback {player.Engine.UsesSubtitleSoftwareFallback})", 4000);
        }
    }

    /// <summary>VLC 3 can hold Stop for about six seconds while a first cue waits for a removed video output.</summary>
    public static async Task StopWithNewSubtitles(string root)
    {
        string video = await SubtitledVideo(root);
        foreach (bool bridge in new[] { true, false })
        {
            using var engine = new MediaService(hardwareDecoding: true, hardwareDecoder: "d3d11va", enableDiagnosticLogging: false, wpfSubtitleComposition: bridge);
            var image = new Image(); new Grid().Children.Add(image); using var renderer = new VlcWpfRenderer(engine, image);
            for (int i = 0; i < 12; i++)
            {
                engine.PlayFile(video);
                await Until(() => engine.MediaPlayer.Spu >= 0, "The embedded subtitle is selected");
                await Task.Delay(i % 6 * 20);
                var timer = Stopwatch.StartNew(); engine.Stop();
                Check(timer.ElapsedMilliseconds < 2500, $"Stop {i} returned after {timer.ElapsedMilliseconds} ms while a subtitle was starting (module {engine.SubtitleBridge != null})");
                Check(engine.MediaPlayer.State == VLCState.Stopped, $"Playback is stopped: {engine.MediaPlayer.State}");
            }
        }
    }

    private static async Task<string> SubtitledVideo(string root)
    {        string folder = Path.Combine(root, "subtitle-fallback-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        string subtitle = Path.Combine(folder, "cue.srt"), video = Path.Combine(folder, "embedded.mkv");
        SubtitleEditingService.WriteSrt(subtitle, [new SubtitleCue(0, 3000, "Embedded ñ")]);
        await FfmpegJob.Run(["-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=30", "-f", "lavfi", "-i", "sine=440:r=48000", "-i", subtitle, "-t", "4",
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-c:a", "aac", "-c:s", "srt", video], CancellationToken.None);
        return video;
    }
}
