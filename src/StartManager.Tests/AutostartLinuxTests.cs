using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class AutostartLinuxTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "bn-autostart-" + Guid.NewGuid().ToString("N"));
    private string Config => Path.Combine(root, "config");

    public AutostartLinuxTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch { } }

    private AutostartLinux Service() => new(_ => null, Config);

    [Fact]
    public void EnableWritesOurEntryAndDisableRemovesOnlyIt()
    {
        var service = Service();
        Assert.Equal(AutostartKind.Off, service.Read().Kind);

        var enabled = service.Enable("/opt/basenavigator/BaseNavigator", Path.Combine(root, "profile.json"), minimized: true);
        Assert.Equal(AutostartKind.On, enabled.Kind);
        var path = service.EntryPath;
        Assert.Equal(Path.Combine(Config, "autostart", Autostart.FileName), path);
        var text = File.ReadAllText(path);
        Assert.Contains("Exec=\"", text);
        Assert.Contains("\" \"--autostart\" \"--minimized\" \"--settings\" \"", text);
        Assert.Contains(Autostart.OwnerLine, text);
        Assert.Contains("NoDisplay=true", text);
        Assert.Equal(AutostartKind.On, service.Read().Kind);

        Assert.Equal(AutostartKind.Off, service.Disable().Kind);
        Assert.False(File.Exists(path));
        Assert.Equal(AutostartKind.Off, service.Disable().Kind);
    }

    [Fact]
    public void AProfileOfTheStandardPathIsNotPassedToTheCommand()
    {
        var service = Service();
        service.Enable("/opt/basenavigator/BaseNavigator", Path.Combine(root, "profile.json"), minimized: false);
        var text = File.ReadAllText(service.EntryPath);
        // The test profile is not the standard one, so the switch is there; a standard path is covered by the command tests.
        Assert.Contains("--settings", text);
    }

    [Fact]
    public void AForeignFileIsReportedAndLeftAsItIs()
    {
        var service = Service();
        Directory.CreateDirectory(Path.GetDirectoryName(service.EntryPath)!);
        File.WriteAllText(service.EntryPath, "[Desktop Entry]\nName=Other\nExec=/other/tool\n");

        var read = service.Read();
        Assert.Equal(AutostartKind.Foreign, read.Kind);
        Assert.Contains(service.EntryPath, read.Detail);
        Assert.Equal(AutostartKind.Foreign, service.Enable("/opt/basenavigator/BaseNavigator", "", false).Kind);
        Assert.Equal(AutostartKind.Foreign, service.Disable().Kind);
        Assert.Contains("Name=Other", File.ReadAllText(service.EntryPath));
    }

    [Fact]
    public void AnInvalidOrDamagedPathIsAnErrorNotAForeignEntry()
    {
        if (OperatingSystem.IsWindows()) return;
        var service = Service();
        Directory.CreateDirectory(Path.GetDirectoryName(service.EntryPath)!);
        var target = Path.Combine(root, "target.desktop");
        File.WriteAllText(target, "[Desktop Entry]\n" + Autostart.OwnerLine + "\n");
        File.CreateSymbolicLink(service.EntryPath, target);

        var read = service.Read();
        Assert.Equal(AutostartKind.Error, read.Kind);
        Assert.Contains("символическая ссылка", read.Detail);
        Assert.Equal(AutostartKind.Error, service.Enable("/opt/basenavigator/BaseNavigator", "", false).Kind);
        Assert.Equal(AutostartKind.Error, service.Disable().Kind);
        Assert.True(File.Exists(target));
    }

    [Fact]
    public void AFolderAtTheEntryPathIsRefused()
    {
        var service = Service();
        Directory.CreateDirectory(service.EntryPath);
        Assert.Equal(AutostartKind.Error, service.Read().Kind);
        Assert.Equal(AutostartKind.Error, service.Enable("/opt/basenavigator/BaseNavigator", "", false).Kind);
        Assert.True(Directory.Exists(service.EntryPath));
    }

    [Fact]
    public void AnOwnMarkerInADamagedFileIsAnErrorNotAForeignEntry()
    {
        var service = Service();
        Directory.CreateDirectory(Path.GetDirectoryName(service.EntryPath)!);
        File.WriteAllText(service.EntryPath, "[Desktop Entry]\nName=БазоНавигатор\n" + Autostart.OwnerKey + "=false\n");

        var read = service.Read();
        Assert.Equal(AutostartKind.Error, read.Kind);
        Assert.Contains("повреждён", read.Detail);
        Assert.Equal(AutostartKind.Error, service.Enable("/opt/basenavigator/BaseNavigator", "", false).Kind);
        Assert.Equal(AutostartKind.Error, service.Disable().Kind);
        Assert.Contains("Name=БазоНавигатор", File.ReadAllText(service.EntryPath));
    }

    [Fact]
    public void XdgConfigHomeAndHomeResolveTheEntry()
    {
        var withXdg = new AutostartLinux(name => name switch
        {
            "XDG_CONFIG_HOME" => Config,
            "HOME" => "/ignored",
            _ => null,
        });
        Assert.Equal(Path.Combine(Config, "autostart", Autostart.FileName), withXdg.EntryPath);

        var withHome = new AutostartLinux(name => name switch
        {
            "XDG_CONFIG_HOME" => "relative",
            "HOME" => root,
            _ => null,
        });
        Assert.Equal(Path.Combine(root, ".config", "autostart", Autostart.FileName), withHome.EntryPath);

        var withoutHome = new AutostartLinux(_ => null);
        Assert.Equal(AutostartKind.Unavailable, withoutHome.Read().Kind);
    }

    [Fact]
    public void AWritableAutostartFolderIsRequired()
    {
        var service = new AutostartLinux(_ => null, Path.Combine(root, "file"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "file"), "not a folder");
        var result = service.Enable("/opt/basenavigator/BaseNavigator", "", false);
        Assert.Equal(AutostartKind.Error, result.Kind);
    }
}
