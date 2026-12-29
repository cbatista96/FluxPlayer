using FluxPlayer.Models;
using FluxPlayer.Services;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Windows;
using System.Windows.Controls;

/// <summary>The fifteen Settings choices that used to be stored without being applied.</summary>
internal static class SettingsPreferenceChecks
{
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    public static async Task Run(string root)
    {
        Check(PlaybackPreferences.VideoOutputModule("DirectX") == "direct3d11", "DirectX maps to Direct3D 11");
        Check(PlaybackPreferences.VideoOutputModule("OpenGL") == "glwin32", "OpenGL maps to the Windows OpenGL output");
        Check(PlaybackPreferences.VideoOutputModule("GDI") == "wingdi", "GDI maps to the Windows GDI output");
        Check(PlaybackPreferences.VideoOutputModule("Auto") == null, "Auto leaves the video output to LibVLC");
        Check(PlaybackPreferences.ScalerMode("Bilinear") == 2 && PlaybackPreferences.ScalerMode("Bicubic") == 3 && PlaybackPreferences.ScalerMode("Lanczos") == 7, "Scaler names map to swscale modes");
        Check(PlaybackPreferences.ScalerMode("Auto") == 0, "Auto scaler adds no swscale mode");
        Check(PlaybackPreferences.SubtitleDecoderEncoding("Windows-1252") == "Windows-1252" && PlaybackPreferences.SubtitleDecoderEncoding("Auto") == null, "Subtitle decoder encoding");

        Check(UpdateCheckService.ShouldCheckOnStartup("Always") && !UpdateCheckService.ShouldCheckOnStartup("Manual"), "Startup checks follow Always");
        Check(UpdateCheckService.AllowsManualCheck("Manual") && !UpdateCheckService.AllowsManualCheck("Never"), "Never blocks a manual check");
        Check(UpdateCheckService.IsNewer("v1.5.0", "1.4.0") && !UpdateCheckService.IsNewer("1.4.0", "1.4.0"), "A higher GitHub tag is newer");

        using var handler = new StubHandler("""{"tag_name":"v9.9.9","html_url":"https://example.test/release"}""");
        using var http = new HttpClient(handler);
        var newer = await new UpdateCheckService(http).CheckAsync();
        Check(newer.Checked && newer.Newer && newer.LatestVersion == "9.9.9" && newer.ReleaseUrl.Contains("example.test"), "A fake GitHub reply reports a newer release");

        using var failed = new HttpClient(new StubHandler("{}", HttpStatusCode.BadGateway));
        var missed = await new UpdateCheckService(failed).CheckAsync();
        Check(!missed.Checked && missed.Error != null, "A failed update reply is reported without throwing");

        string folder = Path.Combine(root, "prefs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string lists = Path.Combine(folder, "lists"), temp = Path.Combine(folder, "temp"), video = Path.Combine(folder, "video"), audio = Path.Combine(folder, "audio"), stream = Path.Combine(folder, "stream");
        foreach (string path in new[] { lists, temp, video, audio, stream }) Directory.CreateDirectory(path);
        var settings = new AppSettings
        {
            PlaylistsFolder = lists,
            TempFolder = temp,
            VideoRecordingFolder = video,
            AudioRecordingFolder = audio,
            StreamRecordingFolder = stream
        };
        UserFolders.Apply(settings);
        try
        {
            Check(UserFolders.Playlists(settings) == Path.GetFullPath(lists), "Playlist dialogs use the chosen folder");
            Check(UserFolders.VideoRecordings(settings) == Path.GetFullPath(video) && UserFolders.AudioRecordings(settings) == Path.GetFullPath(audio) && UserFolders.StreamRecordings(settings) == Path.GetFullPath(stream), "Recording dialogs use the chosen folders");
            Check(UserFolders.TempFile("flux-test-", ".tmp").StartsWith(Path.GetFullPath(temp), StringComparison.OrdinalIgnoreCase), "Temporary files use the chosen folder");
            Check(UserFolders.Playlists(new AppSettings()) == Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "An empty playlist folder keeps Documents");
        }
        finally { UserFolders.Apply(new AppSettings()); }

        string latin = Path.Combine(folder, "latin.srt");
        File.WriteAllBytes(latin, [0x31, 0x0A, .."00:00:01,000 --> 00:00:02,000\n"u8, 0x41, 0xF1, 0x6F, 0x0A, 0x0A]);
        Check(SubtitleDocument.Read(latin, "Windows-1252", false).Single().Text == "Año", "Windows-1252 subtitles keep accented letters");
        Check(SubtitleEncodings.ReadAllText(latin, "Auto").Contains("Año"), "Auto falls back from invalid UTF-8");
        string cache = Path.Combine(folder, "cache");
        string prepared = new SubtitleCleanup(false, 0) { Encoding = "Windows-1252" }.Prepare(latin, cache);
        Check(prepared != latin && File.ReadAllText(prepared).Contains("Año"), "A chosen encoding writes a UTF-8 copy");
        Check(new SubtitleCleanup(false, 0).Prepare(latin, cache) == latin, "UTF-8 without cleaning leaves the original file");

        var label = new TextBlock { Text = "Sample", FontSize = 12 };
        var window = new Window { Content = label, Width = 200, Height = 80, ShowActivated = false, ShowInTaskbar = false };
        try
        {
            window.Show();
            LargeInterfaceText.SetEnabled(true);
            LargeInterfaceText.Apply(window);
            Check(Math.Abs(label.FontSize - 15) < 0.1, $"Large interface text scales 12 to 15, got {label.FontSize}");
            LargeInterfaceText.SetEnabled(false);
            LargeInterfaceText.Apply(window);
            Check(Math.Abs(label.FontSize - 12) < 0.1, "Turning large text off restores the original size");
        }
        finally
        {
            LargeInterfaceText.SetEnabled(false);
            window.Close();
        }
    }

    private sealed class StubHandler(string body, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }
}
