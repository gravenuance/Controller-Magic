using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ControllerMagic;

// Names the chosen sound output or the new volume for a moment at the bottom of the cursor's screen.
internal sealed class SoundToast : OverlayWindow
{
    // As wide as the loudest speaker is on Windows.
    private const double IconSlot = 24;

    // Room around the toast for its shadow.
    private const double ShadowMargin = 16;

    private readonly Icon _icon = new() { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Left, Foreground = Tokens.Accent };
    private readonly TextBlock _text = CreateText();
    // Never seen: it only keeps the toast as wide as its text.
    private readonly TextBlock _widest = CreateText();
    private readonly DispatcherTimer _hideTimer = new() { Interval = ToastLook.ShownFor };

    // As wide as the longest text, as the window itself can't be seen: only the toast in it changes size.
    public SoundToast(IOverlayScreen screen) : base(screen, "Controller Magic sound", new Size(
        2 * ToastLook.SidePadding + IconSlot + ToastLook.IconGap + ToastLook.MaxTextWidth + 2 * ShadowMargin,
        ToastLook.Height + 2 * ShadowMargin))
    {
        _widest.Opacity = 0;
        AutomationProperties.SetAccessibilityView(_widest, AccessibilityView.Raw);
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Assertive);

        Content = new Border
        {
            Height = ToastLook.Height,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            // Less the border on the left; more on the right, where Windows' text measuring adds some.
            Padding = new Thickness(ToastLook.SidePadding - 1, 0, ToastLook.SidePadding + 2, 0),
            Background = Tokens.Surface,
            BorderBrush = Tokens.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            BoxShadow = BoxShadows.Parse("0 4 12 0 #60000000"),
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    new Panel { Width = IconSlot, Children = { _icon } },
                    new Panel { Margin = new Thickness(ToastLook.IconGap, 0, 0, 0), Children = { _widest, _text } },
                },
            },
        };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };
    }

    // Restarts the countdown if already shown.
    public void ShowMessage(SoundMessage message, string? screenName)
    {
        _icon.Data = ControllerMagic.Icon.Find(message.Icon.ToString());
        _text.Text = message.Text;
        _widest.Text = message.WidestText;

        ShowOnScreen(screenName, aboveBottom: ToastLook.BottomMargin - ShadowMargin);
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    protected override void OnClosed(EventArgs e)
    {
        _hideTimer.Stop();
        base.OnClosed(e);
    }

    private static TextBlock CreateText() => new()
    {
        FontWeight = FontWeight.SemiBold,
        MaxWidth = ToastLook.MaxTextWidth,
        TextTrimming = TextTrimming.CharacterEllipsis,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Center,
    };
}
