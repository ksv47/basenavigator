using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// «Сортировать по наименованию» (the original's SortByAlfa) and the manual order of the list.
public sealed class ManualOrderUiTests
{
    private static void WriteList(string path)
    {
        File.WriteAllText(path, "[Alpha]\nConnect=File=\"D:\\\\Bases\\\\Alpha\";\nID=11111111-1111-1111-1111-111111111111\nOrderInTree=3\n" +
            "[Beta]\nConnect=File=\"D:\\\\Bases\\\\Beta\";\nID=22222222-2222-2222-2222-222222222222\nOrderInTree=1\n" +
            "[Gamma]\nConnect=File=\"D:\\\\Bases\\\\Gamma\";\nID=33333333-3333-3333-3333-333333333333\nOrderInTree=2\n", new UTF8Encoding(false));
    }

    private static List<string> ShownNames(MainWindow window)
    {
        var bases = Headless.Field<ListBox>(window, "bases");
        return [.. (bases.ItemsSource?.Cast<object>() ?? []).Select(x => x.ToString() ?? "")
            .Where(x => x is "Alpha" or "Beta" or "Gamma")];
    }

    private static List<string> AllRowNames(MainWindow window)
    {
        var bases = Headless.Field<ListBox>(window, "bases");
        // The caches of the computer (the VM has real ones) add the «Отсутствующие конфигурации» section at the end: it is
        // not part of the list under test.
        return [.. (bases.ItemsSource?.Cast<object>() ?? []).Select(x => x.ToString() ?? "")
            .TakeWhile(x => !x.StartsWith("ОТСУТСТВУЮЩИЕ КОНФИГУРАЦИИ", StringComparison.Ordinal))];
    }

    [AvaloniaFact]
    public void TheManualOrderIsShownWhenTheAlphabeticalSortingIsOff()
    {
        using var temp = new TempProfile();
        WriteList(temp.ListPath);
        var store = new LibraryStore(temp.SettingsPath);
        var profile = store.Load();
        store.Save(profile with { Appearance = profile.Appearance with { SortByName = false } });
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        Assert.Equal(["Beta", "Gamma", "Alpha"], ShownNames(window));
        window.Close();
    }

    [AvaloniaFact]
    public void TheAlphabeticalSortingIsTheDefault()
    {
        using var temp = new TempProfile();
        WriteList(temp.ListPath);
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        Assert.Equal(["Alpha", "Beta", "Gamma"], ShownNames(window));
        window.Close();
    }

    [AvaloniaFact]
    public void TheStylePageHasTheAlphabeticalSortingSwitch()
    {
        var editor = new AppearanceEditor(new AppearanceSettings());
        var window = new Window { Content = editor, Width = 560, Height = 720 };
        window.Show();
        Headless.Pump(() => window.Bounds.Width > 0);
        var box = window.GetVisualDescendants().OfType<CheckBox>()
            .FirstOrDefault(x => AutomationProperties.GetName(x) == "Сортировать по наименованию");
        Assert.NotNull(box);
        Assert.True(box!.IsChecked);
        box.IsChecked = false;
        Assert.False(editor.ReadSettings().SortByName);
        window.Close();
    }

    private static object Row(MainWindow window, string name)
    {
        var list = Headless.Field<ListBox>(window, "bases");
        return list.ItemsSource!.Cast<object>().First(x => x.ToString() == name);
    }

    // The rows of a short list are all visible: the point of a row is its index under the list, as the row height is fixed.
    private static Point Center(MainWindow window, object row)
    {
        var list = Headless.Field<ListBox>(window, "bases");
        var rows = list.ItemsSource!.Cast<object>().ToList();
        var index = rows.FindIndex(x => ReferenceEquals(x, row));
        Assert.True(index >= 0, "row not in the list: " + row);
        var origin = list.TranslatePoint(new Point(0, 0), window);
        Assert.NotNull(origin);
        var height = AppearanceSettings.DefaultRowHeight;
        return new Point(origin!.Value.X + Math.Min(200, list.Bounds.Width / 2), origin.Value.Y + index * height + height / 2);
    }

    private static void Drag(MainWindow window, object row, object target, bool below)
    {
        var start = Center(window, row);
        var end = Center(window, target);
        end = end.WithY(end.Y + (below ? AppearanceSettings.DefaultRowHeight / 4 : -AppearanceSettings.DefaultRowHeight / 4));
        window.MouseDown(start, MouseButton.Left);
        Assert.True(Headless.Field<object?>(window, "dragRow") is not null, "the press did not take the row");
        for (var step = 1; step <= 8; step++)
            window.MouseMove(new Point(start.X + (end.X - start.X) * step / 8, start.Y + (end.Y - start.Y) * step / 8), RawInputModifiers.LeftMouseButton);
        Assert.True(Headless.Field<bool>(window, "dragging"), "the move did not start the drag");
        window.MouseUp(end, MouseButton.Left, RawInputModifiers.LeftMouseButton);
        Headless.Pump(() => !Headless.Field<bool>(window, "writing"));
    }

    [AvaloniaFact]
    public void DraggingABaseInsideItsGroupSavesTheManualOrder()
    {
        using var temp = new TempProfile();
        // Gamma is first by its OrderInTree; Alpha is dragged above it.
        WriteList(temp.ListPath);
        var store = new LibraryStore(temp.SettingsPath);
        var profile = store.Load();
        store.Save(profile with { Appearance = profile.Appearance with { SortByName = false } });
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        Headless.Pump(() => Headless.Field<ListBox>(window, "bases").Bounds.Height > 0);
        Drag(window, Row(window, "Alpha"), Row(window, "Gamma"), below: false);
        Assert.Equal(["Alpha", "Gamma"], ShownNames(window).Where(x => x is "Alpha" or "Gamma"));
        var saved = new V8iStore(temp.ListPath).Load(new());
        Assert.Equal(1d, saved.Bases.Single(x => x.Name == "Beta").OrderInTree);
        Assert.Equal(2d, saved.Bases.Single(x => x.Name == "Alpha").OrderInTree);
        Assert.Equal(3d, saved.Bases.Single(x => x.Name == "Gamma").OrderInTree);
        window.Close();
    }

    private static void WriteGroupedList(string path)
    {
        File.WriteAllText(path, "[Alpha]\nConnect=File=\"D:\\\\Bases\\\\Alpha\";\nID=11111111-1111-1111-1111-111111111111\nOrderInTree=1\n" +
            "[Beta]\nConnect=File=\"D:\\\\Bases\\\\Beta\";\nID=22222222-2222-2222-2222-222222222222\nFolder=/Группа А\nOrderInTree=1\n" +
            "[Gamma]\nConnect=File=\"D:\\\\Bases\\\\Gamma\";\nID=33333333-3333-3333-3333-333333333333\nFolder=/Группа Б\nOrderInTree=1\n" +
            "[Группа А]\nID=AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA\nFolder=/\n[Группа Б]\nID=BBBBBBBB-BBBB-BBBB-BBBB-BBBBBBBBBBBB\nFolder=/\n", new UTF8Encoding(false));
    }

    [AvaloniaFact]
    public void DraggingAGroupIntoAnotherGroupMovesItsBases()
    {
        using var temp = new TempProfile();
        WriteGroupedList(temp.ListPath);
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        Headless.Pump(() => Headless.Field<ListBox>(window, "bases").Bounds.Height > 0);
        Drag(window, Row(window, "Группа Б  (1)"), Row(window, "Группа А  (1)"), below: false);
        var saved = new V8iStore(temp.ListPath).Load(new());
        Assert.Equal("Группа А/Группа Б", saved.Bases.Single(x => x.Name == "Gamma").Group);
        var text = File.ReadAllText(temp.ListPath);
        Assert.Contains("[Группа Б]", text);
        Assert.Contains("Folder=/Группа А\n", text);
        Assert.Contains("Folder=/Группа А/Группа Б", text);
        window.Close();
    }

    [AvaloniaFact]
    public void DraggingABaseOntoTheFavoritesAddsTheMark()
    {
        using var temp = new TempProfile();
        WriteList(temp.ListPath);
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        Headless.Pump(() => Headless.Field<ListBox>(window, "bases").Bounds.Height > 0);
        Drag(window, Row(window, "Alpha"), Row(window, "ИЗБРАННОЕ"), below: false);
        var favorite = Assert.Single(new ActivityStore(temp.SettingsPath).Load().Favorites);
        Assert.Equal(new Guid("11111111-1111-1111-1111-111111111111"), favorite.Id);
        window.Close();
    }

    [AvaloniaFact]
    public void AFavoriteIsAddedByDragOnAReadOnlyList()
    {
        using var temp = new TempProfile();
        WriteList(temp.ListPath);
        var readOnly = false;
        try
        {
            if (OperatingSystem.IsWindows()) File.SetAttributes(temp.ListPath, FileAttributes.ReadOnly);
            else File.SetUnixFileMode(temp.ListPath, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            var probe = new V8iStore(temp.ListPath); probe.Load(new());
            readOnly = probe.ReadOnly is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException) { }
        try
        {
            if (!readOnly) return; // the platform cannot make the list read-only for this test
            var window = new MainWindow(temp.SettingsPath);
            window.Show();
            Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
            Headless.Pump(() => Headless.Field<ListBox>(window, "bases").Bounds.Height > 0);
            Drag(window, Row(window, "Alpha"), Row(window, "ИЗБРАННОЕ"), below: false);
            Assert.Single(new ActivityStore(temp.SettingsPath).Load().Favorites);
            window.Close();
        }
        finally
        {
            if (OperatingSystem.IsWindows()) File.SetAttributes(temp.ListPath, FileAttributes.Normal);
            else File.SetUnixFileMode(temp.ListPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    [AvaloniaFact]
    public void MovingAGroupKeepsTheOrderOfEachLevelIndependent()
    {
        // Group A has Beta (order 1); group B has Delta (1) and Gamma (2); the root has Alpha (2). After B becomes a subgroup
        // of A the numbers of its bases overlap the numbers of A's own bases and of the root, but the levels stay apart: the
        // bases of B are never mixed with the direct bases of A, and the internal order of B stays as it was.
        using var temp = new TempProfile();
        File.WriteAllText(temp.ListPath, "[Alpha]\nConnect=File=\"D:\\\\Bases\\\\Alpha\";\nID=11111111-1111-1111-1111-111111111111\nOrderInTree=2\n" +
            "[Beta]\nConnect=File=\"D:\\\\Bases\\\\Beta\";\nID=22222222-2222-2222-2222-222222222222\nFolder=/Группа А\nOrderInTree=1\n" +
            "[Gamma]\nConnect=File=\"D:\\\\Bases\\\\Gamma\";\nID=33333333-3333-3333-3333-333333333333\nFolder=/Группа Б\nOrderInTree=2\n" +
            "[Delta]\nConnect=File=\"D:\\\\Bases\\\\Delta\";\nID=44444444-4444-4444-4444-444444444444\nFolder=/Группа Б\nOrderInTree=1\n" +
            "[Группа А]\nID=AAAAAAAA-AAAA-AAAA-AAAA-AAAAAAAAAAAA\nFolder=/\n[Группа Б]\nID=BBBBBBBB-BBBB-BBBB-BBBB-BBBBBBBBBBBB\nFolder=/\n", new UTF8Encoding(false));
        var store = new LibraryStore(temp.SettingsPath);
        var profile = store.Load();
        store.Save(profile with { Appearance = profile.Appearance with { SortByName = false } });
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        Headless.Pump(() => Headless.Field<ListBox>(window, "bases").Bounds.Height > 0);
        Drag(window, Row(window, "Группа Б  (2)"), Row(window, "Группа А  (1)"), below: false);
        var expected = new[] { "ИЗБРАННОЕ", "ИНФОРМАЦИОННЫЕ БАЗЫ  [4]", "Группа А  (3)", "Группа Б  (2)", "Delta", "Gamma", "Beta", "Alpha" };
        Assert.Equal(expected, AllRowNames(window));
        Assert.Equal([1d, 2d], new V8iStore(temp.ListPath).Load(new()).Bases.Where(x => x.Group == "Группа А/Группа Б").OrderBy(x => x.OrderInTree).Select(x => x.OrderInTree));
        window.Close();
        // The same order after a reopen: no value of another level moves a base.
        var reopened = new MainWindow(temp.SettingsPath);
        reopened.Show();
        Headless.Pump(() => !Headless.Field<bool>(reopened, "reading"));
        Headless.Pump(() => Headless.Field<ListBox>(reopened, "bases").Bounds.Height > 0);
        Assert.Equal(expected, AllRowNames(reopened));
        reopened.Close();
    }
}
