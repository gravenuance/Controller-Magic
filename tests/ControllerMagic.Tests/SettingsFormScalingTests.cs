using System.Runtime.InteropServices;
using System.Windows.Forms;
using Xunit;

namespace ControllerMagic.Tests;

// The window is sent what Windows sends when it moves to a screen with another scale.
[Collection("AppSettings")]
public sealed class SettingsFormScalingTests
{
    private const int WM_DPICHANGED = 0x02E0;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, ref RECT suggested);

    private static void MoveToAScreenAt(Form form, int dpi)
    {
        var suggested = new RECT { Right = form.Width * dpi / 96, Bottom = form.Height * dpi / 96 };
        _ = SendMessage(form.Handle, WM_DPICHANGED, (dpi << 16) | dpi, ref suggested);
    }

    private static List<Control> Descendants(Control root)
    {
        var found = new List<Control>();
        foreach (Control child in root.Controls)
        {
            found.Add(child);
            found.AddRange(Descendants(child));
        }
        return found;
    }

    // GDI's size for the font, in pixels.
    private static float PixelSize(Font font) => font.Unit == GraphicsUnit.Pixel ? font.Size : font.SizeInPoints * 96 / 72;

    private static SettingsForm Create(ControllerPoller poller)
    {
        var form = new SettingsForm(poller) { WorkArea = () => new Rectangle(0, 0, 3840, 2160) };
        form.FitBody();
        return form;
    }

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void EverythingScalesWithTheScreen_AndNothingIsCutOffOrOverlaps(int dpi)
    {
        using var poller = WindowsPoller.Create();
        using var form = Create(poller);
        var all = Descendants(form);
        var at96 = all.ToDictionary(control => control, control => (control.Bounds, Font: PixelSize(control.Font)));
        float scale = dpi / 96f;

        // By way of another scale, so that going back to 100% is a change too.
        MoveToAScreenAt(form, dpi == 96 ? 192 : 96 + 1);
        MoveToAScreenAt(form, dpi);

        var problems = new List<string>();
        foreach (var control in all)
        {
            var (before, font) = at96[control];
            string name = $"{control.GetType().Name} '{control.Text}{control.AccessibleName}' in {control.Parent?.GetType().Name}";
            if (MathF.Abs(PixelSize(control.Font) - font * scale) > 0.1f)
                problems.Add($"{name}: font {PixelSize(control.Font)} px, not {font * scale}");

            // Text is measured, so a size made from it is only near the scaled one.
            float slack = 2 + 0.08f * scale * before.Width;
            var bounds = control.Bounds;
            if (MathF.Abs(bounds.Left - before.Left * scale) > slack || MathF.Abs(bounds.Top - before.Top * scale) > slack
                || MathF.Abs(bounds.Width - before.Width * scale) > slack || MathF.Abs(bounds.Height - before.Height * scale) > 2 + 0.08f * scale * before.Height)
            {
                problems.Add($"{name}: {bounds}, at 100% {before}");
            }

            if (control.Parent is { } parent && control is not CardPanel
                && !new Rectangle(Point.Empty, parent.ClientSize).Contains(bounds))
            {
                problems.Add($"{name}: {bounds} is cut off by {parent.ClientSize}");
            }

            if (control is Label { AutoSize: false, AutoEllipsis: false, TextAlign: ContentAlignment.MiddleRight } readout
                && TextRenderer.MeasureText(readout.Text, readout.Font).Width > readout.Width)
            {
                problems.Add($"{name}: text is wider than {readout.Width}");
            }

            foreach (Control sibling in control.Parent?.Controls.Cast<Control>() ?? [])
            {
                // A list's name has always reached 2 px into the top of its box.
                bool nameOnItsList = (control, sibling) is (Label, ChipList) or (ChipList, Label)
                    && Rectangle.Intersect(sibling.Bounds, bounds).Height <= Math.Ceiling(2 * scale);
                if (sibling != control && sibling is not CardPanel && !nameOnItsList && sibling.Bounds.IntersectsWith(bounds))
                    problems.Add($"{name}: overlaps {sibling.GetType().Name} '{sibling.Text}' {sibling.Bounds}");
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.InRange(form.ClientSize.Width, 684 * scale - 1, 684 * scale + 1);
        var nav = Assert.Single(all.OfType<NavList>());
        Assert.InRange(nav.Width, 192 * scale - 1, 192 * scale + 1);
        Assert.Equal(all.OfType<CardPanel>().Max(card => card.Height) + (int)Math.Round(16 * scale) * 2, nav.Height, tolerance: 1);
        using var bold = new Font(Theme.UiFontBold.FontFamily, Theme.UiFontBold.SizeInPoints * dpi / 72, GraphicsUnit.Pixel);
        foreach (var page in Enum.GetValues<SettingsPage>())
        {
            int needed = TextRenderer.MeasureText(SettingsPages.Title(page), bold, Size.Empty, TextFormatFlags.NoPadding).Width;
            Assert.True(nav.TextBounds((int)page).Width >= needed, $"'{SettingsPages.Title(page)}' is cut: {needed} px in {nav.TextBounds((int)page)}");
        }
    }

    // A window taller than its screen scrolls its page instead, at any scale.
    [Fact]
    public void OnAShortScreen_TheScaledPageScrolls()
    {
        using var poller = WindowsPoller.Create();
        using var form = Create(poller);
        form.WorkArea = () => new Rectangle(0, 0, 1920, 500);

        MoveToAScreenAt(form, 192);

        Assert.InRange(form.Height, 1, 500);
        Assert.True(Assert.Single(Descendants(form).OfType<NavList>().Select(nav => nav.Parent!.Controls.OfType<Panel>().Last())).AutoScroll);
    }

    // Reproduces B204: when a tall list makes the 200% window taller than Windows' max track height,
    // Height is clamped below ClientSize.Height, so returning to 100% passed a negative chromeHeight.
    [Fact]
    public void ScalingDown_AfterTallWindowExceededOsMaxHeight_DoesNotThrow()
    {
        var saved = AppSettings.Instance.WatchedProcessNames;
        try
        {
            using var poller = WindowsPoller.Create();
            using var form = Create(poller);
            var watched = Descendants(form).OfType<ChipList>().First();
            for (int i = 0; i < 30; i++)
                watched.AddItem($"some-long-process-name-{i}");
            form.FitBody();

            MoveToAScreenAt(form, 192);
            MoveToAScreenAt(form, 96);

            var nav = Assert.Single(Descendants(form).OfType<NavList>());
            Assert.Equal(nav.Bottom, form.ClientSize.Height);
        }
        finally
        {
            AppSettings.Instance.WatchedProcessNames = saved;
        }
    }

    [Fact]
    public void DpiChange_WhileMinimized_ScalesAndFitsAfterRestore()
    {
        using var poller = WindowsPoller.Create();
        using var form = Create(poller);
        form.Opacity = 0;
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-20000, -20000);
        form.IsStartupEnabled = _ => Task.FromResult(AppSettings.Instance.RunAtStartup);
        form.DetectDriverStatus = _ => Task.FromResult(new DriverStatus(HidHideInstalled: true, NetworkAvailable: true));
        form.Show();
        form.WindowState = FormWindowState.Minimized;

        MoveToAScreenAt(form, 144);
        form.WindowState = FormWindowState.Normal;

        var nav = Assert.Single(Descendants(form).OfType<NavList>());
        Assert.Equal(Dpi.Scale(684, 144), form.ClientSize.Width);
        Assert.Equal(nav.Bottom, form.ClientSize.Height);
    }
}
