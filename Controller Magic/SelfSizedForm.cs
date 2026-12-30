namespace ControllerMagic;

// A window that sizes itself for the screen it is shown on, before it gets there, so Windows mustn't scale it again.
internal abstract class SelfSizedForm : Form
{
    protected override bool OnGetDpiScaledSize(int deviceDpiOld, int deviceDpiNew, ref Size desiredSize)
    {
        desiredSize = Size;
        return true;
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        e.Cancel = true;
        base.OnDpiChanged(e);
    }
}
