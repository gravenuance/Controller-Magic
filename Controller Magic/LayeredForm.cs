using System.Runtime.InteropServices;

namespace ControllerMagic;

// A click-through window above all others that shows what is drawn on its canvas, each pixel as transparent as it was
// drawn. Nothing is painted the usual way, and Opacity and TransparencyKey must stay unset: Windows
// refuses such a picture on a window that uses them.
internal abstract class LayeredForm : Form
{
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    // Width and height in 96 DPI pixels.
    private readonly int _size;
    private LayeredPicture _picture;
    private bool _refused;

    protected LayeredForm(int size)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        _size = size;
        Size = new Size(size, size);
        _picture = new LayeredPicture(Size);
    }

    // Draw on it in 96 DPI pixels.
    protected Graphics Canvas => _picture.Canvas;

    // The DPI of the screen it is sized for.
    internal int LayoutDpi { get; private set; } = Dpi.Default;

    // Takes the size a screen of that DPI gives it. What was on the canvas is gone, so draw and present anew.
    internal void ScaleTo(int dpi)
    {
        if (dpi == LayoutDpi)
            return;

        int pixels = Dpi.Scale(_size, dpi);
        var picture = new LayeredPicture(new Size(pixels, pixels), dpi);
        _picture.Dispose();
        _picture = picture;
        LayoutDpi = dpi;
        Size = new Size(pixels, pixels);
    }

    // It must never take focus: the app underneath has it.
    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_LAYERED | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    // Windows would resize it for a screen with another scaling, but it has to stay the size of its picture,
    // which only ScaleTo changes.
    protected override bool OnGetDpiScaledSize(int deviceDpiOld, int deviceDpiNew, ref Size desiredSize)
    {
        desiredSize = Size;
        return true;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        e.Cancel = true;
        base.OnDpiChanged(e);
    }

    // Shows what is on the canvas now. Done before the window is shown, its first frame is already the right one.
    protected bool Present(double opacity = 1)
    {
        bool shown = _picture.ShowOn(Handle, opacity);
        // Once, not for every frame.
        if (!shown && !_refused)
            AppLog.Default.Warning($"{GetType().Name}: Windows refused the picture (Win32 error {Marshal.GetLastPInvokeError()})");
        _refused = !shown;
        return shown;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _picture.Dispose();
        base.Dispose(disposing);
    }
}
