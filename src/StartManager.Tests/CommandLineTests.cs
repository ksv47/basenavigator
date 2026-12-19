using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class CommandLineTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "cli-tests-" + Guid.NewGuid());
    public CommandLineTests() => Directory.CreateDirectory(root);
    public void Dispose() => Directory.Delete(root, true);

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("--version")]
    public void InformationDoesNotResolveAProfile(string key)
    {
        var args = DiagnosticArguments.Parse([key]);
        Assert.Equal(key == "--version", args.Version);
        Assert.Equal(key != "--version", args.Help);
        Assert.Equal("", args.SettingsPath);
        Assert.Empty(Directory.GetFileSystemEntries(root));
    }

    [Theory]
    [InlineData("--help", "-h")]
    [InlineData("--settings", "-h")]
    [InlineData("--help", "--version")]
    [InlineData("--help", "--portable")]
    [InlineData("--version", "--single-instance")]
    [InlineData("--no-gui", "--normal")]
    [InlineData("--list", "relative.v8i")]
    [InlineData("--mode", "designer")]
    [InlineData("--launch", "bad-id")]
    [InlineData("--no-gui", "--no-gui")]
    public void InvalidCombinationsAreRejected(string first, string second) =>
        Assert.Throws<ArgumentException>(() => DiagnosticArguments.Parse([first, second]));

    [Theory]
    [InlineData("--help")]
    [InlineData("--version")]
    public void InformationAllowsNoGui(string key) => Assert.True(DiagnosticArguments.Parse(["--no-gui", key]).NoGui);

    [Fact] public void ListCanOpenGuiAndEmptyListIsDistinctFromOmitted()
    {
        var list = Path.Combine(root, "Общий список.v8i");
        Assert.Equal(list, DiagnosticArguments.Parse(["--list", list]).ListPath);
        Assert.Equal("", DiagnosticArguments.Parse(["--list", ""]).ListPath);
        Assert.Null(DiagnosticArguments.Parse([]).ListPath);
        Assert.Throws<ArgumentException>(() => DiagnosticArguments.Parse(["--list", list, "--no-gui"]));
    }

    [Fact] public void LaunchDefaultsToSavedListAndEnterpriseWithoutChangingProfile()
    {
        var path = Path.Combine(root, "profile.json");
        var list = Path.Combine(root, "saved.v8i");
        new LibraryStore(path).Save(new Library { ListPath = list });
        var before = File.ReadAllBytes(path);
        var id = Guid.NewGuid();
        var options = DiagnosticArguments.Parse(["--launch", id.ToString(), "--settings", path, "--no-gui"]);
        Assert.Equal(new ShortcutRequest(path, list, id, false), options.LaunchRequest());
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Fact] public void ExplicitEmptyListOverridesSavedList()
    {
        var path = Path.Combine(root, "profile.json");
        new LibraryStore(path).Save(new Library { ListPath = Path.Combine(root, "saved.v8i") });
        var id = Guid.NewGuid();
        var options = DiagnosticArguments.Parse(["--settings", path, "--list", "", "--mode", "designer", "--launch", id.ToString()]);
        Assert.Equal(new ShortcutRequest(path, "", id, true), options.LaunchRequest());
    }

    [Fact] public void LegacyShortcutRoundtripsThroughUnifiedParser()
    {
        var request = new ShortcutRequest(Path.Combine(root, "Профиль с пробелом.json"), "", Guid.NewGuid(), true);
        var options = DiagnosticArguments.Parse([.. request.Arguments(), "--no-gui", "--log-level", "off"]);
        Assert.Equal(request, options.LaunchRequest());
        Assert.True(options.NoGui);
        Assert.Equal(DiagnosticLevel.Off, options.Level);
    }

    [Theory]
    [InlineData(new[] { "--install-desktop" }, DesktopCommand.Install)]
    [InlineData(new[] { "--uninstall-desktop" }, DesktopCommand.Uninstall)]
    [InlineData(new[] { "--no-gui", "--install-desktop" }, DesktopCommand.Install)]
    [InlineData(new[] { "--uninstall-desktop", "--no-gui" }, DesktopCommand.Uninstall)]
    public void DesktopCommandsParseWithoutProfile(string[] args, DesktopCommand expected)
    {
        var options = DiagnosticArguments.Parse(args);
        Assert.Equal(expected, options.Desktop);
        Assert.Equal(args.Contains("--no-gui"), options.NoGui);
        Assert.Equal("", options.SettingsPath);
        Assert.Equal(UpdateCommand.None, options.Update);
        Assert.Equal(DesktopCommand.None, DiagnosticArguments.Parse([]).Desktop);
    }

    [Theory]
    [InlineData("--install-desktop", "--uninstall-desktop")]
    [InlineData("--install-desktop", "--install-desktop")]
    [InlineData("--install-desktop", "--update")]
    [InlineData("--rollback", "--uninstall-desktop")]
    [InlineData("--uninstall-desktop", "--help")]
    [InlineData("--version", "--install-desktop")]
    [InlineData("--install-desktop", "--portable")]
    [InlineData("--uninstall-desktop", "--settings")]
    public void DesktopCommandsStandAlone(string first, string second) =>
        Assert.Throws<ArgumentException>(() => DiagnosticArguments.Parse([first, second]));

    [Fact] public void DesktopCommandRejectsLaunch()
    {
        var error = Assert.Throws<ArgumentException>(() => DiagnosticArguments.Parse(["--install-desktop", "--launch", Guid.NewGuid().ToString()]));
        Assert.Contains("ярлыка меню приложений используются отдельно", error.Message);
        Assert.Contains("--install-desktop или --uninstall-desktop",
            Assert.Throws<ArgumentException>(() => DiagnosticArguments.Parse(["--uninstall-desktop", "--install-desktop"])).Message);
    }

    [Fact] public void LaunchRequestNeedsABase()
    {
        Assert.Throws<InvalidOperationException>(() => DiagnosticArguments.Parse([]).LaunchRequest());
    }

    [Theory]
    [InlineData("0.4.1", "0.4.1.0")]
    [InlineData("0.4.1.2", "0.4.1.2")]
    public void RollbackTakesAnOptionalArchivedVersion(string value, string expected)
    {
        var options = DiagnosticArguments.Parse(["--rollback", value]);
        Assert.Equal(UpdateCommand.Rollback, options.Update);
        Assert.Equal(expected, options.RollbackVersion!.ToString());
        Assert.Equal("", options.SettingsPath);
    }

    [Fact] public void RollbackWithoutAVersionRestoresTheNewestOne()
    {
        var options = DiagnosticArguments.Parse(["--rollback"]);
        Assert.Equal(UpdateCommand.Rollback, options.Update);
        Assert.Null(options.RollbackVersion);
        Assert.Contains("номер сохранённой версии",
            Assert.Throws<ArgumentException>(() => DiagnosticArguments.Parse(["--rollback", "не версия"])).Message);
    }

    [Fact] public void ModeNeedsALaunchAndAValueItKnows()
    {
        Assert.Contains("только вместе с --launch",
            Assert.Throws<ArgumentException>(() => DiagnosticArguments.Parse(["--mode", "enterprise"])).Message);
        Assert.Contains("enterprise или designer",
            Assert.Throws<ArgumentException>(() => DiagnosticArguments.Parse(["--launch", Guid.NewGuid().ToString(), "--mode", "other"])).Message);
        Assert.False(DiagnosticArguments.Parse(["--launch", Guid.NewGuid().ToString(), "--mode", "enterprise"]).Designer);
    }

    [Fact] public void SettingsMustNameAFileNotAFolder()
    {
        Assert.Contains("а не к каталогу",
            Assert.Throws<ArgumentException>(() => DiagnosticArguments.Parse(["--settings", Path.Combine(root, "..")])).Message);
        var drive = Path.GetPathRoot(Path.GetFullPath(root))!;
        Assert.Contains("а не к каталогу",
            Assert.Throws<ArgumentException>(() => DiagnosticArguments.Parse(["--settings", drive])).Message);
        var file = Path.Combine(root, "profile.json");
        Assert.Equal(file, DiagnosticArguments.Parse(["--settings", file]).SettingsPath);
    }

    [Fact] public void HelpDescribesDesktopCommands()
    {
        Assert.Contains("BaseNavigator --install-desktop | --uninstall-desktop", CommandLineHelp.Text);
        Assert.Contains("  --install-desktop   Только Linux:", CommandLineHelp.Text);
        Assert.Contains("  --uninstall-desktop Только Linux:", CommandLineHelp.Text);
        Assert.Contains("команды обновления и ярлыка меню приложений используются отдельно", CommandLineHelp.Text);
        Assert.Contains("--no-gui без --launch (или справки, версии, команд обновления и ярлыка меню приложений) — ошибка.", CommandLineHelp.Text);
    }

    [Fact]
    public void AutostartAndMinimizedAreTheKeysOfTheAutostartEntry()
    {
        var simple = DiagnosticArguments.Parse(["--autostart"]);
        Assert.True(simple.Autostart);
        Assert.False(simple.Minimized);

        var path = Path.Combine(root, "profile.json");
        var full = DiagnosticArguments.Parse(["--autostart", "--minimized", "--settings", path, "--portable"]);
        Assert.True(full.Autostart);
        Assert.True(full.Minimized);
        Assert.Equal(path, full.SettingsPath);
        Assert.Equal(Path.Combine(new SettingsStorage().PortableDirectory, "library.json"), DiagnosticArguments.Parse(
            ["--autostart", "--portable"]).SettingsPath);
    }

    [Theory]
    [InlineData("--minimized")]
    [InlineData("--autostart", "--launch", "11111111-1111-1111-1111-111111111111")]
    [InlineData("--autostart", "--no-gui")]
    [InlineData("--autostart", "--update")]
    [InlineData("--autostart", "--install-desktop")]
    [InlineData("--autostart", "--help")]
    [InlineData("--autostart", "--version")]
    [InlineData("--autostart", "--autostart")]
    [InlineData("--minimized", "--minimized")]
    public void AutostartIsNotMixedWithOtherCommands(params string[] args) =>
        Assert.Throws<ArgumentException>(() => DiagnosticArguments.Parse(args));

    [Fact]
    public void HelpDescribesTheAutostartKeys()
    {
        Assert.Contains("--autostart", CommandLineHelp.Text);
        Assert.Contains("--minimized", CommandLineHelp.Text);
        Assert.Contains("только с --autostart", CommandLineHelp.Text);
    }

    // Issue #5: the helper starts the updated program with the arguments of the run that installed it, but the autostart keys
    // would hide or minimize the restarted window again: only those two are dropped.
    [Fact]
    public void RestartArgumentsDropTheStartupHidingAndKeepTheRest()
    {
        var settings = Path.Combine(root, "profile.json");
        var list = Path.Combine(root, "bases.v8i");
        Assert.Equal(["--settings", settings, "--portable", "--list", list, "--log-level", "debug"],
            DiagnosticArguments.RestartArguments(["--autostart", "--minimized", "--settings", settings, "--portable", "--list", list, "--log-level", "debug"]));
        Assert.Equal(["--portable"], DiagnosticArguments.RestartArguments(["--minimized", "--portable"]));
        Assert.Empty(DiagnosticArguments.RestartArguments(["--autostart", "--minimized"]));
        Assert.Empty(DiagnosticArguments.RestartArguments([]));
        // A value that merely looks like a key stays: the helper copies the command line, it does not parse it again here.
        Assert.Equal(["--settings", "a.json", "--autostart=1"], DiagnosticArguments.RestartArguments(["--settings", "a.json", "--autostart=1"]));
    }
}
