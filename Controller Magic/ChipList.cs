namespace ControllerMagic
{
    // Comma-separated text was hard to scan and fiddly to edit; this shows each entry as a
    // removable chip with a trailing text box to add new ones (Enter commits). Adding or removing
    // touches only that one chip, so the add box keeps focus between entries.
    internal sealed class ChipList : FlowLayoutPanel
    {
        private readonly List<string> _items = new();
        private readonly TextBox _addBox;

        public event Action<List<string>>? ItemsChanged;

        public Color ChipBg { get; set; } = Color.FromArgb(0x14, 0x16, 0x1A);
        public Color ChipBorder { get; set; } = Color.FromArgb(0x2C, 0x30, 0x38);
        public Color ChipText { get; set; } = Color.FromArgb(0xE8, 0xEA, 0xED);
        public Color MutedText { get; set; } = Color.FromArgb(0x86, 0x8F, 0xA0);
        public Color FocusColor { get; set; } = Color.FromArgb(0xE8, 0xA3, 0x3D);

        public List<string> GetItems() => new(_items);

        // The DPI of the screen it is laid out for.
        public int LayoutDpi
        {
            get;
            set
            {
                if (field == value)
                    return;
                field = value;

                SuspendLayout();
                SizeForDpi();
                foreach (var chip in Controls.OfType<Chip>())
                    chip.LayoutDpi = value;
                ResumeLayout();
                Invalidate();
            }
        } = Dpi.Default;

        private int Px(int pixels) => Dpi.Scale(pixels, LayoutDpi);

        private void SizeForDpi()
        {
            Padding = new Padding(Px(7));
            _addBox.Width = Px(110);
            _addBox.Margin = new Padding(Px(4), Px(6), Px(3), Px(3));
        }

        public ChipList()
        {
            FlowDirection = FlowDirection.LeftToRight;
            WrapContents = true;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            AccessibleRole = AccessibleRole.Grouping;

            _addBox = new TextBox
            {
                BorderStyle = BorderStyle.None,
                PlaceholderText = "+ add…",
                AccessibleName = "Add entry",
            };
            _addBox.KeyDown += (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                string text = _addBox.Text.Trim();
                if (text.Length > 0)
                {
                    AddItem(text);
                    _addBox.Clear();
                }
            };
            Controls.Add(_addBox);
            SizeForDpi();
        }

        public void ApplyPalette(Color chipBg, Color chipBorder, Color chipText, Color muted, Color fieldBg, Color focus)
        {
            ChipBg = chipBg;
            ChipBorder = chipBorder;
            ChipText = chipText;
            MutedText = muted;
            FocusColor = focus;
            BackColor = fieldBg;
            _addBox.BackColor = fieldBg;
            _addBox.ForeColor = chipText;
        }

        public void SetItems(IEnumerable<string> items)
        {
            ArgumentNullException.ThrowIfNull(items);

            SuspendLayout();
            foreach (var chip in Controls.OfType<Chip>().ToList())
            {
                Controls.Remove(chip);
                chip.Dispose();
            }

            _items.Clear();
            foreach (var item in items)
            {
                _items.Add(item);
                InsertChip(item);
            }
            ResumeLayout();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using var border = new SolidBrush(ChipBorder);
            int line = Px(1);
            e.Graphics.FillRectangle(border, 0, 0, Width, line);
            e.Graphics.FillRectangle(border, 0, Height - line, Width, line);
            e.Graphics.FillRectangle(border, 0, 0, line, Height);
            e.Graphics.FillRectangle(border, Width - line, 0, line, Height);
        }

        internal void AddItem(string item)
        {
            if (_items.Any(i => string.Equals(i, item, StringComparison.OrdinalIgnoreCase)))
                return;

            _items.Add(item);
            InsertChip(item);
            ItemsChanged?.Invoke(GetItems());
        }

        // Chips sit before the add box, in item order.
        private void InsertChip(string item)
        {
            var chip = new Chip(item)
            {
                LayoutDpi = LayoutDpi,
                ChipBg = ChipBg,
                ChipBorder = ChipBorder,
                ChipText = ChipText,
                MutedText = MutedText,
                FocusColor = FocusColor,
            };
            chip.RemoveRequested += RemoveChip;
            // Laid out once it is in place, so a new height is reported with the add box already moved.
            SuspendLayout();
            Controls.Add(chip);
            Controls.SetChildIndex(chip, Controls.GetChildIndex(_addBox));
            ResumeLayout();
        }

        private void RemoveChip(Chip chip)
        {
            int index = Controls.GetChildIndex(chip, throwException: false);
            if (index < 0)
                return;

            bool hadFocus = chip.ContainsFocus;
            _items.RemoveAt(index);
            Controls.Remove(chip);

            // Keyboard removal hands focus to the next chip, or the add box after the last one.
            if (hadFocus)
                Controls[Math.Min(index, Controls.Count - 1)].Focus();

            // The chip is still inside its own click or key handler; dispose once that unwinds.
            if (chip.IsHandleCreated)
                chip.BeginInvoke(chip.Dispose);
            else
                chip.Dispose();

            ItemsChanged?.Invoke(GetItems());
        }
    }
}
