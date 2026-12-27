using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ControllerMagic.Tests;

// The headless screen is 1920 by 1280 pixels.
public sealed class OverlayTests : IDisposable
{
    private static readonly OverlayFrame NothingSelected = new(KeyboardMode: true, Layer: 0, Sector: -1, Slot: 0);
    private static readonly OverlayFrame OnT = NothingSelected with { Sector = 1 };

    private readonly FakeTimeProvider _clock = new();
    private readonly FakeOverlayScreen _screen = new();
    private readonly string _dir = Directory.CreateTempSubdirectory("cm-overlay-").FullName;
    private OverlayFrame _frame = NothingSelected;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private Task WithWheel(Action<KeyboardWheelWindow> test) =>
        With(() => new KeyboardWheelWindow(_screen, () => _frame, _clock), test);

    private Task WithToast(Action<SoundToast> test) => With(() => new SoundToast(_screen), test);

    private static Task With<T>(Func<T> create, Action<T> test) where T : Window => HeadlessApp.Run(() =>
    {
        var window = create();
        try
        {
            test(window);
        }
        finally
        {
            window.Close();
        }
    });

    private void After(KeyboardWheelWindow wheel, int milliseconds)
    {
        _clock.Advance(TimeSpan.FromMilliseconds(milliseconds));
        wheel.Follow();
    }

    private static Color ColourAt(Window window, int x, int y)
    {
        Dispatcher.UIThread.RunJobs();
        using var picture = window.CaptureRenderedFrame()!;
        using var pixels = picture.Lock();
        int pixel = Marshal.ReadInt32(pixels.Address, y * pixels.RowBytes + x * 4);
        var (first, green, third) = ((byte)pixel, (byte)(pixel >> 8), (byte)(pixel >> 16));
        return pixels.Format == Avalonia.Platform.PixelFormat.Bgra8888
            ? Color.FromRgb(third, green, first)
            : Color.FromRgb(first, green, third);
    }

    private static void AssertClose(Color expected, Color actual)
    {
        Assert.InRange(actual.R, expected.R - 2, expected.R + 2);
        Assert.InRange(actual.G, expected.G - 2, expected.G + 2);
        Assert.InRange(actual.B, expected.B - 2, expected.B + 2);
    }

    private static string Letters(KeyboardWheelWindow wheel) =>
        string.Concat(wheel.GetVisualDescendants().OfType<WheelTile>().Select(tile => tile.Label));

    private static KeyEcho Echo(KeyboardWheelWindow wheel) => wheel.GetVisualDescendants().OfType<KeyEcho>().Single();

    [Fact]
    public Task Wheel_ItsLegendCanBeReadOverAnything() => WithWheel(wheel =>
    {
        wheel.ShowWheel(screenName: null);
        wheel.Background = Brushes.White;

        var behindLegend = ColourAt(wheel, WheelLook.WindowSize / 2 + WheelLook.LegendEdge + 4, WheelLook.WindowSize / 2 + WheelLook.LegendEdge - 10);

        // The background over white.
        double clear = 1 - WheelLook.LegendBackground.A / 255.0;
        byte Over(byte channel) => (byte)Math.Round(channel * (1 - clear) + 255 * clear);
        AssertClose(Color.FromRgb(Over(Palette.Bg.R), Over(Palette.Bg.G), Over(Palette.Bg.B)), behindLegend);
    });

    [Fact]
    public Task Wheel_OpensInTheMiddleOfTheScreen_FloatingAndInFront() => WithWheel(wheel =>
    {
        Assert.Equal([(wheel, false)], _screen.Floated);

        wheel.ShowWheel(null);

        Assert.True(wheel.IsVisible);
        Assert.False(wheel.ShowActivated);
        Assert.Equal(new PixelPoint(660, 340), wheel.Position);
        Assert.Equal([(wheel, true)], _screen.InFront);
    });

    [Fact]
    public Task Wheel_OpenedAgain_ComesBackToTheFront() => WithWheel(wheel =>
    {
        wheel.ShowWheel(null);
        wheel.HideWheel();
        Assert.False(wheel.IsVisible);

        wheel.ShowWheel(null);

        Assert.True(wheel.IsVisible);
        Assert.Equal(2, _screen.InFront.Count);
    });

    [Fact]
    public Task Wheel_ShowsTheKeysOfTheChosenLayer() => WithWheel(wheel =>
    {
        wheel.ShowWheel(null);
        Assert.Equal("ehgqtdyzalwocbiuvnmkspjrfx", Letters(wheel));

        _frame = NothingSelected with { Layer = 1 };
        After(wheel, 16);

        Assert.Equal("1920345678", Letters(wheel));
    });

    [Fact]
    public Task Wheel_LightsTheSelectedKey() => WithWheel(wheel =>
    {
        wheel.ShowWheel(null);
        AssertClose(Color.FromRgb(20, 22, 27), ColourAt(wheel, 187, 201));

        _frame = OnT;
        After(wheel, 60);

        AssertClose(Color.FromRgb(200, 141, 53), ColourAt(wheel, 187, 201));
        AssertClose(Color.FromRgb(20, 22, 27), ColourAt(wheel, 288, 160));
    });

    [Fact]
    public Task TypedLetter_ShowsLargeInTheMiddle_AndFades() => WithWheel(wheel =>
    {
        wheel.ShowWheel(null);
        wheel.EchoKey('g');
        AssertClose(Color.FromRgb(232, 163, 61), ColourAt(wheel, 275, 300));

        After(wheel, 350);
        // Three quarters of it, over black.
        AssertClose(Color.FromRgb(174, 122, 46), ColourAt(wheel, 285, 300));

        After(wheel, 350);
        Assert.False(Echo(wheel).IsVisible);
        AssertClose(Colors.Black, ColourAt(wheel, 285, 300));
    });

    [Fact]
    public Task TypedLetter_FadesTogetherWithItsOutline() => HeadlessApp.Run(() =>
    {
        var echo = new KeyEcho(_clock);
        var window = new Window
        {
            Width = 200, Height = 200, WindowDecorations = WindowDecorations.None, Background = Brushes.White, Content = echo,
        };
        window.Show();
        echo.Start('g');
        _clock.Advance(TimeSpan.FromMilliseconds(350));
        echo.Advance();

        // At the letter's edge, where the outline runs under it: three quarters of it, over white.
        AssertClose(Color.FromRgb(238, 186, 110), ColourAt(window, 78, 100));
        window.Close();
    });

    [Fact]
    public Task TypedLetter_IsGoneWhenTheWheelOpensAgain() => WithWheel(wheel =>
    {
        wheel.EchoKey('g');
        wheel.ShowWheel(null);
        Assert.False(Echo(wheel).IsVisible);

        wheel.EchoKey('g');
        wheel.HideWheel();
        wheel.ShowWheel(null);
        After(wheel, 16);

        Assert.False(Echo(wheel).IsVisible);
    });

    [Fact]
    public Task Toast_ShowsAtTheBottomOfTheScreen_FloatingAndInFront() => WithToast(toast =>
    {
        Assert.Equal([(toast, false)], _screen.Floated);

        toast.ShowMessage(SoundMessage.ForOutput(new SoundOutput("tv", "TV é")), null);

        Assert.True(toast.IsVisible);
        Assert.False(toast.ShowActivated);
        // 48 pixels above the bottom, less the 16 around it for the shadow.
        Assert.Equal(new PixelPoint(613, 1172), toast.Position);
        Assert.Equal([(toast, true)], _screen.InFront);
        Assert.Contains(toast.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "TV é" && text.Opacity == 1);
    });

    [Fact]
    public Task Toast_StaysOneWidthWhileTheVolumeChanges_AndCutsALongName() => WithToast(toast =>
    {
        double WidthOf(SoundMessage message)
        {
            toast.ShowMessage(message, null);
            toast.UpdateLayout();
            return toast.GetVisualDescendants().OfType<Border>().Single(border => border.CornerRadius != default).Bounds.Width;
        }

        double low = WidthOf(SoundMessage.ForVolume(new VolumeLevel(5, false)));
        Assert.Equal(low, WidthOf(SoundMessage.ForVolume(new VolumeLevel(100, true))));
        Assert.True(WidthOf(SoundMessage.ForOutput(new SoundOutput("a", "A"))) < low);
        Assert.InRange(WidthOf(SoundMessage.ForOutput(new SoundOutput("a", new string('a', 500)))), 640, 665);
    });

    [Fact]
    public Task EverySpeaker_HasItsPicture() => HeadlessApp.Run(() =>
        Assert.All(Enum.GetValues<SpeakerIcon>(), icon => Assert.NotNull(Icon.Find(icon.ToString()))));

    [Fact]
    public Task KeyboardMode_OpensAndClosesTheWheel_UntilTheAppStops() => HeadlessApp.Run(() =>
    {
        static void PressLeftStick(ControllerPoller poller)
        {
            poller.ProcessButtons(new PadState { IsConnected = true, Buttons = PadButtons.LeftThumb });
            poller.ProcessButtons(new PadState { IsConnected = true });
            Dispatcher.UIThread.RunJobs();
        }

        var log = new AppLog(Path.Combine(_dir, "app.log"), TimeProvider.System);
        using var store = new SettingsStore(Path.Combine(_dir, "settings.json"), legacyPath: null, TimeProvider.System, log);
        using var poller = LinuxPoller.Create(new UinputDesktopInput(_ => { }, _ => { }), new SoundServer(), new FakeShellExtension(), new PadHiding());
        using var ui = new DesktopUi(
            store.Load(), poller, new Autostart(_dir, "/opt/controller-magic", log), new PadHiding(), _ => { }, _screen, new FakeShellExtension());

        PressLeftStick(poller);
        var wheel = ui.Wheel!;
        Assert.True(wheel.IsVisible);

        // Up, where E is.
        poller.ProcessKeyboardMode(new PadState { IsConnected = true, LeftThumbY = 32767, Buttons = PadButtons.A });
        Dispatcher.UIThread.RunJobs();
        Assert.True(Echo(wheel).IsVisible);

        PressLeftStick(poller);
        Assert.False(wheel.IsVisible);

        // Pressed while the app is already stopping.
        ui.Stop();
        PressLeftStick(poller);
        Assert.False(wheel.IsVisible);

        // Nobody listens any more, so it stays as it was.
        PressLeftStick(poller);
        Assert.True(poller.KeyboardMode);
        log.Flush();
    });
}
