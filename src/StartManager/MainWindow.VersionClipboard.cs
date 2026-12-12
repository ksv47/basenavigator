using StartManager.Core;

namespace StartManager;

public sealed partial class MainWindow
{
    /// <summary>«Копировать версию» / «Вставить версию» of the original (actV8CopyVersion, actV8PastVersion): the version and
    /// bitness of one base kept in this window until the program closes, as the original's FV8SavedVersion. Not the system
    /// clipboard: only a version of a base is kept, so nothing foreign is read or parsed.</summary>
    private PlatformVersionChoice? copiedVersion;

    // The original's «Копировать версию» (actV8CopyVersion): a base with a version of its own; a base that follows the common
    // settings has nothing to copy, as the original disables the item for it.
    private void CopyVersion()
    {
        if (loadFailed || reading || closed) return;
        if (bases.SelectedItem is not LibraryRow { Entry: { } entry }) return;
        if (PlatformVersions.Assigned(entry) is not { } choice)
        {
            status.Text = "У базы нет собственной версии платформы: копировать нечего.";
            return;
        }
        copiedVersion = choice;
        status.Text = "Версия платформы скопирована: " + PlatformVersions.Label(choice) + ".";
    }

    // The original's «Вставить версию» (actV8PastVersion): assigns the copied version to the base as «Назначить версию»
    // does — Version= of the record and the base's own rule — so the same conflict checks apply.
    private async void PasteVersion()
    {
        if (loadFailed || reading || closed) return;
        if (bases.SelectedItem is not LibraryRow { Entry: { } entry }) return;
        if (copiedVersion is not { } choice) { status.Text = "Версия платформы не скопирована: сначала выберите «Копировать версию»."; return; }
        if (ListLocked() || CommonLocked(entry)) return;
        if (library.Bases.All(x => x.Id != entry.Id)) { status.Text = GoneMessage; return; }
        var label = PlatformVersions.Label(choice);
        try
        {
            var (next, changed) = PlatformVersions.Assign(library, [entry.Id], choice);
            if (changed == 0) status.Text = $"Версия {label} уже назначена. " + SourceDescription();
            else if (await Persist(next, required: [entry.Id]))
            {
                Refresh();
                status.Text = $"Версия {label} назначена базе «{entry.Name}».";
            }
        }
        catch (ArgumentException ex) { status.Text = ex.Message; }
        RestoreListFocus();
    }
}
