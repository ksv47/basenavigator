using System.Reflection;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

/// <summary>«Закладки 1–9»: the fifth column of the original with the blue digit, the keys Ctrl+1..9, Shift+Ctrl+1..9,
/// Alt+1..9, Ctrl+E and Ctrl+Shift+P, and the menu «Закладка N: (пусто)/имя».</summary>
public sealed class BookmarksUiTests
{
    private static readonly Guid NorthId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid SouthId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private static void WriteList(TempProfile temp) =>
        File.WriteAllText(temp.ListPath, $"[Северный]\nID={NorthId}\nConnect=File=\"D:\\\\Bases\\\\North\";\n" +
            $"[Южный]\nID={SouthId}\nConnect=File=\"D:\\\\Bases\\\\South\";\n", new UTF8Encoding(false));

    private static (MainWindow Window, ListBox List) Open(TempProfile temp)
    {
        WriteList(temp);
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        return (window, Headless.Field<ListBox>(window, "bases"));
    }

    private static void Select(ListBox list, string name) =>
        list.SelectedItem = list.ItemsSource!.Cast<object>().First(x => x.ToString() == name);

    // The window's tunnel handler of its scope, as the focused window receives the original's bookmark keys.
    private static void Press(Window window, Key key, KeyModifiers modifiers) =>
        window.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            KeyModifiers = modifiers
        });

    private static string Source(TempProfile temp) => ActivityStore.Source(temp.SettingsPath, temp.ListPath);

    private static ListBoxItem Row(ListBox list, string name)
    {
        list.UpdateLayout();
        return list.GetRealizedContainers().OfType<ListBoxItem>().First(x => x.Content?.ToString() == name);
    }

    private static bool HasBadge(ListBoxItem row, int index) =>
        row.GetVisualDescendants().OfType<Grid>().Any(x => AutomationProperties.GetName(x) == $"Закладка {index}");

    [AvaloniaFact]
    public void TheDigitAppearsInTheBookmarkColumnAndSurvivesARestart()
    {
        using var temp = new TempProfile();
        var (window, list) = Open(temp);
        Select(list, "Северный");
        Press(window, Key.D1, KeyModifiers.Control | KeyModifiers.Shift);
        Headless.Pump(() => new ActivityStore(temp.SettingsPath).Load().Bookmarks.Count == 1);

        var saved = Assert.Single(new ActivityStore(temp.SettingsPath).Load().Bookmarks);
        Assert.Equal((Source(temp), 1, NorthId), (saved.Source, saved.Index, saved.Id));
        Assert.Equal("Закладка 1: Северный.", Headless.Field<TextBlock>(window, "status").Text);
        Assert.True(HasBadge(Row(list, "Северный"), 1));

        // The same key on the marked base removes the mark, as actBookmarkExecute does.
        Press(window, Key.D1, KeyModifiers.Control | KeyModifiers.Shift);
        Headless.Pump(() => new ActivityStore(temp.SettingsPath).Load().Bookmarks.Count == 0);
        window.UpdateLayout();
        Assert.False(HasBadge(Row(list, "Северный"), 1));
        Assert.Equal("Закладка 1 снята.", Headless.Field<TextBlock>(window, "status").Text);

        // Mark it again, close and reopen: the activity file keeps the slot and its digit.
        Press(window, Key.D1, KeyModifiers.Control | KeyModifiers.Shift);
        Headless.Pump(() => new ActivityStore(temp.SettingsPath).Load().Bookmarks.Count == 1);
        window.Close();
        Headless.Pump(() => true);

        var reopened = new MainWindow(temp.SettingsPath);
        reopened.Show();
        Headless.Pump(() => !Headless.Field<bool>(reopened, "reading"));
        var reopenedList = Headless.Field<ListBox>(reopened, "bases");
        Assert.True(HasBadge(Row(reopenedList, "Северный"), 1));
        reopened.Close();
        Headless.Pump(() => true);
    }

    [AvaloniaFact]
    public void ADoubleClickInTheBookmarkColumnTogglesTheMark()
    {
        using var temp = new TempProfile();
        var (window, list) = Open(temp);
        var row = Row(list, "Северный");
        var cell = row.GetVisualDescendants().OfType<Grid>()
            .First(x => (AutomationProperties.GetName(x) ?? "").StartsWith("Закладки:", StringComparison.Ordinal));
        var point = cell.TranslatePoint(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2), window)!.Value;
        window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
        window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
        Headless.Pump(() => new ActivityStore(temp.SettingsPath).Load().Bookmarks.Count == 1);
        Assert.Equal(1, Assert.Single(new ActivityStore(temp.SettingsPath).Load().Bookmarks).Index);

        // The same double click removes it; the base itself is not started (there is no 1C client here at all).
        window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
        window.MouseDown(point, MouseButton.Left); window.MouseUp(point, MouseButton.Left);
        Headless.Pump(() => new ActivityStore(temp.SettingsPath).Load().Bookmarks.Count == 0);
        Assert.Equal("Метка закладки снята.", Headless.Field<TextBlock>(window, "status").Text);
        window.Close();
        Headless.Pump(() => true);
    }

    [AvaloniaFact]
    public void CtrlShiftPSetsTheFirstFreeMarkAndRemovesIt()
    {
        using var temp = new TempProfile();
        var (window, list) = Open(temp);
        Select(list, "Северный");
        Press(window, Key.P, KeyModifiers.Control | KeyModifiers.Shift);
        Headless.Pump(() => new ActivityStore(temp.SettingsPath).Load().Bookmarks.Count == 1);
        Assert.Equal(1, Assert.Single(new ActivityStore(temp.SettingsPath).Load().Bookmarks).Index);
        Assert.Equal("Закладка 1: Северный.", Headless.Field<TextBlock>(window, "status").Text);
        Press(window, Key.P, KeyModifiers.Control | KeyModifiers.Shift);
        Headless.Pump(() => new ActivityStore(temp.SettingsPath).Load().Bookmarks.Count == 0);
        Assert.Equal("Метка закладки снята.", Headless.Field<TextBlock>(window, "status").Text);
        window.Close();
        Headless.Pump(() => true);
    }

    [AvaloniaFact]
    public void AMarkOfAFullListSaysTheOriginalWords()
    {
        using var temp = new TempProfile();
        var store = new ActivityStore(temp.SettingsPath);
        for (var index = 1; index <= 9; index++) store.AssignBookmark(Source(temp), index, Guid.NewGuid());
        var (window, list) = Open(temp);
        Select(list, "Северный");
        Press(window, Key.P, KeyModifiers.Control | KeyModifiers.Shift);
        Headless.Pump(() => Headless.Field<TextBlock>(window, "status").Text == "Все закладки уже определены!");
        Assert.Equal(9, new ActivityStore(temp.SettingsPath).Load().Bookmarks.Count);
        window.Close();
        Headless.Pump(() => true);
    }

    [AvaloniaFact]
    public void CtrlDigitGoesToTheBaseAndClearsASearchThatHidesIt()
    {
        using var temp = new TempProfile();
        new ActivityStore(temp.SettingsPath).AssignBookmark(Source(temp), 1, NorthId);
        var (window, list) = Open(temp);
        Select(list, "Южный");
        var search = Headless.Field<TextBox>(window, "search");
        search.Text = "Южный";
        Headless.Pump(() => list.ItemsSource!.Cast<object>().All(x => x.ToString() != "Северный"));

        Press(window, Key.D1, KeyModifiers.Control);
        Headless.Pump(() => true);
        Assert.Equal("", search.Text);
        Assert.Equal("Северный", (list.SelectedItem as object)?.ToString());
        Assert.Equal("Закладка 1: Северный.", Headless.Field<TextBlock>(window, "status").Text);

        // A slot that was never marked says the original's words.
        Press(window, Key.D3, KeyModifiers.Control);
        Assert.Equal("Закладка 3 не определена!", Headless.Field<TextBlock>(window, "status").Text);
        window.Close();
        Headless.Pump(() => true);
    }

    [AvaloniaFact]
    public void TheMenuNamesTheSlotsAndTheStaleOne()
    {
        using var temp = new TempProfile();
        var stale = Guid.Parse("55555555-5555-5555-5555-555555555555");
        var store = new ActivityStore(temp.SettingsPath);
        store.AssignBookmark(Source(temp), 1, NorthId);
        store.AssignBookmark(Source(temp), 2, stale);
        var (window, list) = Open(temp);
        Select(list, "Южный");

        var build = typeof(MainWindow).GetMethod("BuildBookmarksMenu", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var menu = (ContextMenu)build.Invoke(window, null)!;
        var names = menu.ItemsSource!.OfType<MenuItem>().Select(x => AutomationProperties.GetName(x) ?? "").ToList();
        Assert.Equal(["Очистить закладки", "Закладка 1: Северный", "Закладка 2: (база отсутствует)",
            "Закладка 3: (пусто)", "Закладка 4: (пусто)", "Закладка 5: (пусто)", "Закладка 6: (пусто)",
            "Закладка 7: (пусто)", "Закладка 8: (пусто)", "Закладка 9: (пусто)"], names);

        // A stale slot is not navigated to and keeps its mark until «Очистить закладки».
        var slot = menu.ItemsSource!.OfType<MenuItem>().First(x => (AutomationProperties.GetName(x) ?? "").StartsWith("Закладка 2:", StringComparison.Ordinal));
        slot.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, slot));
        Headless.Pump(() => true);
        Assert.Equal("Закладка 2: база отсутствует в списке.", Headless.Field<TextBlock>(window, "status").Text);
        Assert.Equal(stale, new ActivityStore(temp.SettingsPath).Load().Bookmarks.Single(x => x.Index == 2).Id);
        window.Close();
        Headless.Pump(() => true);
    }
}
