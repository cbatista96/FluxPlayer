using FluxPlayer.Models;
using System.IO;

namespace FluxPlayer.Services;

/// <summary>Finds out why a source could not be played, in words a listener can act on. The texts are catalog keys.</summary>
public static class PlaybackFailure
{
    public const string NotFound = "File not found", DriveMissing = "Drive not available", AccessDenied = "Access denied to the file",
        InUse = "The file is in use by another program", Empty = "Empty file", Damaged = "Damaged file",
        Unsupported = "Damaged file or unsupported format", Network = "The network address could not be opened", ReadError = "The file could not be read";

    /// <summary>Failures that another decoder or video output cannot solve.</summary>
    public static bool IsSourceProblem(string reason) => reason is not (Unsupported or Network);

    /// <summary>Describes a source without letting an unreachable drive or share hold the playlist.</summary>
    public static async Task<string> DescribeAsync(string path)
    {
        try { return await Task.Run(() => Describe(path)).WaitAsync(TimeSpan.FromSeconds(3)); }
        catch (TimeoutException) { return ReadError; }
    }

    /// <summary>Reads at most the first bytes. It can wait for a slow disk or share, so call it away from the UI thread.</summary>
    public static string Describe(string path)
    {
        if (MediaFormats.IsNetwork(path)) return Network;
        try
        {
            if (Path.GetPathRoot(path) is { Length: > 0 } root && !Directory.Exists(root)) return DriveMissing;
            if (Directory.Exists(path)) return Unsupported;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (file.Length == 0) return Empty;
            Span<byte> head = stackalloc byte[16];
            int count = file.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            return HasSignature(Path.GetExtension(path), head[..count]) == false ? Damaged : Unsupported;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return NotFound; }
        catch (UnauthorizedAccessException) { return AccessDenied; }
        catch (IOException e) when ((e.HResult & 0xFFFF) is 32 or 33) { return InUse; }
        catch (Exception e) when (e is IOException or ArgumentException or NotSupportedException) { return ReadError; }
    }

    private static bool IsBox(ReadOnlySpan<byte> head)
    {
        if (head.Length < 8) return false;
        var type = head[4..8];
        return type.SequenceEqual("ftyp"u8) || type.SequenceEqual("moov"u8) || type.SequenceEqual("mdat"u8) || type.SequenceEqual("free"u8) || type.SequenceEqual("skip"u8) || type.SequenceEqual("wide"u8);
    }

    // Null means that the format has no fixed signature at its start, so nothing can be concluded from it.
    private static bool? HasSignature(string extension, ReadOnlySpan<byte> head) => extension.ToLowerInvariant() switch
    {
        ".mp4" or ".m4v" or ".m4a" or ".m4b" => IsBox(head),
        ".mkv" or ".mka" or ".webm" => head.StartsWith<byte>([0x1A, 0x45, 0xDF, 0xA3]),
        ".avi" or ".wav" => head.StartsWith("RIFF"u8) || head.StartsWith("RF64"u8),
        ".ogg" or ".opus" or ".oga" or ".ogv" => head.StartsWith("OggS"u8),
        ".flv" => head.StartsWith("FLV"u8),
        ".wmv" or ".wma" or ".asf" => head.StartsWith<byte>([0x30, 0x26, 0xB2, 0x75]),
        _ => null
    };
}

/// <summary>A subscriber that is retrying the same source sets <see cref="Retrying"/>, which keeps the playlist on it.</summary>
public sealed class PlaybackFailedEventArgs(string reason) : EventArgs
{
    public string Reason { get; } = reason;
    public bool Retrying { get; set; }
}
