using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Wpf.Ui.Controls;

/// <summary>
/// WPF delivers ContentRendered after pending input, so a user can close a window before its Fluent title bar
/// has finished attaching to the native handle.
/// </summary>
internal static class WindowCloseRaceChecks
{
    public static async Task Run()
    {
        var failures = new List<string>();
        void Capture(object sender, DispatcherUnhandledExceptionEventArgs e) { failures.Add(e.Exception.Message); e.Handled = true; }
        var dispatcher = Dispatcher.CurrentDispatcher;
        dispatcher.UnhandledException += Capture;
        try
        {
            for (int i = 0; i < 10; i++)
            {
                bool rendered = false;
                var window = Build(); window.ContentRendered += (_, _) => rendered = true;
                window.Show(); window.UpdateLayout(); await dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
                Check(!rendered, "The window must close before its first render for this check to be meaningful");
                window.Close();
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            }
            Check(failures.Count == 0, $"Closing a window that is still opening raised {failures.Count} errors: {failures.FirstOrDefault()}");

            var settled = Build(); var ready = new TaskCompletionSource(); settled.ContentRendered += (_, _) => ready.TrySetResult();
            settled.Show(); await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
            settled.WindowState = WindowState.Maximized; settled.WindowState = WindowState.Normal; settled.Close();
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.Background);
            Check(failures.Count == 0, "A fully opened window still attaches its title bar and closes normally");
        }
        finally { dispatcher.UnhandledException -= Capture; }
    }

    private static FluentWindow Build()
    {
        var content = new Grid(); content.Children.Add(new TitleBar { Title = "Close race", Height = 36, VerticalAlignment = VerticalAlignment.Top });
        return new FluentWindow { Width = 320, Height = 200, Left = 40, Top = 40, ShowActivated = false, ShowInTaskbar = false, Content = content };
    }

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
