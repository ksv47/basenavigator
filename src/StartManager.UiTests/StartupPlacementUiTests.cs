using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

public sealed class StartupPlacementUiTests
{
    [AvaloniaFact]
    public void StartMinimizedHidesToTheTrayWhenTheRuleAllows()
    {
        using var temp = new TempProfile();
        var store = new LibraryStore(temp.SettingsPath);
        store.Save(store.Load() with { HideToTrayOnMinimize = true });
        var window = new MainWindow(temp.SettingsPath, startMinimized: true);
        window.AssumeTrayIcon();
        window.Show();
        Headless.Pump(() => window.IsVisible);
        Headless.Pump(() => !window.IsVisible);
        Assert.False(window.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void StartMinimizedWithoutTheHidingRuleStaysInTheTaskBar()
    {
        using var temp = new TempProfile();
        var window = new MainWindow(temp.SettingsPath, startMinimized: true);
        window.AssumeTrayIcon();
        window.Show();
        Headless.Pump(() => window.IsVisible);
        Assert.Equal(WindowState.Minimized, window.WindowState);
        Assert.True(window.IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void ARestoredWindowIsNotMinimizedAgainAfterTheLoad()
    {
        using var temp = new TempProfile();
        var window = new MainWindow(temp.SettingsPath, startMinimized: true);
        window.AssumeTrayIcon();
        window.Show();
        Headless.Pump(() => Headless.Field<Library>(window, "library").ListPath == temp.ListPath);
        try
        {
            Assert.Equal(WindowState.Minimized, window.WindowState);
            // The user restores the window while the profile and the list were loading: the late minimized handling must not
            // minimize (or hide) it again (AUD-06 of 13.12).
            window.WindowState = WindowState.Normal;
            Headless.Pump(() => window.WindowState == WindowState.Normal);
            window.StartMinimizedAfterLoadForTest();
            Assert.Equal(WindowState.Normal, window.WindowState);
            Assert.True(window.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void AReturnFromTheTrayOfAnAutostartWindowIsNotMinimizedAgain()
    {
        using var temp = new TempProfile();
        var store = new LibraryStore(temp.SettingsPath);
        store.Save(store.Load() with { HideToTrayOnMinimize = true });
        var window = new MainWindow(temp.SettingsPath, startMinimized: true);
        window.AssumeTrayIcon();
        window.Show();
        Headless.Pump(() => !window.IsVisible);
        try
        {
            window.ShowFromTray();
            Headless.Pump(() => window.IsVisible);
            Assert.Equal(WindowState.Normal, window.WindowState);
            Assert.True(window.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ASavedConnectedMonitorPlacesTheWindowThere()
    {
        using var temp = new TempProfile();
        var probe = new MainWindow(temp.SettingsPath);
        probe.Show();
        Headless.Pump(() => probe.IsVisible && probe.Screens is not null);
        var screen = probe.Screens!.All[0];
        var choice = MonitorScreens.Describe(screen);
        var store = new LibraryStore(temp.SettingsPath);
        store.Save(store.Load() with { Monitor = choice });
        var expected = MonitorLayout.Center(screen.WorkingArea.X, screen.WorkingArea.Y, screen.WorkingArea.Width,
            screen.WorkingArea.Height, (int)Math.Ceiling(717 * screen.Scaling), (int)Math.Ceiling(590 * screen.Scaling));

        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => window.IsVisible);
        Assert.Equal(WindowStartupLocation.Manual, window.WindowStartupLocation);
        Assert.Equal(new PixelPoint(expected.X, expected.Y), window.Position);
        window.Close();
        probe.Close();
    }
}
