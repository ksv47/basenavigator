using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using StartManager.Core;

namespace StartManager;

// «Закладки 1–9» of the original (actSetBookmark, actBookmark1..9, actGotoBookmark1..9, actBookmarkRun1..9,
// actBookmarkMemu): a narrow column after «Размер», a menu of nine slots and the keys Ctrl+1..9 / Shift+Ctrl+1..9 /
// Alt+1..9, Ctrl+E and Ctrl+Shift+P. The marks are local, like favorites: they live in the activity file of the profile
// under the source of the open list and are never written into the .v8i.
public sealed partial class MainWindow
{
    private const int BookmarkSlots = 9;
    private static readonly IBrush BookmarkFill = new SolidColorBrush(Color.Parse("#4A7DB1"));
    private Control? bookmarkHeader;

    // The original's column is 25 px wide at its font; a larger list font keeps the digit inside.
    private double BookmarkWidth => Math.Max(25, Math.Ceiling(UiTypography.Measure("9", typography.ListFamily, typography.ListSize).Width) + 12);

    private int BookmarkIndexOf(BaseEntry entry) =>
        activity.Bookmarks.FirstOrDefault(x => x.Source == ActivitySource && x.Id == entry.Id)?.Index ?? 0;

    private Bookmark? BookmarkSlot(int index) =>
        activity.Bookmarks.FirstOrDefault(x => x.Source == ActivitySource && x.Index == index);

    private BaseEntry? BookmarkBase(int index) => BookmarkSlot(index) is { } slot
        ? ShownBases().FirstOrDefault(x => x.Id == slot.Id) : null;

    private bool AnyBookmark => activity.Bookmarks.Any(x => x.Source == ActivitySource);

    // The cell of the fifth column: the original's blue square with the white digit of the mark (its images 32–40 of
    // ImgListTree). A double click anywhere in the cell (also in an empty one) is the original's «Метка».
    private Control BookmarkCell(BaseEntry entry)
    {
        var index = BookmarkIndexOf(entry);
        var cell = new Grid { Background = Brushes.Transparent, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        cell.DoubleTapped += (_, e) => { e.Handled = true; ToggleBookmarkAuto(entry); };
        if (index == 0)
        {
            AutomationProperties.SetName(cell, "Закладки: двойной щелчок — поставить метку");
            ToolTip.SetTip(cell, "Двойной щелчок — поставить метку закладки (Ctrl+Shift+P)");
            return cell;
        }
        var badge = BookmarkBadge(index);
        badge.HorizontalAlignment = HorizontalAlignment.Center; badge.VerticalAlignment = VerticalAlignment.Center;
        cell.Children.Add(badge);
        ToolTip.SetTip(cell, $"Закладка {index} · двойной щелчок — снять метку");
        AutomationProperties.SetName(cell, $"Закладка {index}");
        return cell;
    }

    private Control BookmarkBadge(int index)
    {
        var size = Math.Clamp(Math.Round(typography.IconSize), 16, 20);
        var box = new Border { Width = size, Height = size, Background = BookmarkFill, CornerRadius = new CornerRadius(1) };
        var digit = new TextBlock
        {
            Text = index.ToString(CultureInfo.InvariantCulture), Foreground = Brushes.White,
            FontSize = Math.Clamp(typography.ListSize - 3, 9, 12), FontWeight = FontWeight.Bold,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        // The digit is the only automation peer of the cell: name it, so a screen reader says the mark and not «1».
        AutomationProperties.SetName(digit, $"Закладка {index}");
        box.Child = digit;
        return box;
    }

    private static int KeyDigit(Key key) => key switch
    {
        Key.D1 => 1, Key.D2 => 2, Key.D3 => 3, Key.D4 => 4, Key.D5 => 5,
        Key.D6 => 6, Key.D7 => 7, Key.D8 => 8, Key.D9 => 9, _ => 0
    };

    private void FocusSelectedRow() => Dispatcher.UIThread.Post(() =>
    {
        bases.UpdateLayout();
        if (bases.SelectedItem is { } selected) bases.ContainerFromItem(selected)?.Focus(NavigationMethod.Directional);
    }, DispatcherPriority.Loaded);

    // As favorites: a mark needs a base whose identity survives a reload of the list.
    private bool RequireBookmarkIdentity(BaseEntry entry)
    {
        if (PersistentIdentity(entry)) return true;
        if (CommonOf(entry) is { } common)
        { status.Text = $"В записи общего списка {common.ListPath} нет постоянного ID: закладка для этой базы недоступна."; return false; }
        if (ReadOnlyList is { } reason)
        { status.Text = $"В записи .v8i нет постоянного ID, а список только для чтения ({reason}): закладка и ярлык для этой базы недоступны."; return false; }
        status.Text = "В записи .v8i нет постоянного ID. Сначала сохраните свойства базы через Alt+Enter; затем можно поставить закладку или создать ярлык.";
        return false;
    }

    // The original's actSetBookmark «Метка» (Ctrl+Shift+P) and the double click on the bookmark column: a marked base loses
    // its mark, an unmarked one gets the first free slot.
    private void ToggleBookmarkAuto(BaseEntry? entry = null)
    {
        if (loadFailed || reading || closed) return;
        entry ??= Selected();
        if (entry is null) return;
        if (!RequireBookmarkIdentity(entry)) return;
        var id = entry.Id; var name = entry.Name; var selected = (bases.SelectedItem as LibraryRow)?.Key;
        var index = 0; var removed = false;
        _ = WriteBookmarks(() =>
        {
            var result = activityStore.ToggleBookmark(ActivitySource, id);
            index = result.Index;
            removed = result.Removed;
            return result.Activity;
        }, "Сохранение закладок…", () => index > 0 ? $"Закладка {index}: {name}."
            : removed ? "Метка закладки снята." : "Все закладки уже определены!", selected);
    }

    // The original's actBookmark1..9 (Shift+Ctrl+1..9): the slot of this base removes the mark, another base is replaced
    // after the question of the original, a base marked elsewhere moves into this slot.
    private async void AssignBookmark(int index)
    {
        if (index is < 1 or > BookmarkSlots) return;
        if (loadFailed || reading || closed) { status.Text = MainCommands.BusyText; return; }
        if (Selected() is not { } entry) return;
        if (!RequireBookmarkIdentity(entry)) return;
        if (BookmarkSlot(index) is { } occupied && occupied.Id != entry.Id)
        {
            var question = $"Закладка #{index} уже определена для другого элемента!\n\nВы действительно хотите переопределить закладку?";
            if (!await MessageBoxes.Ask(this, typography, "Закладка", question, safeDefault: false)) return;
            if (closed || reading) return;
            // The selection could have changed while the question was open; reassignment must still name this base.
            if (Selected() is not { } again || again.Id != entry.Id) return;
        }
        var id = entry.Id; var name = entry.Name; var selected = (bases.SelectedItem as LibraryRow)?.Key;
        var cleared = false;
        await WriteBookmarks(() =>
        {
            var result = activityStore.AssignBookmark(ActivitySource, index, id);
            cleared = result.Cleared;
            return result.Activity;
        }, "Сохранение закладок…", () => cleared ? $"Закладка {index} снята." : $"Закладка {index}: {name}.", selected);
    }

    // actGotoBookmark1..9 (Ctrl+1..9): the base gets the focus and is scrolled into view; a search that hides it is cleared.
    private void GoToBookmark(int index)
    {
        if (index is < 1 or > BookmarkSlots) return;
        if (loadFailed || reading) { status.Text = MainCommands.BusyText; return; }
        if (BookmarkSlot(index) is null) { status.Text = $"Закладка {index} не определена!"; return; }
        var entry = BookmarkBase(index);
        if (entry is null) { status.Text = $"Закладка {index}: база отсутствует в списке."; return; }
        if (!PassesPlatformFilter(entry)) { status.Text = $"Закладка {index}: база скрыта отбором по версии платформы."; return; }
        var query = search.Text?.Trim() ?? "";
        if (query.Length > 0 && !BaseSearch.Matches(entry, query, searchMode)) search.Text = "";
        RevealSelected(entry.Id.ToString());
        BuildRows(entry.Id.ToString());
        if (bases.SelectedItem is not LibraryRow { Entry: { } chosen } || chosen.Id != entry.Id)
        { status.Text = $"Закладка {index}: база скрыта отбором."; return; }
        bases.ScrollIntoView(bases.SelectedItem!);
        FocusSelectedRow();
        status.Text = $"Закладка {index}: {entry.Name}.";
    }

    // actBookmarkRun1..9 (Alt+1..9): the original focuses the marked base and starts 1С:Предприятие.
    private void RunBookmark(int index)
    {
        if (index is < 1 or > BookmarkSlots) return;
        if (loadFailed || reading) { status.Text = MainCommands.BusyText; return; }
        if (BookmarkSlot(index) is null) { status.Text = $"Закладка {index} не определена!"; return; }
        if (BookmarkBase(index) is not { } entry) { status.Text = $"Закладка {index}: база отсутствует в списке."; return; }
        GoToBookmark(index);
        LaunchEntry(entry, designer: false);
    }

    // The original's pbBookmarks and actBookmarkMemu (Ctrl+E): «Очистить закладки», then «Закладка N: (пусто)» or the name.
    private ContextMenu BuildBookmarksMenu()
    {
        var menu = ClassicMenu("Закладки");
        var items = new List<Control>();
        var clear = new MenuItem { Header = MenuHeader("Очистить закладки"), Classes = { "scaled" }, IsEnabled = AnyBookmark };
        AutomationProperties.SetName(clear, "Очистить закладки");
        clear.Click += (_, _) => ClearBookmarksFlow();
        items.Add(clear); items.Add(new Separator());
        for (var index = 1; index <= BookmarkSlots; index++)
        {
            var slot = BookmarkSlot(index);
            var entry = slot is null ? null : ShownBases().FirstOrDefault(x => x.Id == slot.Id);
            var label = slot is null ? $"Закладка {index}: (пусто)"
                : entry is not null ? $"Закладка {index}: {entry.Name}" : $"Закладка {index}: (база отсутствует)";
            var item = new MenuItem { Header = MenuHeader(label), Classes = { "scaled" } };
            AutomationProperties.SetName(item, label);
            var number = index;
            item.Click += (_, _) => BookmarkSlotClick(number);
            items.Add(item);
        }
        menu.ItemsSource = items;
        return menu;
    }

    private void ShowBookmarksMenu(Control anchor)
    {
        if (closed) return;
        var menu = BuildBookmarksMenu();
        menu.Placement = PlacementMode.BottomEdgeAlignedRight;
        menu.Closed += (_, _) => RestoreListFocus();
        menu.Open(anchor);
    }

    // mBMItemClick of the original: an empty slot takes the focused base, a filled one goes to its base.
    private void BookmarkSlotClick(int index)
    {
        if (BookmarkSlot(index) is null) { AssignBookmark(index); return; }
        GoToBookmark(index);
    }

    // actBookmarksClearExecute: the question of the original, then only the slots of the open list are removed.
    private async void ClearBookmarksFlow()
    {
        if (!AnyBookmark) return;
        if (!await MessageBoxes.Ask(this, typography, "Закладки", "Все закладки будут очищены!\nПродолжать?")) return;
        if (closed || reading) return;
        var selected = (bases.SelectedItem as LibraryRow)?.Key;
        await WriteBookmarks(() => activityStore.ClearBookmarks(ActivitySource), "Сохранение закладок…",
            () => "Закладки очищены.", selected);
    }

    // As the view and the favorites: the write is guarded by the profile's lock, the window waits a bounded time and an
    // error is said in the status line, not by a failed close.
    private async Task WriteBookmarks(Func<Activity> change, string busy, Func<string> done, string? selected)
    {
        BeginWriting(busy);
        try
        {
            var updated = await Task.Run(change);
            activity = updated;
            if (closed) return;
            BuildRows(selected);
            UpdateTrayMenu();
            status.Text = done();
        }
        catch (Exception ex)
        {
            if (!closed) status.Text = "Закладки не сохранены: " + LegacyImport.ErrorMessage(ex);
        }
        finally { EndWriting(false); }
    }
}
