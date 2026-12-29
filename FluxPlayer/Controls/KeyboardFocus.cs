using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace FluxPlayer.Controls;

/// <summary>
/// Player windows give single keys such as Space and the arrows to playback. Once the user moves with Tab, the focused control
/// gets the keys that operate it; a mouse press gives them back, so clicking a button never changes what Space does.
/// </summary>
public sealed class KeyboardFocus
{
    public bool Navigating { get; private set; }

    public void Mouse() => Navigating = false;

    /// <summary>Call first for each key. Returns true when the key moves the focus or operates the focused control.</summary>
    public bool Owns(Key key, ModifierKeys modifiers, IInputElement? focused)
    {
        if (key == Key.Tab && (modifiers & ~ModifierKeys.Shift) == 0) return Navigating = true;
        return Navigating && modifiers == ModifierKeys.None && Operates(key, focused);
    }

    /// <summary>Leaves the controls, for example when they fade out over video.</summary>
    public void Release(Window window, DependencyObject controls)
    {
        if (!Navigating || Keyboard.FocusedElement is not DependencyObject focused || !IsInside(focused, controls)) return;
        Navigating = false;
        // A window gives the focus back to the control it remembers, so it has to forget it first.
        FocusManager.SetFocusedElement(window, null);
        System.Windows.Input.Keyboard.Focus(window);
    }

    public static bool Operates(Key key, IInputElement? focused) => focused switch
    {
        ButtonBase => key is Key.Space or Key.Enter,
        ComboBox => key is Key.Space or Key.Enter or Key.Up or Key.Down or Key.Home or Key.End,
        // The arrows already seek, with the step chosen in the settings.
        Slider { Name: "SeekBar" or "FsSeekBar" } => false,
        Slider => IsMove(key),
        ListBoxItem => IsMove(key) || key is Key.Space or Key.Enter or Key.Delete,
        _ => false
    };

    private static bool IsMove(Key key) => key is Key.Up or Key.Down or Key.Left or Key.Right or Key.Home or Key.End or Key.PageUp or Key.PageDown;

    private static bool IsInside(DependencyObject element, DependencyObject container)
    {
        for (DependencyObject? node = element; node != null; node = node is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (ReferenceEquals(node, container)) return true;
        return false;
    }
}
