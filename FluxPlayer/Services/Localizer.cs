using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace FluxPlayer.Services;

public sealed record InterfaceLanguage(string Id, string NativeName);

/// <summary>
/// Interface language catalog. English text is the key; a language without an entry falls back to English,
/// so a catalog can grow without touching the windows. Add a language by registering it in
/// <see cref="Available"/> and <see cref="Catalogs"/>.
/// </summary>
public static partial class Localizer
{
    public static readonly InterfaceLanguage[] Available = [new("English", "English"), new("Spanish", "Español")];

    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> Catalogs = new(StringComparer.Ordinal)
    {
        ["Spanish"] = Variants(Merge(SpanishCatalog, SpanishWindows, SpanishWindows2, SpanishTools1, SpanishTools2, SpanishTools3, SpanishMessages1, SpanishMessages2, SpanishMessages3, SpanishMessages4, SpanishTools4, SpanishTools5))
    };

    private static readonly DependencyProperty SourceProperty = DependencyProperty.RegisterAttached("Source", typeof(string), typeof(Localizer));
    private static readonly DependencyProperty RenderedProperty = DependencyProperty.RegisterAttached("Rendered", typeof(string), typeof(Localizer));
    private static readonly DependencyProperty TipSourceProperty = DependencyProperty.RegisterAttached("TipSource", typeof(string), typeof(Localizer));
    private static readonly DependencyProperty TipRenderedProperty = DependencyProperty.RegisterAttached("TipRendered", typeof(string), typeof(Localizer));
    private static readonly DependencyProperty BarSourceProperty = DependencyProperty.RegisterAttached("BarSource", typeof(string), typeof(Localizer));
    private static readonly DependencyProperty BarRenderedProperty = DependencyProperty.RegisterAttached("BarRendered", typeof(string), typeof(Localizer));
    private static readonly DependencyProperty HintSourceProperty = DependencyProperty.RegisterAttached("HintSource", typeof(string), typeof(Localizer));
    private static readonly DependencyProperty HintRenderedProperty = DependencyProperty.RegisterAttached("HintRendered", typeof(string), typeof(Localizer));
    private static readonly DependencyProperty NameSourceProperty = DependencyProperty.RegisterAttached("NameSource", typeof(string), typeof(Localizer));
    private static readonly DependencyProperty NameRenderedProperty = DependencyProperty.RegisterAttached("NameRendered", typeof(string), typeof(Localizer));

    public static string Current { get; private set; } = "English";
    public static event EventHandler? Changed;

    public static string Normalize(string? id) =>
        Available.FirstOrDefault(language => string.Equals(language.Id, id, StringComparison.OrdinalIgnoreCase))?.Id ?? "English";

    public static void Use(string? id)
    {
        string next = Normalize(id);
        if (next == Current) return;
        Current = next;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>The English text an element was built with, even while it shows a translation (<paramref name="shown"/> when it was never translated).</summary>
    public static string SourceOf(DependencyObject element, string shown) => (string?)element.GetValue(SourceProperty) ?? shown;

    /// <summary>The English tooltip behind the one shown.</summary>
    public static string TipSourceOf(DependencyObject element, string shown) =>
        shown == (string?)element.GetValue(TipRenderedProperty) ? (string?)element.GetValue(TipSourceProperty) ?? shown : shown;

    /// <summary>Translates one tooltip that code has just rewritten.</summary>
    public static void ApplyTip(FrameworkElement element)
    {
        if (element.ToolTip is string tip) Render(element, tip, text => element.ToolTip = text, TipSourceProperty, TipRenderedProperty);
    }

    private static readonly System.Text.RegularExpressions.Regex ValueTail = new(@"^(?<head>\D*?[^\d\s+\-−:])(?<sep>:?\s+)(?<tail>[+\-−]?\d.*)$", System.Text.RegularExpressions.RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    /// <summary>
    /// Translates a message that carries values, such as "Speed 2x", "Bookmark at 00:12:00" or "Channel routing: Stereo": the words are translated and the values kept.
    /// Text that is already translated, or has no known words, comes back unchanged.
    /// </summary>
    public static string Rich(string text)
    {
        if (Current == "English" || string.IsNullOrEmpty(text)) return text;
        string direct = T(text);
        if (direct != text) return direct;
        // A message may carry trailing spaces or a final period of its own; translate what is inside and keep the rest.
        string trimmed = text.TrimEnd();
        if (trimmed.Length > 0 && trimmed != text) return Rich(trimmed) + text[trimmed.Length..];
        // Status lines join independent facts: "3 channels · Scheduler stopped".
        if (text.Contains(" · ", StringComparison.Ordinal))
        {
            string joined = string.Join(" · ", text.Split(" · ").Select(Rich));
            if (joined != text) return joined;
        }
        int colon = text.IndexOf(": ", StringComparison.Ordinal);
        if (colon > 0)
        {
            string head = T(text[..colon]);
            if (head != text[..colon]) return head + ": " + Rich(text[(colon + 2)..]);
        }
        try
        {
            var count = CountHead.Match(text);
            if (count.Success)
            {
                string words = Rich(count.Groups["words"].Value);
                if (words != count.Groups["words"].Value) return count.Groups["count"].Value.Replace(" of ", " " + T("of") + " ") + " " + words;
            }
            var match = ValueTail.Match(text);
            if (match.Success)
            {
                string head = T(match.Groups["head"].Value);
                if (head != match.Groups["head"].Value) return head + match.Groups["sep"].Value + match.Groups["tail"].Value;
            }
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { }
        // Messages that start with fixed words followed by a value.
        if (Current == "Spanish")
            foreach (var (english, spanish) in SpanishPrefixes)
                if (text.StartsWith(english, StringComparison.Ordinal)) return spanish + text[english.Length..];
        int sentence = text.IndexOf(". ", StringComparison.Ordinal);
        if (sentence > 0)
        {
            string first = Sentence(text[..(sentence + 1)]), rest = Sentence(text[(sentence + 2)..]);
            if (first != text[..(sentence + 1)] || rest != text[(sentence + 2)..]) return first + " " + rest;
        }
        return text;
    }

    private static string Sentence(string text)
    {
        string whole = Rich(text);
        return whole == text && text.EndsWith('.') && Rich(text[..^1]) is var bare && bare != text[..^1] ? bare + "." : whole;
    }

    // "12 folders", "3 of 40 entries".
    private static readonly System.Text.RegularExpressions.Regex CountHead = new(@"^(?<count>\d[\d.,:]*(?: of \d[\d.,]*)?) (?<words>\p{L}.*)$", System.Text.RegularExpressions.RegexOptions.Compiled, TimeSpan.FromMilliseconds(100));

    /// <summary>Translates a literal, keeping a dynamic tail such as " (+5 s)" or " — 4:12" intact.</summary>
    public static string T(string text)
    {
        if (Current == "English" || string.IsNullOrEmpty(text) || !Catalogs.TryGetValue(Current, out var catalog)) return text;
        if (catalog.TryGetValue(text, out var exact)) return exact;
        foreach (string separator in new[] { " (", " — " })
        {
            int at = text.IndexOf(separator, StringComparison.Ordinal);
            if (at > 0 && catalog.TryGetValue(text[..at], out var head)) return head + text[at..];
        }
        return text;
    }

    /// <summary>
    /// Translates menu headers and visible labels below <paramref name="root"/>. The English original is remembered per
    /// element, so switching language repeatedly never translates a translation, and code that rewrites a label later is respected.
    /// </summary>
    public static void Apply(DependencyObject root)
    {
        Translate(root);
        foreach (object child in LogicalTreeHelper.GetChildren(root))
            if (child is DependencyObject node) Apply(node);
        if (root is ComboBox { IsEditable: false, SelectedIndex: >= 0 } list && ((bool)list.GetValue(ChoicesProperty) || list.SelectedItem is ComboBoxItem)) RedrawChoice(list);
        // A context menu hangs from its owner by a property, so the logical walk does not reach it.
        if (root is FrameworkElement { ContextMenu: { } menu }) Apply(menu);
        if (root is Window window) TranslateTitleBars(window);
    }

    // The Fluent title bar lives in the window template, so the logical walk above never reaches it.
    private static void TranslateTitleBars(DependencyObject node)
    {
        int count = node is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetChildrenCount(node) : 0;
        for (int i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(node, i);
            if (child is Wpf.Ui.Controls.TitleBar { Title.Length: > 0 } bar && !BindingOperations.IsDataBound(bar, Wpf.Ui.Controls.TitleBar.TitleProperty))
                Render(bar, bar.Title, text => bar.Title = text, BarSourceProperty, BarRenderedProperty, WindowTitle);
            TranslateTitleBars(child);
        }
    }

    private static void Translate(DependencyObject node)
    {
        if (node is FrameworkElement tipped) ApplyTip(tipped);
        // Screen readers announce this name; a bound one follows its own source.
        if (System.Windows.Automation.AutomationProperties.GetName(node) is { Length: > 0 } spoken
            && !BindingOperations.IsDataBound(node, System.Windows.Automation.AutomationProperties.NameProperty))
            Render(node, spoken, text => System.Windows.Automation.AutomationProperties.SetName(node, text), NameSourceProperty, NameRenderedProperty, Rich);
        if (node is HeaderedContentControl { Header: string section } headed && !BindingOperations.IsDataBound(headed, HeaderedContentControl.HeaderProperty))
            Render(headed, section, text => headed.Header = text, HintSourceProperty, HintRenderedProperty);
        switch (node)
        {
            // It translates its own text and keeps the English original underneath.
            case Windows.LocalizedStatusText status:
                status.CoerceValue(TextBlock.TextProperty);
                break;
            // Lists of plain strings use the string itself as the value, so only what is drawn is translated.
            case ComboBox { IsEditable: false, DisplayMemberPath: "" } list when CanShowChoices(list):
                list.ItemTemplate = ChoiceTemplate();
                list.SetValue(ChoicesProperty, true);
                break;
            case Window window when window.Title.Length > 0 && !BindingOperations.IsDataBound(window, Window.TitleProperty):
                Render(window, window.Title, text => window.Title = text, translate: WindowTitle);
                break;
            case Wpf.Ui.Controls.TextBox { PlaceholderText.Length: > 0 } box when !BindingOperations.IsDataBound(box, Wpf.Ui.Controls.TextBox.PlaceholderTextProperty):
                Render(box, box.PlaceholderText, text => box.PlaceholderText = text, HintSourceProperty, HintRenderedProperty);
                break;
            case Wpf.Ui.Controls.ToggleSwitch toggle:
                if (toggle.OnContent is string on) Render(toggle, on, text => toggle.OnContent = text, BarSourceProperty, BarRenderedProperty);
                if (toggle.OffContent is string off) Render(toggle, off, text => toggle.OffContent = text, HintSourceProperty, HintRenderedProperty);
                break;
            case DataGrid grid:
                foreach (var column in grid.Columns)
                    if (column.Header is string columnHeader && columnHeader.Length > 0)
                        Render(column, columnHeader, text => column.Header = text);
                break;
            case MenuItem item when item.Header is string header:
                Render(item, header, text => item.Header = text);
                break;
            case TextBlock block when !BindingOperations.IsDataBound(block, TextBlock.TextProperty) && block.Inlines.Count <= 1:
                Render(block, block.Text, text => block.Text = text);
                break;
            // A combo item without a Tag carries its text as the stored value (e.g. equalizer presets), so the value stays as written.
            case ComboBoxItem { Tag: null } choice:
                if (choice.Content is string && (choice.ContentTemplate == null || (bool)choice.GetValue(ChoicesProperty)))
                {
                    choice.ContentTemplate = ChoiceTemplate();
                    choice.SetValue(ChoicesProperty, true);
                }
                break;
            case ContentControl control when control.Content is string content
                && !BindingOperations.IsDataBound(control, ContentControl.ContentProperty):
                Render(control, content, text => control.Content = text);
                break;
        }
    }

    private static string WindowTitle(string title)
    {
        const string suffix = " · FluxPlayer";
        string whole = T(title);
        return whole == title && title.EndsWith(suffix, StringComparison.Ordinal) ? T(title[..^suffix.Length]) + suffix : whole;
    }

    /// <summary>For a grid column of plain string choices: draws them translated and keeps the strings as the values.</summary>
    public static Style ChoiceStyle(Style? basedOn, string name) => new(typeof(ComboBox), basedOn) { Setters = { new Setter(ItemsControl.ItemTemplateProperty, ChoiceTemplate()), new Setter(System.Windows.Automation.AutomationProperties.NameProperty, T(name)) } };

    private static readonly DependencyProperty ChoicesProperty = DependencyProperty.RegisterAttached("Choices", typeof(bool), typeof(Localizer), new PropertyMetadata(false));

    private static bool CanShowChoices(ComboBox list) =>
        (bool)list.GetValue(ChoicesProperty) || (list.ItemTemplate == null && list.ItemTemplateSelector == null && !list.Items.OfType<ContentControl>().Any());

    // The closed box keeps the template it had when the choice was made; WPF reads it again only when the box changes mode.
    private static void RedrawChoice(ComboBox list)
    {
        list.SetCurrentValue(ComboBox.IsEditableProperty, true);
        list.SetCurrentValue(ComboBox.IsEditableProperty, false);
    }

    // A new template on every call, so a change of language redraws the choices.
    private static DataTemplate ChoiceTemplate()
    {
        var text = new FrameworkElementFactory(typeof(TextBlock));
        text.SetBinding(TextBlock.TextProperty, new Binding { Converter = ChoiceText.Instance, Mode = BindingMode.OneWay });
        var template = new DataTemplate { VisualTree = text };
        template.Seal();
        return template;
    }

    private sealed class ChoiceText : IValueConverter
    {
        public static readonly ChoiceText Instance = new();
        public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => value?.ToString() is { } text ? T(text) : null;
        public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture) => Binding.DoNothing;
    }

    private static void Render(DependencyObject element, string current, Action<string> assign, DependencyProperty? sourceKey = null, DependencyProperty? renderedKey = null, Func<string, string>? translate = null)
    {
        sourceKey ??= SourceProperty; renderedKey ??= RenderedProperty;
        string? source = (string?)element.GetValue(sourceKey);
        if (source == null || current != (string?)element.GetValue(renderedKey)) source = current;
        string rendered = (translate ?? T)(source);
        element.SetValue(sourceKey, source);
        element.SetValue(renderedKey, rendered);
        if (rendered != current) assign(rendered);
    }

    private static IReadOnlyDictionary<string, string> Merge(params IReadOnlyDictionary<string, string>[] parts)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in parts) foreach (var (key, value) in part) all[key] = value;
        return all;
    }

    // The same phrase is written with "..." in menus and "…" in dialogs.
    private static IReadOnlyDictionary<string, string> Variants(IReadOnlyDictionary<string, string> source)
    {
        var all = new Dictionary<string, string>(source, StringComparer.Ordinal);
        foreach (var (key, value) in source)
        {
            if (key.EndsWith("...", StringComparison.Ordinal)) all.TryAdd(key[..^3] + "…", value.EndsWith("...", StringComparison.Ordinal) ? value[..^3] + "…" : value);
            else if (key.EndsWith('…')) all.TryAdd(key[..^1] + "...", value.EndsWith('…') ? value[..^1] + "..." : value);
        }
        return all;
    }
}
