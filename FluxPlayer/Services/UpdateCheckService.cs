using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace FluxPlayer.Services;

public sealed record UpdateCheckResult(bool Checked, bool Newer, string CurrentVersion, string LatestVersion, string ReleaseUrl, string? Error);

/// <summary>Asks GitHub whether a newer FluxPlayer release exists. It never downloads or installs anything.</summary>
public sealed class UpdateCheckService
{
    public const string LatestReleaseApi = "https://api.github.com/repos/cbatista96/FluxPlayer/releases/latest";
    public const string ReleasesPage = "https://github.com/cbatista96/FluxPlayer/releases/latest";
    private readonly HttpClient _http;

    public UpdateCheckService(HttpClient? http = null)
    {
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        if (!_http.DefaultRequestHeaders.UserAgent.Any())
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("FluxPlayer");
        if (!_http.DefaultRequestHeaders.Accept.Any())
            _http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static bool ShouldCheckOnStartup(string? mode) =>
        string.Equals(mode, "Always", StringComparison.OrdinalIgnoreCase);

    public static bool AllowsManualCheck(string? mode) =>
        !string.Equals(mode, "Never", StringComparison.OrdinalIgnoreCase);

    public static string CurrentVersion()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version;
        return version == null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }

    public static bool IsNewer(string latest, string current)
    {
        return Version.TryParse(Normalize(latest), out var remote) && Version.TryParse(Normalize(current), out var local) && remote > local;
    }

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken token = default)
    {
        string current = CurrentVersion();
        try
        {
            using var response = await _http.GetAsync(LatestReleaseApi, token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new(false, false, current, "", ReleasesPage, "The update server did not answer.");
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(stream, cancellationToken: token).ConfigureAwait(false);
            string tag = json.RootElement.TryGetProperty("tag_name", out var tagName) ? tagName.GetString() ?? "" : "";
            string url = json.RootElement.TryGetProperty("html_url", out var html) ? html.GetString() ?? ReleasesPage : ReleasesPage;
            string latest = Normalize(tag);
            if (latest.Length == 0) return new(false, false, current, "", ReleasesPage, "The latest release has no version number.");
            return new(true, IsNewer(latest, current), current, latest, url, null);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or IOException)
        {
            return new(false, false, current, "", ReleasesPage, "The update check could not finish.");
        }
    }

    private static string Normalize(string value)
    {
        string text = (value ?? "").Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];
        return text;
    }
}
