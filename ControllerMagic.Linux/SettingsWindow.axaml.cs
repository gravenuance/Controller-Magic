using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ControllerMagic;

// The Settings window, built once and kept: closing it only hides it, and CloseForGood really closes
// it when the app ends.
internal sealed partial class SettingsWindow : Window
{
    private static readonly TimeSpan StatusInterval = TimeSpan.FromMilliseconds(500);

    private readonly SettingsViewModel _model;
    private readonly AppSettings _settings;
    private readonly DispatcherTimer _statusTimer;
    private bool _closingForGood;

    public SettingsWindow(SettingsViewModel model, AppSettings settings)
    {
        _model = model;
        _settings = settings;
        DataContext = model;
        InitializeComponent();

        _statusTimer = new DispatcherTimer(StatusInterval, DispatcherPriority.Background, (_, _) => _model.RefreshStatus());
        _statusTimer.Stop();

        foreach (InputElement surface in new InputElement[] { TitleBar, StatusRow, PageArea })
            surface.PointerPressed += OnSurfacePressed;
    }

    public void ShowOrActivate()
    {
        if (!IsVisible)
        {
            _model.Refresh();
            FitHeight();
            Show();
            // As a keyboard user would get there, so the ring shows where the arrow keys go.
            Nav.ContainerFromIndex(Nav.SelectedIndex)?.Focus(NavigationMethod.Directional);
            _statusTimer.Start();
        }

        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    public void CloseForGood()
    {
        _closingForGood = true;
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        _statusTimer.Stop();
        _settings.FlushPendingSave();
        if (_closingForGood || e.CloseReason == WindowCloseReason.OSShutdown)
            return;

        e.Cancel = true;
        Hide();
    }

    // As tall as the tallest page, so none scrolls; on a screen too short for that, the page area does.
    private void FitHeight()
    {
        var shown = _model.Pages.Select(page => page.IsShown).ToList();
        foreach (var page in _model.Pages)
            page.IsShown = true;
        SizeToContent = SizeToContent.Height;
        Measure(new Size(Width, double.PositiveInfinity));
        double content = DesiredSize.Height;
        foreach (var (page, isShown) in _model.Pages.Zip(shown))
            page.IsShown = isShown;

        SizeToContent = SizeToContent.Manual;
        double room = Screens.Primary is { } screen ? screen.WorkingArea.Height / screen.Scaling : double.PositiveInfinity;
        Height = Math.Min(content, room);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void OnSurfacePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.Handled && CanDragFrom(e.Source) && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

    // Everything on a page has something else to show: the page, a row or an entry.
    internal static bool CanDragFrom(object? source) => source is StyledElement { DataContext: SettingsViewModel };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        // Enter and Space click the button by themselves.
        else if (e.Key is Key.Delete or Key.Back && e.Source is Button { DataContext: ListEntry } remove)
        {
            e.Handled = true;
            RemoveEntry(remove);
        }

        base.OnKeyDown(e);
    }

    private void OnRemoveClick(object? sender, RoutedEventArgs e) => RemoveEntry((Button)sender!);

    // The focus goes to the next entry, or to the box for a new one after the last.
    private static void RemoveEntry(Button remove)
    {
        if (remove.DataContext is not ListEntry entry || remove.FindAncestorOfType<ItemsControl>() is not { } list)
            return;

        int index = list.Items.IndexOf(entry);
        entry.Remove();
        list.UpdateLayout();
        list.ContainerFromIndex(index)?.GetVisualDescendants().OfType<InputElement>()
            .FirstOrDefault(element => element.Focusable)?.Focus(NavigationMethod.Directional);
    }
}
