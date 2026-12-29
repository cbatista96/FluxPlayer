namespace FluxPlayer.Models;

public class TrackInfo
{
    public int Id { get; }
    public string Name { get; }

    /// <summary>The name as shown: generic ones such as "Track 1" follow the interface language.</summary>
    public string Label => Services.Localizer.Rich(Name);

    public TrackInfo(int id, string name)
    {
        Id = id;
        Name = name;
    }

    public override string ToString() => Name;
}
