using FluxPlayer.Controls;
using FluxPlayer.Models;
using FluxPlayer.Services;
using FluxPlayer.ViewModels;
using FluxPlayer.Windows;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

/// <summary>Accessible names, translated shortcut tooltips and layouts that must hold in every interface language.</summary>
internal static class InterfaceChecks
{
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private static string NameOf(UIElement element) => UIElementAutomationPeer.CreatePeerForElement(element)?.GetName() ?? "";

    public static Task Names()
    {
        var icon = new Button { Content = "\uE713", ToolTip = "Settings" };
        var explicitName = new Button { Content = "\uE713", ToolTip = "Settings" };
        System.Windows.Automation.AutomationProperties.SetName(explicitName, "Chosen");
        var text = new Button { Content = "Save", ToolTip = "Write the changes" };
        var captioned = new Button { ToolTip = "Reset to flat", Content = new StackPanel { Children = { new TextBlock { Text = "\uE777" }, new TextBlock { Text = "Reset" } } } };
        var toggle = new CheckBox(); var other = new ComboBox();
        var card = new Grid { Children = { new StackPanel { Children = { new TextBlock { Text = "Remember position" }, new TextBlock { Text = "Details" } } }, toggle, other } };
        var root = new StackPanel { Children = { icon, explicitName, text, captioned, card } };
        AccessibleNames.Apply(root); AccessibleNames.Apply(root);
        Check(NameOf(icon) == "Settings", $"An icon button is named by its tooltip: '{NameOf(icon)}'");
        icon.ToolTip = "Ajustes"; icon.GetBindingExpression(System.Windows.Automation.AutomationProperties.NameProperty)!.UpdateTarget();
        Check(NameOf(icon) == "Ajustes", "The name follows a translated tooltip");
        Check(NameOf(explicitName) == "Chosen", "An explicit name wins");
        Check(NameOf(text) == "Save", "A visible caption stays the name");
        Check(NameOf(captioned) == "Reset", $"A button is named by its own visible caption: '{NameOf(captioned)}'");
        Check(NameOf(toggle) == "Remember position", $"A field is named by the title of its card: '{NameOf(toggle)}'");
        Check(NameOf(other) == "", "A caption is never borrowed across another control");
        return Task.CompletedTask;
    }

    public static Task ShortcutTooltips()
    {
        string previous = Localizer.Current;
        var button = new Button { ToolTip = "Settings" }; HotkeyHint.SetAction(button, "OpenSettings");
        try
        {
            Localizer.Use("Spanish"); Localizer.Apply(button);
            HotkeyHint.Refresh(_ => "Ctrl+,");
            Check((string)button.ToolTip == "Ajustes (Ctrl+,)", $"A shortcut tooltip keeps the interface language: {button.ToolTip}");
            HotkeyHint.Refresh(_ => "F10");
            Check((string)button.ToolTip == "Ajustes (F10)", $"Changing the shortcut keeps the translation: {button.ToolTip}");
            Localizer.Use("English"); Localizer.Apply(button);
            Check((string)button.ToolTip == "Settings (F10)", $"English returns after switching back: {button.ToolTip}");
        }
        finally { Localizer.Use(previous); }
        return Task.CompletedTask;
    }

    public static async Task EqualizerRow(string root)
    {
        string folder = Path.Combine(root, "equalizer-row-" + Guid.NewGuid().ToString("N")), previous = Localizer.Current;
        using var engine = new MediaService(hardwareDecoding: false, enableDiagnosticLogging: false);
        await using var library = new LibraryService(Path.Combine(folder, "library"));
        var view = new MainViewModel(engine, new SettingsService(folder), new AppSettings { Volume = 0, AutoPlay = false }, library);
        var added = WindowSmokeChecks.SharedResources();
        try
        {
            foreach (var language in Localizer.Available)
            {
                Localizer.Use(language.Id);
                var window = new EqualizerWindow(view, view.CurrentTheme) { ShowActivated = false, ShowInTaskbar = false };
                window.Show(); Localizer.Apply(window); AccessibleNames.Apply(window); window.UpdateLayout();
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                foreach (var button in Descendants(window).OfType<Button>().Where(item => item.IsVisible))
                {
                    var bounds = button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize));
                    Check(bounds.Left >= 0 && bounds.Right <= window.ActualWidth, $"{language.Id}: '{NameOf(button)}' stays inside the window ({bounds.Right:0} of {window.ActualWidth:0})");
                }
                window.Close();
            }
        }
        finally
        {
            Localizer.Use(previous);
            foreach (var dictionary in added) Application.Current.Resources.MergedDictionaries.Remove(dictionary);
            await view.ShutdownAsync();
        }
    }

    public static Task AudioCard()
    {
        var added = WindowSmokeChecks.SharedResources();
        try
        {
            foreach (bool compact in new[] { false, true, false })
            {
                var card = new AudioNowPlaying { Compact = !compact }; card.Compact = compact;
                card.Measure(new Size(728, double.PositiveInfinity));
                double limit = compact ? AudioNowPlaying.CompactHeight : AudioNowPlaying.FullHeight;
                Check(card.DesiredSize.Height <= limit, $"The audio card fits its row (compact {compact}): {card.DesiredSize.Height:0} of {limit:0}");
            }
        }
        finally { foreach (var dictionary in added) Application.Current.Resources.MergedDictionaries.Remove(dictionary); }
        return Task.CompletedTask;
    }

    public static Task FailureReasons(string root)
    {
        string folder = Path.Combine(root, "failure-reasons-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        string Write(string name, params byte[] bytes) { string path = Path.Combine(folder, name); File.WriteAllBytes(path, bytes); return path; }
        void Reason(string path, string expected) { string actual = PlaybackFailure.Describe(path); Check(actual == expected, $"{Path.GetFileName(path)}: expected '{expected}', got '{actual}'"); }
        Reason(Path.Combine(folder, "gone.mp3"), PlaybackFailure.NotFound);
        Reason(Path.Combine(folder, "no such folder", "gone.mp3"), PlaybackFailure.NotFound);
        Reason(Write("empty.mp3"), PlaybackFailure.Empty);
        Reason(Write("damaged.mp4", 1, 2, 3, 4, 5, 6, 7, 8, 9), PlaybackFailure.Damaged);
        Reason(Write("short.mkv", 0x1A), PlaybackFailure.Damaged);
        Reason(Write("signed.mkv", 0x1A, 0x45, 0xDF, 0xA3, 0), PlaybackFailure.Unsupported);
        Reason(Write("raw.mp3", 1, 2, 3), PlaybackFailure.Unsupported);
        Reason("https://localhost/none.mp3", PlaybackFailure.Network);
        string used = Write("used.mp3", 1, 2, 3);
        using (new FileStream(used, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Reason(used, PlaybackFailure.InUse);
        if (Enumerable.Range('D', 23).Select(letter => (char)letter + ":\\").FirstOrDefault(drive => !Directory.Exists(drive)) is { } missing) Reason(missing + "x.mp3", PlaybackFailure.DriveMissing);
        Check(PlaybackFailure.IsSourceProblem(PlaybackFailure.NotFound) && !PlaybackFailure.IsSourceProblem(PlaybackFailure.Unsupported), "Only a file that is really unreadable skips the video recovery");
        string previous = Localizer.Current;
        try
        {
            Localizer.Use("Spanish");
            foreach (string reason in new[] { PlaybackFailure.NotFound, PlaybackFailure.DriveMissing, PlaybackFailure.AccessDenied, PlaybackFailure.InUse, PlaybackFailure.Empty, PlaybackFailure.Damaged, PlaybackFailure.Unsupported, PlaybackFailure.Network, PlaybackFailure.ReadError })
                Check(Localizer.T(reason) != reason, $"'{reason}' is translated");
        }
        finally { Localizer.Use(previous); }
        return Task.CompletedTask;
    }

    /// <summary>A missing entry of a saved list stays in it, marked, instead of disappearing.</summary>
    public static async Task MissingEntries(string root, string wav)
    {
        string folder = Path.Combine(root, "missing-entries-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        string good = Path.Combine(folder, "good.wav"), list = Path.Combine(folder, "list.m3u8"); File.Copy(wav, good);
        File.WriteAllLines(list, ["#EXTM3U", "gone.wav", "good.wav"]);
        using var engine = new MediaService(hardwareDecoding: false, enableDiagnosticLogging: false);
        await using var library = new LibraryService(Path.Combine(folder, "library"));
        var view = new MainViewModel(engine, new SettingsService(Path.Combine(folder, "settings")), new AppSettings { Volume = 0, AutoPlay = false }, library);
        try
        {
            view.AddFilesToPlaylist([list]);
            Check(view.Playlist.Count == 2 && view.Playlist[0].Error == PlaybackFailure.NotFound && !view.Playlist[1].HasError, $"A list keeps its missing entry ({string.Join(" / ", view.Playlist.Select(item => item.Title + ":" + item.Error))})");
            Check(view.Playlist[0].SpokenName.Contains(view.Playlist[0].ErrorText), "Screen readers hear the reason with the title");
        }
        finally { await view.ShutdownAsync(); }
    }

    public static Task HighContrast()
    {
        var added = WindowSmokeChecks.SharedResources();
        var resources = Application.Current.Resources;
        string[] accents = ["SystemAccentColor", "SystemAccentColorPrimary", "SystemAccentColorSecondary", "SystemAccentColorTertiary"];
        var saved = accents.Where(key => resources.Keys.OfType<string>().Contains(key)).ToDictionary(key => key, key => resources[key]);
        try
        {
            // The application turns a saved high contrast on before its first window has set an accent.
            foreach (string key in accents) resources.Remove(key);
            ThemeService.SetHighContrast(true);
            Check(((SolidColorBrush)resources["FxSurfaceBrush"]).Color == Colors.Black, "High contrast can be on before the accent exists");
            ThemeService.SetHighContrast(false);
            foreach (string key in accents) resources[key] = Colors.SteelBlue;
            foreach (bool light in new[] { false, true })
            {
                // Like the application: the accent first, then the theme that uses it.
                var theme = new Wpf.Ui.Markup.ThemesDictionary { Theme = light ? Wpf.Ui.Appearance.ApplicationTheme.Light : Wpf.Ui.Appearance.ApplicationTheme.Dark };
                resources.MergedDictionaries.Add(theme); added = [.. added, theme];
                ThemeService.ApplyDialogPalette(light);
                Color Shared(string key) => ((SolidColorBrush)Application.Current.Resources[key]).Color;
                var normal = Shared("FxSurfaceBrush"); double dim = (double)Application.Current.Resources["FxDimOpacity"];
                ThemeService.SetHighContrast(true);
                var surface = light ? Colors.White : Colors.Black;
                Check(Shared("FxSurfaceBrush") == surface, "High contrast surfaces are solid");
                foreach (string key in new[] { "FxAccentTextBrush", "FxErrorTextBrush", "FxDangerTextBrush", "FxSuccessTextBrush", "FxWarnTextBrush", "FxBrandTextBrush" })
                    Check(Contrast(Shared(key), surface) >= 7, $"{key} reaches 7:1 (light {light}): {Contrast(Shared(key), surface):0.0}");
                Check(((SolidColorBrush)resources["TextFillColorSecondaryBrush"]).Color == (light ? Colors.Black : Colors.White), "The library controls follow high contrast");
                foreach (var (key, color) in ThemeService.ContrastPlayerPalette(light))
                    if (key.Contains("Foreground")) Check(Contrast(color, surface) >= 7, key + " reaches 7:1");
                Check((double)Application.Current.Resources["FxDimOpacity"] == 1, "High contrast text is not faded");
                ThemeService.SetHighContrast(false);
                Check(Shared("FxSurfaceBrush") == normal && (double)Application.Current.Resources["FxDimOpacity"] == dim, "Turning it off restores the theme");
                Check(Contrast(Shared("FxErrorTextBrush"), light ? Colors.White : Color.FromRgb(0x20, 0x20, 0x20)) >= 4.5, "The error in the list is readable in the normal themes");
            }
        }
        finally
        {
            ThemeService.SetHighContrast(false);
            foreach (string key in accents) if (saved.TryGetValue(key, out object? value)) resources[key] = value; else resources.Remove(key);
            foreach (var dictionary in added) Application.Current.Resources.MergedDictionaries.Remove(dictionary);
        }
        return Task.CompletedTask;
    }

    private static double Contrast(Color a, Color b)
    {
        static double Level(Color c) { static double One(byte v) { double x = v / 255d; return x <= .03928 ? x / 12.92 : Math.Pow((x + .055) / 1.055, 2.4); } return .2126 * One(c.R) + .7152 * One(c.G) + .0722 * One(c.B); }
        double first = Level(a), second = Level(b);
        return (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05);
    }

    public static Task KeyboardRules()
    {
        var button = new Button(); var volume = new Slider(); var seek = new Slider { Name = "SeekBar" }; var row = new ListBoxItem();
        var focus = new KeyboardFocus();
        Check(!focus.Owns(System.Windows.Input.Key.Space, System.Windows.Input.ModifierKeys.None, button), "Without Tab, Space stays a player shortcut");
        focus.Owns(System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.None, null);
        Check(focus.Owns(System.Windows.Input.Key.Space, System.Windows.Input.ModifierKeys.None, button), "After Tab, Space presses the focused button");
        Check(!focus.Owns(System.Windows.Input.Key.Space, System.Windows.Input.ModifierKeys.Control, button), "Shortcuts with modifiers stay with the player");
        Check(KeyboardFocus.Operates(System.Windows.Input.Key.Up, volume) && !KeyboardFocus.Operates(System.Windows.Input.Key.Left, seek), "Arrows move the volume bar; the seek bar keeps the configured step");
        Check(KeyboardFocus.Operates(System.Windows.Input.Key.Delete, row) && !KeyboardFocus.Operates(System.Windows.Input.Key.M, button), "A row accepts Delete; letters stay shortcuts");
        return Task.CompletedTask;
    }

    /// <summary>What a tool window draws follows the language, while the values it stores do not.</summary>
    public static async Task TranslatedChoices()
    {
        string previous = Localizer.Current;
        var added = WindowSmokeChecks.SharedResources();
        var choices = new ComboBox { ItemsSource = new[] { "Low-pass", "High-pass" }, SelectedIndex = 0 };
        var tagless = new ComboBox { Items = { new ComboBoxItem { Content = "Night mode" } }, SelectedIndex = 0 };
        var tab = new TabItem { Header = "Recordings", Content = new TextBlock() };
        var menu = new ContextMenu { Items = { new MenuItem { Header = "Import recipe…" } } };
        var status = new LocalizedStatusText { Text = "2 matching lists · 1 saved" };
        var window = new Window { Title = "Picture presets · FluxPlayer", Width = 400, Height = 300, ShowActivated = false, ShowInTaskbar = false, Content = new StackPanel { ContextMenu = menu, Children = { choices, tagless, new TabControl { Items = { tab } }, status } } };
        try
        {
            window.Show();
            foreach (var (language, low, night, tabText, menuText, statusText, title) in new[]
            {
                ("Spanish", "Paso bajo", "Modo nocturno", "Grabaciones", "Importar receta…", "2 listas coincidentes · 1 guardadas", "Ajustes de imagen guardados · FluxPlayer"),
                ("English", "Low-pass", "Night mode", "Recordings", "Import recipe…", "2 matching lists · 1 saved", "Picture presets · FluxPlayer")
            })
            {
                Localizer.Use(language); Localizer.Apply(window); window.UpdateLayout();
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                bool Shows(DependencyObject root, string text) => Descendants(root).OfType<TextBlock>().Any(block => block.Text == text);
                Check(Shows(choices, low) && Equals(choices.SelectedItem, "Low-pass"), $"{language}: a choice shows '{low}' and keeps its value");
                Check(Shows(tagless, night) && Equals(((ComboBoxItem)tagless.SelectedItem).Content, "Night mode"), $"{language}: a fixed choice shows '{night}' and keeps its value");
                Check(Equals(tab.Header, tabText) && Equals(((MenuItem)menu.Items[0]!).Header, menuText), $"{language}: tabs and menus are translated ({tab.Header}, {((MenuItem)menu.Items[0]!).Header})");
                Check(status.Text == statusText && window.Title == title, $"{language}: status and title are translated ({status.Text}, {window.Title})");
            }
        }
        finally
        {
            window.Close(); Localizer.Use(previous);
            foreach (var dictionary in added) Application.Current.Resources.MergedDictionaries.Remove(dictionary);
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject node)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(node); index++)
        {
            var child = VisualTreeHelper.GetChild(node, index);
            yield return child;
            foreach (var nested in Descendants(child)) yield return nested;
        }
    }
}
