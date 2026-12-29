using CommunityToolkit.Mvvm.ComponentModel;

namespace FluxPlayer.Models;

public partial class MediaItem : ObservableObject
{
    [ObservableProperty] private string _filePath = string.Empty;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _duration = "--:--";
    [ObservableProperty] private bool _isPlaying = false;
    [ObservableProperty] private int _index = 0;
    [ObservableProperty] private string _artist = string.Empty;
    [ObservableProperty] private string _album = string.Empty;
    [ObservableProperty] private string _genre = string.Empty;
    [ObservableProperty] private long _durationMs;
    [ObservableProperty] private int _queuePosition = 0;

    // Thumbnail view: the picture and the column it occupies (0 hides it in the plain list view).
    [ObservableProperty] private System.Windows.Media.ImageSource? _thumbnail;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ThumbHeight))] private double _thumbWidth;
    public double ThumbHeight => ThumbWidth * 9 / 16;

    /// <summary>Why the last attempt to play this entry failed (a catalog key), or empty.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ErrorText), nameof(HasError), nameof(SpokenName))] private string _error = string.Empty;
    public bool HasError => Error.Length > 0;
    public string ErrorText => Services.Localizer.T(Error);
    /// <summary>What a screen reader announces for the playlist row.</summary>
    public string SpokenName => HasError ? $"{Title}. {ErrorText}" : Title;
    public void RefreshLanguage() { OnPropertyChanged(nameof(ErrorText)); OnPropertyChanged(nameof(SpokenName)); }

    partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(SpokenName));

    public bool IsNetwork => MediaFormats.IsNetwork(FilePath);

    public bool IsAudio => MediaFormats.IsAudio(FilePath);

    public string Icon => IsNetwork ? "\uE774" : IsAudio ? "\uE8D6" : "\uE714";

    partial void OnFilePathChanged(string value)
    {
        OnPropertyChanged(nameof(IsNetwork));
        OnPropertyChanged(nameof(IsAudio));
        OnPropertyChanged(nameof(Icon));
    }
}
