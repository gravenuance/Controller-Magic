using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace ControllerMagic;

// The Settings window's slider, drawn like the Windows version's. Not Avalonia's own, which corrects
// its value to a range that isn't bound yet and so could write a wrong value back to the setting.
internal sealed class ValueSlider : Control
{
    public static readonly StyledProperty<int> MinimumProperty = AvaloniaProperty.Register<ValueSlider, int>(nameof(Minimum));
    public static readonly StyledProperty<int> MaximumProperty = AvaloniaProperty.Register<ValueSlider, int>(nameof(Maximum), 100);
    public static readonly StyledProperty<int> ValueProperty =
        AvaloniaProperty.Register<ValueSlider, int>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);

    private const double ThumbRadius = 7;

    private static readonly ImmutablePen TrackPen = new(Tokens.Surface2, 4, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen TrackEdgePen = new(Tokens.Line);
    private static readonly ImmutablePen FillPen = new(Tokens.Accent, 4, lineCap: PenLineCap.Round);
    private static readonly ImmutablePen ThumbPen = new(Tokens.Bg, 2);
    private static readonly ImmutableSolidColorBrush Glow = new(Tokens.WithAlpha(Palette.Accent, 55));

    static ValueSlider()
    {
        AffectsRender<ValueSlider>(MinimumProperty, MaximumProperty, ValueProperty, IsFocusedProperty);
        FocusableProperty.OverrideDefaultValue<ValueSlider>(true);
    }

    public ValueSlider()
    {
        Height = 20;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public int Minimum
    {
        get => GetValue(MinimumProperty);
        set => SetValue(MinimumProperty, value);
    }

    public int Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public int Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private int KeyStep => Math.Max(1, (Maximum - Minimum) / 100);

    private void SetByUser(int value) => SetCurrentValue(ValueProperty, Math.Clamp(value, Minimum, Maximum));

    private void SetFromPointer(double x)
    {
        double usable = Bounds.Width - ThumbRadius * 2;
        double t = usable <= 0 ? 0 : Math.Clamp((x - ThumbRadius) / usable, 0, 1);
        SetByUser(Minimum + (int)Math.Round(t * (Maximum - Minimum)));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        Focus(NavigationMethod.Pointer);
        e.Pointer.Capture(this);
        SetFromPointer(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (ReferenceEquals(e.Pointer.Captured, this))
            SetFromPointer(e.GetPosition(this).X);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        e.Pointer.Capture(null);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int direction = e.Key switch
        {
            Key.Left or Key.Down => -1,
            Key.Right or Key.Up => 1,
            _ => 0,
        };
        if (direction != 0)
        {
            SetByUser(Value + direction * KeyStep);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    public override void Render(DrawingContext context)
    {
        double usable = Bounds.Width - ThumbRadius * 2;
        double t = Maximum > Minimum ? Math.Clamp((double)(Value - Minimum) / (Maximum - Minimum), 0, 1) : 0;
        double middle = Bounds.Height / 2;
        var thumb = new Point(ThumbRadius + t * usable, middle);
        var left = new Point(ThumbRadius, middle);
        var right = new Point(Bounds.Width - ThumbRadius, middle);
        var edge = new Vector(0, -2);

        // The whole control takes clicks, not only what is drawn on.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        context.DrawLine(TrackPen, left, right);
        context.DrawLine(TrackEdgePen, left + edge, right + edge);
        context.DrawLine(FillPen, left, thumb);
        if (IsFocused)
            context.DrawEllipse(Glow, null, thumb, ThumbRadius + 3, ThumbRadius + 3);
        context.DrawEllipse(Tokens.Accent, null, thumb, ThumbRadius, ThumbRadius);
        context.DrawEllipse(null, ThumbPen, thumb, ThumbRadius - 1, ThumbRadius - 1);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ValueProperty && ControlAutomationPeer.FromElement(this) is { } peer)
        {
            var (before, after) = change.GetOldAndNewValue<int>();
            peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, (double)before, (double)after);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SliderPeer(this);

    private sealed class SliderPeer(ValueSlider owner) : ControlAutomationPeer(owner), IRangeValueProvider
    {
        public bool IsReadOnly => false;

        public double Minimum => owner.Minimum;

        public double Maximum => owner.Maximum;

        public double Value => owner.Value;

        public double SmallChange => owner.KeyStep;

        public double LargeChange => owner.KeyStep;

        public void SetValue(double value) => owner.SetByUser((int)Math.Round(value));

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
    }
}
