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

    private readonly LayeredPicture _picture;
    private bool _refused;

    protected LayeredForm(int size)
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(size, size);
        _picture = new LayeredPicture(Size);
    }

    protected Graphics Canvas => _picture.Canvas;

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

    // Windows would resize it for a screen with another scaling, but its picture has a fixed size.
    protected override bool OnGetDpiScaledSize(int deviceDpiOld, int deviceDpiNew, ref Size desiredSize)
    {
        desiredSize = Size;
        return true;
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
