using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Wpf.Ui.Controls;

namespace FluxPlayer.Windows;

internal static class ToolWindowChrome
{
    /// <summary>A 1080p screen at 200% keeps about 490 units of height once the taskbar is there.</summary>
    public const double SmallScreenHeight = 480;
    private const double TitleHeight = 36;

    public static UIElement Wrap(FluentWindow window, UIElement content)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var title = new TitleBar
        {
            Title = window.Title,
            Height = TitleHeight,
            ShowClose = true,
            ShowMaximize = window.ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip,
            ShowMinimize = window.ResizeMode != ResizeMode.NoResize
        };
        // The page exists from the start, because moving a live layout to another parent interrupts its styles and animations.
        var page = new Grid { Children = { content } };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Content = page };
        Grid.SetRow(scroll, 1); root.Children.Add(title); root.Children.Add(scroll);
        // The window has set its own minimum by now, in XAML or later in its constructor.
        window.SourceInitialized += (_, _) => AllowSmallScreen(window, scroll, page);
        window.Loaded += (_, _) => FitToOwnerScreen(window);
        return root;
    }

    /// <summary>Below the height a layout was designed for, the window keeps that layout and scrolls it instead of refusing to shrink.</summary>
    private static void AllowSmallScreen(Window window, ScrollViewer scroll, Grid page)
    {
        if (window.MinHeight <= SmallScreenHeight) return;
        double designed = window.MinHeight - TitleHeight;
        window.MinHeight = SmallScreenHeight;
        scroll.SizeChanged += (_, e) =>
        {
            bool small = e.NewSize.Height < designed;
            page.Height = small ? designed : double.NaN;
            scroll.VerticalScrollBarVisibility = small ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        };
    }

    // The title bar and the footer have to stay reachable on smaller displays and at increased Windows scaling.
    private static void FitToOwnerScreen(Window window)
    {
        if (window.WindowState != WindowState.Normal) return;
        var reference = window.Owner ?? window;
        var working = System.Windows.Forms.Screen.FromHandle(new WindowInteropHelper(reference).Handle).WorkingArea;
        var transform = PresentationSource.FromVisual(reference)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var area = Rect.Transform(new Rect(working.X, working.Y, working.Width, working.Height), transform);
        window.MinWidth = Math.Min(window.MinWidth, area.Width); window.MinHeight = Math.Min(window.MinHeight, area.Height);
        double width = window.ActualWidth, height = window.ActualHeight;
        if (width > area.Width) window.Width = width = area.Width;
        if (height > area.Height) window.Height = height = area.Height;
        if (double.IsNaN(window.Left) || double.IsNaN(window.Top)) return;
        window.Left = Math.Clamp(window.Left, area.Left, area.Right - width);
        window.Top = Math.Clamp(window.Top, area.Top, area.Bottom - height);
    }
}
