using StartManager.Core;

namespace StartManager;

public sealed partial class MainWindow
{
    /// <summary>«Назначить цвет» of the original: the colour is a local setting of the base (the original keeps it in its own
    /// config by the base ID), so only the profile is written and the .v8i is left untouched. The row is rebuilt in place, as
    /// after the favorite mark, so the list is not read again.</summary>
    private async void AssignCategory(int category)
    {
        if (loadFailed || reading || writing || closed) return;
        if (bases.SelectedItem is not LibraryRow { Entry: { } entry }) return;
        if (CommonOf(entry) is not null)
        {
            status.Text = "База общего списка: локальные настройки для неё не сохраняются, цвет недоступен.";
            return;
        }
        if (!PersistentIdentity(entry))
        {
            status.Text = "В записи .v8i нет постоянного ID: цвет базы не сохранится после перечитывания списка.";
            return;
        }
        if (library.Bases.All(x => x.Id != entry.Id)) return;
        if (!await ResolvePendingProfile() || closed) return;
        var updated = entry with { Category = category };
        var next = library with { Bases = library.Bases.Select(x => x.Id == entry.Id ? updated : x).ToList() };
        var selected = (bases.SelectedItem as LibraryRow)?.Key;
        BeginWriting("Сохранение цвета базы…");
        try
        {
            var settings = store; var profile = ProfileToSave(next);
            await Task.Run(() => settings.Save(profile));
            library = next; profilePending = false;
            BuildRows(selected);
            status.Text = category == 0 ? "Стандартный цвет базы." : $"Цвет базы: {BaseCategory.Name(category)}.";
        }
        catch (Exception ex)
        {
            status.Text = "Цвет базы не сохранён: " + LegacyImport.ErrorMessage(ex);
        }
        finally { EndWriting(false); }
    }
}
