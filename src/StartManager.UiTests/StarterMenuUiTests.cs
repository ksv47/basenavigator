using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// Issue #3: as in the original, the «1С:Стартер» ▾ menu offers the platform family and architecture, not every installed
// build: one flat item per family and architecture, starting the newest starter of the pair. On a machine with dozens of
// builds the menu stays short (the user's clarification 14.12.2026: the original has no choice of a specific version).
public sealed class StarterMenuUiTests
{
    private static string Client(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    private static PlatformStarter Starter(string version, PlatformArchitecture architecture = PlatformArchitecture.X64, bool common = false)
    {
        var folder = Path.Combine(Path.GetTempPath(), "bn-starter-menu", version);
        return new PlatformStarter(Path.Combine(folder, common ? Client("1cestart") : Client("1cv8")), architecture, Version.Parse(version));
    }

    private static (MainWindow Window, ContextMenu Menu, List<PlatformStarter> Chosen) Build(TempProfile temp, IReadOnlyList<PlatformStarter> starters)
    {
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        var chosen = new List<PlatformStarter>();
        var build = typeof(MainWindow).GetMethod("BuildStarterMenu", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var menu = (ContextMenu)build.Invoke(window, [starters, (Action<PlatformStarter>)chosen.Add])!;
        return (window, menu, chosen);
    }

    private static List<MenuItem> Items(ContextMenu menu) => menu.ItemsSource!.OfType<MenuItem>().ToList();

    private static void Click(MenuItem item) => item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));

    private static void Close(MainWindow window)
    {
        window.Close();
        Headless.Pump(() => true);
    }

    [AvaloniaFact]
    public void AStarterIsShownByFamilyAndArchitectureWithoutBuildAndStartsOnClick()
    {
        using var temp = new TempProfile();
        var starter = Starter("8.5.4.2072", common: true);
        var (window, menu, chosen) = Build(temp, [starter]);
        try
        {
            var item = Assert.Single(Items(menu));
            Assert.Equal("1С:Предприятие 8.5 (x64)", AutomationProperties.GetName(item));
            Assert.True(item.IsEnabled);
            Assert.Null(item.ItemsSource);
            Assert.Equal(starter.Executable, ToolTip.GetTip(item));
            Click(item);
            Assert.Equal([starter], chosen);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void BuildsOfOneFamilyAndArchitectureCollapseToTheNewestAndX86StaysSeparate()
    {
        using var temp = new TempProfile();
        var common = Starter("8.5.4.2072", common: true);
        var x64New = Starter("8.3.27.1989");
        var x64Old = Starter("8.3.20.100");
        var x86New = Starter("8.3.27.1989", PlatformArchitecture.X86);
        var x86Old = Starter("8.3.18.1", PlatformArchitecture.X86);
        var old82 = Starter("8.2.19.106", PlatformArchitecture.X86);
        var (window, menu, chosen) = Build(temp, [common, x64Old, x64New, x86Old, x86New, old82]);
        try
        {
            var items = Items(menu);
            Assert.Equal(["1С:Предприятие 8.5 (x64)", "1С:Предприятие 8.3 (x64)", "1С:Предприятие 8.3", "1С:Предприятие 8.2"],
                items.Select(x => AutomationProperties.GetName(x)));
            Assert.All(items, x => Assert.Null(x.ItemsSource));
            Assert.Equal([common.Executable, x64New.Executable, x86New.Executable, old82.Executable],
                items.Select(x => (string)ToolTip.GetTip(x)!));
            Click(items[2]);
            Assert.Equal([x86New], chosen);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void TwentyOneBuildsOfOneFamilyAndArchitectureAreOneItemStartingTheNewest()
    {
        using var temp = new TempProfile();
        var starters = Enumerable.Range(1, 21).Select(i => Starter($"8.3.99.{i}")).ToList();
        var (window, menu, chosen) = Build(temp, starters);
        try
        {
            var item = Assert.Single(Items(menu));
            Assert.Equal("1С:Предприятие 8.3 (x64)", AutomationProperties.GetName(item));
            Assert.Null(item.ItemsSource);
            Assert.Equal(starters[^1].Executable, ToolTip.GetTip(item));
            Click(item);
            Assert.Equal([starters[^1]], chosen);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void FamiliesGoNewestFirstAndX64BeforeX86OfTheSameVersion()
    {
        using var temp = new TempProfile();
        var older83 = Starter("8.3.20.100");
        var newer85 = Starter("8.5.4.2072", common: true);
        var old82 = Starter("8.2.19.106", PlatformArchitecture.X86);
        var newer83x64 = Starter("8.3.27.1989");
        var older85 = Starter("8.5.3.1", common: true);
        var newer83x86 = Starter("8.3.27.1989", PlatformArchitecture.X86);
        var (window, menu, _) = Build(temp, [older83, newer85, old82, newer83x64, older85, newer83x86]);
        try
        {
            var items = Items(menu);
            Assert.Equal(["1С:Предприятие 8.5 (x64)", "1С:Предприятие 8.3 (x64)", "1С:Предприятие 8.3", "1С:Предприятие 8.2"],
                items.Select(x => AutomationProperties.GetName(x)));
            // The newest build of the pair is the one the item starts.
            Assert.Equal(newer85.Executable, ToolTip.GetTip(items[0]));
            Assert.Equal(newer83x64.Executable, ToolTip.GetTip(items[1]));
            Assert.Equal(newer83x86.Executable, ToolTip.GetTip(items[2]));
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void NoStartersShowTheDisabledNotice()
    {
        using var temp = new TempProfile();
        var (window, menu, chosen) = Build(temp, []);
        try
        {
            var notice = Assert.Single(Items(menu));
            Assert.Equal("Установленные платформы 1С не найдены", AutomationProperties.GetName(notice));
            Assert.False(notice.IsEnabled);
            Click(notice);
            Assert.Empty(chosen);
        }
        finally { Close(window); }
    }
}
