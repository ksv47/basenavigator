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

    // «Назначить цвет» of a group: a local setting of the profile, like the colour of a base and the folder of a group.
    // The list file is not touched, and a common list's group is refused with its reason in the status line.
    private async void AssignGroupColor(string group, int category)
    {
        if (loadFailed || reading || writing || closed || category is < 0 or > BaseCategory.Max) return;
        group = Groups.Normalize(group);
        if (bases.SelectedItem is not LibraryRow { Entry: null, Section: LibrarySection.None, Orphan: null } row ||
            !row.Group.Equals(group, StringComparison.OrdinalIgnoreCase))
        {
            status.Text = "Строка изменилась. Выберите группу заново.";
            return;
        }
        if (CommonGroupLocked(group)) return;
        if (!await ResolvePendingProfile() || closed) return;
        if (!Groups.All(library).Contains(group, StringComparer.OrdinalIgnoreCase))
        {
            status.Text = $"Группа «{group}» не найдена в списке.";
            return;
        }
        var next = Groups.WithColor(library, group, category);
        // The colour is a local setting, but its record ID comes from the open list: the same ID follows an external rename.
        if (category > 0 && sharedList?.GroupRecordId(group) is { } recordId)
            next = next with { GroupColors = [.. next.GroupColors.Select(x => x.Group.Equals(group, StringComparison.OrdinalIgnoreCase) ? x with { Id = recordId } : x)] };
        var selected = row.Key;
        BeginWriting("Сохранение цвета группы…");
        try
        {
            var settings = store; var profile = ProfileToSave(next);
            await Task.Run(() => settings.Save(profile));
            library = next; profilePending = false;
            BuildRows(selected);
            status.Text = category == 0 ? "Стандартный цвет группы." : $"Цвет группы: {BaseCategory.Name(category)}.";
        }
        catch (Exception ex)
        {
            status.Text = "Цвет группы не сохранён: " + LegacyImport.ErrorMessage(ex);
        }
        finally { EndWriting(false); }
    }
}
