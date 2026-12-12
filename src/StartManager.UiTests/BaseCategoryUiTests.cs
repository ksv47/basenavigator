using System.Reflection;
using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

/// <summary>«Назначить цвет» of the base's context menu: the palette of the original, saving to the profile only and the
/// coloured sign of the row.</summary>
public sealed class BaseCategoryUiTests
{
    private static readonly Guid Id = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static void WriteList(string path) =>
        File.WriteAllText(path, $"[Nordwind]\nConnect=File=\"D:\\\\Bases\\\\Demo\";\nID={Id}\n", new UTF8Encoding(false));

    private static (MainWindow Window, ListBox List) Open(TempProfile temp)
    {
        WriteList(temp.ListPath);
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        var list = Headless.Field<ListBox>(window, "bases");
        list.SelectedItem = list.ItemsSource!.Cast<object>().First(x => x.ToString() == "Nordwind");
        return (window, list);
    }

    private static ContextMenu Menu(MainWindow window)
    {
        var menu = new ContextMenu();
        typeof(MainWindow).GetMethod("BuildContextMenu", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, [menu]);
        return menu;
    }

    private static MenuItem CategoryMenu(MainWindow window) =>
        Menu(window).ItemsSource!.OfType<MenuItem>().First(x => AutomationProperties.GetName(x) == "Назначить цвет");

    private static MenuItem ColourItem(MainWindow window, string name) =>
        CategoryMenu(window).ItemsSource!.OfType<MenuItem>().First(x => AutomationProperties.GetName(x) == name);

    private static bool ProfileSays(string path, int category)
    {
        try { return File.Exists(path) && File.ReadAllText(path).Contains($"\"Category\": {category}", StringComparison.Ordinal); }
        catch (IOException) { return false; }
    }

    [AvaloniaFact]
    public void TheMenuOffersTheSevenColoursAndStandard()
    {
        using var temp = new TempProfile();
        var (window, _) = Open(temp);
        var menu = Menu(window);
        var order = menu.ItemsSource!.OfType<MenuItem>().Select(x => AutomationProperties.GetName(x)).ToList();
        // As in the original: «Назначить цвет» before «Открыть каталог» and «Копировать».
        var categoryIndex = order.IndexOf("Назначить цвет");
        var foldersIndex = order.IndexOf("Открыть каталог");
        var copyIndex = order.IndexOf("Копировать");
        Assert.True(categoryIndex >= 0 && categoryIndex < foldersIndex && foldersIndex < copyIndex);
        var category = CategoryMenu(window);
        Assert.True(category.IsEnabled);
        var items = category.ItemsSource!.OfType<MenuItem>().ToList();
        Assert.Equal([.. BaseCategory.AllNames, "<Стандартный>"], items.Select(x => AutomationProperties.GetName(x)));
        Assert.All(items, x => Assert.True(x.IsEnabled));
        // «Стандартный» is the colour of a base that has none: its item carries the mark.
        Assert.True(items[^1].IsChecked);
        window.Close();
    }

    [AvaloniaFact]
    public void AColourIsSavedToTheProfileAndDoesNotTouchTheList()
    {
        using var temp = new TempProfile();
        var (window, list) = Open(temp);
        var listBytes = File.ReadAllBytes(temp.ListPath);
        var red = ColourItem(window, "Красный");
        red.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, red));
        Headless.Pump(() => ProfileSays(temp.SettingsPath, 2));
        Assert.Equal(2, Assert.Single(new LibraryStore(temp.SettingsPath).Load().Bases).Category);
        Assert.Equal(listBytes, File.ReadAllBytes(temp.ListPath));
        // The row shows the colour's sign in place of the base's own sign.
        var row = list.ItemsSource!.Cast<object>().First(x => x.ToString() == "Nordwind");
        Headless.Pump(() => list.ContainerFromItem(row) is Control);
        var sign = Assert.IsAssignableFrom<Control>(list.ContainerFromItem(row)).GetVisualDescendants().OfType<Border>()
            .FirstOrDefault(x => ReferenceEquals(x.Background, UiColors.CategoryBrush(2)));
        Assert.NotNull(sign);
        // «Стандартный» removes it again.
        var standard = ColourItem(window, "<Стандартный>");
        standard.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, standard));
        Headless.Pump(() => ProfileSays(temp.SettingsPath, 0));
        Assert.Equal(0, Assert.Single(new LibraryStore(temp.SettingsPath).Load().Bases).Category);
        Assert.Equal(listBytes, File.ReadAllBytes(temp.ListPath));
        window.Close();
    }
}
