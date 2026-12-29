namespace FluxPlayer.Services;

/// <summary>Maps the Settings choices that used to be stored without being applied.</summary>
public static class PlaybackPreferences
{
    public static string? VideoOutputModule(string? setting) => setting switch
    {
        "DirectX" => "direct3d11",
        "OpenGL" => "glwin32",
        "GDI" => "wingdi",
        _ => null
    };

    /// <summary>LibVLC swscale-mode: 0 auto, 2 bilinear, 3 bicubic, 7 Lanczos.</summary>
    public static int ScalerMode(string? setting) => setting switch
    {
        "Bilinear" => 2,
        "Bicubic" => 3,
        "Lanczos" => 7,
        _ => 0
    };

    public static string? SubtitleDecoderEncoding(string? setting) => setting switch
    {
        "UTF-8" => "UTF-8",
        "ISO-8859-1" => "ISO-8859-1",
        "Windows-1252" => "Windows-1252",
        _ => null
    };
}
