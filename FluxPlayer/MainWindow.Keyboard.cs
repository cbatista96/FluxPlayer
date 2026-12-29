using FluxPlayer.Controls;
using FluxPlayer.Models;
using FluxPlayer.Services;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace FluxPlayer;

public partial class MainWindow
{
    private readonly KeyboardFocus _keyboardFocus = new();

    private void InitializeKeyboardFocus()
    {
        // A popup is a window of its own, so Tab cannot walk into it from the button that opened it.
        foreach (var popup in new[] { AvSyncPopup, RecentFilesPopup, ToolbarMorePopup })
        {
            IInputElement? opener = null;
            popup.Opened += (_, _) =>
            {
                opener = _keyboardFocus.Navigating ? Keyboard.FocusedElement : null;
                if (opener == null || popup.Child is not FrameworkElement child) return;
                KeyboardNavigation.SetTabNavigation(child, KeyboardNavigationMode.Cycle);
                Dispatcher.BeginInvoke(() => child.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)), DispatcherPriority.Input);
            };
            popup.Closed += (_, _) => { if (_keyboardFocus.Navigating) opener?.Focus(); opener = null; };
        }
    }

    /// <summary>Returns true when the focused control, and not a player shortcut, takes the key.</summary>
    private bool HandleFocusedControlKey(KeyEventArgs e)
    {
        var focused = Keyboard.FocusedElement;
        if (!_keyboardFocus.Owns(e.Key, Keyboard.Modifiers, focused)) return false;
        if (_isFullscreen) ShowChromeNow();

        if (focused is ComboBox { IsDropDownOpen: false } combo && e.Key is (Key.Space or Key.Enter))
        {
            combo.IsDropDownOpen = true;
            e.Handled = true;
        }
        else if (focused is ListBoxItem { DataContext: MediaItem item } row && ReferenceEquals(ItemsControl.ItemsControlFromItemContainer(row), PlaylistBox))
            HandlePlaylistRowKey(row, item, e);
        else if (focused is Button { Name: "RemoveBtn", DataContext: MediaItem removed } && e.Key != Key.Tab)
        {
            if (!e.IsRepeat) RemoveFocusedRow(removed);
            e.Handled = true;
        }
        return true;
    }

    private void HandlePlaylistRowKey(ListBoxItem row, MediaItem item, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Space or Key.Enter:
                _vm.PlayItemCommand.Execute(item);
                break;
            case Key.Delete:
                RemoveFocusedRow(item);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // Row templates are built after the window was translated and named.
    private void RemoveBtn_Loaded(object sender, RoutedEventArgs e)
    {
        Localizer.Apply((DependencyObject)sender);
        AccessibleNames.Apply((DependencyObject)sender);
    }

    private void RemoveFocusedRow(MediaItem item)
    {
        int index = PlaylistBox.Items.IndexOf(item);
        _vm.RemoveFromPlaylistCommand.Execute(item);
        Dispatcher.BeginInvoke(() =>
        {
            if (PlaylistBox.Items.Count == 0) { PlaylistBox.Focus(); return; }
            int next = Math.Clamp(index, 0, PlaylistBox.Items.Count - 1);
            PlaylistBox.ScrollIntoView(PlaylistBox.Items[next]);
            (PlaylistBox.ItemContainerGenerator.ContainerFromIndex(next) as ListBoxItem)?.Focus();
        }, DispatcherPriority.Input);
    }
}
