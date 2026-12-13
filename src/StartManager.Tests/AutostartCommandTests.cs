using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class AutostartCommandTests
{
    [Fact]
    public void TheWindowsCommandQuotesTheProgramAndTheProfile()
    {
        var executable = Path.Combine(Path.GetTempPath(), "Base Navigator", "BaseNavigator.exe");
        var profile = Path.Combine(Path.GetTempPath(), "Test User", "library.json");
        var command = Autostart.Command(executable, profile, minimized: true, includeSettings: true);
        Assert.Equal(ShortcutRequest.WindowsQuote(executable) + " --autostart --minimized --settings " +
            ShortcutRequest.WindowsQuote(profile), command);
    }

    [Fact]
    public void TheStandardProfileIsNotNamed()
    {
        var executable = Path.Combine(Path.GetTempPath(), "BaseNavigator");
        var command = Autostart.Command(executable, Path.Combine(Path.GetTempPath(), "library.json"),
            minimized: false, includeSettings: false);
        Assert.Equal(ShortcutRequest.WindowsQuote(executable) + " --autostart", command);
        Assert.Equal(["--autostart"], Autostart.Arguments("", false, false));
    }

    [Fact]
    public void TheSettingsArgumentNeedsAFullPath()
    {
        Assert.Throws<ArgumentException>(() => Autostart.Command(Path.Combine(Path.GetTempPath(), "BaseNavigator"), "profile.json", false, true));
        Assert.Throws<ArgumentException>(() => Autostart.Command("BaseNavigator", "", false, false));
    }

    [Fact]
    public void TheLinuxEntryIsOwnAndHiddenFromMenus()
    {
        var executable = Path.Combine(Path.GetTempPath(), "BaseNavigator");
        var profile = Path.Combine(Path.GetTempPath(), "profile.json");
        var text = Autostart.LinuxEntry(executable, profile, minimized: true, includeSettings: true);
        Assert.StartsWith("[Desktop Entry]\n", text);
        Assert.Contains("Exec=" + ShortcutRequest.DesktopExec(executable,
            ["--autostart", "--minimized", "--settings", profile]) + "\n", text);
        Assert.Contains("NoDisplay=true\n", text);
        Assert.Contains(Autostart.OwnerLine + "\n", text);
    }

    [Fact]
    public void TheProgramPathMustBeRooted()
    {
        Assert.Throws<ArgumentException>(() => Autostart.LinuxEntry("BaseNavigator", "", false, false));
        Assert.Throws<ArgumentException>(() => Autostart.Command("BaseNavigator", "", false, false));
    }

    [Fact]
    public void TheStandardProfileIsRecognizedByPath()
    {
        Assert.False(Autostart.IncludeSettings(LibraryStore.DefaultPath));
        Assert.True(Autostart.IncludeSettings(Path.Combine(Path.GetTempPath(), "bn-autostart-" + Guid.NewGuid() + ".json")));
        Assert.Throws<ArgumentException>(() => Autostart.IncludeSettings(""));
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\BaseNavigator\\BaseNavigator.exe\" --autostart", @"C:\Program Files\BaseNavigator\BaseNavigator.exe")]
    [InlineData("\"C:\\BaseNavigator.exe\" --autostart --minimized", @"C:\BaseNavigator.exe")]
    [InlineData("C:\\BaseNavigator.exe --autostart", @"C:\BaseNavigator.exe")]
    [InlineData("  \"C:\\BaseNavigator.exe\"  ", @"C:\BaseNavigator.exe")]
    public void TheExecutableIsReadFromARunCommand(string command, string expected) =>
        Assert.Equal(expected, Autostart.ExecutableOf(command));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"unclosed")]
    public void AnUnreadableCommandHasNoExecutable(string command) => Assert.Null(Autostart.ExecutableOf(command));

    [Theory]
    [InlineData("\"C:\\BaseNavigator.exe\" --autostart", true)]
    [InlineData("\"D:\\Old\\basenavigator.EXE\" --autostart", true)]
    [InlineData("\"C:\\Other\\Tool.exe\" --autostart", false)]
    [InlineData("\"C:\\BaseNavigator\\NotBaseNavigator.exe\" --autostart", false)]
    public void OnlyOurProgramFileCountsAsOurEntry(string command, bool own) =>
        Assert.Equal(own, Autostart.LooksLikeOwnExecutable(command));

    [Fact]
    public void TheLinuxConfigHomePrefersAnAbsoluteXdgSetting()
    {
        var home = Path.Combine(Path.GetTempPath(), "bn-home");
        Assert.Equal(home, Autostart.LinuxConfigHome(name => name switch
        {
            "XDG_CONFIG_HOME" => home,
            "HOME" => "/ignored",
            _ => null,
        }));
        Assert.Equal(Path.Combine(home, ".config"), Autostart.LinuxConfigHome(name => name switch
        {
            "XDG_CONFIG_HOME" => "relative",
            "HOME" => home,
            _ => null,
        }));
        Assert.Throws<InvalidOperationException>(() => Autostart.LinuxConfigHome(_ => null));
    }
}
