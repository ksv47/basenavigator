using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;

namespace StartManager;

// Moving the bases and groups of the list with the mouse, as the original's vstV8List does (smMainForm.dfm;
// _Unit207.pas vstV8ListDragAllowed / vstV8ListDragOver / vstV8ListDragDrop): a base or a group is dragged into another
// group, before or after a row, or onto «Избранное». The platform drag-and-drop of Avalonia 12 starts from the pressed
// event and works differently on Windows and X11; this window moves its own rows and needs no platform drag: the pointer is
// captured once the mouse has moved far enough. The root sections, the favorite shortcuts and the bases of common lists are
// not dragged (the original allows no node of level 0 and no «external» record), the right button never starts a move.
public sealed partial class MainWindow
{
    private enum DropMode { None, Before, After, Into }

    private const double DragThreshold = 5;

    private LibraryRow? dragRow;
    private Point dragStart;
    private bool dragging;
    private IPointer? dragPointer;
    private ListBoxItem? dropContainer;
    private LibraryRow? dropRow;
    private DropMode dropMode;

    private void AttachListDragDrop()
    {
        bases.AddHandler(PointerPressedEvent, ListPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        bases.AddHandler(PointerMovedEvent, ListPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        bases.AddHandler(PointerReleasedEvent, ListPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        bases.AddHandler(PointerCaptureLostEvent, (_, _) => CancelDrag(), handledEventsToo: true);
        bases.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (!dragging || e.Key != Key.Escape) return;
            e.Handled = true; CancelDrag();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void ListPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        dragRow = null; dragging = false; dropRow = null; dropMode = DropMode.None;
        CancelDropMark();
        if (loadFailed || reading || closed) return;
        if (!e.GetCurrentPoint(bases).Properties.IsLeftButtonPressed) return;
        var ancestors = (e.Source as Visual)?.GetSelfAndVisualAncestors().ToList() ?? [];
        // An expander of a group or a section is a button: pressing it is no drag.
        if (ancestors.OfType<Button>().Any()) return;
        if (ancestors.OfType<ListBoxItem>().FirstOrDefault()?.Content is not LibraryRow row) return;
        if (!CanDrag(row)) return;
        dragRow = row;
        dragStart = e.GetPosition(bases);
    }

    private void ListPointerMoved(object? sender, PointerEventArgs e)
    {
        if (dragRow is null) return;
        if (!dragging)
        {
            if (!e.GetCurrentPoint(bases).Properties.IsLeftButtonPressed) { dragRow = null; return; }
            var moved = e.GetPosition(bases) - dragStart;
            if (Math.Abs(moved.X) < DragThreshold && Math.Abs(moved.Y) < DragThreshold) return;
            dragging = true;
            dragPointer = e.Pointer;
            e.Pointer.Capture(bases);
        }
        e.Handled = true;
        UpdateDrop(e.GetPosition(bases));
    }

    private void ListPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!dragging)
        {
            dragRow = null; dropRow = null; dropMode = DropMode.None;
            return;
        }
        // The capture is released below; the drop is remembered before the capture-lost handler clears the fields.
        var dragged = dragRow; var target = dropRow; var mode = dropMode;
        var pointer = e.Pointer;
        e.Handled = true;
        FinishDrag(pointer);
        if (dragged is not null && target is not null && mode != DropMode.None) _ = ApplyDrop(dragged, target, mode);
    }

    private void FinishDrag(IPointer? pointer)
    {
        FinishDragCore();
        pointer?.Capture(null);
    }

    private void CancelDrag()
    {
        var pointer = dragPointer;
        FinishDragCore();
        pointer?.Capture(null);
    }

    private void FinishDragCore()
    {
        CancelDropMark();
        dragRow = null; dragging = false; dragPointer = null; dropRow = null; dropMode = DropMode.None;
    }

    // The root sections, the favorite shortcuts, the caches of missing configurations and the bases of common lists are not
    // moved; a group is moved only when it belongs to the open list.
    private bool CanDrag(LibraryRow row)
    {
        if (row.Section != LibrarySection.None || row.Orphan is not null) return false;
        if (row.Entry is { } entry) return !row.FavoriteShortcut && CommonOf(entry) is null;
        return Groups.All(library).Contains(row.Group, StringComparer.OrdinalIgnoreCase);
    }

    private void UpdateDrop(Point point)
    {
        AutoScroll(point);
        LibraryRow? row = null; DropMode mode = DropMode.None; ListBoxItem? container = null;
        if (DropAt(point) is { } found) { row = found.Row; mode = found.Mode; container = found.Container; }
        if (ReferenceEquals(row, dropRow) && mode == dropMode && ReferenceEquals(container, dropContainer)) return;
        CancelDropMark();
        dropRow = row; dropMode = mode; dropContainer = container;
        if (container is not null && mode != DropMode.None)
            container.Classes.Add(mode switch { DropMode.Before => "drop-before", DropMode.After => "drop-after", _ => "drop-into" });
    }

    private void CancelDropMark()
    {
        if (dropContainer is null) return;
        dropContainer.Classes.Remove("drop-before");
        dropContainer.Classes.Remove("drop-after");
        dropContainer.Classes.Remove("drop-into");
        dropContainer = null;
    }

    // The near edge of the list is scrolled while the pointer stays there; one step per move is enough for the usual lists.
    private void AutoScroll(Point point)
    {
        var scroll = bases.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        if (scroll is null) return;
        const double edge = 18; const double step = 12;
        var delta = point.Y < edge ? -step : point.Y > bases.Bounds.Height - edge ? step : 0;
        if (delta == 0) return;
        var y = Math.Clamp(scroll.Offset.Y + delta, 0, Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height));
        if (Math.Abs(y - scroll.Offset.Y) > 0.1) scroll.Offset = new Vector(scroll.Offset.X, y);
    }

    // The row under the pointer and what the drop would do with it; null when the pointer is not over a row or the drop is
    // not allowed (the original hides its drop mark then too).
    private (LibraryRow Row, DropMode Mode, ListBoxItem Container)? DropAt(Point point)
    {
        if (dragRow is not { } dragged) return null;
        if (point.X < 0 || point.Y < 0 || point.X > bases.Bounds.Width || point.Y > bases.Bounds.Height) return null;
        ListBoxItem? container = null; double relative = 0;
        foreach (var item in bases.GetVisualDescendants().OfType<ListBoxItem>())
        {
            if (item.Content is not LibraryRow) continue;
            if (item.TranslatePoint(default, bases) is not { } origin) continue;
            if (point.Y >= origin.Y && point.Y <= origin.Y + item.Bounds.Height) { container = item; relative = point.Y - origin.Y; break; }
        }
        if (container?.Content is not LibraryRow target || target.Key == dragged.Key) return null;
        // A base: into a group, before or after a base, onto «Избранное», or into the root of «Информационные базы».
        if (dragged.Entry is { } entry)
        {
            if (CommonOf(entry) is not null) return null;
            if (target.FavoriteShortcut) return target.Entry is not null ? (target, DropMode.Into, container) : null;
            if (target.Section == LibrarySection.Favorites) return (target, DropMode.Into, container);
            if (target.Section == LibrarySection.Orphans || target.Orphan is not null) return null;
            if (target.Section == LibrarySection.All) return (target, DropMode.Into, container);
            if (target.Section != LibrarySection.None) return null;
            if (target.Entry is { } other) return CommonOf(other) is null
                ? (target, relative < container.Bounds.Height / 2 ? DropMode.Before : DropMode.After, container) : null;
            return (target, DropMode.Into, container);
        }
        // A group: into another group, the group of a base, or the root. A group never goes inside itself or its own subtree.
        if (!Groups.All(library).Contains(dragged.Group, StringComparer.OrdinalIgnoreCase)) return null;
        if (target.FavoriteShortcut || target.Section == LibrarySection.Favorites || target.Section == LibrarySection.Orphans || target.Orphan is not null) return null;
        if (target.Section == LibrarySection.All) return (target, DropMode.Into, container);
        if (target.Section != LibrarySection.None) return null;
        var group = target.Entry?.Group ?? target.Group;
        if (target.Entry is { } baseTarget && CommonOf(baseTarget) is not null) return null;
        if (group.Length > 0 && Groups.Contains(dragged.Group, group)) return null;
        return (target, DropMode.Into, container);
    }

    private async Task ApplyDrop(LibraryRow dragged, LibraryRow target, DropMode mode)
    {
        if (loadFailed || reading || closed) return;
        try
        {
            if (dragged.Entry is { } entry)
            {
                if (CommonLocked(entry)) return;
                // «Избранное» is a local setting: a base is marked there even when the list itself is read-only, as the key
                // and the menu do. Every other move changes the list and is refused on a read-only one.
                if (mode == DropMode.Into && (target.Section == LibrarySection.Favorites || target.FavoriteShortcut))
                {
                    await AddFavorite(entry);
                    return;
                }
                if (ListLocked()) return;
                await DropBase(entry, target, mode);
                return;
            }
            if (ListLocked()) return;
            await DropGroup(dragged.Group, target);
        }
        catch (Exception ex) { status.Text = "Не удалось переместить: " + LegacyImport.ErrorMessage(ex); }
        finally { RestoreListFocus(); }
    }

    private async Task DropBase(BaseEntry entry, LibraryRow target, DropMode mode)
    {
        var group = Groups.Normalize(mode == DropMode.Into && target.Section == LibrarySection.All ? ""
            : target.Entry?.Group ?? target.Group);
        var sorted = library.Appearance.SortByName;
        var sameGroup = group.Equals(entry.Group, StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<BaseEntry> bases;
        if (sorted && sameGroup)
        {
            if (mode is DropMode.Before or DropMode.After)
                status.Text = "Чтобы изменить порядок в группе, выключите «Сортировать по наименованию» в «Стиле» (группа «Сортировка списка»).";
            else status.Text = "База уже в этой группе.";
            return;
        }
        if (!sorted)
            bases = mode is DropMode.Before or DropMode.After && target.Entry is { } other
                ? ListOrder.Move(library.Bases, entry.Id, other.Id, mode == DropMode.After)
                : ListOrder.Append(library.Bases, entry.Id, group);
        // With the alphabetical sort the position of the row does not matter: only the group changes (as the original does).
        else bases = [.. library.Bases.Select(x => x.Id == entry.Id ? x with { Group = group } : x)];
        if (!await Persist(library with { Bases = [.. bases] }, ensureId: entry.Id)) return;
        // The group the base went into is opened, as the original's toAutoDropExpand does during the drag.
        for (var path = group; path.Length > 0; path = Groups.Parent(path)) collapsed.Remove(path);
        collapsedSections.Remove(LibrarySection.All);
        Refresh(entry.Id);
        status.Text = sameGroup
            ? (group.Length == 0 ? "Порядок баз в корне списка сохранён." : $"Порядок баз в группе «{group}» сохранён.")
            : group.Length == 0 ? $"База «{entry.Name}» перемещена в корень списка."
            : $"База «{entry.Name}» перемещена в группу «{group}».";
    }

    private async Task DropGroup(string group, LibraryRow target)
    {
        if (CommonGroupLocked(group)) return;
        var parent = target.Section == LibrarySection.All ? "" : target.Entry?.Group ?? target.Group;
        var name = group.Split('/')[^1];
        var path = Groups.Normalize(parent.Length == 0 ? name : parent + "/" + name);
        if (path.Equals(group, StringComparison.OrdinalIgnoreCase))
        {
            status.Text = parent.Equals(Groups.Parent(group), StringComparison.OrdinalIgnoreCase) ? "Группа уже в этой группе." : "Группа уже здесь.";
            return;
        }
        if (path.StartsWith(group + "/", StringComparison.OrdinalIgnoreCase))
        {
            status.Text = "Нельзя переместить группу внутрь себя.";
            return;
        }
        Library next;
        try { next = Groups.Rename(library, group, path); }
        catch (ArgumentException ex) { status.Text = ex.Message; return; }
        if (!await Persist(next, group, path)) return;
        collapsed.Clear(); collapsedSections.Clear();
        Refresh();
        BuildRows("group:" + path);
        status.Text = parent.Length == 0 ? $"Группа «{group}» перемещена в корень списка." : $"Группа «{group}» перемещена в группу «{parent}».";
    }
}
