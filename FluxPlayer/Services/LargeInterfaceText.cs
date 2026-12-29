using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FluxPlayer.Services;

/// <summary>Increases interface text when Settings → Accessibility → Large interface text is on.</summary>
public static class LargeInterfaceText
{
    public static readonly DependencyProperty OriginalSizeProperty = DependencyProperty.RegisterAttached(
        "OriginalSize", typeof(double), typeof(LargeInterfaceText), new PropertyMetadata(double.NaN));

    public static bool Enabled { get; private set; }

    public static void SetEnabled(bool enabled) => Enabled = enabled;

    public static void Apply(DependencyObject root)
    {
        ApplyOne(root);
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++) Apply(VisualTreeHelper.GetChild(root, i));
        if (root is FrameworkElement { ContextMenu: { } menu }) Apply(menu);
    }

    private static void ApplyOne(DependencyObject node)
    {
        if (node is not FrameworkElement element) return;
        double current = element switch
        {
            TextBlock text => text.FontSize,
            Control control => control.FontSize,
            _ => double.NaN
        };
        if (double.IsNaN(current) || current <= 0) return;
        double original = (double)element.GetValue(OriginalSizeProperty);
        if (double.IsNaN(original))
        {
            original = current;
            element.SetValue(OriginalSizeProperty, original);
        }
        double next = Enabled ? Math.Round(original * 1.25, 1) : original;
        switch (element)
        {
            case TextBlock text: text.FontSize = next; break;
            case Control control: control.FontSize = next; break;
        }
    }
}
