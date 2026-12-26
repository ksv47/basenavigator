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

/// <summary>«Назначить цвет» of a group: the menu, the profile-only save, the mark of the row and the refusal for a
/// group that exists only in a common list.</summary>
public sealed class GroupColorUiTests
{
    private const string GroupId = "33333333-3333-3333-3333-333333333333";
    private const string BaseId = "11111111-1111-1111-1111-111111111111";

    private static void WriteList(string path) =>
        File.WriteAllText(path, $"[Архив]\r\nID={GroupId}\r\nFolder=/\r\n[Север]\r\nConnect=File=\"D:\\\\Bases\\\\Demo\";\r\nID={BaseId}\r\nFolder=/Архив\r\n",
            new UTF8Encoding(false));

    private static (MainWindow Window, ListBox List, object GroupRow) Open(TempProfile temp)
    {
        WriteList(temp.ListPath);
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        var list = Headless.Field<ListBox>(window, "bases");
        var group = list.ItemsSource!.Cast<object>().First(x => x.ToString() == "Архив  (1)");
        list.SelectedItem = group;
        Headless.Pump(() => ReferenceEquals(list.SelectedItem, group));
        return (window, list, group);
    }

    private static ContextMenu Menu(MainWindow window)
    {
        var menu = new ContextMenu();
        typeof(MainWindow).GetMethod("BuildContextMenu", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, [menu]);
        return menu;
    }

    private static MenuItem CategoryMenu(MainWindow window) =>
        Menu(window).ItemsSource!.OfType<MenuItem>().First(x => AutomationProperties.GetName(x) == "Назначить цвет" && x.IsEnabled);

    private static MenuItem ColourItem(MainWindow window, string name, bool enabled = true) =>
        Menu(window).ItemsSource!.OfType<MenuItem>().First(x => AutomationProperties.GetName(x) == "Назначить цвет" && x.IsEnabled == enabled)
            .ItemsSource!.OfType<MenuItem>().First(x => AutomationProperties.GetName(x) == name);

    private static bool ColorSaved(string settingsPath, string group, int category) =>
        new LibraryStore(settingsPath).Load().GroupColors.Any(x => x.Group.Equals(group, StringComparison.OrdinalIgnoreCase) && x.Category == category);

    private static Control Container(ListBox list, string name)
    {
        var row = list.ItemsSource!.Cast<object>().First(x => x.ToString() == name);
        Headless.Pump(() => list.ContainerFromItem(row) is Control);
        return Assert.IsAssignableFrom<Control>(list.ContainerFromItem(row));
    }

    private static Border? Marker(Control container, int category) =>
        container.GetVisualDescendants().OfType<Border>().FirstOrDefault(x => ReferenceEquals(x.Background, UiColors.CategoryBrush(category)));

    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));

    [AvaloniaFact]
    public void MenuOffersTheSevenColoursAndStandardForAGroup()
    {
        using var temp = new TempProfile();
        var (window, _, _) = Open(temp);
        try
        {
            var menu = Menu(window);
            var order = menu.ItemsSource!.OfType<MenuItem>().Select(x => AutomationProperties.GetName(x)).ToList();
            var categoryIndex = order.IndexOf("Назначить цвет");
            var folderIndex = order.IndexOf("Открыть каталог");
            Assert.True(categoryIndex >= 0 && categoryIndex < folderIndex);
            var category = CategoryMenu(window);
            Assert.True(category.IsEnabled);
            var items = category.ItemsSource!.OfType<MenuItem>().ToList();
            Assert.Equal([.. BaseCategory.AllNames, "<Стандартный>"], items.Select(x => AutomationProperties.GetName(x)));
            Assert.All(items, x => Assert.True(x.IsEnabled));
            Assert.True(items[^1].IsChecked);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ColourIsSavedToTheProfileOnlyAndShownInTheRow()
    {
        using var temp = new TempProfile();
        var (window, list, _) = Open(temp);
        try
        {
            var listBytes = File.ReadAllBytes(temp.ListPath);
            Click(ColourItem(window, "Красный"));
            Headless.Pump(() => ColorSaved(temp.SettingsPath, "Архив", 2));
            var savedColor = Assert.Single(new LibraryStore(temp.SettingsPath).Load().GroupColors);
            Assert.Equal(2, savedColor.Category);
            Assert.Equal(Guid.Parse(GroupId), savedColor.Id);
            Assert.Equal("Цвет группы: Красный.", Headless.Field<TextBlock>(window, "status").Text);
            Assert.Equal(listBytes, File.ReadAllBytes(temp.ListPath));

            var container = Container(list, "Архив  (1)");
            var marker = Marker(container, 2);
            Assert.NotNull(marker);
            Assert.Equal(13, marker!.Width);
            Assert.Equal(8, marker.Height);
            Headless.Pump(() => marker.Bounds.Width >= 12.5 && marker.Bounds.Height >= 7.5);

            // The menu marks the current colour and «Стандартный» removes it again.
            var checkedItems = CategoryMenu(window).ItemsSource!.OfType<MenuItem>().Where(x => x.IsChecked == true).Select(x => AutomationProperties.GetName(x));
            Assert.Equal(["Красный"], checkedItems);
            Click(ColourItem(window, "<Стандартный>"));
            Headless.Pump(() => new LibraryStore(temp.SettingsPath).Load().GroupColors.Count == 0);
            Assert.Equal("Стандартный цвет группы.", Headless.Field<TextBlock>(window, "status").Text);
            Assert.Equal(listBytes, File.ReadAllBytes(temp.ListPath));
            Assert.Null(Marker(Container(list, "Архив  (1)"), 2));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ColorSurvivesReopenAndKeepsItsMarkInBothThemesAndAtFont22()
    {
        foreach (var (theme, font22) in new[] { (AppearanceTheme.Light, false), (AppearanceTheme.Dark, true) })
        {
            using var temp = new TempProfile(font22: font22, theme: theme);
            MainWindow? window = null;
            MainWindow? reopened = null;
            try
            {
                (window, var list, _) = Open(temp);
                Click(ColourItem(window, "Зелёный"));
                Headless.Pump(() => ColorSaved(temp.SettingsPath, "Архив", 6));
                var marker = Marker(Container(list, "Архив  (1)"), 6);
                Assert.NotNull(marker);
                Headless.Pump(() => marker!.Bounds.Width >= 12.5 && marker.Bounds.Height >= 7.5);
                Assert.True(marker.Bounds.Width >= 12.5 && marker.Bounds.Height >= 7.5,
                    $"font22={font22}: marker {marker.Bounds} is clipped");
                var right = Layout.RightPanel(window);
                var panel = Layout.InWindow(right, window);
                Assert.True(panel.Right <= window.ClientSize.Width + 0.5,
                    $"font22={font22}: right panel is clipped: {panel} vs {window.ClientSize}");
                window.Close();
                Headless.Pump(() => true);

                reopened = new MainWindow(temp.SettingsPath);
                reopened.Show();
                Headless.Pump(() => !Headless.Field<bool>(reopened, "reading"));
                var reopenedList = Headless.Field<ListBox>(reopened, "bases");
                reopenedList.UpdateLayout();
                Assert.NotNull(Marker(Container(reopenedList, "Архив  (1)"), 6));
                reopened.Close();
                Headless.Pump(() => true);
            }
            finally
            {
                if (window is { IsVisible: true }) window.Close();
                if (reopened is { IsVisible: true }) reopened.Close();
            }
        }
    }

    [AvaloniaFact]
    public void RenameKeepsTheGroupColor()
    {
        using var temp = new TempProfile();
        var (window, list, _) = Open(temp);
        try
        {
            Click(ColourItem(window, "Красный"));
            Headless.Pump(() => ColorSaved(temp.SettingsPath, "Архив", 2));
            var group = list.ItemsSource!.Cast<object>().First(x => x.ToString() == "Архив  (1)");
            list.SelectedItem = group;
            Headless.Pump(() => ReferenceEquals(list.SelectedItem, group));
            typeof(MainWindow).GetMethod("EditGroup", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, ["Архив"]);
            Headless.Pump(() => window.OwnedWindows.Count > 0);
            var dialog = Assert.Single(window.OwnedWindows);
            Headless.Pump(() => dialog.IsVisible && dialog.Bounds.Width > 0);
            var path = dialog.GetVisualDescendants().OfType<TextBox>().Single(x => AutomationProperties.GetName(x) == "Наименование группы");
            path.Text = "Работа/Архив";
            var ok = dialog.GetVisualDescendants().OfType<Button>().First(x => x.Content?.ToString() == "ОК");
            ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Headless.Pump(() => new LibraryStore(temp.SettingsPath).Load().GroupColors.Any(x => x.Group == "Работа/Архив" && x.Category == 2));
            var saved = new LibraryStore(temp.SettingsPath).Load();
            Assert.Equal(2, Groups.Color(saved, "Работа/Архив"));
            Assert.Equal(0, Groups.Color(saved, "Архив"));
            Headless.Pump(() => window.OwnedWindows.Count == 0);
        }
        finally
        {
            if (window.OwnedWindows.Count > 0) window.OwnedWindows[0].Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public void AGroupOnlyInCommonListsIsRefusedWithItsReason()
    {
        using var temp = new TempProfile();
        var (window, list, _) = Open(temp);
        try
        {
            var listBytes = File.ReadAllBytes(temp.ListPath);
            var commonEntry = new BaseEntry { Id = Guid.NewGuid(), Name = "Коллективная", Kind = ConnectionKind.File, Location = @"D:\Bases\Common", Group = "Общая" };
            Headless.SetField(window, "commonLists", new CommonLoad([new CommonBase(commonEntry, @"D:\common.v8i", true)], []));
            typeof(MainWindow).GetMethod("BuildRows", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, [null]);
            Headless.Pump(() => list.ItemsSource!.Cast<object>().Any(x => x.ToString() == "Общая  (1)"));
            var commonRow = list.ItemsSource!.Cast<object>().First(x => x.ToString() == "Общая  (1)");
            list.SelectedItem = commonRow;
            Headless.Pump(() => ReferenceEquals(list.SelectedItem, commonRow));
            var category = Menu(window).ItemsSource!.OfType<MenuItem>().First(x => AutomationProperties.GetName(x) == "Назначить цвет");
            Assert.False(category.IsEnabled);
            Assert.All(category.ItemsSource!.OfType<MenuItem>(), x => Assert.False(x.IsEnabled));

            typeof(MainWindow).GetMethod("AssignGroupColor", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, ["Общая", 2]);
            Headless.Pump(() => (Headless.Field<TextBlock>(window, "status").Text ?? "").Contains("только в общих списках", StringComparison.Ordinal));
            Assert.Equal("Группа «Общая» есть только в общих списках: изменить её можно в самих списках.", Headless.Field<TextBlock>(window, "status").Text);
            Assert.Empty(new LibraryStore(temp.SettingsPath).Load().GroupColors);
            Assert.Equal(listBytes, File.ReadAllBytes(temp.ListPath));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ColourFromTheMenuFollowsAnExternalRenameOfItsGroupRecord()
    {
        using var temp = new TempProfile();
        var (window, _, _) = Open(temp);
        try
        {
            Click(ColourItem(window, "Красный"));
            Headless.Pump(() => ColorSaved(temp.SettingsPath, "Архив", 2));
            Assert.Equal(Guid.Parse(GroupId), Assert.Single(new LibraryStore(temp.SettingsPath).Load().GroupColors).Id);
        }
        finally { window.Close(); }
        // Another program renames the group record in the .v8i; its ID stays the same.
        var text = File.ReadAllText(temp.ListPath).Replace("[Архив]", "[Офис]").Replace("Folder=/Архив", "Folder=/Офис");
        File.WriteAllText(temp.ListPath, text, new UTF8Encoding(false));

        var reopened = new MainWindow(temp.SettingsPath);
        reopened.Show();
        try
        {
            Headless.Pump(() => !Headless.Field<bool>(reopened, "reading"));
            var saved = Headless.Field<Library>(reopened, "library");
            Assert.Equal(2, Groups.Color(saved, "Офис"));
            Assert.Equal(0, Groups.Color(saved, "Архив"));
            var list = Headless.Field<ListBox>(reopened, "bases");
            Assert.NotNull(Marker(Container(list, "Офис  (1)"), 2));
        }
        finally { reopened.Close(); }
    }

    [AvaloniaFact]
    public void ProfileSaveFailureKeepsThePreviousColorAndReportsIt()
    {
        using var temp = new TempProfile();
        var (window, list, _) = Open(temp);
        try
        {
            Click(ColourItem(window, "Красный"));
            Headless.Pump(() => ColorSaved(temp.SettingsPath, "Архив", 2));
            var listBytes = File.ReadAllBytes(temp.ListPath);
            // Another instance changes the profile after this window read it: the next save must be refused.
            var external = new LibraryStore(temp.SettingsPath);
            external.Save(external.Load() with { KeepVersions = 2 });
            Click(ColourItem(window, "Зелёный"));
            Headless.Pump(() => (Headless.Field<TextBlock>(window, "status").Text ?? "").StartsWith("Цвет группы не сохранён:", StringComparison.Ordinal));
            Assert.StartsWith("Цвет группы не сохранён:", Headless.Field<TextBlock>(window, "status").Text);
            Assert.Equal(2, Groups.Color(Headless.Field<Library>(window, "library"), "Архив"));
            Assert.Equal(2, Assert.Single(new LibraryStore(temp.SettingsPath).Load().GroupColors).Category);
            var container = Container(list, "Архив  (1)");
            Assert.NotNull(Marker(container, 2));
            Assert.Null(Marker(container, 6));
            Assert.Equal(listBytes, File.ReadAllBytes(temp.ListPath));
        }
        finally { window.Close(); }
    }
}
