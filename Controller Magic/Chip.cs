using System.Drawing.Drawing2D;

namespace ControllerMagic
{
    // One removable pill in a ChipList. Self-draws its own "x" glyph rather than composing a
    // separate button, so remove-hit-testing is just "did the click land in the glyph rectangle."
    // Also a tab stop: Delete, Backspace, Enter or Space removes it from the keyboard.
    internal sealed class Chip : Control
    {
        public event Action<Chip>? RemoveRequested;

        // Follows the chip's current size and DPI, which can change after construction.
        private Rectangle CloseHit => new(Width - Px(20), Px(3), Px(16), Px(16));

        // The DPI of the screen it is laid out for.
        public int LayoutDpi
        {
            get;
            set
            {
                if (field == value)
                    return;
                field = value;
                SizeForDpi();
                Invalidate();
            }
        } = Dpi.Default;

        private int Px(int pixels) => Dpi.Scale(pixels, LayoutDpi);

        private float Factor => LayoutDpi / (float)Dpi.Default;

        private void SizeForDpi()
        {
            Font = Theme.At(Theme.ChipFont, LayoutDpi);
            Margin = new Padding(Px(3));

            // The desktop DC measures the same as CreateGraphics() without forcing this control's
            // window handle into existence before it's even parented.
            using var g = Graphics.FromHwnd(IntPtr.Zero);
            var textSize = g.MeasureString(Text, Font);
            Size = new Size((int)textSize.Width + Px(9) + Px(22), Px(22));
        }

        public Color ChipBg { get; set; } = Color.FromArgb(0x14, 0x16, 0x1A);
        public Color ChipBorder { get; set; } = Color.FromArgb(0x2C, 0x30, 0x38);
        public Color ChipText { get; set; } = Color.FromArgb(0xE8, 0xEA, 0xED);
        public Color MutedText { get; set; } = Color.FromArgb(0x86, 0x8F, 0xA0);
        public Color FocusColor { get; set; } = Color.FromArgb(0xE8, 0xA3, 0x3D);

        public Chip(string text)
        {
            Text = text;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = $"Remove {text}";
            AccessibleDefaultActionDescription = "Remove";
            SizeForDpi();
        }

        internal static bool IsRemoveKey(Keys key) => key is Keys.Delete or Keys.Back or Keys.Enter or Keys.Space;

        internal void RequestRemove() => RemoveRequested?.Invoke(this);

        protected override bool IsInputKey(Keys keyData) => IsRemoveKey(keyData) || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || !IsRemoveKey(e.KeyData))
                return;

            e.Handled = true;
            e.SuppressKeyPress = true;
            RequestRemove();
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override AccessibleObject CreateAccessibilityInstance() => new ChipAccessibleObject(this);

        // Lets a screen reader's "activate" remove the chip, matching its "Remove <name>" label.
        private sealed class ChipAccessibleObject(Chip owner) : ControlAccessibleObject(owner)
        {
            public override void DoDefaultAction() => owner.RequestRemove();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = ToggleSwitch.RoundedRect(rect, Height / 2f))
            {
                using var bgBrush = new SolidBrush(ChipBg);
                g.FillPath(bgBrush, path);
                using var borderPen = new Pen(Focused ? FocusColor : ChipBorder, (Focused ? 1.5f : 1f) * Factor);
                g.DrawPath(borderPen, path);
            }

            using (var textBrush = new SolidBrush(ChipText))
                g.DrawString(Text, Font, textBrush, Px(9), (Height - Font.Height) / 2f - Factor);

            bool highlight = Focused || CloseHit.Contains(PointToClient(MousePosition));
            if (highlight)
            {
                using var hoverBrush = new SolidBrush(ChipBorder);
                g.FillEllipse(hoverBrush, CloseHit);
            }

            using var xPen = new Pen(highlight ? ChipText : MutedText, 1.3f * Factor);
            int cx = CloseHit.X + CloseHit.Width / 2, cy = CloseHit.Y + CloseHit.Height / 2;
            int arm = Px(3);
            g.DrawLine(xPen, cx - arm, cy - arm, cx + arm, cy + arm);
            g.DrawLine(xPen, cx - arm, cy + arm, cx + arm, cy - arm);
        }

        // Repainted only when the pointer crosses into or out of the close button, not on every move.
        private bool _closeHot;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            SetCloseHot(CloseHit.Contains(e.Location));
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            SetCloseHot(false);
            base.OnMouseLeave(e);
        }

        private void SetCloseHot(bool hot)
        {
            if (hot == _closeHot)
                return;

            _closeHot = hot;
            Cursor = hot ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && CloseHit.Contains(e.Location))
                RequestRemove();
        }
    }
}
