using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace ControllerMagic;

// What an overlay needs from the screen that Avalonia has no way to ask for.
internal interface IOverlayScreen : IDisposable
{
    // On Wayland, only as fresh as the last time the cursor was over an X11 window.
    PixelPoint CursorPosition { get; }

    // Before the window is first shown: the desktop leaves it where it is put, above every other and
    // without the focus, and clicks go to what is under it.
    void Float(Window window);

    void BringToFront(Window window);
}

// Over a connection of its own, as Avalonia doesn't share its. UI thread only.
internal sealed class X11OverlayScreen : IOverlayScreen
{
    private const string X11 = "libX11.so.6";
    private const string Xext = "libXext.so.6";

    private const nuint OverrideRedirectAttribute = 1 << 9;
    private const int InputShape = 2;
    private const int ReplaceShape = 0;

    private readonly Display _display;

    public X11OverlayScreen()
    {
        _display = XOpenDisplay(0);
        if (_display.IsInvalid)
            throw new InvalidOperationException("couldn't connect to the screen");
    }

    public PixelPoint CursorPosition
    {
        get
        {
            _ = XQueryPointer(_display, XDefaultRootWindow(_display), out _, out _, out int x, out int y, out _, out _, out _);
            return new PixelPoint(x, y);
        }
    }

    public void Float(Window window)
    {
        nuint id = IdOf(window);
        var attributes = new WindowAttributes { OverrideRedirect = 1 };
        _ = XChangeWindowAttributes(_display, id, OverrideRedirectAttribute, in attributes);
        // No part of the window takes the mouse.
        XShapeCombineRectangles(_display, id, InputShape, 0, 0, 0, 0, ReplaceShape, 0);
        _ = XFlush(_display);
    }

    public void BringToFront(Window window)
    {
        _ = XRaiseWindow(_display, IdOf(window));
        _ = XFlush(_display);
    }

    public void Dispose() => _display.Dispose();

    // The server knows the window by now, whichever connection it reads first: Avalonia asks it for the
    // window's frame while creating the window, and waits for the answer.
    private static nuint IdOf(Window window) =>
        window.TryGetPlatformHandle() is { HandleDescriptor: "XID", Handle: var id }
            ? (nuint)id
            : throw new InvalidOperationException("not an X11 window");

    private sealed class Display() : SafeHandle(0, ownsHandle: true)
    {
        public override bool IsInvalid => handle == 0;

        protected override bool ReleaseHandle()
        {
            _ = XCloseDisplay(handle);
            return true;
        }
    }

    // Xlib's XSetWindowAttributes, whose other fields stay as they are.
    [StructLayout(LayoutKind.Explicit, Size = 112)]
    private struct WindowAttributes
    {
        [FieldOffset(88)]
        public int OverrideRedirect;
    }

    [DllImport(X11)]
    private static extern Display XOpenDisplay(nint name);

    [DllImport(X11)]
    private static extern int XCloseDisplay(nint display);

    [DllImport(X11)]
    private static extern nuint XDefaultRootWindow(Display display);

    [DllImport(X11)]
    private static extern int XQueryPointer(
        Display display, nuint window, out nuint root, out nuint child, out int rootX, out int rootY, out int x, out int y, out uint buttons);

    [DllImport(X11)]
    private static extern int XChangeWindowAttributes(Display display, nuint window, nuint which, in WindowAttributes attributes);

    [DllImport(X11)]
    private static extern int XRaiseWindow(Display display, nuint window);

    [DllImport(X11)]
    private static extern int XFlush(Display display);

    [DllImport(Xext)]
    private static extern void XShapeCombineRectangles(
        Display display, nuint window, int kind, int x, int y, nint rectangles, int count, int operation, int ordering);
}
