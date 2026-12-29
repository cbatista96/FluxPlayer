using FluxPlayer.Models;
using System.Speech.Synthesis;

namespace FluxPlayer.Services;

/// <summary>Reads player messages and subtitle lines when the accessibility options ask for it.</summary>
public sealed class SpeechReader : IDisposable
{
    private readonly SpeechSynthesizer _speech = new();
    private string _lastSubtitle = "";
    private bool _disposed;

    public void Apply(AppSettings settings)
    {
        if (_disposed) return;
        _speech.Rate = Math.Clamp(settings.TtsSpeed, -10, 10);
        _speech.Volume = Math.Clamp(settings.TtsVolume, 0, 100);
        if (!string.IsNullOrWhiteSpace(settings.TtsVoice) && settings.TtsVoice != "Default")
        {
            try { _speech.SelectVoice(settings.TtsVoice); }
            catch (ArgumentException) { }
        }
        if (!settings.ScreenReadOSDMessages && !settings.ScreenReadSubtitles) _speech.SpeakAsyncCancelAll();
    }

    public void ReadMessage(AppSettings settings, string? text)
    {
        if (_disposed || !settings.ScreenReadOSDMessages) return;
        Speak(settings, text);
    }

    public void ReadSubtitle(AppSettings settings, string? text)
    {
        if (_disposed || !settings.ScreenReadSubtitles) return;
        string line = (text ?? "").Trim();
        if (line.Length == 0 || line == _lastSubtitle) return;
        _lastSubtitle = line;
        Speak(settings, line);
    }

    public void ClearSubtitle() => _lastSubtitle = "";

    private void Speak(AppSettings settings, string? text)
    {
        string line = (text ?? "").Trim();
        if (line.Length == 0) return;
        Apply(settings);
        try { _speech.SpeakAsyncCancelAll(); _speech.SpeakAsync(line); }
        catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _speech.SpeakAsyncCancelAll(); } catch (InvalidOperationException) { }
        _speech.Dispose();
    }
}
