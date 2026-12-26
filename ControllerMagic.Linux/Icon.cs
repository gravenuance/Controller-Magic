using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace ControllerMagic;

// One of the icons in Assets/Icons.axaml, in the text's colour unless given another.
internal sealed class Icon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = TextElement.ForegroundProperty.AddOwner<Icon>();

    public static readonly FuncValueConverter<SettingsPage, Geometry?> OfPage = new(page => Find(page.ToString()));

    // The square the icons are drawn in.
    private const double DrawnSize = 20;

    static Icon() => AffectsRender<Icon>(DataProperty, ForegroundProperty);

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public static Geometry? Find(string name) =>
        Application.Current is { } app && app.TryGetResource($"Icon{name}", null, out object? icon) ? icon as Geometry : null;

    // For the tray menu, which the desktop draws itself.
    public static Bitmap ToBitmap(string name, IBrush brush, int pixels)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(pixels, pixels));
        DrawOn(bitmap, Find(name), brush);
        return bitmap;
    }

    public override void Render(DrawingContext context) => Draw(context, Data, Foreground, Bounds.Width);

    private static void DrawOn(RenderTargetBitmap bitmap, Geometry? icon, IBrush brush)
    {
        using var context = bitmap.CreateDrawingContext();
        Draw(context, icon, brush, bitmap.Size.Width);
    }

    private static void Draw(DrawingContext context, Geometry? icon, IBrush? brush, double size)
    {
        if (icon is null)
            return;
        using (context.PushTransform(Matrix.CreateScale(size / DrawnSize, size / DrawnSize)))
            context.DrawGeometry(brush, null, icon);
    }
}
