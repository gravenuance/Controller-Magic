using System.Drawing.Drawing2D;

namespace ControllerMagic;

// The letter just typed, large in the middle of the keyboard wheel. A window of its own, as it fades as a whole.
internal sealed class KeyEchoForm : LayeredForm
{
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private readonly KeyEchoAnimation _animation;
    private readonly System.Windows.Forms.Timer _timer;
    private readonly FontFamily _fontFamily = new("Segoe UI");
    private readonly SolidBrush _fill = new(Palette.Accent);
    private readonly Pen _outline = new(Color.Black, WheelLook.EchoOutline) { LineJoin = LineJoin.Round };
    private readonly StringFormat _centred = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
    // The letter's outline at full size, built once per echo; each frame only scales it.
    private GraphicsPath? _path;

    public KeyEchoForm(TimeProvider clock) : base(WheelLook.EchoSize)
    {
        _animation = new KeyEchoAnimation(clock);

        // Runs only while a letter is fading.
        _timer = new System.Windows.Forms.Timer { Interval = 16 };
        _timer.Tick += (_, _) => ApplyFrame();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    // Restarts the fade with this letter, centred on the given point.
    public void Echo(char letter, Point centre)
    {
        _path?.Dispose();
        _path = new GraphicsPath();
        _path.AddString(char.ToUpperInvariant(letter).ToString(), _fontFamily, (int)FontStyle.Bold, WheelLook.EchoLetterSize,
            new Rectangle(0, 0, WheelLook.EchoSize, WheelLook.EchoSize), _centred);
        Location = new Point(centre.X - Width / 2, centre.Y - Height / 2);
        _animation.Start();

        ApplyFrame();
        if (!Visible)
            Show();
        _timer.Start();
    }

    public void Stop()
    {
        _timer.Stop();
        Hide();
    }

    // The timer's tick.
    internal void ApplyFrame()
    {
        if (_animation.Current() is not { } frame)
        {
            Stop();
            return;
        }

        Draw((float)frame.Scale);
        Present(frame.Opacity);
    }

    private void Draw(float scale)
    {
        if (_path is null)
            return;

        var g = Canvas;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        // Scaled about the middle, with the pen scaled back so the outline keeps its width. On top of the canvas's
        // own scaling for the screen, which the restore leaves in place.
        const float middle = WheelLook.EchoSize / 2f;
        var unscaled = g.Save();
        g.TranslateTransform(middle, middle);
        g.ScaleTransform(scale, scale);
        g.TranslateTransform(-middle, -middle);
        _outline.ResetTransform();
        _outline.ScaleTransform(1 / scale, 1 / scale);

        g.DrawPath(_outline, _path);
        g.FillPath(_fill, _path);
        g.Restore(unscaled);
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
