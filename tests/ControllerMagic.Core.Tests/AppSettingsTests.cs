using System.Text.Json;
using ControllerMagic;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace ControllerMagic.Tests;

public sealed class AppSettingsTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-03-04T05:06:07Z", System.Globalization.CultureInfo.InvariantCulture);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"cm-settings-{Guid.NewGuid():N}");
    private readonly FakeTimeProvider _clock = new(Now);

    public AppSettingsTests() => Directory.CreateDirectory(_dir);

    private readonly List<SettingsStore> _stores = [];

    public void Dispose()
    {
        foreach (var store in _stores)
            store.Dispose();
        // The log is written in the background; a write landing mid-delete would fail or recreate the folder.
        Log.Flush();
        Directory.Delete(_dir, recursive: true);
    }

    private AppLog? _log;

    private AppLog Log => _log ??= new AppLog(Path.Combine(_dir, "app.log"), _clock);

    private string SettingsPath => Path.Combine(_dir, "settings.json");
    private string LegacyPath => Path.Combine(_dir, "legacy", "settings.json");
    private string BadBackupPath => SettingsPath + ".bad-20260304050607";

    private SettingsStore CreateStore()
    {
        var store = new SettingsStore(SettingsPath, LegacyPath, _clock, Log);
        _stores.Add(store);
        return store;
    }

    private void WriteSettings(string json) => File.WriteAllText(SettingsPath, json);

    private static JsonElement ReadJson(string path) => JsonElement.Parse(File.ReadAllText(path));

    // Regression: Instance loaded before the ranges were initialised, so every range read as 0..0.
    [Fact]
    public void Instance_KeepsSavedInRangeValues()
    {
        var settings = AppSettings.Instance;

        Assert.Equal(TestEnvironment.StickDeadZone, settings.StickDeadZone);
        Assert.Equal(TestEnvironment.ScrollDeadZone, settings.ScrollDeadZone);
        Assert.Equal(TestEnvironment.KeyboardDeadZone, settings.KeyboardDeadZone);
        Assert.Equal(TestEnvironment.TouchpadSpeed, settings.TouchpadSpeed);
    }

    [Fact]
    public void Load_NoFile_ReturnsDefaultsWithoutWriting()
    {
        var settings = CreateStore().Load();

        Assert.Equal(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        Assert.Equal(4000, settings.StickDeadZone);
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void Load_FileFromBeforeTaskbarFollowing_TurnsItOn()
    {
        WriteSettings($$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion}}, "StickDeadZone": 1234}""");

        var settings = CreateStore().Load();

        Assert.True(settings.TaskbarAppsFollowCursor);
    }

    [Fact]
    public void Load_TaskbarFollowingTurnedOff_StaysOff()
    {
        WriteSettings($$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion}}, "TaskbarAppsFollowCursor": false}""");

        var settings = CreateStore().Load();

        Assert.False(settings.TaskbarAppsFollowCursor);
    }

    [Fact]
    public void Load_CurrentFile_KeepsFieldsAndLeavesFileAlone()
    {
        string json = $$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion}}, "StickDeadZone": 1234, "WatchedProcessNames": ["notepad"]}""";
        WriteSettings(json);

        var settings = CreateStore().Load();

        Assert.Equal(1234, settings.StickDeadZone);
        Assert.Equal(["notepad"], settings.WatchedProcessNames);
        Assert.Equal(json, File.ReadAllText(SettingsPath));
        Assert.Single(Directory.GetFiles(_dir), SettingsPath);
    }

    [Fact]
    public void Load_CorruptJson_BacksUpFileBeforeFallingBackToDefaults()
    {
        const string corrupt = "{ this is not valid json";
        WriteSettings(corrupt);

        var settings = CreateStore().Load();

        Assert.Equal(4000, settings.StickDeadZone);
        Assert.Equal(corrupt, File.ReadAllText(BadBackupPath));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"SchemaVersion": "one"}""")]
    [InlineData("""{"SchemaVersion": -1}""")]
    [InlineData("""{"StickDeadZone": 1, "StickDeadZone": 2}""")]
    [InlineData("""{"WatchedProcessNames": {"a": 1, "a": 2}}""")]
    public void Load_UnusableShape_BacksUpFile(string json)
    {
        WriteSettings(json);

        var settings = CreateStore().Load();

        Assert.Equal(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        Assert.Equal(json, File.ReadAllText(BadBackupPath));
    }

    [Fact]
    public void Load_OneWrongTypedField_KeepsTheOtherFieldsAndBacksUpTheFile()
    {
        string json = $$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion}}, "StickDeadZone": "lots", "TouchpadSpeed": 900}""";
        WriteSettings(json);

        var settings = CreateStore().Load();

        Assert.Equal(4000, settings.StickDeadZone);
        Assert.Equal(900, settings.TouchpadSpeed);
        Assert.Equal(json, File.ReadAllText(BadBackupPath));
        Assert.Equal(900, ReadJson(SettingsPath).GetProperty("TouchpadSpeed").GetInt32());
    }

    [Fact]
    public void Load_OutOfRangeValue_SavesTheCorrectionOnceSoTheNextLoadIsQuiet()
    {
        string json = $$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion}}, "StickDeadZone": 99999, "TouchpadSpeed": 900}""";
        WriteSettings(json);
        string logPath = Path.Combine(_dir, "app.log");

        CreateStore().Load();
        Log.Flush();
        int warningsAfterFirstLoad = File.ReadAllLines(logPath).Count(line => line.Contains("out-of-range", StringComparison.Ordinal));
        var reloaded = CreateStore().Load();
        Log.Flush();
        int warningsAfterSecondLoad = File.ReadAllLines(logPath).Count(line => line.Contains("out-of-range", StringComparison.Ordinal));

        Assert.Equal(1, warningsAfterFirstLoad);
        Assert.Equal(1, warningsAfterSecondLoad);
        Assert.Equal(AppSettings.StickDeadZoneRange.Max, ReadJson(SettingsPath).GetProperty("StickDeadZone").GetInt32());
        Assert.Equal(900, reloaded.TouchpadSpeed);
        Assert.Equal(json, File.ReadAllText(BadBackupPath));
    }

    // Regression: when the correction couldn't be saved, every launch added another identical copy.
    [Fact]
    public void Load_SameDamageAgain_KeepsOneCopy()
    {
        string json = $$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion}}, "StickDeadZone": 99999}""";
        WriteSettings(json);
        CreateStore().Load();
        WriteSettings(json);
        _clock.Advance(TimeSpan.FromMinutes(1));

        CreateStore().Load();

        Assert.Equal([BadBackupPath], Directory.GetFiles(_dir, "settings.json.bad-*"));
    }

    [Fact]
    public void Load_DifferentDamage_KeepsACopyOfEach()
    {
        WriteSettings($$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion}}, "StickDeadZone": 99999}""");
        CreateStore().Load();
        WriteSettings($$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion}}, "StickDeadZone": 88888}""");
        _clock.Advance(TimeSpan.FromMinutes(1));

        CreateStore().Load();

        Assert.Equal(2, Directory.GetFiles(_dir, "settings.json.bad-*").Length);
    }

    [Fact]
    public void Load_OutOfRangeValueWhenBackupFails_LeavesTheFileUntouched()
    {
        string json = $$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion}}, "StickDeadZone": 99999}""";
        WriteSettings(json);
        Directory.CreateDirectory(BadBackupPath);
        var store = CreateStore();

        var settings = store.Load();

        Assert.Equal(AppSettings.StickDeadZoneRange.Max, settings.StickDeadZone);
        Assert.True(store.IsReadOnly);
        Assert.Equal(json, File.ReadAllText(SettingsPath));
    }

    [Fact]
    public void Load_PreVersioningFile_MigratesAndKeepsACopyOfTheOriginal()
    {
        const string legacy = """{"StickSensitivity": 0.042}""";
        WriteSettings(legacy);

        var settings = CreateStore().Load();

        Assert.Equal(0.042f, settings.StickSensitivity);
        Assert.Equal(legacy, File.ReadAllText(SettingsPath + ".v0.bak"));
        Assert.Equal(AppSettings.CurrentSchemaVersion, ReadJson(SettingsPath).GetProperty("SchemaVersion").GetInt32());
    }

    [Fact]
    public void Load_NewerSchema_RunsOnDefaultsAndNeverWritesTheFile()
    {
        string future = $$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion + 1}}, "StickDeadZone": 777}""";
        WriteSettings(future);
        var store = CreateStore();

        var settings = store.Load();
        int loadedDeadZone = settings.StickDeadZone;
        settings.StickDeadZone = 55;
        settings.Save();

        Assert.Equal(4000, loadedDeadZone);
        Assert.True(store.IsReadOnly);
        Assert.Equal(future, File.ReadAllText(SettingsPath));
        Assert.Single(Directory.GetFiles(_dir, "settings.json*"));
    }

    [Fact]
    public void Load_FileLockedAgainstReading_IsReadOnlyAndTreatsStartupAsAlreadyInitialized()
    {
        WriteSettings($$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion}}, "HasInitializedStartup": true, "RunAtStartup": false}""");
        var store = CreateStore();

        AppSettings settings;
        using (new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.None))
            settings = store.Load();

        Assert.True(store.IsReadOnly);
        Assert.True(settings.HasInitializedStartup);
        Assert.False(settings.RunAtStartup);
    }

    [Fact]
    public void Load_UnreadableFileWhoseBackupFails_TreatsStartupAsAlreadyInitialized()
    {
        WriteSettings("not json at all");
        Directory.CreateDirectory(BadBackupPath);
        var store = CreateStore();

        var settings = store.Load();

        Assert.True(store.IsReadOnly);
        Assert.True(settings.HasInitializedStartup);
    }

    [Fact]
    public void Load_NoFile_LeavesStartupToBeInitialized()
    {
        var store = CreateStore();

        var settings = store.Load();

        Assert.False(store.IsReadOnly);
        Assert.False(settings.HasInitializedStartup);
    }

    [Fact]
    public void Load_NewerSchema_TreatsStartupAsAlreadyInitialized()
    {
        WriteSettings($$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion + 1}}}""");

        var settings = CreateStore().Load();

        Assert.True(settings.HasInitializedStartup);
    }

    // Otherwise this start would turn on what the user turned off in GNOME.
    [Fact]
    public void Load_NewerSchema_TreatsTheShellExtensionAsAlreadyTurnedOn()
    {
        WriteSettings($$"""{"SchemaVersion": {{AppSettings.CurrentSchemaVersion + 1}}}""");

        Assert.True(CreateStore().Load().HasTurnedOnShellExtension);
    }

    [Fact]
    public void Save_LeavesTheShellExtensionOutUntilItWasTurnedOn()
    {
        var settings = CreateStore().Load();
        settings.Save();
        Assert.DoesNotContain("ShellExtension", File.ReadAllText(SettingsPath), StringComparison.Ordinal);

        settings.HasTurnedOnShellExtension = true;
        settings.Save();
        Assert.True(CreateStore().Load().HasTurnedOnShellExtension);
    }

    [Fact]
    public void Load_LegacyFile_MovesItToTheNewLocation()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LegacyPath)!);
        File.WriteAllText(LegacyPath, """{"StickDeadZone": 2222}""");

        var settings = CreateStore().Load();

        Assert.Equal(2222, settings.StickDeadZone);
        Assert.Equal(2222, ReadJson(SettingsPath).GetProperty("StickDeadZone").GetInt32());
        Assert.False(File.Exists(LegacyPath));
    }

    [Fact]
    public void Load_UnreadableLegacyFile_IsBackedUpBeforeBeingRemoved()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LegacyPath)!);
        File.WriteAllText(LegacyPath, "not json");

        CreateStore().Load();

        Assert.Equal("not json", File.ReadAllText(BadBackupPath));
    }

    [Fact]
    public void Save_ThenLoad_RoundTripsFields()
    {
        var settings = CreateStore().Load();
        settings.StickDeadZone = 1234;
        settings.WatchedProcessNames = ["notepad", "steam"];
        settings.Save();

        var reloaded = CreateStore().Load();

        Assert.Equal(1234, reloaded.StickDeadZone);
        Assert.Equal(["notepad", "steam"], reloaded.WatchedProcessNames);
    }

    [Fact]
    public void Parse_EveryOlderSchemaVersion_MigratesToCurrent()
    {
        for (int version = 0; version < AppSettings.CurrentSchemaVersion; version++)
        {
            var parsed = SettingsStore.Parse($$"""{"SchemaVersion": {{version}}}""");

            Assert.Equal(SettingsFileState.Older, parsed.State);
            Assert.Equal(AppSettings.CurrentSchemaVersion, parsed.Settings.SchemaVersion);
        }
    }

    private const string ZeroedBy190 =
        """{"SchemaVersion": 1, "StickDeadZone": 0, "ScrollDeadZone": 0, "KeyboardDeadZone": 0, "TouchpadSpeed": 0, "StickSensitivity": 0.03, "WatchedProcessNames": ["mpv"]}""";

    [Fact]
    public void Parse_Version1ZeroedBy190_RestoresThoseFieldsToDefaults()
    {
        var parsed = SettingsStore.Parse(ZeroedBy190);
        var defaults = new AppSettings();

        Assert.Equal(defaults.StickDeadZone, parsed.Settings.StickDeadZone);
        Assert.Equal(defaults.ScrollDeadZone, parsed.Settings.ScrollDeadZone);
        Assert.Equal(defaults.KeyboardDeadZone, parsed.Settings.KeyboardDeadZone);
        Assert.Equal(defaults.TouchpadSpeed, parsed.Settings.TouchpadSpeed);
        Assert.Empty(parsed.CorrectedFields);
    }

    [Fact]
    public void Parse_Version1ZeroedBy190_KeepsTheOtherFields()
    {
        var parsed = SettingsStore.Parse(ZeroedBy190);

        Assert.Equal(0.03f, parsed.Settings.StickSensitivity);
        Assert.Equal(["mpv"], parsed.Settings.WatchedProcessNames);
    }

    // Deadzones of 0 are a legal choice; only the touchpad speed of 0 the Settings slider can't produce marks the damage.
    [Fact]
    public void Parse_Version1ZeroDeadZonesWithRealTouchpadSpeed_KeepsThem()
    {
        var parsed = SettingsStore.Parse(
            """{"SchemaVersion": 1, "StickDeadZone": 0, "ScrollDeadZone": 0, "KeyboardDeadZone": 0, "TouchpadSpeed": 900}""");

        Assert.Equal(0, parsed.Settings.StickDeadZone);
        Assert.Equal(0, parsed.Settings.ScrollDeadZone);
        Assert.Equal(0, parsed.Settings.KeyboardDeadZone);
        Assert.Equal(900, parsed.Settings.TouchpadSpeed);
    }

    [Fact]
    public void Load_Version1ZeroedBy190_WritesTheRepairBackKeepingABackup()
    {
        WriteSettings(ZeroedBy190);

        CreateStore().Load();

        Assert.Equal(ZeroedBy190, File.ReadAllText(SettingsPath + ".v1.bak"));
        var saved = ReadJson(SettingsPath);
        Assert.Equal(AppSettings.CurrentSchemaVersion, saved.GetProperty("SchemaVersion").GetInt32());
        Assert.Equal(new AppSettings().ScrollDeadZone, saved.GetProperty("ScrollDeadZone").GetInt32());
    }

    [Fact]
    public void Parse_NullLists_FallBackToDefaultLists()
    {
        var parsed = SettingsStore.Parse("""{"WatchedProcessNames": null, "StreamingServiceNames": null}""");

        Assert.Equal(new AppSettings().WatchedProcessNames, parsed.Settings.WatchedProcessNames);
        Assert.Equal(new AppSettings().StreamingServiceNames, parsed.Settings.StreamingServiceNames);
        Assert.Equal(["WatchedProcessNames", "StreamingServiceNames"], parsed.CorrectedFields);
    }

    [Fact]
    public void Parse_BlankListEntries_AreRemoved()
    {
        var parsed = SettingsStore.Parse("""{"WatchedProcessNames": ["vlc", null, "  "]}""");

        Assert.Equal(["vlc"], parsed.Settings.WatchedProcessNames);
        Assert.Equal(["WatchedProcessNames"], parsed.CorrectedFields);
    }

    [Theory]
    [InlineData("StickDeadZone", "-5", 0f)]
    [InlineData("StickDeadZone", "99999", 10000f)]
    [InlineData("ScrollDeadZone", "-1", 0f)]
    [InlineData("KeyboardDeadZone", "20000", 10000f)]
    [InlineData("TouchpadSpeed", "0", 300f)]
    [InlineData("TouchpadSpeed", "100000", 3000f)]
    [InlineData("StickSensitivity", "0", 0.005f)]
    [InlineData("StickSensitivity", "4", 0.06f)]
    [InlineData("StickAccelPower", "-3", 1f)]
    [InlineData("StickAccelPower", "0", 1f)]
    [InlineData("StickAccelPower", "9", 4f)]
    [InlineData("StickRampSeconds", "-0.5", 0f)]
    [InlineData("StickRampSeconds", "60", 1f)]
    public void Parse_OutOfRangeNumber_IsClampedToTheSliderRange(string field, string value, float expected)
    {
        var parsed = SettingsStore.Parse($$"""{"{{field}}": {{value}}}""");

        var property = typeof(AppSettings).GetProperty(field)!;
        Assert.Equal(expected, Convert.ToSingle(property.GetValue(parsed.Settings), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal([field], parsed.CorrectedFields);
    }

    [Fact]
    public void Parse_InRangeValues_AreLeftAsIs()
    {
        var parsed = SettingsStore.Parse("""{"StickDeadZone": 0, "TouchpadSpeed": 3000, "StickSensitivity": 0.0185, "StickRampSeconds": 0}""");

        Assert.Equal(0, parsed.Settings.StickDeadZone);
        Assert.Equal(3000, parsed.Settings.TouchpadSpeed);
        Assert.Equal(0.0185f, parsed.Settings.StickSensitivity);
        Assert.Empty(parsed.CorrectedFields);
    }

    [Fact]
    public void Defaults_AreAllWithinTheirRanges()
    {
        Assert.Empty(AppSettings.CreateDefault().Validate());
    }

    [Fact]
    public void RequestSave_WritesOnlyAfterAQuietGap()
    {
        var settings = CreateStore().Load();

        settings.StickDeadZone = 1111;
        settings.RequestSave();
        _clock.Advance(TimeSpan.FromMilliseconds(300));
        settings.StickDeadZone = 2222;
        settings.RequestSave();
        _clock.Advance(TimeSpan.FromMilliseconds(300));
        bool writtenEarly = File.Exists(SettingsPath);
        _clock.Advance(TimeSpan.FromMilliseconds(100));

        Assert.False(writtenEarly);
        Assert.Equal(2222, ReadJson(SettingsPath).GetProperty("StickDeadZone").GetInt32());
    }

    [Fact]
    public void FlushPendingSave_WritesARequestedSaveImmediately()
    {
        var settings = CreateStore().Load();
        settings.StickDeadZone = 3333;
        settings.RequestSave();

        settings.FlushPendingSave();

        Assert.Equal(3333, ReadJson(SettingsPath).GetProperty("StickDeadZone").GetInt32());
    }

    [Fact]
    public async Task FlushPendingSave_WhileTheTimerSaveIsInFlight_WaitsForItToFinish()
    {
        var store = CreateStore();
        var settings = store.Load();
        var ct = TestContext.Current.CancellationToken;
        var writeEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var releaseWrite = new ManualResetEventSlim();
        store.WriteStarting = () =>
        {
            writeEntered.TrySetResult();
            releaseWrite.Wait(TimeSpan.FromSeconds(10), ct);
        };
        settings.StickDeadZone = 5555;
        settings.RequestSave();

        // The timer callback takes the pending save and blocks inside the write.
        var timerSave = Task.Run(() => _clock.Advance(SettingsStore.SaveDelay), ct);
        await writeEntered.Task.WaitAsync(TimeSpan.FromSeconds(10), ct).ConfigureAwait(true);
        var flush = Task.Run(settings.FlushPendingSave, ct);
        bool returnedBeforeWriteFinished = await Task.WhenAny(flush, Task.Delay(250, ct)).ConfigureAwait(true) == flush;
        releaseWrite.Set();
        await timerSave.ConfigureAwait(true);
        await flush.ConfigureAwait(true);

        Assert.False(returnedBeforeWriteFinished);
        Assert.Equal(5555, ReadJson(SettingsPath).GetProperty("StickDeadZone").GetInt32());
    }

    [Fact]
    public void RequestSave_AfterDispose_SavesImmediately()
    {
        var store = CreateStore();
        var settings = store.Load();
        store.Dispose();
        settings.StickDeadZone = 6666;

        settings.RequestSave();

        Assert.Equal(6666, ReadJson(SettingsPath).GetProperty("StickDeadZone").GetInt32());
    }

    [Fact]
    public void FlushPendingSave_WithNothingRequested_WritesNothing()
    {
        var settings = CreateStore().Load();

        settings.FlushPendingSave();

        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void Dispose_FlushesAPendingSave()
    {
        var store = CreateStore();
        var settings = store.Load();
        settings.StickDeadZone = 4444;
        settings.RequestSave();

        store.Dispose();

        Assert.Equal(4444, ReadJson(SettingsPath).GetProperty("StickDeadZone").GetInt32());
    }

    [Fact]
    public void Load_NoLastSettingsPage_OpensOnGeneral()
    {
        var settings = CreateStore().Load();

        Assert.Equal(SettingsPage.General, settings.LastSettingsPage);
    }

    [Fact]
    public void LastSettingsPage_SurvivesASaveAndLoad()
    {
        var settings = CreateStore().Load();
        settings.LastSettingsPage = SettingsPage.Deadzones;
        settings.Save();

        Assert.Equal("Deadzones", ReadJson(SettingsPath).GetProperty("LastSettingsPage").GetString());
        Assert.Equal(SettingsPage.Deadzones, CreateStore().Load().LastSettingsPage);
    }

    [Fact]
    public void Parse_KnownPageName_IsKept()
    {
        var parsed = SettingsStore.Parse("""{"LastSettingsPage": "FullScreenApps"}""");

        Assert.Equal(SettingsPage.FullScreenApps, parsed.Settings.LastSettingsPage);
        Assert.Empty(parsed.DroppedFields);
        Assert.Empty(parsed.CorrectedFields);
    }

    [Fact]
    public void Parse_UnknownPageName_FallsBackToGeneralKeepingOtherValues()
    {
        var parsed = SettingsStore.Parse("""{"LastSettingsPage": "Sound", "StickDeadZone": 1234}""");

        Assert.Equal(SettingsPage.General, parsed.Settings.LastSettingsPage);
        Assert.Equal(1234, parsed.Settings.StickDeadZone);
        Assert.Equal(["LastSettingsPage"], parsed.DroppedFields);
    }

    [Theory]
    [InlineData("99")]
    [InlineData("-1")]
    public void Parse_OutOfRangePageNumber_FallsBackToGeneral(string value)
    {
        var parsed = SettingsStore.Parse($$"""{"LastSettingsPage": {{value}}}""");

        Assert.Equal(SettingsPage.General, parsed.Settings.LastSettingsPage);
        Assert.Equal(["LastSettingsPage"], parsed.CorrectedFields);
    }
}
