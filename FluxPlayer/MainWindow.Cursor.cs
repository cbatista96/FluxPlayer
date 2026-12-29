using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace FluxPlayer;

public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool ClipCursor(ref NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool ClipCursor(IntPtr rect);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);

    private void ApplyFullscreenCursorLock()
    {
        if (!_isFullscreen || !_runtimeSettings.RestrictFullscreenCursor || !IsActive)
        {
            ReleaseFullscreenCursorLock();
            return;
        }
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var rect)) return;
        ClipCursor(ref rect);
    }

    private static void ReleaseFullscreenCursorLock() => ClipCursor(IntPtr.Zero);
}
