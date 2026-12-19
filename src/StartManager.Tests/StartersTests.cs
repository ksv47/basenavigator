using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// «1С:Стартер»: common/1cestart next to the version folders, else 1cv8s or 1cv8 of the installation; started without arguments.
public sealed class StartersTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "bn-starter-" + Guid.NewGuid().ToString("N"));
    public StartersTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    private static string Name(string client) => OperatingSystem.IsWindows() ? client + ".exe" : client;
    private string File(params string[] parts)
    {
        var path = Path.Combine([folder, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, "fixture"); return path;
    }
    // Windows: 1cv8\8.3.x\bin\1cv8.exe; Linux: 1cv8/x86_64/8.3.x/1cv8.
    private PlatformInstallation Installation(string root, string version, PlatformArchitecture architecture = PlatformArchitecture.X64, string client = "1cv8") =>
        new(OperatingSystem.IsWindows() ? File(root, version, "bin", Name(client)) : File(root, "x86_64", version, Name(client)), Version.Parse(version), architecture);

    [Fact] public void TheCommonStarterServesAllVersionsOfItsFolder()
    {
        var common = File("1cv8", "common", Name("1cestart"));
        var older = Installation("1cv8", "8.3.24.1691");
        var newer = Installation("1cv8", "8.3.27.1989");
        var starter = Assert.Single(Starters.Find([older, newer]));
        Assert.Equal(common, starter.Executable);
        Assert.True(starter.Common);
        Assert.Equal(new Version(8, 3, 27, 1989), starter.Newest);
        Assert.Equal("1С:Предприятие 8.3 (x64) · 8.3.27.1989", starter.ToString());
        Assert.Equal(common, Starters.For(older.Executable));
    }

    [Fact] public void WithoutTheCommonStarterTheInstallationGivesItsOwnClient()
    {
        var withStarter = Installation("old", "8.2.19.130", PlatformArchitecture.X86);
        var starterClient = File(Path.GetRelativePath(folder, Path.GetDirectoryName(withStarter.Executable)!), Name("1cv8s"));
        var plain = Installation("plain", "8.3.20.100", PlatformArchitecture.X86);
        var thin = Installation("thin", "8.3.25.1", PlatformArchitecture.X86, "1cv8c"); // the thin client alone is no starter
        var found = Starters.Find([withStarter, plain, thin]);
        Assert.Equal([plain.Executable, starterClient], found.Select(x => x.Executable));
        Assert.All(found, x => Assert.False(x.Common));
        Assert.EndsWith(" · " + Name("1cv8"), found[0].ToString());
    }

    // A client outside the layout of an installation never takes the common folder of another tree.
    [Fact] public void ACommonFolderOfAnUnrelatedTreeIsNotTaken()
    {
        File("common", Name("1cestart"));
        var client = File("tools", "bin", Name("1cv8"));
        Assert.Equal(client, Starters.For(client));
        var deep = File("x", "common", Name("1cestart"));
        var outside = File("x", "y", "8.3.27.1", "z", Name("1cv8"));
        Assert.Equal(outside, Starters.For(outside));
        Assert.NotEqual(deep, Starters.For(outside));
    }

    [Fact] public void OfEqualVersionsTheStarterIsShownAsX64InEitherOrder()
    {
        File("1cv8", "common", Name("1cestart"));
        var x86 = Installation("1cv8", "8.3.27.1", PlatformArchitecture.X86) with { };
        var x64 = x86 with { Architecture = PlatformArchitecture.X64 };
        Assert.Equal(PlatformArchitecture.X64, Assert.Single(Starters.Find([x86, x64])).Architecture);
        Assert.Equal(PlatformArchitecture.X64, Assert.Single(Starters.Find([x64, x86])).Architecture);
    }

    [Fact] public void TheMenuOffersOneStarterPerFamilyAndArchitectureWithoutABuild()
    {
        // The common starter of «a» serves two 8.3 x64 builds; «b» has its own 8.3 x64 starter; 8.3 x86 and 8.2 are other pairs.
        File("a", "common", Name("1cestart"));
        var old64 = Installation("a", "8.3.20.100", PlatformArchitecture.X64);
        var new64 = Installation("a", "8.3.27.1989", PlatformArchitecture.X64);
        var own64 = Installation("b", "8.3.25.1", PlatformArchitecture.X64);
        var x86 = Installation("c", "8.3.18.1", PlatformArchitecture.X86);
        File("d", "common", Name("1cestart"));
        var old82 = Installation("d", "8.2.19.106", PlatformArchitecture.X86);
        var found = Starters.Find([old64, new64, own64, x86, old82]);
        Assert.Equal(4, found.Count);
        var menu = Starters.Menu(found);
        Assert.Equal(["1С:Предприятие 8.3 (x64)", "1С:Предприятие 8.3", "1С:Предприятие 8.2"], menu.Select(x => x.MenuLabel));
        Assert.Equal([new Version(8, 3, 27, 1989), new Version(8, 3, 18, 1), new Version(8, 2, 19, 106)], menu.Select(x => x.Newest));
        Assert.Equal(Path.Combine(folder, "a", "common", Name("1cestart")), menu[0].Executable);
        Assert.Equal(x86.Executable, menu[1].Executable);
        Assert.Equal(Path.Combine(folder, "d", "common", Name("1cestart")), menu[2].Executable);
    }

    [Fact] public void TheMenuNamesFamilyAndArchitectureAndPutsX64FirstOfEqualVersions()
    {
        var x86 = new PlatformStarter(Path.Combine(folder, "x86", Name("1cv8")), PlatformArchitecture.X86, new Version(8, 3, 27, 1989));
        var arm = new PlatformStarter(Path.Combine(folder, "arm", Name("1cv8")), PlatformArchitecture.Arm64, new Version(8, 3, 27, 1989));
        var x64 = new PlatformStarter(Path.Combine(folder, "x64", Name("1cv8")), PlatformArchitecture.X64, new Version(8, 3, 27, 1989));
        var old = new PlatformStarter(Path.Combine(folder, "old", Name("1cestart")), PlatformArchitecture.X86, new Version(8, 2, 19, 106));
        var menu = Starters.Menu([old, x86, arm, x64]);
        Assert.Equal(x64, menu[0]);
        Assert.Equal(4, menu.Count);
        Assert.Equal(["1С:Предприятие 8.3 (x64)", "1С:Предприятие 8.3 (ARM64)", "1С:Предприятие 8.3", "1С:Предприятие 8.2"],
            new[] { x64.MenuLabel, arm.MenuLabel, x86.MenuLabel, old.MenuLabel });
        Assert.Empty(Starters.Menu([]));
    }

    [Fact] public void TheMainButtonTakesTheStarterOfTheBasePlatformElseTheNewest()
    {
        File("a", "common", Name("1cestart"));
        File("b", "common", Name("1cestart"));
        var old = Installation("a", "8.3.18.1");
        var recent = Installation("b", "8.3.27.1");
        var found = Starters.Find([old, recent]);
        Assert.Equal(new Version(8, 3, 27, 1), found[0].Newest);
        Assert.Equal(new Version(8, 3, 18, 1), Starters.Choose(found, old.Executable)!.Newest);
        Assert.Equal(new Version(8, 3, 27, 1), Starters.Choose(found, null)!.Newest);
        Assert.Equal(new Version(8, 3, 27, 1), Starters.Choose(found, Path.Combine(folder, "elsewhere", Name("1cv8")))!.Newest);
        Assert.Null(Starters.Choose([], old.Executable));
    }

    [Fact] public void TheStarterGetsNoArguments()
    {
        File("1cv8", "common", Name("1cestart"));
        var starter = Starters.Find([Installation("1cv8", "8.3.27.1")])[0];
        var info = Starters.StartInfo(starter);
        Assert.Empty(info.ArgumentList);
        Assert.Equal("", info.Arguments);
        Assert.False(info.UseShellExecute);
        Assert.Equal(Path.GetDirectoryName(starter.Executable), info.WorkingDirectory);
        System.IO.File.Delete(starter.Executable);
        Assert.Throws<FileNotFoundException>(() => Starters.StartInfo(starter));
    }

    [Fact] public void TheButtonIsShownByDefault()
    {
        Assert.False(new Library().HideStarterButton);
        var store = new LibraryStore(Path.Combine(folder, "settings.json"));
        store.Save(new Library { HideStarterButton = true });
        Assert.True(store.Load().HideStarterButton);
    }
}
