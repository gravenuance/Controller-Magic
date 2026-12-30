using System.Runtime.InteropServices;

namespace ControllerMagic;

// Names the chosen sound output or the new volume for a moment, like Windows' own volume popup,
// without taking focus or clicks.
internal sealed class SoundToast : Form
{
    // Segoe MDL2/Fluent icon code points.
    internal const string MutedGlyph = "\uE74F";
    internal const string Volume0Glyph = "\uE992";
    internal const string Volume1Glyph = "\uE993";
    internal const string Volume2Glyph = "\uE994";
    internal const string Volume3Glyph = "\uE995";

    internal static string Glyph(SpeakerIcon icon) => icon switch
    {
        SpeakerIcon.Muted => MutedGlyph,
        SpeakerIcon.NoWaves => Volume0Glyph,
        SpeakerIcon.OneWave => Volume1Glyph,
        SpeakerIcon.TwoWaves => Volume2Glyph,
        SpeakerIcon.ThreeWaves => Volume3Glyph,
        _ => throw new ArgumentOutOfRangeException(nameof(icon), icon, null),
    };

    // Without EndEllipsis: measured against no width, it would shorten the name to its ellipsis.
    private const TextFormatFlags MeasureFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;

    private const TextFormatFlags TextFlags =
        TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int CS_DROPSHADOW = 0x00020000;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, in int value, int size);

    private readonly System.Windows.Forms.Timer _hideTimer;
    private SoundMessage _message;
    private int _dpi = Dpi.Default;

    public SoundToast()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Palette.Surface;
        DoubleBuffered = true;
        AccessibleRole = AccessibleRole.Alert;

        _hideTimer = new System.Windows.Forms.Timer { Interval = (int)ToastLook.ShownFor.TotalMilliseconds };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            cp.ClassStyle |= CS_DROPSHADOW;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Windows 10 has no rounded corners and returns an error, leaving square ones.
        _ = DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND, sizeof(int));
    }

    // Shows it at the bottom of the cursor's screen, restarting the countdown if already shown.
    public void ShowMessage(SoundMessage message)
    {
        var cursor = Cursor.Position;
        Bounds = Arrange(message, Dpi.OfMonitorAt(cursor), Screen.FromPoint(cursor).WorkingArea);

        Invalidate();
        if (!Visible)
            Show();
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    // Takes the message and the DPI of the screen it goes to; returns where on it the popup goes.
    internal Rectangle Arrange(SoundMessage message, int dpi, Rectangle work)
    {
        _message = message;
        _dpi = dpi;
        AccessibleName = message.Text;

        int padding = Px(ToastLook.SidePadding);
        int textWidth = Math.Min(
            Math.Max(MeasureText(message.Text), message.WidestText is { } widest ? MeasureText(widest) : 0),
            Px(ToastLook.MaxTextWidth));
        var size = new Size(padding + GlyphSlotWidth() + Px(ToastLook.IconGap) + textWidth + padding, Px(ToastLook.Height));

        return new Rectangle(
            work.X + (work.Width - size.Width) / 2,
            work.Bottom - Px(ToastLook.BottomMargin) - size.Height,
            size.Width,
            size.Height);
    }

    private int Px(int pixels) => Dpi.Scale(pixels, _dpi);

    private int MeasureText(string text) =>
        TextRenderer.MeasureText(text, Theme.At(Theme.UiFontBold, _dpi), Size.Empty, MeasureFlags).Width;

    // Fits the widest glyph shown, the loudest speaker, so the text never shifts between glyphs.
    private int GlyphSlotWidth() => TextRenderer.MeasureText(Volume3Glyph, Theme.At(Theme.IconFont, _dpi)).Width;

    // Its size is worked out for the screen before it goes there, so Windows mustn't scale it again.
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

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Dpi.DrawBorder(e.Graphics, Size, Palette.Line, _dpi);

        int padding = Px(ToastLook.SidePadding);
        var glyphBounds = new Rectangle(padding, 0, GlyphSlotWidth(), Height);
        TextRenderer.DrawText(e.Graphics, Glyph(_message.Icon), Theme.At(Theme.IconFont, _dpi), glyphBounds, Palette.Accent, TextFlags);

        int textX = glyphBounds.Right + Px(ToastLook.IconGap);
        var textBounds = new Rectangle(textX, 0, Width - padding - textX, Height);
        TextRenderer.DrawText(e.Graphics, _message.Text, Theme.At(Theme.UiFontBold, _dpi), textBounds, Palette.Ink, TextFlags);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _hideTimer.Dispose();
        base.Dispose(disposing);
    }
}
