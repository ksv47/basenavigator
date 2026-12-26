using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using StartManager.Core;

namespace StartManager;

public sealed partial class MainWindow
{
    // A newer release found by the startup check of the «уведомлять» way: offered until it is downloaded or the program closes.
    private ReleaseInfo? offeredRelease;
    private string offeredRepository = "";
    private bool updateDownloading, updateOfferOpen;
    private readonly PendingUpdateNotice pendingUpdate = new();
    private Avalonia.Threading.DispatcherTimer? pendingUpdateTimer;

    /// <summary>Shows the result of the startup check once the list is neither read nor written and, for the offer, no other
    /// window of the program is open; until then it is retried every half second.</summary>
    private void PublishPendingUpdate()
    {
        if (closed) { pendingUpdateTimer?.Stop(); return; }
        // A modal dialog of this window cannot open over a hidden or minimized owner: Avalonia refuses a hidden one, and a
        // dialog over a minimized window is an unexpected window at login (audit GLM-01 of 11.12, AUD-01 of 13.12). Such a
        // window therefore counts as «another window is open» for the offer, and the return of the window publishes it again
        // (ShowFromTray or the restore from the task bar).
        var (publish, show) = pendingUpdate.Take(reading || writing || updateOfferOpen,
            OwnedWindows.Any(x => x != shortHelp) || !IsVisible || WindowState == WindowState.Minimized);
        if (publish) status.Text = loadFailed ? updateNotice + " · " + status.Text : SourceDescription();
        if (show) ShowUpdateOffer(automatic: true);
        if (!pendingUpdate.Waiting) { pendingUpdateTimer?.Stop(); return; }
        // While the window is hidden there is nothing to retry every half second: showing the window calls this again.
        if (!IsVisible) { pendingUpdateTimer?.Stop(); return; }
        if (pendingUpdateTimer is null)
        {
            pendingUpdateTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            pendingUpdateTimer.Tick += (_, _) => PublishPendingUpdate();
        }
        pendingUpdateTimer.Start();
    }

    /// <summary>The status bar opens the offer while it shows the notice of the found version.</summary>
    private bool UpdateOfferShown => offeredRelease is not null && !updateDownloading && updateNotice is { Length: > 0 } notice &&
        status.Text?.Contains(notice, StringComparison.Ordinal) == true;

    /// <summary>A test seam: the startup check has found a release. The real check needs the network and the updater, so the headless
    /// tests arm the offer themselves and check that a hidden window does not lose it (audit GLM-01 of 11.12).</summary>
    internal void OfferUpdateForTest(ReleaseInfo release, string repository = "")
    {
        offeredRelease = release; offeredRepository = repository;
        updateNotice = $"Доступна версия {release.Version}";
        pendingUpdate.Found(offers: true);
        PublishPendingUpdate();
    }

    /// <summary>The offer is still waiting for a moment it can be shown (the window hidden, the list busy or another window open).</summary>
    internal bool UpdateOfferWaiting => pendingUpdate.Waiting;

    private void AttachUpdateNotice()
    {
        void Show()
        {
            var clickable = UpdateOfferShown;
            status.Cursor = clickable ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
            ToolTip.SetTip(status, clickable ? status.Text + "\nЩёлкните, чтобы открыть окно обновления." : status.Text);
        }
        status.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) Show(); };
        status.PointerPressed += (_, e) =>
        {
            if (!UpdateOfferShown || !e.GetCurrentPoint(status).Properties.IsLeftButtonPressed) return;
            e.Handled = true; ShowUpdateOffer(automatic: false);
        };
        Show();
    }

    // The original's FormUpdateInfo «Обновление StartManager 1.4»: the icon and the heading, the versions, the release
    // description; «Напомнить позже» on the left, «Загрузить» on the right (bold, the default). By the user's choice there is
    // no countdown, no automatic download and no «Загрузить дистрибутив»: «Загрузить» is «Установить обновление» of
    // «Настройки → Автообновление» — the release is prepared now and applied by the helper after the program closes.
    // While it downloads the window stays with the stage and a bar, its buttons wait; closing it cancels the download (gh is
    // stopped, its folder removed) and the window closes once it has stopped — as the window of a backup.
    private async void ShowUpdateOffer(bool automatic)
    {
        if (offeredRelease is not { } release || closed || updateDownloading || updateOfferOpen) return;
        // Nobody can click the notice of a hidden or minimized window, and the automatic call is held in PublishPendingUpdate:
        // this is the last guard before the dialog, so a release that is not shown now stays pending instead of ending the
        // program (GLM-01) or coming up over a minimized autostart window (AUD-01 of 13.12).
        if (!IsVisible || WindowState == WindowState.Minimized) { pendingUpdate.HoldOffer(); AppLog.Info("update.offer.hidden"); return; }
        // Opened from the notice: it does not come up by itself afterwards (PendingUpdateNotice decides the automatic one).
        if (!automatic) pendingUpdate.Settled();
        if (Updater.ChangedInThisProcess)
        {
            offeredRelease = null;
            status.Text = "Обновление уже подготовлено в этом сеансе — перезапустите программу.";
            return;
        }
        var current = Program.CurrentVersion;
        // The original's bsDialog: a fixed window, its height by the content (step 3e).
        var dialog = new Window { Title = UpdateOffer.Title, Width = 556, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            CanResize = false, CanMinimize = false, CanMaximize = false };
        // As the dialogs of steps 3a–3d: the white heading of the original's forms, then the message and the group of the notes.
        var heading = BackupDialogs.Heading(UpdateOffer.Heading, "", typography.DialogSize);
        var message = DialogLayout.Label(UpdateOffer.Message(release.Version, current));
        // Issue #4: the release description scrolls in its own field, not the whole body of the offer — a long release no longer
        // makes the window as tall as the notes. The field takes about 40 % of the working area, its own scrollbar appears when the
        // notes are longer, and it is never shorter than six lines of the dialog font. The window-sized FitToScreen cap stays.
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var workingHeight = screen is null ? 720 : screen.WorkingArea.Height / screen.Scaling;
        var line = Math.Ceiling(UiTypography.Measure("Йру", typography.DialogFamily, typography.DialogSize).Height);
        var notesMin = Math.Ceiling(line * 6 + 6);
        var notes = new TextBox { Text = UpdateOffer.Notes(release.Notes), IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            Background = UiColors.Field, MinHeight = notesMin, MaxHeight = Math.Max(notesMin, Math.Round(workingHeight * .4)) };
        ScrollViewer.SetVerticalScrollBarVisibility(notes, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        AutomationProperties.SetName(notes, "Описание выпуска");
        var stage = new TextBlock { TextWrapping = TextWrapping.Wrap, IsVisible = false };
        var bar = SettingsWindow.UpdateBar();
        // The stage and the bar appear together, only while the download runs: an empty line would leave a gap in the offer.
        var progressRow = new StackPanel { Spacing = 6, IsVisible = false };
        progressRow.Children.Add(stage); progressRow.Children.Add(bar);
        var body = new StackPanel { Spacing = 12 };
        body.Children.Add(message);
        body.Children.Add(DialogLayout.Group("Информация о выпуске", notes, typography.DialogSize, line: true));
        body.Children.Add(progressRow);
        var buttons = new DockPanel();
        var later = SettingsWindow.Command("Напомнить позже", () => dialog.Close(false)); later.IsCancel = true;
        var keep = library.KeepVersions; var repository = offeredRepository; var proxy = library.UpdateProxy;
        CancellationTokenSource? running = null;
        OfferResult? result = null;
        Button download = null!;
        async Task Download()
        {
            if (running is not null || closed) return;
            using var cancel = new CancellationTokenSource();
            running = cancel; updateDownloading = true;
            later.IsEnabled = false; download.IsEnabled = false;
            stage.Text = new UpdateProgress(UpdateStage.Downloading).Text; stage.IsVisible = bar.IsVisible = progressRow.IsVisible = true;
            var finished = false;
            var progress = new Progress<UpdateProgress>(p => { if (!finished) { stage.Text = p.Text; SettingsWindow.ShowUpdateProgress(bar, p); } });
            try
            {
                // Once the package is prepared the offer ends, also when the helper does not start: the package stays pending and
                // the next start of the program starts the helper (the notice says so); a retry would only meet the restart rule.
                result = new(await Task.Run(() =>
                {
                    try { return Program.CreateUpdater(repository, keep, (proxy, store.PathName)).StageAndLaunch(release, current, Updater.CurrentRuntime, Program.LightBuild,
                        Program.RestartArguments, progress, cancel.Token); }
                    finally { finished = true; }
                }), null);
            }
            catch (Exception ex) { result = new(null, ex); }
            finally { running = null; }
            dialog.Close(true);
        }
        download = SettingsWindow.Command("Загрузить", Download); download.IsDefault = true; download.FontWeight = FontWeight.Bold;
        dialog.Closing += (_, e) =>
        {
            if (running is not { } cancel) return;
            e.Cancel = true;
            if (!cancel.IsCancellationRequested) { cancel.Cancel(); stage.Text = "Отмена загрузки… Дождитесь её остановки."; }
        };
        DockPanel.SetDock(later, Dock.Left); DockPanel.SetDock(download, Dock.Right);
        later.HorizontalAlignment = HorizontalAlignment.Left; download.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Children.Add(later); buttons.Children.Add(download);
        // The body does not scroll (issue #4): the notes field scrolls instead, so the window keeps a bounded height with its
        // buttons in place; FitToScreen still caps it by MaxHeight on a short working area (audit P3 of 09.12).
        dialog.Content = BackupDialogs.WithHeading(heading, DialogLayout.Frame(body, buttons, scrollBody: false));
        typography.ApplyDialog(dialog);
        later.Margin = download.Margin = new Thickness(0);
        dialog.Opened += (_, _) => download.Focus();
        updateOfferOpen = true;
        try { await dialog.ShowDialog<bool>(this); }
        catch (Exception exception)
        {
            // The window was hidden while the offer was prepared, or Avalonia refused the dialog for another reason: the offer waits
            // for the window instead of ending the program with an exception out of an async void (audit GLM-01 of 11.12).
            AppLog.Warning("update.offer.failed", exception);
            pendingUpdate.HoldOffer();
            if (!closed && !reading && !writing) status.Text = SourceDescription();
            return;
        }
        finally { updateOfferOpen = false; updateDownloading = false; }
        // «Напомнить позже» (or the window closed): it does not come up by itself again in this session; the notice still opens it.
        if (result is null) { pendingUpdate.Settled(); if (!closed) RestoreListFocus(); return; }
        OfferDownloaded(release, result);
        // The helper waits: the restart is the user's answer now, not a side effect of a later «Выход» (issue #5).
        if (result.Staged is { HelperError: null } && !closed) await OfferRestart(release.Version, Program.CreateUpdater(repository, keep));
    }

    // The restart the user agreed to: its request is taken back when the program does not close after all.
    private Updater? restartUpdater;

    internal async Task OfferRestart(Version version, Updater updater)
    {
        try
        {
            if (await UpdateRestart.Ask(this, typography, version) && !closed) RestartForUpdate(updater);
        }
        catch (Exception ex)
        {
            // The window was hidden meanwhile: the version is installed on exit all the same.
            AppLog.Warning("update.restart.failed", ex);
        }
    }

    /// <summary>Closes the program as «Выход» does and has the helper start the installed version. Null when the program closes
    /// (now or once the write in progress has ended), otherwise the reason it stays open; no later exit restarts it then.</summary>
    internal string? RestartForUpdate(Updater updater)
    {
        if (closed) return null;
        try { updater.RequestRestart(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Warning("update.restart.failed", ex);
            return status.Text = $"Перезапуск не выполнен: {LegacyImport.ErrorMessage(ex)} Версия будет установлена после закрытия программы.";
        }
        restartUpdater = updater;
        AppLog.Info("update.restart.asked");
        ExitProgram();
        return closed || restartUpdater is not null ? null : status.Text;
    }

    /// <summary>The exit was refused or cancelled: the next one is an ordinary exit again.</summary>
    private void ForgetRestart()
    {
        if (restartUpdater is not { } updater) return;
        restartUpdater = null;
        try { updater.CancelRestart(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLog.Warning("update.restart.cancel_failed", ex); }
    }

    /// <summary>What «Загрузить» of the offer came to: the prepared release, or why not (a cancel is an OperationCanceledException).</summary>
    private sealed record OfferResult(StagedUpdate? Staged, Exception? Failure);

    private void OfferDownloaded(ReleaseInfo release, OfferResult result)
    {
        if (result.Staged is { } staged)
        {
            AppLog.Info(staged.HelperError is null ? "update.offer.staged" : "update.offer.helper_failed");
            offeredRelease = null;
            updateNotice = staged.Notice;
        }
        else if (result.Failure is OperationCanceledException)
        {
            // Nothing was prepared: the offer stays, a click on the notice opens the window again.
            AppLog.Info("update.offer.cancelled");
            // Short enough for the status line of a narrow window (07.11).
            updateNotice = $"Загрузка версии {release.Version} отменена";
        }
        else
        {
            AppLog.Warning("update.offer.failed", result.Failure);
            updateNotice = $"Версия {release.Version} не загружена: {LegacyImport.ErrorMessage(result.Failure ?? new InvalidOperationException())}";
        }
        if (closed) return;
        if (!reading && !writing) status.Text = SourceDescription();
        RestoreListFocus();
    }
}
