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
// The items come from Starters.Menu(installations), as in MainWindow.Starter.ShowStarterMenu.
public sealed class StarterMenuUiTests
{
    private static string Client(string name) => OperatingSystem.IsWindows() ? name + ".exe" : name;

    private static PlatformInstallation Installation(TempProfile temp, string root, string version,
        PlatformArchitecture architecture = PlatformArchitecture.X64, bool ownStarter = false, string client = "1cv8")
    {
        var bin = OperatingSystem.IsWindows()
            ? Path.Combine(temp.Root, root, version, "bin")
            : Path.Combine(temp.Root, root, "x86_64", version);
        Directory.CreateDirectory(bin);
        var executable = Path.Combine(bin, Client(client));
        File.WriteAllText(executable, "fixture");
        if (ownStarter) File.WriteAllText(Path.Combine(bin, Client("1cv8s")), "fixture");
        return new PlatformInstallation(executable, Version.Parse(version), architecture);
    }

    private static string Common(TempProfile temp, string root)
    {
        var dir = Path.Combine(temp.Root, root, "common");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, Client("1cestart"));
        File.WriteAllText(path, "fixture");
        return path;
    }

    private static string Own(PlatformInstallation installation, string client = "1cv8s") =>
        Path.Combine(Path.GetDirectoryName(installation.Executable)!, Client(client));

    private static (MainWindow Window, ContextMenu Menu, List<PlatformStarter> Chosen, IReadOnlyList<PlatformStarter> Starters) Build(
        TempProfile temp, IReadOnlyList<PlatformInstallation> installations)
    {
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        var chosen = new List<PlatformStarter>();
        var starters = Starters.Menu(installations);
        var build = typeof(MainWindow).GetMethod("BuildStarterMenu", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var menu = (ContextMenu)build.Invoke(window, [starters, (Action<PlatformStarter>)chosen.Add])!;
        return (window, menu, chosen, starters);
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
        var common = Common(temp, "c");
        var installation = Installation(temp, "c", "8.5.4.2072");
        var (window, menu, chosen, starters) = Build(temp, [installation]);
        try
        {
            var starter = Assert.Single(starters);
            Assert.Equal(common, starter.Executable);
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
        var common = Common(temp, "a");
        var common85 = Installation(temp, "a", "8.5.4.2072", ownStarter: true);
        var x64New = Installation(temp, "a", "8.3.27.1989", ownStarter: true);
        var x64Old = Installation(temp, "a", "8.3.20.100", ownStarter: true);
        var x86New = Installation(temp, "a", "8.3.27.1989", PlatformArchitecture.X86, ownStarter: true);
        var x86Old = Installation(temp, "a", "8.3.18.1", PlatformArchitecture.X86, ownStarter: true);
        var old82 = Installation(temp, "a", "8.2.19.106", PlatformArchitecture.X86);
        var (window, menu, chosen, starters) = Build(temp, [common85, x64Old, x64New, x86Old, x86New, old82]);
        try
        {
            var items = Items(menu);
            Assert.Equal(["1С:Предприятие 8.5 (x64)", "1С:Предприятие 8.3 (x64)", "1С:Предприятие 8.3", "1С:Предприятие 8.2"],
                items.Select(x => AutomationProperties.GetName(x)));
            Assert.All(items, x => Assert.Null(x.ItemsSource));
            Assert.Equal([common, Own(x64New), Own(x86New), old82.Executable],
                items.Select(x => (string)ToolTip.GetTip(x)!));
            Assert.Equal(starters.Select(x => x.Executable), items.Select(x => (string)ToolTip.GetTip(x)!));
            Click(items[2]);
            Assert.Equal([starters[2]], chosen);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void TwentyOneBuildsOfOneFamilyAndArchitectureAreOneItemStartingTheNewest()
    {
        using var temp = new TempProfile();
        var installations = Enumerable.Range(1, 21).Select(i => Installation(temp, "a", $"8.3.99.{i}")).ToList();
        var (window, menu, chosen, starters) = Build(temp, installations);
        try
        {
            var starter = Assert.Single(starters);
            var item = Assert.Single(Items(menu));
            Assert.Equal("1С:Предприятие 8.3 (x64)", AutomationProperties.GetName(item));
            Assert.Null(item.ItemsSource);
            Assert.Equal(installations[^1].Executable, starter.Executable);
            Assert.Equal(starter.Executable, ToolTip.GetTip(item));
            Click(item);
            Assert.Equal([starter], chosen);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void FamiliesGoNewestFirstAndX64BeforeX86OfTheSameVersion()
    {
        using var temp = new TempProfile();
        var common = Common(temp, "a");
        var older83 = Installation(temp, "a", "8.3.20.100", ownStarter: true);
        var newer85 = Installation(temp, "a", "8.5.4.2072");
        var old82 = Installation(temp, "a", "8.2.19.106", PlatformArchitecture.X86);
        var newer83x64 = Installation(temp, "a", "8.3.27.1989", ownStarter: true);
        var older85 = Installation(temp, "a", "8.5.3.1");
        var newer83x86 = Installation(temp, "a", "8.3.27.1989", PlatformArchitecture.X86, ownStarter: true);
        var (window, menu, _, starters) = Build(temp, [older83, newer85, old82, newer83x64, older85, newer83x86]);
        try
        {
            var items = Items(menu);
            Assert.Equal(["1С:Предприятие 8.5 (x64)", "1С:Предприятие 8.3 (x64)", "1С:Предприятие 8.3", "1С:Предприятие 8.2"],
                items.Select(x => AutomationProperties.GetName(x)));
            // The common starter belongs to the newest pair of its root; another family uses the launcher of its own version.
            Assert.Equal(common, starters[0].Executable);
            Assert.Equal(Own(newer83x64), starters[1].Executable);
            Assert.Equal(Own(newer83x86), starters[2].Executable);
            Assert.Equal(old82.Executable, starters[3].Executable);
            Assert.Equal(starters.Select(x => x.Executable), items.Select(x => (string)ToolTip.GetTip(x)!));
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void NoStartersShowTheDisabledNotice()
    {
        using var temp = new TempProfile();
        var (window, menu, chosen, _) = Build(temp, Array.Empty<PlatformInstallation>());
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

    [AvaloniaFact]
    public void AnotherTreeWithTheSamePairShowsAndStartsTheFullTreesOwnStarter()
    {
        using var temp = new TempProfile();
        var common = Common(temp, "c");
        var full = Installation(temp, "c", "8.5.4.2072", ownStarter: true);
        var thin = Installation(temp, "f", "8.5.4.2072", ownStarter: true, client: "1cv8c");
        var (window, menu, chosen, starters) = Build(temp, [thin, full]);
        try
        {
            var starter = Assert.Single(starters);
            var item = Assert.Single(Items(menu));
            Assert.Equal("1С:Предприятие 8.5 (x64)", AutomationProperties.GetName(item));
            Assert.Equal(Own(full), ToolTip.GetTip(item));
            Assert.NotEqual(common, starter.Executable);
            Assert.NotEqual(Own(thin), starter.Executable);
            Click(item);
            Assert.Equal([starter], chosen);
        }
        finally { Close(window); }
    }
}
