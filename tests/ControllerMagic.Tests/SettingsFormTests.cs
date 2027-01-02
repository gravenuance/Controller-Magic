using System.Windows.Forms;
using ControllerMagic;
using Xunit;

namespace ControllerMagic.Tests;

[Collection("AppSettings")]
public sealed class SettingsFormTests
{
    private static List<T> Descendants<T>(Control root) where T : Control
    {
        var found = new List<T>();
        foreach (Control child in root.Controls)
        {
            if (child is T match)
                found.Add(match);
            found.AddRange(Descendants<T>(child));
        }
        return found;
    }

    [Fact]
    public void Build_HasOnePageForEveryNavigationItem_AndShowsOnlyTheSavedOne()
    {
        using var poller = WindowsPoller.Create();
        using var form = new SettingsForm(poller);

        var nav = Assert.Single(Descendants<NavList>(form));
        var cards = Descendants<CardPanel>(form);

        Assert.Equal(Enum.GetValues<SettingsPage>().Length, cards.Count);
        Assert.Equal(cards.Count, nav.AccessibilityObject.GetChildCount());
        Assert.Equal(SettingsPage.General, form.ShownPage);
        Assert.Equal(0, nav.SelectedIndex);
    }

    [Fact]
    public void SelectingAPage_ShowsThatPageAndRemembersIt()
    {
        using var poller = WindowsPoller.Create();
        using var form = new SettingsForm(poller);
        var nav = Assert.Single(Descendants<NavList>(form));

        try
        {
            nav.SelectedIndex = (int)SettingsPage.Mouse;

            Assert.Equal(SettingsPage.Mouse, form.ShownPage);
            Assert.Equal(SettingsPage.Mouse, AppSettings.Instance.LastSettingsPage);
        }
        finally
        {
            AppSettings.Instance.LastSettingsPage = SettingsPage.General;
        }
    }

    // Creating a control installs a WinForms context whose message loop never runs under the test
    // runner, so awaits that resume on it would hang.
    private static void DetachWinFormsContext() => SynchronizationContext.SetSynchronizationContext(null);

    // The elevated install can't be undone once approved, so hiding the window mid-install must not skip the save.
    [Fact]
    public async Task HidHideInstall_WindowHiddenAfterApproval_StillSavesTheChoiceAndRefreshesDrivers()
    {
        using var poller = WindowsPoller.Create();
        using var form = new SettingsForm(poller);
        using var toggle = new ToggleSwitch { Checked = true };
        DetachWinFormsContext();
        var windowToken = new CancellationTokenSource();
        var installStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var installFinish = new TaskCompletionSource<InstallResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool refreshed = false;
        form.DetectDriverStatus = _ => Task.FromResult(new DriverStatus(HidHideInstalled: false, NetworkAvailable: true));
        form.InstallDrivers = async (_, _, token) =>
        {
            installStarted.TrySetResult();
            return await installFinish.Task.WaitAsync(token).ConfigureAwait(false);
        };
        form.RefreshDriverStatus = () =>
        {
            refreshed = true;
            return Task.CompletedTask;
        };
        bool original = AppSettings.Instance.UseHidHide;
        AppSettings.Instance.UseHidHide = false;

        try
        {
            var apply = form.ApplyHidHideChoiceAsync(toggle, _ => { }, windowToken.Token);
            await installStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken).ConfigureAwait(true);
            await windowToken.CancelAsync().ConfigureAwait(true);
            installFinish.SetResult(new InstallResult(InstallOutcome.Success));
            try
            {
                await apply.ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                // The window is gone, so the outcome is rightly not shown; only the saved state matters.
            }

            Assert.True(AppSettings.Instance.UseHidHide);
            Assert.True(refreshed);
        }
        finally
        {
            AppSettings.Instance.UseHidHide = original;
            windowToken.Dispose();
        }
    }

    [Fact]
    public async Task StartupToggle_WhenTurningOffFails_KeepsTheSavedSettingAndRestoresTheSwitch()
    {
        using var poller = WindowsPoller.Create();
        using var form = new SettingsForm(poller);
        using var toggle = new ToggleSwitch { Checked = false };
        DetachWinFormsContext();
        form.SetStartupEnabled = _ => Task.FromResult(false);
        bool original = AppSettings.Instance.RunAtStartup;
        AppSettings.Instance.RunAtStartup = true;

        try
        {
            await form.ApplyStartupChoiceAsync(toggle).ConfigureAwait(true);

            Assert.True(AppSettings.Instance.RunAtStartup);
            Assert.True(toggle.Checked);
            Assert.False(toggle.Busy);
        }
        finally
        {
            AppSettings.Instance.RunAtStartup = original;
        }
    }

    [Fact]
    public async Task StartupToggle_WhenTurningOffSucceeds_SavesTheSetting()
    {
        using var poller = WindowsPoller.Create();
        using var form = new SettingsForm(poller);
        using var toggle = new ToggleSwitch { Checked = false };
        DetachWinFormsContext();
        form.SetStartupEnabled = _ => Task.FromResult(true);
        bool original = AppSettings.Instance.RunAtStartup;
        AppSettings.Instance.RunAtStartup = true;

        try
        {
            await form.ApplyStartupChoiceAsync(toggle).ConfigureAwait(true);

            Assert.False(AppSettings.Instance.RunAtStartup);
            Assert.False(toggle.Checked);
        }
        finally
        {
            AppSettings.Instance.RunAtStartup = original;
        }
    }

    // Builds the window, lets the test change its lists, and puts the saved lists back.
    private static void WithLists(Action<SettingsForm, ChipList, ChipList> test)
    {
        var watched = AppSettings.Instance.WatchedProcessNames;
        var streaming = AppSettings.Instance.StreamingServiceNames;
        try
        {
            using var poller = WindowsPoller.Create();
            using var form = new SettingsForm(poller);
            var lists = Descendants<ChipList>(form);
            test(form, lists[0], lists[1]);
        }
        finally
        {
            AppSettings.Instance.WatchedProcessNames = watched;
            AppSettings.Instance.StreamingServiceNames = streaming;
        }
    }

    private static void Fill(ChipList list)
    {
        for (int i = 0; i < 30; i++)
            list.AddItem($"some-long-process-name-{i}");
    }

    private static void AssertNothingOverlaps(ChipList first, ChipList second)
    {
        var card = first.Parent!;
        var secondName = card.Controls.OfType<Label>().Single(label => label.Text == "'S' = Skip Intro on");

        // A name has a 20 px line above its list, and a list 10 px below it.
        Assert.Equal(first.Bottom + 10, secondName.Top);
        Assert.Equal(secondName.Top + 20, second.Top);
        Assert.True(second.Bottom < card.Height, $"last list ends at {second.Bottom}, card at {card.Height}");
    }

    [Fact]
    public void FirstList_ThatGrows_PushesWhatIsBelowItDown() => WithLists((_, watched, streaming) =>
    {
        int before = watched.Height;

        Fill(watched);

        Assert.True(watched.Height > before + 100, "the list didn't wrap onto more rows");
        AssertNothingOverlaps(watched, streaming);
    });

    [Fact]
    public void LastList_ThatGrows_MakesTheCardTaller() => WithLists((_, watched, streaming) =>
    {
        Fill(streaming);

        AssertNothingOverlaps(watched, streaming);
    });

    [Fact]
    public void List_ThatShrinksAgain_PullsWhatIsBelowItBackUp() => WithLists((_, watched, streaming) =>
    {
        int top = streaming.Top;
        int height = watched.Parent!.Height;
        int chips = watched.Controls.OfType<Chip>().Count();
        Fill(watched);

        foreach (var chip in watched.Controls.OfType<Chip>().Skip(chips).ToList())
            chip.RequestRemove();

        Assert.Equal(top, streaming.Top);
        Assert.Equal(height, watched.Parent!.Height);
    });

    private static Panel PageHost(SettingsForm form) =>
        Descendants<Panel>(form).Single(panel => panel.AccessibleName == "Settings page");

    [Fact]
    public void List_ThatOutgrowsTheWindow_MakesThePageScroll() => WithLists((form, watched, _) =>
    {
        Assert.False(PageHost(form).AutoScroll);

        Fill(watched);

        Assert.True(PageHost(form).AutoScroll);
    });

    // The page scrolls to the add box when the list changes height, so the box must be in its new place by then.
    [Fact]
    public void List_ThatWraps_HasItsAddBoxInPlaceWhenItReportsItsHeight() => WithLists((_, watched, _) =>
    {
        var addBox = watched.Controls.OfType<TextBox>().Single();
        var reported = new List<Point>();
        watched.SizeChanged += (_, _) => reported.Add(addBox.Location);

        for (int i = 0; i < 30; i++)
        {
            reported.Clear();
            watched.AddItem($"some-long-process-name-{i}");
            if (reported.Count > 0)
                Assert.Equal(addBox.Location, reported[^1]);
        }
    });

    // As on every opening; the next one is as tall as its tallest page again.
    [Fact]
    public void Window_FittedAgain_GrowsWithItsLists() => WithLists((form, watched, _) =>
    {
        form.WorkArea = () => new Rectangle(0, 0, 1920, 4000);
        form.Top = 3900;
        Fill(watched);

        form.FitBody();

        Assert.False(PageHost(form).AutoScroll);
        Assert.Equal(watched.Parent!.Height + 32, PageHost(form).Height);
        Assert.Equal(PageHost(form).Bottom, form.ClientSize.Height);
        Assert.Equal(4000, form.Bottom);
    });

    // 200% scaling on a 1080p screen leaves a window that isn't DPI aware about this much room.
    [Fact]
    public void Window_OnAShortScreen_StaysOnItAndScrolls() => WithLists((form, watched, _) =>
    {
        form.WorkArea = () => new Rectangle(0, 0, 960, 500);
        Fill(watched);

        form.FitBody();

        Assert.True(PageHost(form).AutoScroll);
        Assert.Equal(500, form.Height);
        Assert.Equal(0, form.Top);
    });

    // A selected page's name is bold, the widest it gets.
    [Fact]
    public void Navigation_HasRoomForEveryPageName()
    {
        using var poller = WindowsPoller.Create();
        using var form = new SettingsForm(poller);
        var nav = Assert.Single(Descendants<NavList>(form));
        var pages = Enum.GetValues<SettingsPage>();

        var cut = pages
            .Select((page, index) => (page, Needed: TextRenderer.MeasureText(SettingsPages.Title(page), Theme.UiFontBold).Width, Room: nav.TextBounds(index).Width))
            .Where(name => name.Needed > name.Room)
            .ToList();

        Assert.Empty(cut);
    }

    [Fact]
    public void StatusDot_IsRound()
    {
        using var poller = WindowsPoller.Create();
        using var form = new SettingsForm(poller);
        var dot = Assert.Single(Descendants<Panel>(form), panel => panel.Size == new Size(8, 8));
        using var drawn = new Bitmap(8, 8);

        dot.DrawToBitmap(drawn, new Rectangle(0, 0, 8, 8));

        // The corner is the row's background, the middle the colour for "no controller".
        Assert.Equal(Palette.Surface.ToArgb(), drawn.GetPixel(0, 0).ToArgb());
        Assert.Equal(Palette.Muted.ToArgb(), drawn.GetPixel(4, 4).ToArgb());
    }

    // Real window handles, off every screen, with everything that would ask or change the system faked.
    private static void ShowOffScreen(SettingsForm form, int workHeight)
    {
        form.IsStartupEnabled = _ => Task.FromResult(AppSettings.Instance.RunAtStartup);
        form.SetStartupEnabled = _ => Task.FromResult(false);
        form.DetectDriverStatus = _ => Task.FromResult(new DriverStatus(HidHideInstalled: true, NetworkAvailable: true));
        form.InstallDrivers = (_, _, _) => Task.FromResult(new InstallResult(InstallOutcome.InstallFailed));
        form.RefreshDriverStatus = () => Task.CompletedTask;
        form.WorkArea = () => new Rectangle(-20000, -20000, 2000, workHeight);
        form.Opacity = 0;
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-20000, -20000);
        form.Show();
    }

    private static CardPanel Card(SettingsForm form, SettingsPage page) =>
        Descendants<CardPanel>(form).Single(card => card.AccessibleName == SettingsPages.Title(page));

    // Selects the page, and puts the saved one back for the other tests.
    private static void WithShownLists(int workHeight, Action<SettingsForm, ChipList> test) => WithLists((form, watched, _) =>
    {
        var saved = AppSettings.Instance.LastSettingsPage;
        try
        {
            ShowOffScreen(form, workHeight);
            Assert.Single(Descendants<NavList>(form)).SelectedIndex = (int)SettingsPage.FullScreenApps;
            test(form, watched);
        }
        finally
        {
            AppSettings.Instance.LastSettingsPage = saved;
        }
    });

    [Fact]
    public void PageOpenedFromAScrolledOne_StartsAtTheTop() => WithShownLists(500, (form, watched) =>
    {
        Fill(watched);
        PageHost(form).AutoScrollPosition = new Point(0, 100);
        Assert.NotEqual(Point.Empty, PageHost(form).AutoScrollPosition);
        Assert.False(Card(form, SettingsPage.Mouse).IsHandleCreated);

        Assert.Single(Descendants<NavList>(form)).SelectedIndex = (int)SettingsPage.Mouse;

        Assert.Equal(16, Card(form, SettingsPage.Mouse).Top);
    });

    [Fact]
    public void Window_OpenedAgain_IsFittedToItsLists() => WithLists((form, watched, _) =>
    {
        Fill(watched);

        ShowOffScreen(form, 4000);

        Assert.False(PageHost(form).AutoScroll);
        Assert.Equal(watched.Parent!.Height + 32, PageHost(form).Height);
    });

    [Fact]
    public void AddBoxBeingTypedIn_StaysInViewAsTheListGrows() => WithShownLists(500, (form, watched) =>
    {
        var addBox = watched.Controls.OfType<TextBox>().Single();
        Assert.True(addBox.Focus(), "the add box didn't take the focus");

        Fill(watched);

        var host = PageHost(form);
        var box = host.RectangleToClient(addBox.RectangleToScreen(addBox.ClientRectangle));
        Assert.InRange(box.Top, 0, host.ClientSize.Height - box.Height);
    });

    [Fact]
    public void StatusDot_TurnsToTheConnectedColour_WhenAControllerConnects()
    {
        using var poller = WindowsPoller.Create();
        using var form = new SettingsForm(poller);
        var dot = Assert.Single(Descendants<Panel>(form), panel => panel.Size == new Size(8, 8));
        using var drawn = new Bitmap(8, 8);
        dot.DrawToBitmap(drawn, new Rectangle(0, 0, 8, 8));
        int repaints = 0;
        dot.Invalidated += (_, _) => repaints++;

        poller.IsControllerConnected = true;
        form.RefreshStatus();
        form.RefreshStatus();

        Assert.Equal(1, repaints);
        dot.DrawToBitmap(drawn, new Rectangle(0, 0, 8, 8));
        Assert.Equal(Palette.Good.ToArgb(), drawn.GetPixel(4, 4).ToArgb());
    }

    [Fact]
    public void Window_IsAsTallAsItsTallestPage_SoNoPageNeedsToScroll()
    {
        using var poller = WindowsPoller.Create();
        using var form = new SettingsForm(poller);

        var host = Assert.Single(Descendants<NavList>(form)).Parent!.Controls.OfType<Panel>().Single(panel => panel.AccessibleName == "Settings page");
        int tallestCard = Descendants<CardPanel>(form).Max(card => card.Height);

        Assert.False(host.AutoScroll);
        Assert.True(host.Height >= tallestCard);
        Assert.Equal(host.Bottom, form.ClientSize.Height);
    }

    [Fact]
    public void FitBody_WhenWindowHeightIsClampedByOs_DoesNotThrowOnNextFit() => WithLists((form, watched, streaming) =>
    {
        _ = streaming;
        form.WorkArea = () => new Rectangle(0, 0, 3840, 4000);
        // Create the real HWND off-screen without showing it, then exceed OS max track height (SM_CYMAXTRACK).
        form.ShowInTaskbar = false;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-20000, -20000);
        nint handle = form.Handle;
        Assert.NotEqual(0, handle);
        for (int i = 0; i < 80; i++)
            watched.AddItem($"some-very-long-process-name-{i}");

        form.FitBody();
        form.FitBody();

        Assert.True(PageHost(form).Height > 0);
    });

    [Fact]
    public void FitBody_WhileMinimized_DoesNotThrowAndHasRightHeightAfterRestore() => WithLists((form, watched, _) =>
    {
        ShowOffScreen(form, 4000);
        Fill(watched);
        form.WindowState = FormWindowState.Minimized;

        form.FitBody();
        form.FitBody();
        form.WindowState = FormWindowState.Normal;

        Assert.False(PageHost(form).AutoScroll);
        Assert.Equal(watched.Parent!.Height + 32, PageHost(form).Height);
        Assert.Equal(PageHost(form).Bottom, form.ClientSize.Height);
    });

    [Fact]
    public void MinimizeHideAndShowAgain_DoesNotThrowAndHasRightHeightAfterRestore() => WithLists((form, watched, _) =>
    {
        ShowOffScreen(form, 4000);
        form.WindowState = FormWindowState.Minimized;
        form.Hide();
        Fill(watched);

        form.Show();
        form.WindowState = FormWindowState.Normal;

        Assert.False(PageHost(form).AutoScroll);
        Assert.Equal(watched.Parent!.Height + 32, PageHost(form).Height);
        Assert.Equal(PageHost(form).Bottom, form.ClientSize.Height);
    });
}
