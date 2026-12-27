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
        _message = message;
        AccessibleName = message.Text;

        int padding = LogicalToDeviceUnits(ToastLook.SidePadding);
        int glyphWidth = GlyphSlotWidth();
        int textWidth = Math.Min(
            Math.Max(MeasureText(message.Text), message.WidestText is { } widest ? MeasureText(widest) : 0),
            LogicalToDeviceUnits(ToastLook.MaxTextWidth));
        var size = new Size(padding + glyphWidth + LogicalToDeviceUnits(ToastLook.IconGap) + textWidth + padding, LogicalToDeviceUnits(ToastLook.Height));

        var work = Screen.FromPoint(Cursor.Position).WorkingArea;
        Bounds = new Rectangle(
            work.X + (work.Width - size.Width) / 2,
            work.Bottom - LogicalToDeviceUnits(ToastLook.BottomMargin) - size.Height,
            size.Width,
            size.Height);

        Invalidate();
        if (!Visible)
            Show();
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private static int MeasureText(string text) =>
        TextRenderer.MeasureText(text, Theme.UiFontBold, Size.Empty, MeasureFlags).Width;

    // Fits the widest glyph shown, the loudest speaker, so the text never shifts between glyphs.
    private static int GlyphSlotWidth() => TextRenderer.MeasureText(Volume3Glyph, Theme.IconFont).Width;

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (var pen = new Pen(Palette.Line))
            e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

        int padding = LogicalToDeviceUnits(ToastLook.SidePadding);
        var glyphBounds = new Rectangle(padding, 0, GlyphSlotWidth(), Height);
        TextRenderer.DrawText(e.Graphics, Glyph(_message.Icon), Theme.IconFont, glyphBounds, Palette.Accent, TextFlags);

        int textX = glyphBounds.Right + LogicalToDeviceUnits(ToastLook.IconGap);
        var textBounds = new Rectangle(textX, 0, Width - padding - textX, Height);
        TextRenderer.DrawText(e.Graphics, _message.Text, Theme.UiFontBold, textBounds, Palette.Ink, TextFlags);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _hideTimer.Dispose();
        base.Dispose(disposing);
    }
}
