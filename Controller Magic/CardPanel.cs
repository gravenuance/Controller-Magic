using System.Drawing.Drawing2D;

namespace ControllerMagic
{
    // A rounded, bordered, filled group panel - replacing the old flat divider-line sections. A
    // bordered surface reads as one unit before a single label inside it is even read.
    internal sealed class CardPanel : Panel
    {
        public Color BorderColor { get; set; } = Palette.Line;
        public float CornerRadius { get; set; } = 8f;

        public CardPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Palette.Surface;
            AccessibleRole = AccessibleRole.Grouping;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width > 0 && Height > 0)
            {
                using var path = ToggleSwitch.RoundedRect(new Rectangle(0, 0, Width, Height), CornerRadius);
                var old = Region;
                Region = new Region(path);
                old?.Dispose();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // The border thickens with the corners: 1 px at the radius of 8, kept inside the card.
            float width = CornerRadius / 8f;
            int inset = (int)(width / 2);
            var rect = new Rectangle(inset, inset, Width - 1 - 2 * inset, Height - 1 - 2 * inset);
            using var path = ToggleSwitch.RoundedRect(rect, CornerRadius);
            using var pen = new Pen(BorderColor, width);
            g.DrawPath(pen, path);
        }
    }
}
