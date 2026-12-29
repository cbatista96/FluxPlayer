using FluxPlayer.Models;
using FluxPlayer.Services;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace FluxPlayer;

public partial class MainWindow
{
    private SpeechReader? _speech;
    private DispatcherTimer? _subtitleSpeechTimer;
    private string? _spokenSubtitlePath;
    private DateTime _spokenSubtitleStamp;
    private SubtitleCue[] _spokenCues = [];

    private void InitializePreferenceRuntime()
    {
        _speech = new SpeechReader();
        _speech.Apply(_runtimeSettings);
        _subtitleSpeechTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _subtitleSpeechTimer.Tick += (_, _) => SpeakCurrentSubtitle();
        if (_runtimeSettings.ScreenReadSubtitles) _subtitleSpeechTimer.Start();
        Loaded += (_, _) =>
        {
            if (UpdateCheckService.ShouldCheckOnStartup(_runtimeSettings.UpdateCheckMode))
                _ = CheckForUpdatesAsync(quietIfCurrent: true);
        };
    }

    private void ApplySavedPreferences(AppSettings previous, AppSettings settings)
    {
        UserFolders.Apply(settings);
        LargeInterfaceText.SetEnabled(settings.LargeUiText);
        if (Application.Current != null)
        {
            foreach (Window window in Application.Current.Windows)
                LargeInterfaceText.Apply(window);
        }
        _speech?.Apply(settings);
        if (settings.ScreenReadSubtitles) _subtitleSpeechTimer?.Start();
        else
        {
            _subtitleSpeechTimer?.Stop();
            _speech?.ClearSubtitle();
        }
        ApplyFullscreenCursorLock();
        bool playbackChanged = previous.VideoOutput != settings.VideoOutput
            || previous.VideoScaler != settings.VideoScaler
            || previous.SubtitleEncoding != settings.SubtitleEncoding;
        if (playbackChanged) _vm.ReopenCurrentKeepingPosition();
    }

    private void SpeakOsd(string text) => _speech?.ReadMessage(_runtimeSettings, Localizer.T(text));

    private void SpeakCurrentSubtitle()
    {
        if (_speech == null || !_runtimeSettings.ScreenReadSubtitles || !_vm.HasMedia)
        {
            _speech?.ClearSubtitle();
            return;
        }
        string? path = FindSubtitleFile();
        if (path == null) { _speech.ClearSubtitle(); return; }
        try
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            if (!string.Equals(_spokenSubtitlePath, path, StringComparison.OrdinalIgnoreCase) || stamp != _spokenSubtitleStamp)
            {
                _spokenCues = SubtitleDocument.Read(path, _runtimeSettings.SubtitleEncoding, false);
                _spokenSubtitlePath = path;
                _spokenSubtitleStamp = stamp;
            }
            long time = _vm.Engine.GetTime() - _vm.SubtitleDelayMs;
            var cue = _spokenCues.FirstOrDefault(item => item.StartMs <= time && time <= item.EndMs);
            if (cue == null) { _speech.ClearSubtitle(); return; }
            _speech.ReadSubtitle(_runtimeSettings, cue.Text);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            _speech.ClearSubtitle();
        }
    }

    internal async Task CheckForUpdatesAsync(bool quietIfCurrent)
    {
        var result = await new UpdateCheckService().CheckAsync().ConfigureAwait(true);
        if (!result.Checked)
        {
            if (!quietIfCurrent)
                MessageBox.Show(this, Localizer.T(result.Error ?? "The update check could not finish."), Localizer.T("Check for updates"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (!result.Newer)
        {
            if (!quietIfCurrent)
                MessageBox.Show(this, Localizer.T("FluxPlayer is up to date."), Localizer.T("Check for updates"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        string message = string.Format(Localizer.T("FluxPlayer {0} is available. You have {1}."), result.LatestVersion, result.CurrentVersion);
        SpeakOsd(message);
        if (MessageBox.Show(this, message + "\n\n" + Localizer.T("Open the GitHub release page?"), Localizer.T("Check for updates"), MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
        {
            try { Process.Start(new ProcessStartInfo(result.ReleaseUrl) { UseShellExecute = true }); }
            catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        }
    }

    private void DisposePreferenceRuntime()
    {
        _subtitleSpeechTimer?.Stop();
        _speech?.Dispose();
        _speech = null;
        ReleaseFullscreenCursorLock();
    }
}
