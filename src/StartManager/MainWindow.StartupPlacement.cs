using Avalonia.Controls;
using StartManager.Core;

namespace StartManager;

// «Запускать на мониторе» and «Свернуть после запуска» of the original's «Общее»: the window is placed before it is shown
// and, when the autostart entry asked for it, starts minimized (the existing hide-on-minimize rule may then put it in the tray).
public sealed partial class MainWindow
{
    private bool startupMinimized;
    private bool startupMinimizeHandled;

    /// <summary>Read before the first show: the saved screen of the profile, if it is connected, and the minimized state.</summary>
    private void PrepareStartup(bool minimized)
    {
        startupMinimized = minimized;
        if (minimized)
        {
            WindowState = WindowState.Minimized;
            // A platform may reset the state while the window is being shown; the window then starts minimized again at the
            // first opening only. A restore made by the user after this point is respected: StartMinimizedAfterLoad never
            // minimizes twice (AUD-06 of 13.12), and a later tray return is not turned into a minimize either.
            Opened += (_, _) =>
            {
                if (startupMinimizeHandled) return;
                startupMinimizeHandled = true;
                if (!closed && WindowState != WindowState.Minimized) WindowState = WindowState.Minimized;
            };
        }
        MonitorChoice? saved;
        try { saved = LibraryStore.ReadStored(store.PathName)?.Monitor; }
        catch (Exception ex)
        {
            // The main load of the profile reports the damage itself; placing falls back to the platform's choice.
            AppLog.Warning("startup.monitor.read_failed", ex);
            return;
        }
        if (saved is null) return;
        if (!PlaceOnMonitor(saved)) Opened += (_, _) => PlaceOnMonitor(saved);
    }

    // The profile may be unreadable or the screen list unavailable before the window is shown; the attempt is repeated once
    // in Opened. True also when the saved screen is not connected now: the platform's own placement is the fallback then.
    private bool PlaceOnMonitor(MonitorChoice saved)
    {
        if (Screens is not { } screens) return false;
        var choices = MonitorScreens.All(screens);
        var index = MonitorLayout.Match(choices, saved);
        if (index < 0) return true;
        var screen = screens.All[index];
        var width = (int)Math.Ceiling(Width * screen.Scaling);
        var height = (int)Math.Ceiling(Height * screen.Scaling);
        var (x, y) = MonitorLayout.Center(screen.WorkingArea.X, screen.WorkingArea.Y, screen.WorkingArea.Width,
            screen.WorkingArea.Height, width, height);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new Avalonia.PixelPoint(x, y);
        return true;
    }

    /// <summary>
    /// The window was opened by the autostart entry with «Свернуть после запуска»: it stays minimized, and the existing
    /// «Прятать окно … при сворачивании окна» rule hides it into a live icon exactly as a user's minimize would.
    /// Without that setting it remains minimized in the task bar; without an icon it is never hidden into nothing.
    /// </summary>
    private void StartMinimizedAfterLoad()
    {
        if (!startupMinimized || closed) return;
        // The user has already restored the window while the profile and the list were loading: it stays as the user left it,
        // and no dialog or tray hiding may surprise them (AUD-06 of 13.12).
        if (WindowState != WindowState.Minimized) return;
        if (library.HideToTrayOnMinimize && IconShown()) HideToTray("autostart");
    }

    /// <summary>A test seam: the startup minimized handling can be observed after the load has finished (AUD-06 of 13.12).</summary>
    internal void StartMinimizedAfterLoadForTest() => StartMinimizedAfterLoad();
}
