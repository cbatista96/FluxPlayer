using System.Reflection;
using System.Windows;
using Wpf.Ui.Controls;

namespace FluxPlayer.Services;

/// <summary>
/// WPF-UI 3.0.4 hooks a title bar to its window handle from <see cref="Window.ContentRendered"/>. WPF queues
/// that event below pending keyboard and mouse input, so a window closed while it is still opening receives it
/// after its handle is gone and the title bar throws. Detach the pending handler once such a window closes.
/// </summary>
public static class TitleBarCloseGuard
{
    private static readonly MethodInfo? PendingHook = typeof(TitleBar).GetMethod("OnWindowContentRendered",
        BindingFlags.Instance | BindingFlags.NonPublic, [typeof(object), typeof(EventArgs)]);
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(typeof(TitleBar), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (PendingHook == null || sender is not TitleBar bar || Window.GetWindow(bar) is not { } window) return;
        var hook = PendingHook.CreateDelegate<EventHandler>(bar);
        window.Closed += (_, _) => window.ContentRendered -= hook;
    }
}
