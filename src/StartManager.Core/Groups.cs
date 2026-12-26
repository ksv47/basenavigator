namespace StartManager.Core;

public static class Groups
{
    public static string Normalize(string path) => string.Join('/', path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    public static string Parent(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";
    public static bool Contains(string parent, string path) => path.Equals(parent, StringComparison.OrdinalIgnoreCase) || path.StartsWith(parent + "/", StringComparison.OrdinalIgnoreCase);

    public static List<string> All(Library library)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in library.Groups.Concat(library.Bases.Select(x => x.Group)))
        {
            var path = group;
            while (path.Length > 0) { result.Add(path); path = Parent(path); }
        }
        return result.OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static Library Rename(Library library, string original, string target)
    {
        target = Normalize(target);
        if (target.Length == 0 || target.Any(char.IsControl)) throw new ArgumentException("Введите имя группы.");
        var groups = All(library);
        if (groups.Any(x => x.Equals(target, StringComparison.OrdinalIgnoreCase) && !x.Equals(original, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Такая группа уже существует.");
        if (original.Length == 0) return library with { Groups = groups.Append(target).ToList() };
        if (!groups.Contains(original, StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("Группа не найдена.");
        if (target.StartsWith(original + "/", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Нельзя переместить группу внутрь себя.");
        string Map(string value) => Contains(original, value) ? target + value[original.Length..] : value;
        return library with { Groups = groups.Select(Map).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), Bases = library.Bases.Select(x => x with { Group = Map(x.Group) }).ToList(),
            GroupFolders = MapFolders(library.GroupFolders, Map), GroupColors = MapColors(library.GroupColors, Map) };
    }

    /// <summary>The items of one level of the tree: its groups (full paths) and its bases, already in the order of the column.
    /// Groups go first; with <paramref name="mixed"/> (the original's «Отображать группы сверху» off under the sort by name)
    /// groups and bases are ordered together by their shown name, a group first of equal names.</summary>
    public static IReadOnlyList<(string? Group, BaseEntry? Entry)> Level(IEnumerable<string> groups, IEnumerable<BaseEntry> bases, bool mixed, bool descending)
    {
        var items = groups.Select(x => (Name: x.Split('/')[^1], Group: (string?)x, Entry: (BaseEntry?)null))
            .Concat(bases.Select(x => (x.Name, Group: (string?)null, Entry: (BaseEntry?)x)));
        if (mixed)
        {
            var names = StringComparer.CurrentCultureIgnoreCase;
            items = descending ? items.OrderByDescending(x => x.Name, names).ThenBy(x => x.Entry is not null)
                : items.OrderBy(x => x.Name, names).ThenBy(x => x.Entry is not null);
        }
        return [.. items.Select(x => (x.Group, x.Entry))];
    }

    public static Library RemoveEmpty(Library library, string group)
    {
        if (library.Bases.Any(x => Contains(group, x.Group)) || All(library).Any(x => x.StartsWith(group + "/", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Сначала переместите базы и вложенные группы. Удаляется только пустая группа.");
        return library with { Groups = All(library).Where(x => !x.Equals(group, StringComparison.OrdinalIgnoreCase)).ToList(),
            GroupFolders = library.GroupFolders.Where(x => !Contains(group, Normalize(x.Group))).ToList(),
            GroupColors = library.GroupColors.Where(x => !Contains(group, Normalize(x.Group))).ToList() };
    }

    /// <summary>The folder of the group itself, empty when it has none.</summary>
    public static string Folder(Library library, string group) =>
        library.GroupFolders.LastOrDefault(x => Normalize(x.Group).Equals(group, StringComparison.OrdinalIgnoreCase))?.Folder ?? "";

    /// <summary>«Назначить цвет» of the group: 1–7 of the palette of <see cref="BaseCategory"/>, 0 for «Стандартный» and no entry.</summary>
    public static int Color(Library library, string group)
    {
        var path = Normalize(group);
        return path.Length == 0 ? 0 : library.GroupColors.LastOrDefault(x => Normalize(x.Group).Equals(path, StringComparison.OrdinalIgnoreCase))?.Category ?? 0;
    }

    /// <summary>The library with the group's colour set; 0 removes the entry, unknown fields of the record stay. A group is required.</summary>
    public static Library WithColor(Library library, string group, int category)
    {
        group = Normalize(group);
        if (group.Length == 0) throw new ArgumentException("Не указана группа.");
        if (category is < 0 or > BaseCategory.Max) throw new ArgumentException("Неизвестный цвет группы.");
        var existing = library.GroupColors.LastOrDefault(x => Normalize(x.Group).Equals(group, StringComparison.OrdinalIgnoreCase));
        var rest = library.GroupColors.Where(x => !Normalize(x.Group).Equals(group, StringComparison.OrdinalIgnoreCase)).ToList();
        return library with { GroupColors = category == 0 ? rest
            : rest.Append((existing ?? new GroupColor()) with { Group = group, Category = category }).ToList() };
    }

    /// <summary>The folder for a new base of the group: its own or, as the original's GetParentFolder, its parent's (one level only).</summary>
    public static string InheritedFolder(Library library, string group)
    {
        group = Normalize(group);
        if (group.Length == 0) return "";
        return Folder(library, group) is { Length: > 0 } own ? own : Parent(group) is { Length: > 0 } parent ? Folder(library, parent) : "";
    }

    /// <summary>The library with the group's folder set; an empty folder removes the setting. Unknown fields of the record stay.</summary>
    public static Library WithFolder(Library library, string group, string folder)
    {
        group = Normalize(group); folder = folder.Trim();
        if (folder.Any(char.IsControl)) throw new ArgumentException("Каталог группы содержит недопустимые символы.");
        if (folder.Length > 0 && !Path.IsPathFullyQualified(folder)) throw new ArgumentException("Каталог группы: укажите полный путь или оставьте поле пустым.");
        var existing = library.GroupFolders.LastOrDefault(x => Normalize(x.Group).Equals(group, StringComparison.OrdinalIgnoreCase));
        var rest = library.GroupFolders.Where(x => !Normalize(x.Group).Equals(group, StringComparison.OrdinalIgnoreCase));
        return library with { GroupFolders = folder.Length == 0 ? rest.ToList()
            : rest.Append((existing ?? new GroupFolder()) with { Group = group, Folder = folder }).ToList() };
    }

    /// <summary>The folders of the groups that are still there (a restored local list).</summary>
    public static List<GroupFolder> Existing(IEnumerable<GroupFolder> folders, Library library)
    {
        var groups = new HashSet<string>(All(library), StringComparer.OrdinalIgnoreCase);
        return MapFolders(folders.Where(x => groups.Contains(Normalize(x.Group))), x => x);
    }

    /// <summary>The colours of the groups that are still there (a restored local list).</summary>
    public static List<GroupColor> ExistingColors(IEnumerable<GroupColor> colors, Library library)
    {
        var groups = new HashSet<string>(All(library), StringComparer.OrdinalIgnoreCase);
        return MapColors(colors.Where(x => groups.Contains(Normalize(x.Group))), x => x);
    }

    /// <summary>The folders matched with the group records of a .v8i (group path → record ID, null without one): a folder with
    /// an ID goes to the group of that record wherever it is now, or is dropped when the record is gone; a folder without one
    /// stays with an existing group of its path and takes the ID of its record.</summary>
    public static List<GroupFolder> Reconcile(IEnumerable<GroupFolder> folders, IReadOnlyDictionary<string, Guid?> records, IEnumerable<string> groups) =>
        Reconcile(folders, records, groups, x => x.Group, x => x.Id, (folder, group, id) => folder with { Group = group, Id = id });

    /// <summary>The same for the local colours of the groups: an external rename of the group's record keeps the colour with it.</summary>
    public static List<GroupColor> ReconcileColors(IEnumerable<GroupColor> colors, IReadOnlyDictionary<string, Guid?> records, IEnumerable<string> groups) =>
        Reconcile(colors, records, groups, x => x.Group, x => x.Id, (color, group, id) => color with { Group = group, Id = id });

    private static List<T> Reconcile<T>(IEnumerable<T> items, IReadOnlyDictionary<string, Guid?> records, IEnumerable<string> groups,
        Func<T, string> groupOf, Func<T, Guid?> idOf, Func<T, string, Guid?, T> withIdentity) where T : class
    {
        var existing = new HashSet<string>(groups, StringComparer.OrdinalIgnoreCase);
        var ids = records.Where(x => x.Value is not null).GroupBy(x => x.Value!.Value).ToList();
        var byId = ids.Where(x => x.Count() == 1).ToDictionary(x => x.Key, x => x.Single().Key);
        // An ID two group records share (Codex re-check 13.10) tells nothing: such a record keeps to its path and gets no ID.
        var ambiguous = ids.Where(x => x.Count() > 1).Select(x => x.Key).ToHashSet();
        var result = new List<T>();
        // A record found by its group record's ID goes first: one kept only by its path does not take its group (Grok audit 13.10).
        var ordered = items.OrderBy(x => idOf(x) is { } known && byId.ContainsKey(known) ? 0 : 1).ToList();
        var byIdGroups = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in ordered)
        {
            T? matched;
            if (idOf(item) is { } id && byId.TryGetValue(id, out var path)) matched = withIdentity(item, path, id);
            else if (idOf(item) is { } gone && !ambiguous.Contains(gone)) matched = null;
            else
            {
                var group = Normalize(groupOf(item));
                matched = !existing.Contains(group) ? null : withIdentity(item, group,
                    records.TryGetValue(group, out var record) && record is { } own && byId.ContainsKey(own) ? own : null);
            }
            if (matched is null) continue;
            var matchedGroup = groupOf(matched);
            if (byIdGroups.Contains(matchedGroup)) continue;
            if (idOf(item) is { } found && byId.ContainsKey(found)) byIdGroups.Add(matchedGroup);
            result.RemoveAll(x => groupOf(x).Equals(matchedGroup, StringComparison.OrdinalIgnoreCase));
            result.Add(matched);
        }
        return result;
    }

    /// <summary>The folders follow their groups when the groups get new paths; two folders for one group keep the later one.</summary>
    public static List<GroupFolder> MapFolders(IEnumerable<GroupFolder> folders, Func<string, string> map)
    {
        var result = new List<GroupFolder>();
        foreach (var folder in folders)
        {
            var target = map(Normalize(folder.Group));
            result.RemoveAll(x => x.Group.Equals(target, StringComparison.OrdinalIgnoreCase));
            result.Add(folder with { Group = target });
        }
        return result;
    }

    /// <summary>The colours follow their groups when the groups get new paths; two colours for one group keep the later one.</summary>
    public static List<GroupColor> MapColors(IEnumerable<GroupColor> colors, Func<string, string> map)
    {
        var result = new List<GroupColor>();
        foreach (var color in colors)
        {
            var target = map(Normalize(color.Group));
            result.RemoveAll(x => x.Group.Equals(target, StringComparison.OrdinalIgnoreCase));
            result.Add(color with { Group = target });
        }
        return result;
    }
}
