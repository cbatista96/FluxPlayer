using System.IO;
using System.Text;

namespace FluxPlayer.Services;

/// <summary>Reads external subtitle files with the encoding chosen in Settings.</summary>
public static class SubtitleEncodings
{
    static SubtitleEncodings()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static Encoding Resolve(string? setting, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return new UTF8Encoding(true);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode;
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode;
        return setting switch
        {
            "ISO-8859-1" => Encoding.Latin1,
            "Windows-1252" => Encoding.GetEncoding(1252),
            "Auto" => Detect(bytes),
            _ => new UTF8Encoding(false, false)
        };
    }

    public static string ReadAllText(string path, string? setting)
    {
        byte[] bytes = File.ReadAllBytes(path);
        return Resolve(setting, bytes).GetString(bytes);
    }

    private static Encoding Detect(ReadOnlySpan<byte> bytes)
    {
        try { _ = new UTF8Encoding(false, true).GetString(bytes); return new UTF8Encoding(false, false); }
        catch (DecoderFallbackException) { return Encoding.GetEncoding(1252); }
    }
}
