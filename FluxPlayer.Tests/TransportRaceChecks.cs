using FluxPlayer.Models;
using FluxPlayer.Services;
using FluxPlayer.ViewModels;
using System.Diagnostics;
using System.IO;

/// <summary>
/// Native callbacks are marshalled to the dispatcher asynchronously. These checks hold the UI thread
/// while a native end/error event is queued, issue a newer user command, then verify that the stale
/// event does not act on the newer source.
/// </summary>
internal static class TransportRaceChecks
{
    public static async Task Native(string root, string wav)
    {
        string folder = Path.Combine(root, "transport-races-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        string a = Path.Combine(folder, "a.wav"), b = Path.Combine(folder, "b.wav"), c = Path.Combine(folder, "c.wav");
        foreach (string copy in new[] { a, b, c }) File.Copy(wav, copy);

        using var engine = new MediaService(hardwareDecoding: false, enableDiagnosticLogging: false);
        await using var library = new LibraryService(Path.Combine(folder, "library"));
        var vm = new MainViewModel(engine, new SettingsService(Path.Combine(folder, "settings")),
            new AppSettings { Volume = 0, AutoPlay = true, RememberPlaylist = false, DefaultPlaybackOnEnd = "Next", FileOpenBehavior = "OpenOnlyOne" }, library);
        int nativeEnds = 0, nativeErrors = 0, reportedErrors = 0, playbackFailures = 0;
        engine.EndReached += (_, _) => Interlocked.Increment(ref nativeEnds);
        engine.EncounteredError += (_, _) => Interlocked.Increment(ref nativeErrors);
        vm.ErrorOccurred += (_, _) => reportedErrors++;
        vm.PlaybackFailed += (_, _) => playbackFailures++;
        try
        {
            vm.AddFilesToPlaylist(new[] { a, b, c });
            Check(vm.Playlist.Count == 3, "Three queued sources");

            // A natural end that is still queued must not skip the track the user just chose.
            await PlayNearEnd(vm, engine, 0);
            int endsBefore = Volatile.Read(ref nativeEnds);
            HoldUiUntil(() => Volatile.Read(ref nativeEnds) > endsBefore, 4000, "Native end while the UI is busy");
            vm.PlayAt(1);
            await Settle(vm, engine, b);
            Check(vm.CurrentIndex == 1 && vm.CurrentItem?.FilePath == b, $"Stale end must not advance past the user's choice (index {vm.CurrentIndex})");

            // A natural end that is still queued must not restart playback after the user pressed Stop.
            await PlayNearEnd(vm, engine, 0);
            endsBefore = Volatile.Read(ref nativeEnds);
            HoldUiUntil(() => Volatile.Read(ref nativeEnds) > endsBefore, 4000, "Native end before Stop");
            vm.StopCommand.Execute(null);
            await Task.Delay(1200);
            Check(!engine.IsPlaying && vm.CurrentIndex == 0, $"Stop prevails over a stale end (playing={engine.IsPlaying}, index={vm.CurrentIndex})");

            // A seek guard from the previous source must not freeze the newer source's position display.
            vm.PlayAt(0);
            await Until(() => engine.IsPlaying && vm.TotalDurationMs > 1000, 6000, "Source starts before seek");
            vm.SeekToMs(7000);
            var sinceSeek = Stopwatch.StartNew();
            vm.PlayAt(1);
            await Until(() => engine.IsPlaying && vm.CurrentItem?.FilePath == b && engine.GetTime() > 300 && vm.TotalDurationMs > 1000, 6000, "Newer source reports time");
            await Task.Delay(200);
            Check(sinceSeek.ElapsedMilliseconds < 1400, $"Inconclusive timing: {sinceSeek.ElapsedMilliseconds} ms");
            Check(vm.SeekPosition > 0, $"Newer source position updates during the previous seek guard ({vm.SeekPosition:0.##}%, engine {engine.GetTime()} ms, {sinceSeek.ElapsedMilliseconds} ms after seek)");
            vm.StopCommand.Execute(null);

            // The current unreadable source still reports its own error.
            string vanished = Path.Combine(folder, "moved away.wav"); File.Copy(wav, vanished);
            vm.AddFilesToPlaylist(new[] { vanished });
            File.Delete(vanished);
            int badIndex = vm.Playlist.Count - 1;
            int errorsBefore = Volatile.Read(ref nativeErrors); reportedErrors = 0; playbackFailures = 0;
            vm.PlayAt(badIndex);
            await Until(() => reportedErrors > 0, 5000, () => $"Error for the current broken source (native errors {Volatile.Read(ref nativeErrors) - errorsBefore}, ends {Volatile.Read(ref nativeEnds)}, index {vm.CurrentIndex}, state {engine.MediaPlayer.State})");
            Check(playbackFailures == 1, "A native failure requests playback recovery once");
            Check(vm.Playlist[badIndex].Error == PlaybackFailure.NotFound, $"The missing entry says why it failed ({vm.Playlist[badIndex].Error})");

            // A general message must not be treated as a playback failure (it would restart healthy video).
            playbackFailures = 0; reportedErrors = 0;
            vm.AddNetworkUrl("javascript:alert(1)");
            Check(reportedErrors == 1 && playbackFailures == 0, "General messages do not request playback recovery");

            // An error from an abandoned source must not be reported against the newer valid source.
            errorsBefore = Volatile.Read(ref nativeErrors);
            vm.PlayAt(badIndex);
            HoldUiUntil(() => Volatile.Read(ref nativeErrors) > errorsBefore, 4000, "Native error while the UI is busy");
            reportedErrors = 0;
            vm.PlayAt(2);
            await Settle(vm, engine, c);
            Check(reportedErrors == 0, $"Stale errors are not reported for the newer source ({reportedErrors})");
            Check(vm.CurrentIndex == 2 && engine.IsPlaying, "Valid source keeps playing after an abandoned failure");

            // Unrecognized and empty containers end without a native error: report them and continue with the next valid source.
            string corrupt = Path.Combine(folder, "corrupt.mp4"), empty = Path.Combine(folder, "empty.mp3");
            File.WriteAllBytes(corrupt, Enumerable.Range(0, 4096).Select(i => (byte)(i * 37 % 251)).ToArray());
            File.WriteAllBytes(empty, []);
            vm.ClearPlaylistCommand.Execute(null);
            vm.AddFilesToPlaylist(new[] { corrupt, b, empty });
            Check(vm.Playlist.Count == 3, "Unreadable sources stay queued");
            reportedErrors = 0;
            vm.PlayAt(0);
            await Settle(vm, engine, b);
            Check(reportedErrors == 1, $"An unrecognized container is reported before continuing ({reportedErrors})");
            reportedErrors = 0;
            vm.PlayAt(2);
            await Until(() => reportedErrors == 1, 5000, "An empty file is reported");
            await Task.Delay(1500);
            Check(reportedErrors == 1, $"An empty file is reported once ({reportedErrors})");

            Check(vm.Playlist[0].Error == PlaybackFailure.Damaged && vm.Playlist[1].Error == "" && vm.Playlist[2].Error == PlaybackFailure.Empty,
                $"Each entry shows its own reason ({string.Join(" / ", vm.Playlist.Select(item => item.Error))})");

            // Repeat-one cannot repeat an unreadable source: it goes on with the next entry instead of reopening it or stopping.
            vm.RepeatMode = RepeatMode.One; reportedErrors = 0;
            int endsBeforeRepeat = Volatile.Read(ref nativeEnds);
            vm.PlayAt(0);
            await Settle(vm, engine, b);
            Check(vm.CurrentIndex == 1 && reportedErrors == 1 && Volatile.Read(ref nativeEnds) - endsBeforeRepeat == 1,
                $"Repeat-one leaves an unreadable source once (errors {reportedErrors}, ends {Volatile.Read(ref nativeEnds) - endsBeforeRepeat}, playing {engine.IsPlaying})");

            // Repeat-all over only unrecognized containers must stop after one pass.
            string corrupt2 = Path.Combine(folder, "corrupt 2.mkv"); File.Copy(corrupt, corrupt2);
            vm.RepeatMode = RepeatMode.All; vm.ClearPlaylistCommand.Execute(null); reportedErrors = 0;
            vm.AddFilesToPlaylist(new[] { corrupt, corrupt2 });
            vm.PlayAt(0);
            await Task.Delay(3000);
            Check(!engine.IsPlaying && reportedErrors == 2, $"Repeat-all stops after every queued source failed once ({reportedErrors})");
            Check(vm.Playlist.All(item => item.Error == PlaybackFailure.Damaged), "Every entry of a broken list is marked");

            // Whatever the order or the end-of-file setting, the list reaches the only entry that plays.
            string late = Path.Combine(folder, "vanished later.wav"); File.Copy(wav, late);
            foreach (var (repeat, shuffle, start) in new[] { (RepeatMode.None, false, 0), (RepeatMode.All, false, 4), (RepeatMode.None, true, 0) })
            {
                if (!File.Exists(late)) File.Copy(wav, late);
                vm.StopCommand.Execute(null); vm.ClearPlaylistCommand.Execute(null);
                vm.RepeatMode = repeat; vm.Shuffle = shuffle;
                vm.AddFilesToPlaylist(new[] { corrupt, empty, corrupt2, b, late });
                File.Delete(late);
                vm.PlayAt(start);
                await Settle(vm, engine, b);
                Check(vm.CurrentItem?.Error == "" && vm.Playlist[start].HasError, $"Repeat {repeat}, shuffle {shuffle}: failures are marked and the good entry is not");
            }
            vm.Shuffle = false;

            // An entry that works again loses its mark when it plays.
            vm.Playlist[3].Error = PlaybackFailure.InUse;
            vm.PlayAt(3);
            await Settle(vm, engine, b);
            Check(vm.Playlist[3].Error == "", "Playing an entry removes its old error");

            // Stopping while a failure is being examined wins over the automatic advance.
            vm.PlayAt(0);
            await Task.Delay(5);
            int stoppedAt = vm.CurrentIndex;
            vm.StopCommand.Execute(null);
            await Task.Delay(1500);
            Check(!engine.IsPlaying && vm.CurrentIndex == stoppedAt, $"Stop prevails over the advance after a failure (stopped at {stoppedAt}, index {vm.CurrentIndex})");
            vm.RepeatMode = RepeatMode.None;
        }
        finally
        {
            vm.StopCommand.Execute(null);
            await vm.ShutdownAsync();
        }
    }

    /// <summary>Seeded transport sequence: every command leaves the engine on the item the view model shows, and the last command prevails.</summary>
    public static async Task SeededStress(string root, string wav, int seed = 20261228, int actions = 100)
    {
        string folder = Path.Combine(root, "transport-stress-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        var sources = Enumerable.Range(0, 4).Select(i => Path.Combine(folder, $"track {i} ñ.wav")).ToArray();
        foreach (string source in sources) File.Copy(wav, source);
        using var engine = new MediaService(hardwareDecoding: false, enableDiagnosticLogging: false);
        await using var library = new LibraryService(Path.Combine(folder, "library"));
        var vm = new MainViewModel(engine, new SettingsService(Path.Combine(folder, "settings")),
            new AppSettings { Volume = 0, AutoPlay = true, RememberPlaylist = false, DefaultPlaybackOnEnd = "Next", FileOpenBehavior = "OpenOnlyOne" }, library);
        int reportedErrors = 0; vm.ErrorOccurred += (_, message) => reportedErrors++;
        var random = new Random(seed); var log = new List<string>();
        try
        {
            vm.AddFilesToPlaylist(sources);
            vm.PlayAt(0);
            await Until(() => engine.IsPlaying, 6000, "Initial playback");
            for (int step = 0; step < actions; step++)
            {
                int action = random.Next(10);
                string name;
                switch (action)
                {
                    case 0: name = "PlayPause"; vm.PlayPauseCommand.Execute(null); break;
                    case 1: name = "Stop"; vm.StopCommand.Execute(null); break;
                    case 2: { long at = random.Next(0, 8000); name = "Seek " + at; vm.SeekToMs(at); break; }
                    case 3: name = "SeekNearEnd"; if (vm.TotalDurationMs > 0) vm.SeekToMs(vm.TotalDurationMs - random.Next(50, 400)); break;
                    case 4: name = "Next"; vm.NextCommand.Execute(null); break;
                    case 5: name = "Previous"; vm.PreviousCommand.Execute(null); break;
                    case 6: { int index = random.Next(sources.Length); name = "PlayAt " + index; vm.PlayAt(index); break; }
                    case 7: { float rate = new[] { 0.5f, 1f, 1.5f, 2f }[random.Next(4)]; name = "Rate " + rate; vm.PlaybackRate = rate; break; }
                    case 8: name = "SeekForward"; vm.SeekToMs(engine.GetTime() + 10_000); break;
                    default: name = "SeekBack"; vm.SeekToMs(engine.GetTime() - 10_000); break;
                }
                log.Add($"{step}:{name}");
                if (vm.HasMedia && vm.CurrentItem != null && engine.MediaPlayer.Media is { } media)
                    Check(string.Equals(new Uri(media.Mrl).LocalPath, vm.CurrentItem.FilePath, StringComparison.OrdinalIgnoreCase),
                        $"Engine source matches the shown item after {name} ({media.Mrl} vs {vm.CurrentItem.FilePath}); seed {seed}; {string.Join(", ", log.TakeLast(8))}");
                await Task.Delay(random.Next(0, 160));
            }

            // Finish with a deterministic command and verify it prevails over any queued native work.
            vm.PlaybackRate = 1f;
            vm.PlayAt(2);
            await Until(() => engine.IsPlaying && vm.CurrentItem?.FilePath == sources[2], 6000, () => $"Final PlayAt prevails; seed {seed}; {string.Join(", ", log.TakeLast(8))}");
            vm.SeekToMs(3000);
            await Task.Delay(1500);
            Check(vm.CurrentIndex == 2 && vm.CurrentItem?.FilePath == sources[2] && engine.IsPlaying, $"Last command still applies after settling (index {vm.CurrentIndex}); seed {seed}");
            Check(vm.IsPlaying == engine.IsPlaying, "View model and engine agree on transport state");
            Check(engine.GetTime() >= 3000 && engine.GetTime() < 6500 && vm.SeekPosition > 30 && vm.SeekPosition < 85, $"Position follows the last seek (engine {engine.GetTime()} ms, bar {vm.SeekPosition:0.#}%)");
            Check(reportedErrors == 0, $"No playback errors for valid sources ({reportedErrors})");
            vm.StopCommand.Execute(null);
            await Task.Delay(500);
            Check(!engine.IsPlaying && !vm.IsPlaying, "Stop prevails at the end of the sequence");
            foreach (string source in sources)
                using (new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
            File.WriteAllLines(Path.Combine(folder, "sequence.txt"), log);
        }
        finally { await vm.ShutdownAsync(); }
    }

    private static async Task PlayNearEnd(MainViewModel vm, MediaService engine, int index)
    {
        vm.PlayAt(index);
        await Until(() => engine.IsPlaying && engine.GetDuration() > 1000 && vm.TotalDurationMs > 1000, 6000, "Source starts");
        vm.SeekToMs(engine.GetDuration() - 250);
    }

    private static async Task Settle(MainViewModel vm, MediaService engine, string expected)
    {
        await Until(() => engine.IsPlaying && vm.CurrentItem?.FilePath == expected, 6000, () => $"Expected {Path.GetFileName(expected)}; current {Path.GetFileName(vm.CurrentItem?.FilePath)} at index {vm.CurrentIndex}, playing={engine.IsPlaying}");
        await Task.Delay(1200);
    }

    // Blocks the dispatcher on purpose so that native callbacks queue their UI work behind the next command.
    private static void HoldUiUntil(Func<bool> condition, int timeoutMs, string what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition()) { if (watch.ElapsedMilliseconds > timeoutMs) throw new TimeoutException(what); Thread.Sleep(20); }
        Thread.Sleep(100);
    }

    private static Task Until(Func<bool> condition, int timeoutMs, string what) => Until(condition, timeoutMs, () => what);

    private static async Task Until(Func<bool> condition, int timeoutMs, Func<string> what)
    {
        var watch = Stopwatch.StartNew();
        while (!condition()) { if (watch.ElapsedMilliseconds > timeoutMs) throw new TimeoutException(what()); await Task.Delay(50); }
    }

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
