using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// Stage 3 of the tray (reports/tray-20261210/plan.md): the closing button, minimizing and Escape hide the main window while the
// icon exists, and the icon brings it back. The headless platform has no notification area, so the window is told that the icon is
// there (MainWindow.AssumeTrayIcon); the decision itself is covered by src/StartManager.Tests/TrayHidingTests.cs.
public sealed class TrayHidingUiTests
{
    // The profile of the temporary folder with the hiding settings the test needs; the list path stays as TempProfile made it.
    private static TempProfile ProfileWith(bool close = false, bool minimize = false, bool escape = false)
    {
        var profile = new TempProfile();
        var store = new LibraryStore(profile.SettingsPath);
        store.Save(store.Load() with { HideToTrayOnClose = close, HideToTrayOnMinimize = minimize, HideToTrayOnEscape = escape });
        return profile;
    }

    // Waits for the profile to be read: until then the window holds an empty Library, where every hiding setting is off.
    private static MainWindow Opened(TempProfile profile, bool tray = true)
    {
        var window = new MainWindow(profile.SettingsPath);
        if (tray) window.AssumeTrayIcon();
        window.Show();
        Headless.Pump(() => Headless.Field<Library>(window, "library").ListPath == profile.ListPath);
        return window;
    }

    // Closes the window of the test for good: the settings of the test must not hide it instead.
    private static void Finish(MainWindow window)
    {
        Headless.SetField(window, "library", new Library());
        window.Close();
    }

    [AvaloniaFact]
    public void TheClosingButtonHidesTheWindowWhileTheProgramKeepsRunning()
    {
        using var temp = ProfileWith(close: true);
        var window = Opened(temp);
        try
        {
            window.Close();
            Assert.False(window.IsVisible);
            Assert.False(Headless.Field<bool>(window, "closed")); // the window lives: the program did not end

            window.RunTrayAction(new TrayMenuCommand(TrayMenu.OpenMainWindowText, TrayMenuAction.OpenMainWindow));
            Assert.True(window.IsVisible);
            Assert.Equal(WindowState.Normal, window.WindowState);
        }
        finally { Finish(window); }
    }

    [AvaloniaFact]
    public void TheClosingButtonSavesTheViewBeforeHiding()
    {
        using var temp = ProfileWith(close: true);
        var window = Opened(temp);
        try
        {
            Headless.Pump(() => Headless.Field<bool>(window, "viewRestored"));
            Headless.Field<HashSet<string>>(window, "collapsed").Add("group:Nordwind");
            window.Close();
            Assert.False(window.IsVisible);
            Assert.False(Headless.Field<bool>(window, "closed"));
            // The hidden program may be ended by force: the close button saved the view before, and it still does (audit P2-2).
            var source = ActivityStore.Source(temp.SettingsPath, temp.ListPath);
            var view = Assert.Single(new ActivityStore(temp.SettingsPath).Load().Views, x => x.Source == source);
            Assert.Contains("group:Nordwind", view.Collapsed);
        }
        finally { Finish(window); }
    }

    [AvaloniaFact]
    public void TheClosingButtonEndsTheProgramWhenTheSettingIsOff()
    {
        using var temp = ProfileWith();
        var window = Opened(temp);
        window.Close();
        Assert.True(Headless.Field<bool>(window, "closed"));
    }

    [AvaloniaFact]
    public void WithoutTheIconTheWindowIsNotHiddenAndTheProgramEnds()
    {
        // A platform without the notification area (a Linux session without a StatusNotifier host): hiding would make the window
        // unreachable, so the closing button behaves as before.
        using var temp = ProfileWith(close: true);
        var window = Opened(temp, tray: false);
        window.Close();
        Assert.True(Headless.Field<bool>(window, "closed"));
    }

    [AvaloniaFact]
    public void MinimizingHidesTheWindowAndTheIconBringsItBackNormal()
    {
        using var temp = ProfileWith(minimize: true);
        var window = Opened(temp);
        try
        {
            window.WindowState = WindowState.Minimized;
            Headless.Pump(() => !window.IsVisible);
            Assert.False(window.IsVisible);

            window.RunTrayAction(new TrayMenuCommand(TrayMenu.OpenMainWindowText, TrayMenuAction.OpenMainWindow));
            Assert.True(window.IsVisible);
            Assert.Equal(WindowState.Normal, window.WindowState);
        }
        finally { Finish(window); }
    }

    [AvaloniaFact]
    public void MinimizingKeepsTheWindowWhenTheSettingIsOff()
    {
        using var temp = ProfileWith();
        var window = Opened(temp);
        try
        {
            window.WindowState = WindowState.Minimized;
            Headless.Pump(() => window.WindowState == WindowState.Minimized);
            Assert.True(window.IsVisible);
        }
        finally { Finish(window); }
    }

    [AvaloniaFact]
    public void EscapeHidesTheWindow()
    {
        using var temp = ProfileWith(escape: true);
        var window = Opened(temp);
        try
        {
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Headless.Pump(() => !window.IsVisible);
            Assert.False(window.IsVisible);
            Assert.False(Headless.Field<bool>(window, "closed"));
        }
        finally { Finish(window); }
    }

    [AvaloniaFact]
    public void EscapeInTheSearchFieldKeepsTheWindow()
    {
        using var temp = ProfileWith(escape: true);
        var window = Opened(temp);
        try
        {
            var search = Headless.Field<TextBox>(window, "search");
            search.Focus();
            Headless.Pump(() => window.FocusManager?.GetFocusedElement() == search);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Headless.Pump(() => true);
            Assert.True(window.IsVisible);
        }
        finally { Finish(window); }
    }
}
