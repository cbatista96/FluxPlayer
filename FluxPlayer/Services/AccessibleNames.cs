using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;

namespace FluxPlayer.Services;

/// <summary>
/// Gives icon buttons and form fields the name a screen reader announces. An icon font glyph is not a name, and WPF
/// does not use the tooltip or the caption beside a field. Names written explicitly always win.
/// </summary>
public static class AccessibleNames
{
    public static void Apply(DependencyObject root)
    {
        if (root is Control control && NeedsName(control)) Name(control);
        foreach (object child in LogicalTreeHelper.GetChildren(root))
            if (child is DependencyObject node) Apply(node);
    }

    private static bool NeedsName(Control control)
    {
        if (control is not (ButtonBase or ComboBox or Slider or TextBoxBase or PasswordBox or ListBox)
            || control.ReadLocalValue(AutomationProperties.NameProperty) != DependencyProperty.UnsetValue
            || AutomationProperties.GetLabeledBy(control) != null) return false;
        return control is not ButtonBase { Content: string text } || IsGlyph(text);
    }

    private static void Name(Control control)
    {
        // A button whose content is a panel usually carries its own visible caption.
        if (control is ButtonBase && Caption(control) is { } own) Follow(control, own);
        else if (control.ToolTip is string)
            // Bound, because tooltips change with the language and with the configured shortcuts.
            control.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(control.ToolTip)) { RelativeSource = RelativeSource.Self });
        else if (Preceding(control) is { } label) Follow(control, label);
    }

    // Several WPF peers ignore LabeledBy, so the caption text is bound directly.
    private static void Follow(Control control, TextBlock caption) =>
        control.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(caption.Text)) { Source = caption });

    /// <summary>The closest caption placed before a field in its row, such as the title of a settings card.</summary>
    private static TextBlock? Preceding(FrameworkElement element)
    {
        if (element.Parent is not Panel panel) return null;
        for (int index = panel.Children.IndexOf(element) - 1; index >= 0; index--)
        {
            var sibling = panel.Children[index];
            if (sibling is Control) return null;
            if ((sibling as TextBlock is { } text && !IsGlyph(text.Text) ? text : Caption(sibling)) is { } label) return label;
        }
        return null;
    }

    private static TextBlock? Caption(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBlock text && !IsGlyph(text.Text)) return text;
            if (child is Panel or Decorator && Caption((DependencyObject)child) is { } nested) return nested;
        }
        return null;
    }

    // Icon fonts keep their symbols in the Unicode private use area.
    private static bool IsGlyph(string text) => text.All(character => character is >= '\uE000' and <= '\uF8FF' || char.IsWhiteSpace(character));
}
