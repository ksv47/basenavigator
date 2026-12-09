namespace StartManager.Core;

/// <summary>The manual order of the bases in their groups, as the original keeps it (OrderInTree= of the .v8i record, its
/// TreeOrder; _Unit207.pas, vstV8ListCompareNodes): a smaller value is higher, a base without a value keeps its place in
/// the list file. This program renumbers the bases of the group it changes with whole numbers 1..N: a whole number reads the
/// same on every locale (the original's own writer uses FloatToStr with the decimal separator of the system), and the move of
/// one base never needs a value between two neighbours.</summary>
public static class ListOrder
{
    /// <summary>The bases in manual order: OrderInTree ascending, then the bases without one in the order given. The order of
    /// equal values and of bases without a value stays as it is in the source (the file, the profile).</summary>
    public static List<BaseEntry> Ordered(IEnumerable<BaseEntry> entries) =>
        [.. entries.Select((entry, index) => (entry, index))
            .OrderBy(x => x.entry.OrderInTree is null ? 1 : 0)
            .ThenBy(x => x.entry.OrderInTree ?? 0)
            .ThenBy(x => x.index)
            .Select(x => x.entry)];

    /// <summary>The bases of one group in manual order.</summary>
    public static List<BaseEntry> OrderedInGroup(IEnumerable<BaseEntry> entries, string group) =>
        Ordered(entries.Where(x => x.Group.Equals(group, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The list with the base moved to the group of <paramref name="targetId"/>, right before it or after it. The order
    /// numbers of that group become 1..N; the other groups keep their values. A missing base or target changes nothing.</summary>
    public static IReadOnlyList<BaseEntry> Move(IReadOnlyList<BaseEntry> bases, Guid movedId, Guid targetId, bool after)
    {
        var moved = bases.FirstOrDefault(x => x.Id == movedId);
        var target = bases.FirstOrDefault(x => x.Id == targetId);
        if (moved is null || target is null || moved.Id == target.Id) return bases;
        var group = target.Group;
        var placed = moved with { Group = group };
        var withMoved = bases.Select(x => x.Id == moved.Id ? placed : x).ToList();
        var level = OrderedInGroup(withMoved, group).Where(x => x.Id != moved.Id).ToList();
        var index = level.FindIndex(x => x.Id == target.Id);
        if (index < 0) return bases;
        level.Insert(after ? index + 1 : index, placed);
        return Renumber(withMoved, group, level.Select(x => x.Id));
    }

    /// <summary>The list with the base moved to the end of <paramref name="group"/>; the order numbers of that group become 1..N.
    /// A missing base changes nothing.</summary>
    public static IReadOnlyList<BaseEntry> Append(IReadOnlyList<BaseEntry> bases, Guid movedId, string group)
    {
        var moved = bases.FirstOrDefault(x => x.Id == movedId);
        if (moved is null) return bases;
        group = Groups.Normalize(group);
        var placed = moved with { Group = group };
        var withMoved = bases.Select(x => x.Id == moved.Id ? placed : x).ToList();
        var level = OrderedInGroup(withMoved, group).Where(x => x.Id != moved.Id).Append(placed).ToList();
        return Renumber(withMoved, group, level.Select(x => x.Id));
    }

    /// <summary>The list with the order numbers of <paramref name="group"/> set to 1..N in the given sequence; every other field
    /// and every other base stays as it is. Bases of the group absent from the sequence keep their numbers (they are not shown
    /// in that group now); a number that already matches is not rewritten.</summary>
    public static IReadOnlyList<BaseEntry> Renumber(IReadOnlyList<BaseEntry> bases, string group, IEnumerable<Guid> order)
    {
        var numbers = order.Select((id, index) => (id, number: (double)(index + 1)))
            .GroupBy(x => x.id).ToDictionary(x => x.Key, x => x.First().number);
        var result = new List<BaseEntry>(bases.Count);
        foreach (var entry in bases)
            result.Add(entry.Group.Equals(group, StringComparison.OrdinalIgnoreCase) && numbers.TryGetValue(entry.Id, out var number) &&
                entry.OrderInTree != number ? entry with { OrderInTree = number } : entry);
        return result;
    }
}
