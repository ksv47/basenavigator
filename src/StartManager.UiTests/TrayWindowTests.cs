using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// The icon of the notification area is a platform object that the headless platform does not have: these tests cover the parts of
// the window around it — the favorites it offers, the actions of the menu and the exit (reports/tray-20261210/plan.md, этап 2).
public sealed class TrayWindowTests
{
    private static MainWindow Opened(TempProfile profile)
    {
        var window = new MainWindow(profile.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        return window;
    }

    // Two bases with a stored ID: a file one and one on a web server, where the configurator does not connect.
    private static (Guid File, Guid Web) WriteList(TempProfile profile)
    {
        var file = Guid.NewGuid();
        var web = Guid.NewGuid();
        File.WriteAllText(profile.ListPath,
            $"[Nordwind]\nConnect=File=\"D:\\\\Bases\\\\Demo\";\nID={file:D}\n\n[Demo]\nConnect=ws=\"http://demo-server/demo\";\nID={web:D}\n",
            new UTF8Encoding(false));
        return (file, web);
    }

    [AvaloniaFact]
    public void FavoritesOfTheOpenListComeWithTheirModes()
    {
        using var temp = new TempProfile();
        var (file, web) = WriteList(temp);
        var source = ActivityStore.Source(temp.SettingsPath, temp.ListPath);
        new ActivityStore(temp.SettingsPath).AddFavorites(source, [file, web]);
        var window = Opened(temp);
        try
        {
            Headless.Pump(() => Headless.Field<Activity>(window, "activity").Favorites.Count == 2);
            var favorites = window.TrayFavorites();
            Assert.Equal(2, favorites.Count);
            var demo = Assert.Single(favorites, x => x.Name == "Demo");
            var nordwind = Assert.Single(favorites, x => x.Name == "Nordwind");
            Assert.Equal(source, demo.Source);
            Assert.Equal(web, demo.Id);
            Assert.False(demo.DesignerAllowed);
            Assert.Equal(file, nordwind.Id);
            Assert.True(nordwind.DesignerAllowed);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void OpenWindowCommandBringsTheWindowBack()
    {
        using var temp = new TempProfile();
        var window = Opened(temp);
        try
        {
            window.Hide();
            Assert.False(window.IsVisible);
            window.RunTrayAction(new TrayMenuCommand(TrayMenu.OpenMainWindowText, TrayMenuAction.OpenMainWindow));
            Assert.True(window.IsVisible);
            Assert.Equal(WindowState.Normal, window.WindowState);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ExitCommandShutsTheLifetimeDown()
    {
        using var temp = new TempProfile();
        var window = Opened(temp);
        var shutdown = false;
        window.AttachExit(() => shutdown = true);
        try
        {
            window.RunTrayAction(new TrayMenuCommand(TrayMenu.ExitText, TrayMenuAction.Exit));
            Assert.True(shutdown);
            Assert.True(Headless.Field<bool>(window, "exiting"));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ExitWaitsForTheEndOfTheWrite()
    {
        using var temp = new TempProfile();
        var window = Opened(temp);
        var shutdown = false;
        window.AttachExit(() => shutdown = true);
        try
        {
            // A write is in progress: the window's Closing refuses the close then, and «Выход» waits the same way (audit TRAY-01).
            Headless.SetField(window, "writing", true);
            window.RunTrayAction(new TrayMenuCommand(TrayMenu.ExitText, TrayMenuAction.Exit));
            Assert.False(shutdown);
            Assert.True(window.IsVisible);
            Assert.False(Headless.Field<bool>(window, "exiting"));
            // The write has ended: the deferred exit closes the window and only then reports the exit.
            Headless.SetField(window, "writing", false);
            window.ExitWhenRequested();
            Headless.Pump(() => shutdown);
            Assert.True(Headless.Field<bool>(window, "closed"));
        }
        finally { if (!Headless.Field<bool>(window, "closed")) window.Close(); }
    }

    // An unwritten local profile is not a wait «Выход» can sit out: the window's Closing offers to save a copy, and that offer is
    // a modal dialog of the window. Over a hidden owner Avalonia refuses one, so the icon's exit brings the window back first
    // (second audit round, R2-01); a refused offer leaves «Выход» retryable instead of latching it.
    [AvaloniaFact]
    public void ExitSavesThePendingProfileBeforeItCloses()
    {
        using var temp = new TempProfile();
        var window = Opened(temp);
        var shutdown = false;
        window.AttachExit(() => shutdown = true);
        try
        {
            window.Hide();
            Headless.SetField(window, "profilePending", true);
            window.RunTrayAction(new TrayMenuCommand(TrayMenu.ExitText, TrayMenuAction.Exit));
            // The retry runs from the window's own close, so the program closes only when the write has ended.
            Headless.Pump(() => Headless.Field<bool>(window, "closed"));
            Assert.True(shutdown);
            Assert.False(Headless.Field<bool>(window, "profilePending"));
        }
        finally { if (!Headless.Field<bool>(window, "closed")) window.Close(); }
    }

    [AvaloniaFact]
    public void RefusedExitOfferOverAHiddenWindowStaysRetryable()
    {
        using var temp = new TempProfile();
        var window = Opened(temp);
        var shutdown = false;
        window.AttachExit(() => shutdown = true);
        var original = File.ReadAllBytes(temp.SettingsPath);
        var blocked = false;
        try
        {
            // The profile on the disk cannot be written any more: the retry fails and the offer comes up.
            File.Delete(temp.SettingsPath);
            Directory.CreateDirectory(temp.SettingsPath);
            blocked = true;
            window.Hide();
            Headless.SetField(window, "profilePending", true);
            window.RunTrayAction(new TrayMenuCommand(TrayMenu.ExitText, TrayMenuAction.Exit));
            Headless.Pump(() => window.IsVisible && window.OwnedWindows.Count > 0);
            var dialog = window.OwnedWindows[0];
            var cancel = dialog.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == "Отмена");
            cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Headless.Pump(() => window.OwnedWindows.Count == 0);
            Assert.False(Headless.Field<bool>(window, "closed"));
            Assert.True(window.IsVisible);
            Assert.False(Headless.Field<bool>(window, "exitRequested"));
            Assert.False(Headless.Field<bool>(window, "exiting"));
            // The cause is gone: the same «Выход» writes the pending profile and closes the window.
            Directory.Delete(temp.SettingsPath);
            File.WriteAllBytes(temp.SettingsPath, original);
            blocked = false;
            window.RunTrayAction(new TrayMenuCommand(TrayMenu.ExitText, TrayMenuAction.Exit));
            Headless.Pump(() => Headless.Field<bool>(window, "closed"));
            Assert.True(shutdown);
            Assert.False(Headless.Field<bool>(window, "profilePending"));
        }
        finally
        {
            if (blocked) { try { Directory.Delete(temp.SettingsPath, true); } catch { } }
            if (!Headless.Field<bool>(window, "closed")) window.Close();
        }
    }

    [AvaloniaFact]
    public void NativeMenuKeepsTheStructureOfTheModel()
    {
        using var temp = new TempProfile();
        var (_, web) = WriteList(temp);
        new ActivityStore(temp.SettingsPath).AddFavorites(ActivityStore.Source(temp.SettingsPath, temp.ListPath), [web]);
        var window = Opened(temp);
        try
        {
            Headless.Pump(() => Headless.Field<Activity>(window, "activity").Favorites.Count == 1);
            var menu = window.BuildTrayMenu();
            // The first line is a command, the second a submenu, the third a separator: a same-name overload of the conversion
            // once resolved to itself and recursed, so the whole menu is built here (a stack overflow would fail the run).
            Assert.Equal([TrayMenu.OpenMainWindowText, TrayMenu.FavoritesText, TrayMenu.SettingsFolderText, TrayMenu.ExitText],
                menu.Items.OfType<NativeMenuItem>().Where(x => x is not NativeMenuItemSeparator).Select(x => x.Header));
            var favorites = Assert.IsType<NativeMenuItem>(menu.Items[1]);
            var demo = Assert.IsType<NativeMenuItem>(Assert.Single(favorites.Menu!.Items));
            Assert.Equal("Demo", demo.Header);
            var modes = demo.Menu!.Items.OfType<NativeMenuItem>().ToList();
            Assert.Equal([(TrayMenu.EnterpriseText, true), (TrayMenu.DesignerText, false)],
                modes.Select(x => (x.Header, x.IsEnabled)));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ABaseRemovedFromTheListIsNotLaunched()
    {
        using var temp = new TempProfile();
        var window = Opened(temp);
        try
        {
            // The tray action runs with the window hidden: the status line would be invisible, so the window comes back (audit P2-1).
            window.Hide();
            var favorite = new TrayFavorite("Удалённая", Guid.NewGuid(),
                ActivityStore.Source(temp.SettingsPath, temp.ListPath));
            window.RunTrayAction(new TrayMenuCommand(TrayMenu.EnterpriseText, TrayMenuAction.LaunchEnterprise, favorite));
            Assert.True(window.IsVisible);
            Assert.Contains("больше не в списке", Headless.Field<TextBlock>(window, "status").Text);
        }
        finally { window.Close(); }
    }
}
