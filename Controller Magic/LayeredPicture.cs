using System.ComponentModel;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ControllerMagic;

// A picture in which every pixel has its own transparency, in the memory Windows shows a layered window from.
internal sealed class LayeredPicture : IDisposable
{
    private const int DIB_RGB_COLORS = 0;
    private const byte AC_SRC_OVER = 0;
    private const byte AC_SRC_ALPHA = 1;
    private const int ULW_ALPHA = 2;

    private readonly Size _size;
    private readonly Bitmap _pixels;
    private nint _dc;
    private nint _section;
    private readonly nint _originalBitmap;

    // Size is in screen pixels; the canvas is drawn on in 96 DPI pixels, scaled to the given DPI.
    public LayeredPicture(Size size, int dpi = Dpi.Default)
    {
        _size = size;
        _dc = CreateCompatibleDC(0);
        if (_dc == 0)
            throw new Win32Exception("CreateCompatibleDC failed");

        // A negative height puts the top row first, as Bitmap has it.
        var header = new BITMAPINFOHEADER
        {
            Size = Marshal.SizeOf<BITMAPINFOHEADER>(), Width = size.Width, Height = -size.Height, Planes = 1, BitCount = 32,
        };
        _section = CreateDIBSection(_dc, header, DIB_RGB_COLORS, out nint bits, 0, 0);
        if (_section == 0)
            throw new Win32Exception("CreateDIBSection failed");

        _originalBitmap = SelectObject(_dc, _section);
        _pixels = new Bitmap(size.Width, size.Height, size.Width * 4, PixelFormat.Format32bppPArgb, bits);
        // Fonts in points would otherwise follow the DPI of the screen the app started on.
        _pixels.SetResolution(Dpi.Default, Dpi.Default);
        Canvas = Graphics.FromImage(_pixels);
        Canvas.ScaleTransform(Dpi.Factor(dpi), Dpi.Factor(dpi));
    }

    // Starts out fully transparent.
    public Graphics Canvas { get; }

    // A copy of what has been drawn so far.
    public Bitmap Snapshot()
    {
        Canvas.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
        return new Bitmap(_pixels);
    }

    // Puts the picture on the window, which works before the window is shown too. False with the reason in
    // GetLastPInvokeError when Windows refuses.
    public bool ShowOn(nint window, double opacity)
    {
        Canvas.Flush(System.Drawing.Drawing2D.FlushIntention.Sync);
        var size = _size;
        var origin = Point.Empty;
        var blend = new BLENDFUNCTION
        {
            BlendOp = AC_SRC_OVER, SourceConstantAlpha = (byte)Math.Round(opacity * 255), AlphaFormat = AC_SRC_ALPHA,
        };
        return UpdateLayeredWindow(window, 0, 0, size, _dc, origin, 0, blend, ULW_ALPHA);
    }

    public void Dispose()
    {
        if (_dc == 0)
            return;

        Canvas.Dispose();
        _pixels.Dispose();
        ReleaseMemory();
        GC.SuppressFinalize(this);
    }

    ~LayeredPicture() => ReleaseMemory();

    // Also after a constructor that failed halfway.
    private void ReleaseMemory()
    {
        if (_dc == 0)
            return;

        if (_section != 0)
        {
            _ = SelectObject(_dc, _originalBitmap);
            _ = DeleteObject(_section);
        }

        _ = DeleteDC(_dc);
        _section = _dc = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateDIBSection(nint dc, in BITMAPINFOHEADER info, int usage, out nint bits, nint file, int offset);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint handle);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint handle);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint dc);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UpdateLayeredWindow(
        nint window, nint screenDc, nint position, in Size size, nint sourceDc, in Point source, int colourKey, in BLENDFUNCTION blend, int flags);
}
