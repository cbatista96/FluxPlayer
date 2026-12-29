using System.Windows;
using System.Windows.Controls;

namespace FluxPlayer.Controls;

public partial class AudioNowPlaying : UserControl
{
    /// <summary>Card heights, margins included. The compact card leaves room for the queue in a short window.</summary>
    public const double FullHeight = 202, CompactHeight = 108;

    private bool _compact;

    public AudioNowPlaying() => InitializeComponent();

    /// <summary>Keeps the cover, title and artist and drops the secondary lines.</summary>
    public bool Compact
    {
        get => _compact;
        set
        {
            if (_compact == value) return;
            _compact = value;
            Cover.Width = Cover.Height = value ? 62 : 126;
            Card.Padding = new Thickness(value ? 12 : 18);
            Heading.Visibility = Details.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            TrackTitle.FontSize = value ? 18 : 23;
            Actions.Orientation = value ? Orientation.Horizontal : Orientation.Vertical;
        }
    }
}
