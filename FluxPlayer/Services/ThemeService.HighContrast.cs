using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;

namespace FluxPlayer.Services;

/// <summary>
/// High contrast is an option on top of the chosen theme, not another theme: light themes use black on white and dark themes
/// white on black, with opaque surfaces, visible outlines and no faded text.
/// </summary>
public static partial class ThemeService
{
    // The secondary text of the normal themes is dimmed with these shared opacities.
    private static readonly (string Key, double Value)[] DimLevels = [("FxFaintOpacity", .35), ("FxDimOpacity", .55), ("FxSoftOpacity", .75)];
    private static readonly string[] VideoSurfaceKeys =
        ["PlayerPrimaryForegroundBrush", "PlayerSecondaryForegroundBrush", "PlayerHoverBrush", "PlayerPressedBrush", "PlayerSeparatorBrush", "ChipBrush", "ChipBorderBrush", "SliderTrackBrush"];
    private static ResourceDictionary? _contrastDictionary;

    public static bool HighContrast { get; private set; }

    /// <summary>Changes the shared palette. Each open window follows with <see cref="Apply"/>.</summary>
    public static void SetHighContrast(bool enabled)
    {
        if (HighContrast == enabled) return;
        HighContrast = enabled;
        ApplyDialogPalette(_paletteIsLight);
    }

    /// <summary>The colors of the player controls, shared by the main window and the controls drawn over video.</summary>
    public static IReadOnlyDictionary<string, Color> ContrastPlayerPalette(bool light)
    {
        Color text = light ? Colors.Black : Colors.White, surface = light ? Colors.White : Colors.Black;
        return new Dictionary<string, Color>
        {
            ["PlayerPrimaryForegroundBrush"] = text, ["PlayerSecondaryForegroundBrush"] = text, ["PlayerSeparatorBrush"] = text,
            ["PlayerHoverBrush"] = light ? Rgb(0xC8C8C8) : Rgb(0x505050), ["PlayerPressedBrush"] = light ? Rgb(0xA8A8A8) : Rgb(0x707070),
            ["ChipBrush"] = surface, ["ChipBorderBrush"] = text, ["SliderTrackBrush"] = light ? Rgb(0x767676) : Rgb(0x8C8C8C),
            ["ChromeTintBrush"] = surface
        };
    }

    /// <summary>Controls drawn over video keep a dark palette in every theme; this makes theirs follow high contrast.</summary>
    public static void ApplyVideoSurfacePalette(params FrameworkElement[] surfaces)
    {
        var palette = ContrastPlayerPalette(light: false);
        foreach (var surface in surfaces)
            foreach (string key in VideoSurfaceKeys)
                if (HighContrast) surface.Resources[key] = Freeze(new SolidColorBrush(palette[key]));
                else surface.Resources.Remove(key);
    }

    private static Color Rgb(uint value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);

    private static void ApplyContrastPalette(ResourceDictionary resources, bool light, Action<string, uint, uint> set)
    {
        foreach (var (key, value) in DimLevels) resources[key] = HighContrast ? 1d : value;
        if (_contrastDictionary != null) { resources.MergedDictionaries.Remove(_contrastDictionary); _contrastDictionary = null; }
        if (!HighContrast) return;

        foreach (string name in new[] { "FxSurface", "FxSidebar", "FxCard", "FxChip", "FxFooter", "FxDialogSurface" }) set(name, 0xFF000000, 0xFFFFFFFF);
        foreach (string name in new[] { "FxCardBorder", "FxDivider", "FxChipBorder", "FxDialogBorder" }) set(name, 0xFFFFFFFF, 0xFF000000);
        set("FxHover", 0xFF404040, 0xFFD0D0D0);
        set("FxPressed", 0xFF606060, 0xFFB4B4B4);
        set("FxAccentText", 0xFF8BE0FF, 0xFF003A8C);
        set("FxAccentFill", 0xFF8BE0FF, 0xFF003A8C);
        set("FxAccentBorder", 0xFF8BE0FF, 0xFF003A8C);
        set("FxAccentSoft", 0xFF003A52, 0xFFCDE2FF);
        set("FxDangerText", 0xFFFF9C9C, 0xFF8E0000);
        set("FxErrorText", 0xFFFF8A8A, 0xFF8E0000);
        set("FxDangerBg", 0xFF3A0000, 0xFFFFE4E4);
        set("FxDangerBorder", 0xFFFF9C9C, 0xFF8E0000);
        set("FxSuccessText", 0xFF8CFF9E, 0xFF005200);
        set("FxSuccessBg", 0xFF00260A, 0xFFE2F7E2);
        set("FxSuccessBorder", 0xFF8CFF9E, 0xFF005200);
        set("FxBrandText", 0xFFDCC6FF, 0xFF45169C);
        set("FxWarnText", 0xFFFFE066, 0xFF5E3700);

        // The control library reads the accent while it creates its brushes. At startup there is none yet: the first window applies
        // the theme, which sets it, and then comes back here before anything is shown.
        // Only the application level counts, because the default accent of the library cannot be resolved from here.
        if (!resources.Keys.OfType<string>().Contains("SystemAccentColorPrimary")) return;
        if (resources.MergedDictionaries.LastOrDefault(item => item.Source?.OriginalString.Contains("/Resources/Theme/", StringComparison.OrdinalIgnoreCase) == true) is { } theme)
            resources.MergedDictionaries.Add(_contrastDictionary = ContrastControls(theme, light));
    }

    // The control library names its brushes by role, so its translucent ones are replaced by role instead of listing about 300 keys.
    private static ResourceDictionary ContrastControls(ResourceDictionary theme, bool light)
    {
        Color text = light ? Colors.Black : Colors.White, surface = light ? Colors.White : Colors.Black;
        Color hover = light ? Rgb(0xD0D0D0) : Rgb(0x404040), disabled = light ? Rgb(0x595959) : Rgb(0xB0B0B0);
        var result = new ResourceDictionary();
        foreach (string key in theme.Keys.OfType<string>().ToArray())
        {
            if (theme[key] is not Brush brush || brush is DrawingBrush) continue;
            Color? color = (brush as SolidColorBrush)?.Color;
            bool Has(params string[] words) => words.Any(word => key.Contains(word, StringComparison.Ordinal));
            bool saturated = color is { } c && Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B)) > 24;
            if (saturated || Has("Accent", "Checked", "Inverse", "Badge", "FillOn", "Smoke", "FocusStroke") && !Has("Unchecked")) continue;
            // A fully transparent brush means "nothing here" and stays that way.
            if (color is { A: 0 }) continue;
            Color next = Has("Disabled") ? Has("Background", "FillColor", "FillOff") ? surface : disabled
                : Has("Foreground", "TextFill", "Placeholder", "Glyph", "Stroke", "Border", "ControlStrongFill", "ThumbFill", "KnobFill", "TrackFill", "TickBar", "Separator") ? text
                : Has("PointerOver", "Pressed", "Selected", "SubtleFill", "ControlFillColorSecondary", "ControlFillColorTertiary") ? hover
                : surface;
            result[key] = Freeze(new SolidColorBrush(next));
        }
        return result;
    }
}
