using System.Drawing.Drawing2D;

namespace ControllerMagic;

// The letter just typed, faded as a whole window: the keyboard overlay's colour key can't show
// partial transparency, so fading inside it would only darken the letter, not let the desktop through.
internal sealed class KeyEchoForm : Form
{
    // Pure black is the colour key, so the outline is the nearest colour that still shows.
    private static readonly Color OutlineColor = Color.FromArgb(1, 1, 1);

    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private readonly KeyEchoAnimation _animation;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly FontFamily _fontFamily = new("Segoe UI");
    private readonly SolidBrush _fill = new(Palette.Accent);
    private readonly Pen _outline = new(OutlineColor, WheelLook.EchoOutline) { LineJoin = LineJoin.Round };
    private readonly StringFormat _centred = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
    // The letter's outline at full size, built once per echo; each frame only scales it.
    private GraphicsPath? _path;
    private double _scale = 1;

    public KeyEchoForm(TimeProvider clock)
    {
        _animation = new KeyEchoAnimation(clock);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.Black;
        TransparencyKey = Color.Black;
        DoubleBuffered = true;
        Size = new Size(WheelLook.EchoSize, WheelLook.EchoSize);

        // Runs only while a letter is fading.
        _timer = new System.Windows.Forms.Timer { Interval = 16 };
        _timer.Tick += (_, _) => ApplyFrame();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    // Restarts the fade with this letter, centred on the given point.
    public void Echo(char letter, Point centre)
    {
        _path?.Dispose();
        _path = new GraphicsPath();
        _path.AddString(char.ToUpperInvariant(letter).ToString(), _fontFamily, (int)FontStyle.Bold, WheelLook.EchoLetterSize, ClientRectangle, _centred);
        Location = new Point(centre.X - Width / 2, centre.Y - Height / 2);
        _animation.Start();

        if (!Visible)
        {
            // Fully transparent until the first frame, so DWM's placeholder frame for a new window never shows.
            Opacity = 0;
            Show();
        }

        _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
        Hide();
    }

    private void ApplyFrame()
    {
        if (_animation.Current() is not { } frame)
        {
            Stop();
            return;
        }

        Opacity = frame.Opacity;
        _scale = frame.Scale;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_path is null)
            return;

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // Scaled about the middle, with the pen scaled back so the outline keeps its width.
        float scale = (float)_scale;
        g.TranslateTransform(ClientSize.Width / 2f, ClientSize.Height / 2f);
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(-ClientSize.Width / 2f, -ClientSize.Height / 2f);
        _outline.ResetTransform();
        _outline.ScaleTransform(1 / scale, 1 / scale);

        g.DrawPath(_outline, _path);
        g.FillPath(_fill, _path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _path?.Dispose();
            _fontFamily.Dispose();
            _fill.Dispose();
            _outline.Dispose();
            _centred.Dispose();
        }

        base.Dispose(disposing);
    }
}
