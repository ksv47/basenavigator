using System.Reflection;
using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

/// <summary>«Копировать версию» / «Вставить версию» of the base's context menu: the version of one base goes to another as
/// «Назначить версию» writes it, the list and the profile alike.</summary>
public sealed class PlatformVersionClipboardUiTests
{
    private static readonly Guid NorthId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid SouthId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static void WriteList(string path, string northVersion, string southVersion) =>
        File.WriteAllText(path, $"[Северный]\nConnect=File=\"D:\\\\Bases\\\\North\";\nID={NorthId}\nVersion={northVersion}\n" +
            $"[Южный]\nConnect=File=\"D:\\\\Bases\\\\South\";\nID={SouthId}\nVersion={southVersion}\nCustom=keep\n", new UTF8Encoding(false));

    private static (MainWindow Window, ListBox List) Open(TempProfile temp, string northVersion = "8.3.24.1342", string southVersion = "8.3")
    {
        WriteList(temp.ListPath, northVersion, southVersion);
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        var list = Headless.Field<ListBox>(window, "bases");
        return (window, list);
    }

    private static void Select(ListBox list, string name) =>
        list.SelectedItem = list.ItemsSource!.Cast<object>().First(x => x.ToString() == name);

    private static ContextMenu Menu(MainWindow window)
    {
        var menu = new ContextMenu();
        typeof(MainWindow).GetMethod("BuildContextMenu", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(window, [menu]);
        return menu;
    }

    private static MenuItem Item(MainWindow window, string prefix) =>
        Menu(window).ItemsSource!.OfType<MenuItem>().First(x => (AutomationProperties.GetName(x) ?? "").StartsWith(prefix, StringComparison.Ordinal));

    // The list's handler of a key of its scope, as the focused list receives it: Ctrl+Shift+C / Ctrl+Shift+V of the original.
    private static void Press(ListBox list, Key key) =>
        list.RaiseEvent(new KeyEventArgs
        {
            RoutedEvent = InputElement.KeyDownEvent,
            Key = key,
            KeyModifiers = KeyModifiers.Control | KeyModifiers.Shift
        });

    [AvaloniaFact]
    public void CopyAndPasteStayNextToAssignVersionAndTheVersionGoesToTheOtherBase()
    {
        using var temp = new TempProfile();
        var (window, list) = Open(temp);
        Select(list, "Северный");
        var menu = Menu(window);
        var items = menu.ItemsSource!.OfType<MenuItem>().ToList();
        var names = items.Select(x => AutomationProperties.GetName(x) ?? "").ToList();
        var assign = names.FindIndex(x => x.StartsWith("Назначить версию", StringComparison.Ordinal));
        var copy = names.FindIndex(x => x.StartsWith("Копировать версию", StringComparison.Ordinal));
        var paste = names.FindIndex(x => x.StartsWith("Вставить версию", StringComparison.Ordinal));
        Assert.True(assign >= 0 && copy == assign + 1 && paste == assign + 2, string.Join(" | ", names));
        // Nothing is copied yet: the paste names no version and is off; the copy names the base's own version.
        Assert.Equal("Копировать версию ( 8.3.24.1342 )", names[copy]);
        Assert.Equal("Вставить версию", names[paste]);
        var pasteItem = items[paste];
        Assert.False(pasteItem.IsEnabled);

        var copyItem = items[copy];
        Assert.True(copyItem.IsEnabled);
        copyItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, copyItem));
        Assert.Equal("Версия платформы скопирована: 8.3.24.1342.", Headless.Field<TextBlock>(window, "status").Text);

        // The other base: the paste shows what it will assign and writes it as «Назначить версию» does.
        Select(list, "Южный");
        var ready = Item(window, "Вставить версию");
        Assert.Equal("Вставить версию ( 8.3.24.1342 )", AutomationProperties.GetName(ready));
        Assert.True(ready.IsEnabled);
        ready.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, ready));
        Headless.Pump(() => new LibraryStore(temp.SettingsPath).Load().Bases.FirstOrDefault(x => x.Id == SouthId)?.PlatformRule?.Version == "8.3.24.1342");
        Assert.Equal("Версия 8.3.24.1342 назначена базе «Южный».", Headless.Field<TextBlock>(window, "status").Text);

        // Version= got the release where the record stands; the other record and its unknown line stay as they were.
        var text = File.ReadAllText(temp.ListPath);
        Assert.Contains($"[Северный]\nConnect=File=\"D:\\\\Bases\\\\North\";\nID={NorthId}\nVersion=8.3.24.1342\n", text);
        Assert.Contains($"[Южный]\nConnect=File=\"D:\\\\Bases\\\\South\";\nID={SouthId}\nVersion=8.3.24.1342\nCustom=keep\n", text);
        var south = new LibraryStore(temp.SettingsPath).Load().Bases.Single(x => x.Id == SouthId);
        Assert.Equal(("8.3.24.1342", "8.3.24.1342"), (south.PlatformVersion, south.PlatformRule!.Version));
        window.Close();
    }

    [AvaloniaFact]
    public void TheOriginalKeysCopyAndPasteTheVersion()
    {
        using var temp = new TempProfile();
        var (window, list) = Open(temp);
        Select(list, "Северный");
        Press(list, Key.C);
        Assert.Equal("Версия платформы скопирована: 8.3.24.1342.", Headless.Field<TextBlock>(window, "status").Text);

        Select(list, "Южный");
        Press(list, Key.V);
        Headless.Pump(() => new LibraryStore(temp.SettingsPath).Load().Bases.FirstOrDefault(x => x.Id == SouthId)?.PlatformRule?.Version == "8.3.24.1342");
        Assert.Equal("Версия 8.3.24.1342 назначена базе «Южный».", Headless.Field<TextBlock>(window, "status").Text);
        Assert.Contains($"Version=8.3.24.1342\nCustom=keep", File.ReadAllText(temp.ListPath));
        window.Close();
    }

    [AvaloniaFact]
    public void ABaseWithoutItsOwnVersionHasNothingToCopy()
    {
        using var temp = new TempProfile();
        var (window, list) = Open(temp, northVersion: "", southVersion: "8.3");
        Select(list, "Северный");
        var copy = Item(window, "Копировать версию");
        Assert.Equal("Копировать версию", AutomationProperties.GetName(copy));
        Assert.False(copy.IsEnabled);
        Assert.False(Item(window, "Вставить версию").IsEnabled);
        window.Close();
    }
}
