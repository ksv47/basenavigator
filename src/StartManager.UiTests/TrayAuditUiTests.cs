using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// The paths the first rounds left untested (independent audit GLM-5.4 of 11.12): the window's own «Выход», the exit under an owned
// window that refuses the close, the automatic update offer over a window hidden in the tray and the state the icon restores.
public sealed class TrayAuditUiTests
{
    private static TempProfile ProfileWith(bool close = false, bool minimize = false)
    {
        var profile = new TempProfile();
        var store = new LibraryStore(profile.SettingsPath);
        store.Save(store.Load() with { HideToTrayOnClose = close, HideToTrayOnMinimize = minimize });
        return profile;
    }

    private static TempProfile ProfileWithAfterLaunchTray()
    {
        var profile = new TempProfile();
        var store = new LibraryStore(profile.SettingsPath);
        store.Save(store.Load() with { AfterLaunch = AfterLaunchAction.Tray });
        return profile;
    }

    private static MainWindow Opened(TempProfile profile)
    {
        var window = new MainWindow(profile.SettingsPath);
        window.AssumeTrayIcon();
        window.Show();
        Headless.Pump(() => Headless.Field<Library>(window, "library").ListPath == profile.ListPath);
        return window;
    }

    private static Button ButtonNamed(Window window, string caption) =>
        window.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == caption);

    private static void Finish(MainWindow window)
    {
        Headless.SetField(window, "library", new Library());
        window.Close();
    }

    // «Выход» of the window must end the program; it used to be a plain Close(), which the hiding of the closing button turned into
    // another hide and left the program running with its locks (GLM-02).
    [AvaloniaFact]
    public void TheExitButtonOfTheWindowEndsTheProgramWhenTheHidingIsOn()
    {
        using var temp = ProfileWith(close: true);
        var window = Opened(temp);
        var shutdown = false;
        window.AttachExit(() => shutdown = true);
        try
        {
            ButtonNamed(window, "Выход").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Headless.Pump(() => Headless.Field<bool>(window, "closed"));
            Assert.True(shutdown);
        }
        finally { if (!Headless.Field<bool>(window, "closed")) Finish(window); }
    }

    // An owned window may refuse the close while its work runs (a backup, a download, a save): the exit then must not stay latched,
    // or «Выход» is ignored, the hiding stops working and a later write ends the program by surprise (GLM-03).
    [AvaloniaFact]
    public void ExitUnderAWindowThatRefusesTheCloseRollsTheMarksBack()
    {
        using var temp = ProfileWith(close: true);
        var window = Opened(temp);
        var shutdown = false;
        window.AttachExit(() => shutdown = true);
        var refuse = true;
        var dialog = new Window { Title = "Работа", Width = 200, Height = 100 };
        dialog.Closing += (_, e) => e.Cancel = refuse;
        try
        {
            dialog.Show(window);
            Headless.Pump(() => window.OwnedWindows.Count == 1);
            window.ExitProgram();
            Assert.False(Headless.Field<bool>(window, "closed"));
            Assert.False(Headless.Field<bool>(window, "exitRequested"));
            Assert.False(Headless.Field<bool>(window, "exiting"));
            Assert.Contains("не закрыто", Headless.Field<TextBlock>(window, "status").Text);
            // The exit is forgotten: the end of a write does not close the program behind the open window.
            window.ExitWhenRequested();
            Headless.Pump(() => true);
            Assert.False(Headless.Field<bool>(window, "closed"));
            Assert.False(shutdown);
            // The work is over: the same «Выход» closes the program, and the hiding setting does not turn it into a hide.
            refuse = false;
            dialog.Close();
            Headless.Pump(() => window.OwnedWindows.Count == 0);
            window.ExitProgram();
            Headless.Pump(() => Headless.Field<bool>(window, "closed"));
            Assert.True(shutdown);
        }
        finally { if (!Headless.Field<bool>(window, "closed")) Finish(window); }
    }

    // Avalonia refuses a modal dialog over a hidden owner: the automatic offer used to end the program with that exception. It must
    // wait for the window and come up when the icon brings it back (GLM-01).
    [AvaloniaFact]
    public void TheAutomaticOfferWaitsForTheHiddenWindowAndComesUpAfterItReturns()
    {
        using var temp = new TempProfile();
        var window = Opened(temp);
        try
        {
            window.Hide();
            Assert.False(window.IsVisible);
            window.OfferUpdateForTest(new ReleaseInfo(new Version(9, 9, 9, 9), "v9.9.9.9", "Изменения выпуска 9.9.9.9."));
            Assert.Empty(window.OwnedWindows);
            Assert.True(window.UpdateOfferWaiting);
            window.RunTrayAction(new TrayMenuCommand(TrayMenu.OpenMainWindowText, TrayMenuAction.OpenMainWindow));
            Headless.Pump(() => window.OwnedWindows.Count > 0);
            var dialog = window.OwnedWindows[0];
            Assert.Equal(UpdateOffer.Title, dialog.Title);
            // «Напомнить позже»: the offer does not come up by itself again, and nothing is left waiting.
            ButtonNamed(dialog, "Напомнить позже").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Headless.Pump(() => window.OwnedWindows.Count == 0);
            Assert.False(window.UpdateOfferWaiting);
        }
        finally { if (!Headless.Field<bool>(window, "closed")) Finish(window); }
    }

    // A minimized autostart window is not a place for an automatic modal either: the offer waits and comes up after the user
    // restores the window (AUD-01 of 13.12).
    [AvaloniaFact]
    public void TheAutomaticOfferWaitsForAMinimizedWindowAndComesUpAfterItIsRestored()
    {
        using var temp = new TempProfile();
        var window = new MainWindow(temp.SettingsPath, startMinimized: true);
        window.AssumeTrayIcon();
        window.Show();
        Headless.Pump(() => Headless.Field<Library>(window, "library").ListPath == temp.ListPath);
        try
        {
            Assert.Equal(WindowState.Minimized, window.WindowState);
            window.OfferUpdateForTest(new ReleaseInfo(new Version(9, 9, 9, 9), "v9.9.9.9", "Изменения выпуска 9.9.9.9."));
            Assert.Empty(window.OwnedWindows);
            Assert.True(window.UpdateOfferWaiting);
            window.WindowState = WindowState.Normal;
            Headless.Pump(() => window.OwnedWindows.Count > 0);
            var dialog = window.OwnedWindows[0];
            Assert.Equal(UpdateOffer.Title, dialog.Title);
            ButtonNamed(dialog, "Напомнить позже").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Headless.Pump(() => window.OwnedWindows.Count == 0);
            Assert.False(window.UpdateOfferWaiting);
        }
        finally { if (!Headless.Field<bool>(window, "closed")) Finish(window); }
    }

    // Minimizing to the icon must not lose a maximized window, and the icon must not turn a visible maximized one into a normal one
    // (GLM-07).
    [AvaloniaFact]
    public void TheIconBringsAMaximizedWindowBackMaximized()
    {
        using var temp = ProfileWith(minimize: true);
        var window = Opened(temp);
        try
        {
            window.WindowState = WindowState.Maximized;
            Headless.Pump(() => window.WindowState == WindowState.Maximized);
            window.WindowState = WindowState.Minimized;
            Headless.Pump(() => !window.IsVisible);
            window.RunTrayAction(new TrayMenuCommand(TrayMenu.OpenMainWindowText, TrayMenuAction.OpenMainWindow));
            Assert.True(window.IsVisible);
            Assert.Equal(WindowState.Maximized, window.WindowState);
            // «Открыть главное окно» over a visible maximized window keeps its state.
            window.RunTrayAction(new TrayMenuCommand(TrayMenu.OpenMainWindowText, TrayMenuAction.OpenMainWindow));
            Assert.Equal(WindowState.Maximized, window.WindowState);
        }
        finally { Finish(window); }
    }

    // «Свернуть в трэй» after a launch used to check only that the icon object exists: a Linux StatusNotifier host that took the
    // icon away would leave the window hidden with nothing on the screen to bring it back (R4-01). It must ask the same live
    // question as every other hide, and the status line must say why the window stayed.
    [AvaloniaFact]
    public void AfterLaunchHidingWaitsForTheLiveIconHost()
    {
        using var temp = ProfileWithAfterLaunchTray();
        var window = Opened(temp);
        try
        {
            window.AssumeTrayHostLost();
            window.HideAfterLaunchForTest();
            Assert.True(window.IsVisible);
            Assert.Contains("окно не скрыто в трэй", Headless.Field<TextBlock>(window, "status").Text);
            // The general note for later rebuilds of the status line: the settings page still says the hiding is on.
            Assert.Contains("не будет скрываться", Headless.Field<string>(window, "trayNote"));
            // The host is back: the same decision hides the window, and the note about the lost host goes away.
            window.AssumeTrayHostLost(false);
            window.HideAfterLaunchForTest();
            Assert.False(window.IsVisible);
            Assert.Equal("", Headless.Field<string>(window, "trayNote"));
        }
        finally { Finish(window); }
    }
}
