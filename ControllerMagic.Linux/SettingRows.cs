using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ControllerMagic;

// One line of a Settings page. It keeps what it shows, so reading the setting again changes only
// what is different.
internal abstract class RowViewModel(string name) : ObservableObject
{
    public string Name { get; } = name;

    public abstract void Refresh();
}

internal sealed class SliderRow : RowViewModel
{
    private readonly SliderDefinition _definition;
    private readonly AppSettings _settings;
    private int _value;

    public SliderRow(SliderDefinition definition, AppSettings settings)
        : base(definition.Name)
    {
        _definition = definition;
        _settings = settings;
        _value = Saved;
    }

    public int Minimum => _definition.Range.Min;

    public int Maximum => _definition.Range.Max;

    public int Value
    {
        get => _value;
        set
        {
            if (value == _value)
                return;
            _definition.Set(_settings, value);
            _settings.RequestSave();
            Show(value);
        }
    }

    public string Readout => _definition.FormatReadout(_value);

    public Func<double, double>? Curve
    {
        get
        {
            int value = _value;
            return _definition.Curve is { } curve ? t => curve(value, t) : null;
        }
    }

    public double? Gauge => _definition.Gauge?.Invoke(_value);

    private int Saved => _definition.Range.Clamp(_definition.Get(_settings));

    public override void Refresh()
    {
        if (Saved != _value)
            Show(Saved);
    }

    private void Show(int value)
    {
        _value = value;
        OnPropertyChanged(nameof(Value));
        OnPropertyChanged(nameof(Readout));
        OnPropertyChanged(nameof(Curve));
        OnPropertyChanged(nameof(Gauge));
    }
}

internal sealed class ToggleRow : RowViewModel
{
    private readonly Func<bool> _read;
    private readonly Action<bool> _apply;
    private bool _isOn;

    public ToggleRow(string name, Func<bool> read, Action<bool> apply)
        : base(name)
    {
        _read = read;
        _apply = apply;
        _isOn = read();
        IsAvailable = true;
    }

    // One that can't be used, and says why.
    public ToggleRow(string name, string unavailable)
        : this(name, () => false, _ => { })
    {
        IsAvailable = false;
        Status = unavailable;
    }

    public bool IsAvailable { get; }

    public string? Status { get; }

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (!SetProperty(ref _isOn, value))
                return;
            _apply(value);
            // Back to how it was when that didn't work.
            Refresh();
        }
    }

    public override void Refresh() => SetProperty(ref _isOn, _read(), nameof(IsOn));
}

internal sealed class ListRow : RowViewModel
{
    private readonly Func<List<string>> _read;
    private readonly Action<List<string>> _apply;

    public ListRow(string name, Func<List<string>> read, Action<List<string>> apply)
        : base(name)
    {
        _read = read;
        _apply = apply;
        Entries = [.. read().Select(NewEntry), new AddEntry(Add)];
    }

    // The entries, and after them the box that adds one.
    public ObservableCollection<object> Entries { get; }

    private IEnumerable<string> Items => Entries.OfType<ListEntry>().Select(entry => entry.Text);

    public override void Refresh()
    {
        var saved = _read();
        if (Items.SequenceEqual(saved, StringComparer.Ordinal))
            return;

        while (Entries.Count > 1)
            Entries.RemoveAt(0);
        foreach (string item in saved)
            InsertLast(item);
    }

    private ListEntry NewEntry(string text) => new(text, Remove);

    private void InsertLast(string text) => Entries.Insert(Entries.Count - 1, NewEntry(text));

    private void Add(string text)
    {
        if (Items.Contains(text, StringComparer.OrdinalIgnoreCase))
            return;
        InsertLast(text);
        Save();
    }

    private void Remove(ListEntry entry)
    {
        if (Entries.Remove(entry))
            Save();
    }

    private void Save() => _apply([.. Items]);
}

internal sealed class ListEntry(string text, Action<ListEntry> remove)
{
    public string Text { get; } = text;

    public string RemoveLabel => $"Remove {Text}";

    public void Remove() => remove(this);
}

internal sealed partial class AddEntry(Action<string> add) : ObservableObject
{
    [ObservableProperty]
    public partial string? Text { get; set; }

    [RelayCommand]
    private void Add()
    {
        string text = Text?.Trim() ?? "";
        if (text.Length == 0)
            return;
        add(text);
        Text = "";
    }
}
