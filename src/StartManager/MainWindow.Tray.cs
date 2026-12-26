using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;

namespace StartManager;

// The icon in the notification area (item 15 of the plan): the original's smTrayIcon and its menu (smTrayMenuShow). Avalonia 12
// has no separate event for the right button, so the icon's menu is native: the left click returns the main window, the right one
// opens «Открыть главное окно», «Избранные», «Каталог настроек» and «Выход». The popup window of favorites of the original
// (FormTrayForm) and its screenshot are later steps — reports/tray-20261210/plan.md.
public sealed partial class MainWindow
{
    private TrayIcon? tray;
    private NativeMenu? trayMenu;
    private Action? exitCompleted;
    private bool exiting;
    // «Выход» of the icon asked for the close: the close goes through the window's Closing, so a write in progress or an
    // unwritten local profile finishes first, and a later retry does not hide the window again.
    private bool exitRequested;
    // The window's Closing is waiting for the answer of the offer about an unwritten local profile: another retry of «Выход»
    // must not open the window's Closing a second time meanwhile (second audit round, R2-01).
    private bool resolvingProfile;
    // The headless platform has no notification area (Avalonia has no headless implementation of the icon): the tests say the icon
    // exists to check the hiding of the window itself (stage 3, src/StartManager.UiTests/TrayHidingUiTests.cs).
    private bool trayAssumed;
    // The same kind of test seam for the Linux host: a Windows headless run cannot ask the session bus, and the icon object may
    // outlive the host that shows it (audit R4-01 of 11.12).
    private bool trayHostLostForTest;
    // The last live answer about the host: the unavailability note stays while the host is gone and goes away when it returns.
    private bool trayHostGone;
    // The state the window had before it was hidden: minimizing to the icon must not lose the maximized window (GLM-07 of 11.12).
    private WindowState shownState = WindowState.Normal;

    /// <summary>The icon is created by the program once, before the window is shown: without a notification area (a session
    /// without the platform icon) the failure is only logged and the program works without the icon.</summary>
    internal void AttachTray(IClassicDesktopStyleApplicationLifetime lifetime)
    {
        // A shutdown the program starts itself (an update, the system session) must not look like the hiding of the window.
        lifetime.ShutdownRequested += (_, _) => exiting = true;
        if (tray is not null || !(OperatingSystem.IsWindows() || OperatingSystem.IsLinux())) return;
        // Linux shows the item only with a StatusNotifier watcher. Its host may be gone while the watcher still answers
        // «registered» (KDE's kded, live check of 11.12): the icon is created then, because a returning host shows the items
        // already registered, while the hiding stays off until a live host name appears (TrayHost.State).
        var hostState = TrayHost.State();
        if (hostState == TrayHost.TrayHostState.Unavailable) { AppLog.Warning("tray.unavailable.no_host"); return; }
        TrayIcon? icon = null;
        TrayIcons? icons = null;
        try
        {
            // The menu is built before the icon is published: a failure while its lines are built must not leave the window
            // hideable with an icon that has no «Выход» (audit TRAY-02). The icon goes into the collection and `tray` is
            // assigned only when both the icon and its menu are ready; the catch removes what was already added.
            // The menu object stays the same after that: Windows shows the menu it exported at the start, so the lines are
            // replaced in place (setting TrayIcon.Menu again did not reach the shown menu — checked live on 10.12).
            trayMenu = new NativeMenu();
            UpdateTrayMenu();
            icon = new TrayIcon { ToolTipText = "БазоНавигатор", IsVisible = true, Menu = trayMenu };
            // An icon without a picture would switch the hiding on behind an icon nobody can see: a missing picture counts as a
            // failure of the whole transaction, as a missing menu does (audit GLM-09 of 11.12).
            icon.Icon = TrayImage() ?? throw new InvalidOperationException("Значок программы не загружен из ресурсов.");
            icon.Clicked += (_, _) => ShowFromTray();
            // The collection is attached to the application, so the icon lives while the program runs (also with the window hidden).
            icons = TrayIcon.GetIcons(Application.Current!) ?? new TrayIcons();
            icons.Add(icon);
            TrayIcon.SetIcons(Application.Current!, icons);
            tray = icon;
            AppLog.Info("tray.created");
            // The icon exists, but no screen shows it now: the state line explains why the hiding is off until a host returns.
            if (hostState == TrayHost.TrayHostState.Stale) trayHostGone = true;
        }
        catch (Exception exception)
        {
            tray = null; trayMenu = null;
            try
            {
                if (icon is not null)
                {
                    if (icons is not null) icons.Remove(icon);
                    icon.Dispose();
                }
            }
            catch (Exception cleanup) { AppLog.Warning("tray.dispose.failed", cleanup); }
            AppLog.Warning("tray.create.failed", exception);
        }
    }

    /// <summary>Only the exit path, without the platform icon: what the headless tests can check (the icon itself has no
    /// headless platform implementation).</summary>
    internal void AttachExit(Action completed) => exitCompleted = completed;

    /// <summary>The headless tests say the icon exists: the hiding of the window is checked without the platform icon.</summary>
    internal void AssumeTrayIcon(bool available = true) => trayAssumed = available;

    /// <summary>The headless tests say the Linux StatusNotifier host is gone while the icon is assumed (audit R4-01).</summary>
    internal void AssumeTrayHostLost(bool lost = true) => trayHostLostForTest = lost;

    /// <summary>The icon exists: the window may be hidden into it (a platform without the icon keeps the window on the screen).</summary>
    internal bool TrayAvailable => tray is not null || trayAssumed;

    // Stage 3 of the plan: the closing button, minimizing and Escape hide the window while the icon is there and the settings say
    // so. The handlers live with the window from its construction and read the profile at every event, so a change in «Настройки»
    // works without a restart. The hiding of the closing button is in the window's Closing (MainWindow's constructor): only that
    // handler knows whether the close is the user's or the program's own.
    private void HookTrayHiding()
    {
        // Avalonia 12 has no StateChanged event of a window: the window state is an ordinary property of it.
        PropertyChanged += (_, e) =>
        {
            if (e.Property != WindowStateProperty) return;
            // The state the window returns to: hiding by minimizing must not turn a maximized window into a normal one (GLM-07).
            if (WindowState != WindowState.Minimized)
            {
                shownState = WindowState;
                // A release found before the window was restored from the task bar waits until now (AUD-01 of 13.12). The post
                // keeps the dialog out of the property-change notification itself.
                if (IsVisible && !resolvingProfile && !exitRequested)
                    Avalonia.Threading.Dispatcher.UIThread.Post(PublishPendingUpdate);
            }
            else if (HidesToTray(TrayHideReason.Minimize)) HideToTray("minimize");
        };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            // Escape of a drag (MainWindow.DragDrop), of an open popup and of a text field is theirs, as before.
            if (e.Key != Key.Escape || e.Handled || dragging) return;
            if (!HidesToTray(TrayHideReason.Escape, DialogLayout.HasOpenPopup(this), TextInputFocused())) return;
            e.Handled = true;
            HideToTray("escape");
        }, RoutingStrategies.Tunnel);
    }

    private bool HidesToTray(TrayHideReason reason, bool popupOpen = false, bool textInputFocused = false) =>
        TrayHiding.ShouldHide(library, reason, new TrayHideState(IconShown(), exiting, popupOpen, textInputFocused));

    // The icon is there and really shown. Windows keeps it while the program runs; on Linux the StatusNotifier host may restart or
    // be reloaded and take the icon with it, so the host is asked again before every hide: a lost icon must not leave the window
    // unreachable (audit GLM-08 of 11.12). On KDE the watcher's own answer is not enough — kded keeps saying «registered» after
    // plasmashell is stopped — so TrayHost requires the live host name there (live check of 11.12). The answer is cheap and the
    // settings page still explains the state. A headless test cannot ask the session bus (GitHub's Ubuntu runner has no host):
    // there AssumeTrayIcon is the answer, and AssumeTrayHostLost simulates the host that went away (CI run 48821929377).
    private bool IconShown()
    {
        if (tray is null && !trayAssumed) return false;
        if (!trayHostLostForTest && (trayAssumed || TrayHost.IsAvailable()))
        {
            // The host came back: the note about hiding being off is no longer true.
            if (trayHostGone) { trayHostGone = false; NoteTrayUnavailable(); }
            return true;
        }
        trayHostGone = true;
        AppLog.Warning("tray.host.lost");
        NoteTrayUnavailable();
        return false;
    }

    // The window leaves the screen and the task bar; the icon stays (it belongs to the application, not to the window). The window
    // state is kept as it is: ShowFromTray brings the window back in the normal state, so a hidden minimized window returns normal.
    private void HideToTray(string code)
    {
        if (closed || !IsVisible) return;
        AppLog.Info("tray.hide." + code);
        Hide();
    }

    // Escape belongs to a text field first (the search box, the executable path, a name being typed): the focus may sit on a part
    // of the field (its text presenter), so the visual ancestors are searched too.
    private bool TextInputFocused() => FocusManager?.GetFocusedElement() is Control focused &&
        focused.GetSelfAndVisualAncestors().OfType<TextBox>().Any();

    // «Свернуть в трэй» after a launch: without a live icon the window would be lost, so it stays and the status line says why.
    // The check is the same live one as every other hide: a Linux host that vanished after the icon was attached must not hide
    // the window either (audit R4-01 of 11.12).
    private void HideAfterLaunch()
    {
        if (IconShown()) { HideToTray("after_launch"); return; }
        status.Text += " Значок в области уведомлений недоступен: окно не скрыто в трэй.";
    }

    /// <summary>The after-launch hiding as the decision alone: a headless run cannot start 1C (audit R4-01).</summary>
    internal void HideAfterLaunchForTest() => HideAfterLaunch();

    // The icons of the notification area are not on every platform (Linux without a StatusNotifier host): the hiding settings
    // then cannot work. The status line says so after the profile is read, and the note travels with SourceDescription(): the
    // list notices, the update check and the reloads rebuild that text, so a one-time append to status.Text was lost (found
    // live on the Linux VM, 10.12). The settings page says the same while the icon is missing.
    private string trayNote = "";
    private void NoteTrayUnavailable()
    {
        // The icon object may still exist while the screen has no icon: the Linux host took it away (audit R4-01).
        if (TrayAvailable && !trayHostGone) { trayNote = ""; return; }
        if (!(library.HideToTrayOnClose || library.HideToTrayOnMinimize || library.HideToTrayOnEscape ||
            library.AfterLaunch == AfterLaunchAction.Tray)) { trayNote = ""; return; }
        if (trayNote.Length == 0) AppLog.Warning("tray.unavailable.hiding_off");
        trayNote = "Значок в области уведомлений недоступен: окно не будет скрываться в трэй.";
    }

    // Windows builds the handle from the ICO data; the Linux StatusNotifierItem gets the PNG picture (the same file the dialogs use).
    private static WindowIcon? TrayImage()
    {
        var resource = OperatingSystem.IsWindows() ? "avares://BaseNavigator/Assets/basenavigator.ico" : "avares://BaseNavigator/Assets/basenavigator.png";
        try
        {
            using var stream = Avalonia.Platform.AssetLoader.Open(new Uri(resource));
            return new WindowIcon(stream);
        }
        catch (Exception exception) { AppLog.Warning("tray.icon.failed", exception); return null; }
    }

    private void DetachTray()
    {
        if (tray is not { } icon) return;
        tray = null; trayMenu = null;
        try
        {
            if (Application.Current is { } current && TrayIcon.GetIcons(current) is { } icons) icons.Remove(icon);
            icon.Dispose();
        }
        catch (Exception exception) { AppLog.Warning("tray.dispose.failed", exception); }
    }

    /// <summary>The window comes back from the icon: in the state it had before the hiding (the original's TrayShow). The remembered
    /// state is given to the platform before the window is shown: showing a hidden window restores the state the platform last showed
    /// it in (the normal one), and the check after Show() no longer saw a minimized window — Show() had already reset it. A maximized
    /// window therefore came back normal, also when it had been hidden by the closing button (live check of 11.12). The assignment is
    /// made even when the managed state already matches: the platform setter is what makes Show() use it. A visible maximized window
    /// is not turned into a normal one (audit GLM-07 of 11.12).</summary>
    internal void ShowFromTray()
    {
        if (closed) return;
        if (!IsVisible)
        {
            WindowState = shownState;
            Show();
        }
        else if (WindowState == WindowState.Minimized) WindowState = shownState;
        Activate();
        // The offer of a found release waited while the window sat in the tray: now it can come up (audit GLM-01 of 11.12).
        if (!resolvingProfile && !exitRequested) PublishPendingUpdate();
    }

    /// <summary>A modal dialog owned by the main window cannot open over a hidden one (Avalonia's ShowDialog refuses a non-visible
    /// owner): a tray launch that has to ask or report brings the window back first; a start that needs no dialog stays hidden.
    /// A minimized window comes back too: a dialog over it would be an unexpected window at login (AUD-01 of 13.12).</summary>
    internal void ShowForDialog()
    {
        if (!closed && (!IsVisible || WindowState == WindowState.Minimized)) ShowFromTray();
    }

    /// <summary>The favorites of the open list and of the common lists, as the section «Избранное» of the main window shows them.</summary>
    internal IReadOnlyList<TrayFavorite> TrayFavorites() =>
        [.. ShownBases().Where(IsFavorite)
            .Select(x => new TrayFavorite(x.Name, x.Id, SourceOf(x), x.Kind != ConnectionKind.Web))];

    // Rebuilt when the favorites or the shown bases change; the platform icon shows the lines of the same menu it exported first.
    private void UpdateTrayMenu()
    {
        if (trayMenu is not { } menu) return;
        var favorites = TrayFavorites();
        menu.Items.Clear();
        foreach (var item in TrayMenu.Build(favorites)) menu.Add(ToNativeLine(item));
    }

    /// <summary>The native menu of the current favorites: one line per favorite with both modes under it. Built apart from the icon,
    /// so the headless tests check the conversion (the platform icon does not exist there).</summary>
    internal NativeMenu BuildTrayMenu() => ToNativeMenu(TrayMenu.Build(TrayFavorites()));

    // The names differ on purpose: same-name overloads of a static and an instance method made the command line resolve to the
    // TrayMenuItem method and recurse (a stack overflow found by the first live start of 10.12).
    private NativeMenu ToNativeMenu(IReadOnlyList<TrayMenuItem> items)
    {
        var menu = new NativeMenu();
        foreach (var item in items) menu.Add(ToNativeLine(item));
        return menu;
    }

    private NativeMenuItemBase ToNativeLine(TrayMenuItem item) => item switch
    {
        TrayMenuSeparator => new NativeMenuItemSeparator(),
        TrayMenuLabel label => new NativeMenuItem(label.Header) { IsEnabled = false },
        TrayMenuSubmenu submenu => new NativeMenuItem(submenu.Header) { Menu = ToNativeMenu(submenu.Items) },
        TrayMenuCommand command => ToNativeCommand(command),
        _ => throw new ArgumentOutOfRangeException(nameof(item))
    };

    private NativeMenuItem ToNativeCommand(TrayMenuCommand command)
    {
        var item = new NativeMenuItem(command.Header) { IsEnabled = command.Enabled };
        item.Click += (_, _) => RunTrayAction(command);
        return item;
    }

    internal void RunTrayAction(TrayMenuCommand command)
    {
        switch (command.Action)
        {
            case TrayMenuAction.OpenMainWindow: ShowFromTray(); break;
            case TrayMenuAction.OpenSettingsFolder: OpenSettingsFolder(); break;
            case TrayMenuAction.Exit: ExitProgram(); break;
            case TrayMenuAction.LaunchEnterprise:
            case TrayMenuAction.LaunchDesigner:
                if (command.Favorite is { } favorite) LaunchFromTray(favorite, command.Action == TrayMenuAction.LaunchDesigner);
                break;
        }
    }

    /// <summary>«Выход» of the menu: the window closes as by its own closing button, so the view is saved and a write in progress
    /// or an unwritten local profile is handled first (the Closing guards of the window); the lifetime then ends the program
    /// (ShutdownMode.OnMainWindowClose). The forced lifetime.Shutdown() is not used: in Avalonia 12.2.1 it ignores a cancelled
    /// Closing (`ignoreCancel`) and could stop the process in the middle of a profile or list write (audit TRAY-01).</summary>
    internal void ExitProgram()
    {
        if (closed || exitRequested) return;
        exitRequested = true;
        AppLog.Info("program.exit.asked");
        TryExit();
    }

    // The transient waits of the window's Closing: a list/profile write and a cache cleanup. An unwritten local profile is not a
    // wait — the Closing offers to save a copy, to continue without it or to cancel — and the offer brings the window back
    // itself, because Avalonia refuses a modal dialog over a hidden owner (second audit round, R2-01). EndWriting and the end of
    // the cache cleanup call ExitWhenRequested() again.
    private void TryExit()
    {
        if (closed || !exitRequested || resolvingProfile) return;
        if (writing || cacheBusy)
        {
            // The menu gives no answer otherwise and looks broken on a slow share: say what the exit waits for (audit GLM-06).
            status.Text = writing ? "Программа закроется после завершения записи." : "Программа закроется после окончания очистки временных файлов.";
            AppLog.Info("program.exit.deferred");
            return;
        }
        exiting = true;
        Close();
        // The window's Closing decides from here: it either continues into the offer (the retry comes back through EndWriting) or
        // clears the marks itself when the offer was cancelled; a close refused by a write that started meanwhile ends in
        // EndingRefused. The closed window reports the exit (Closed, MainWindow.cs), also when the offer came first.
        // An owned window may refuse the close while its work runs (a backup, a download, a settings save, a copy): the program then
        // stays open, and the marks must roll back, or «Выход» is ignored for the rest of the session, the hiding by the closing
        // button, minimizing and Escape stops working, and the next end of a write closes the program by surprise (audit GLM-03).
        if (closed || resolvingProfile || writing || cacheBusy) return;
        exitRequested = false; exiting = false;
        ForgetRestart();
        AppLog.Info("program.exit.refused");
        status.Text = "Окно не закрыто: завершите работу открытых окон программы и повторите «Выход».";
        if (!IsVisible) ShowFromTray();
    }

    /// <summary>The deferred exit is repeated after the work the close waits for has ended (a test seam as well: the headless
    /// tests set the busy field and call this instead of waiting for a real write).</summary>
    internal void ExitWhenRequested()
    {
        if (exitRequested && !closed) Avalonia.Threading.Dispatcher.UIThread.Post(TryExit);
    }

    // A close the program or the OS started was refused (a write in progress): a hidden window must show why the program is still
    // running, and the next close follows the settings again. An exit asked for with «Выход» is deferred instead (TryExit), so
    // this runs only for a shutdown the lifetime started.
    private void EndingRefused()
    {
        if (!exiting) return;
        exiting = false;
        if (!closed && !IsVisible) ShowFromTray();
    }

    private void OpenSettingsFolder()
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(store.PathName));
        if (folder is null) return;
        OpenFolder(folder);
    }

    // The base is looked up by its ID and the key of its list at the click: the list may have been reloaded or the base removed
    // since the menu was built. A missing base is said, not launched (the original keeps its ID and would start nothing).
    private void LaunchFromTray(TrayFavorite favorite, bool designer)
    {
        if (closed) return;
        // A status line is all these answers are: on a hidden window the user would not see it, so the window comes back.
        if (loadFailed || reading) { status.Text = MainCommands.BusyText; ShowForDialog(); return; }
        var entry = ShownBases().FirstOrDefault(x => x.Id == favorite.Id && SourceOf(x) == favorite.Source);
        if (entry is null)
        {
            status.Text = $"База «{favorite.Name}» больше не в списке. Откройте меню значка заново.";
            ShowForDialog();
            return;
        }
        if (designer && entry.Kind == ConnectionKind.Web) { status.Text = MainCommands.WebDesignerText; ShowForDialog(); return; }
        LaunchEntry(entry, designer);
    }
}


