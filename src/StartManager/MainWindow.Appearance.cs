using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using StartManager.Core;

namespace StartManager;

public sealed partial class MainWindow
{
    /// <summary>«Theme = System» follows the platform: a flip of the system theme makes the same stored list colours
    /// readable on the other field again. The styles keep their brushes, so only the colour of each brush changes.</summary>
    private void RefreshListColorBrushes()
    {
        var dark = Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
        foreach (var (brush, color) in listColorBrushes)
            if (ListColors.Readable(color, dark) is { } readable) brush.Color = Color.Parse(readable);
    }

    private async void OpenPreferences(string section)
    {
        if (reading || closed) return;
        if (!await ResolvePendingProfile() || closed) return;
        var settingsStore = store;
        var baseline = library;
        if (loadFailed)
        {
            reading = true;
            try { settingsStore = new LibraryStore(store.PathName); baseline = await Task.Run(settingsStore.Load); }
            catch (Exception ex) { if (!closed) status.Text = "Не удалось открыть настройки: " + LegacyImport.ErrorMessage(ex); return; }
            finally { reading = false; }
        }
        if (closed) return;
        var dialog = new SettingsWindow(baseline, store.PathName, section,
            async (path, client, appearance) =>
            {
                var next = baseline;
                var source = sharedList;
                if (path != baseline.ListPath || loadFailed)
                {
                    next = LibrarySources.Select(baseline, store.PathName, path);
                    source = path.Length == 0 ? null : new V8iStore(path);
                    if (source is not null) next = await Task.Run(() => source.Load(next));
                }
                return (next with { Executable = client, Appearance = appearance }, source);
            },
            async (next, source, import) =>
            {
                string? warning = null;
                if (import is not null)
                {
                    var result = await Task.Run(() => LegacyImport.Apply(import, settingsStore, activityStore));
                    next = result.Library; source = null; warning = result.FavoriteError;
                }
                else await Task.Run(() => settingsStore.Save(next));
                var common = await Task.Run(() => LoadCommonLists(next, settingsStore.PathName));
                if (closed) return (next, warning);
                var previousSource = ActivitySource; var collapseBefore = library.Appearance.CollapseGroupsOnStart;
                store = settingsStore; baseline = library = next; sharedList = source; commonLists = common;
                zoomChanged = false;
                // Before Refresh(): its platform scan must see the folders just saved.
                PlatformCatalog.UseFolders(next);
                listOverrideActive = false;
                loadFailed = false;
                collapsed.Clear(); collapsedSections.Clear(); search.Text = "";
                RebuildInterface(); Refresh(); await LoadActivity();
                // The startup collapse setting applies to the open window when it or the list is changed; other applies keep
                // their previous behavior (the groups and sections are left open).
                if (!closed && (collapseBefore != library.Appearance.CollapseGroupsOnStart || previousSource != ActivitySource))
                    RestoreSavedView();
                NoteTrayUnavailable();
                status.Text = warning ?? (import is null ? "Настройки сохранены. " + SourceDescription() : "Импорт завершён. Открыт локальный список.");
                return (library, warning);
            }, trayAvailable: TrayAvailable, autostart: Autostart.ForCurrentUser());
        dialog.HelpRequested = () => ShowShortHelpForSettings(dialog);
        dialog.RestartRequested = RestartForUpdate;
        await dialog.ShowDialog(this);
    }
}
