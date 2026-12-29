using FluxPlayer.Models;
using Microsoft.Win32;
using System.IO;

namespace FluxPlayer.Services;

/// <summary>Folders chosen in Settings, with the previous defaults when a folder is empty or unusable.</summary>
public static class UserFolders
{
    private static string _tempRoot = Path.GetTempPath();

    public static string TempRoot => _tempRoot;

    public static void Apply(AppSettings settings)
    {
        _tempRoot = ExistingOrCreated(settings.TempFolder) ?? Path.GetTempPath();
    }

    public static string? Existing(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        try
        {
            string full = Path.GetFullPath(folder.Trim());
            return Directory.Exists(full) ? full : null;
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static string Playlists(AppSettings settings) =>
        Existing(settings.PlaylistsFolder) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    public static string VideoRecordings(AppSettings settings) =>
        Existing(settings.VideoRecordingFolder) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

    public static string AudioRecordings(AppSettings settings) =>
        Existing(settings.AudioRecordingFolder) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);

    public static string StreamRecordings(AppSettings settings) =>
        Existing(settings.StreamRecordingFolder) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

    public static void Prefer(FileDialog dialog, string folder)
    {
        if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
    }

    public static void Prefer(OpenFolderDialog dialog, string folder)
    {
        if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
    }

    public static string TempFile(string prefix, string extension)
    {
        Directory.CreateDirectory(_tempRoot);
        return Path.Combine(_tempRoot, prefix + Guid.NewGuid().ToString("N") + extension);
    }

    public static string TempDirectory(string prefix)
    {
        string folder = Path.Combine(_tempRoot, prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string? ExistingOrCreated(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        try
        {
            string full = Path.GetFullPath(folder.Trim());
            Directory.CreateDirectory(full);
            return Directory.Exists(full) ? full : null;
        }
        catch (Exception e) when (e is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
