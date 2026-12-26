using Avalonia;
using Avalonia.Markup.Xaml;

namespace ControllerMagic;

internal sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);
}
