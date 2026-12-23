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
    // The installation's own starter next to its client: bin/1cv8s.exe on Windows, 8.3.x/1cv8s on Linux.
    private string Own(string root, string version, string client = "1cv8s") =>
        OperatingSystem.IsWindows() ? File(root, version, "bin", Name(client)) : File(root, "x86_64", version, Name(client));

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
        // «a» has two 8.3 x64 builds under common, «b» has the same pair in another root; 8.3 x86 and 8.2 are other pairs.
        // The shared pair makes each a build use its own launcher; the menu still collapses the builds to the newest one.
        File("a", "common", Name("1cestart"));
        var old64 = Installation("a", "8.3.20.100", PlatformArchitecture.X64);
        Own("a", "8.3.20.100");
        var new64 = Installation("a", "8.3.27.1989", PlatformArchitecture.X64);
        var newOwn = Own("a", "8.3.27.1989");
        var own64 = Installation("b", "8.3.25.1", PlatformArchitecture.X64);
        var x86 = Installation("c", "8.3.18.1", PlatformArchitecture.X86);
        File("d", "common", Name("1cestart"));
        var old82 = Installation("d", "8.2.19.106", PlatformArchitecture.X86);
        var found = Starters.Find([old64, new64, own64, x86, old82]);
        Assert.Equal(5, found.Count);
        var menu = Starters.Menu([old64, new64, own64, x86, old82]);
        Assert.Equal(["1С:Предприятие 8.3 (x64)", "1С:Предприятие 8.3", "1С:Предприятие 8.2"], menu.Select(x => x.MenuLabel));
        Assert.Equal([new Version(8, 3, 27, 1989), new Version(8, 3, 18, 1), new Version(8, 2, 19, 106)], menu.Select(x => x.Newest));
        Assert.Equal(newOwn, menu[0].Executable);
        Assert.False(menu[0].Common);
        Assert.Equal(x86.Executable, menu[1].Executable);
        Assert.Equal(Path.Combine(folder, "d", "common", Name("1cestart")), menu[2].Executable);
    }

    // A peer outside the standard installation layout (RootOf == null) must not count as another root sharing the pair.
    [Fact] public void AClientOutsideTheInstallationLayoutIsNotAnotherRootWithTheSamePair()
    {
        var common = File("c", "common", Name("1cestart"));
        var full = Installation("c", "8.5.4.2072");
        var fullOwn = Own("c", "8.5.4.2072");
        var stray = new PlatformInstallation(File("stray", "tools", Name("1cv8")), new Version(8, 5, 4, 2072), PlatformArchitecture.X64);
        Assert.Equal(common, Starters.For(full.Executable));
        foreach (var order in new[] { new[] { full, stray }, new[] { stray, full } })
        {
            var found = Starters.Find(order);
            Assert.Contains(found, x => x.Executable == common);
            Assert.DoesNotContain(found, x => x.Executable == fullOwn);
            var item = Assert.Single(Starters.Menu(order), x => x.MenuLabel == "1С:Предприятие 8.5 (x64)");
            Assert.Equal(common, item.Executable);
            Assert.True(item.Common);
        }
    }

    // A stray peer whose path sorts before the standard root must not take the family menu item.
    [Fact] public void TheMenuPrefersAStandardRootOverANonLayoutPeerOfEqualVersion()
    {
        var common = File("z", "common", Name("1cestart"));
        var full = Installation("z", "8.5.4.2072");
        Own("z", "8.5.4.2072");
        var stray = new PlatformInstallation(File("a", "tools", Name("1cv8")), new Version(8, 5, 4, 2072), PlatformArchitecture.X64);
        foreach (var order in new[] { new[] { full, stray }, new[] { stray, full } })
        {
            var item = Assert.Single(Starters.Menu(order), x => x.MenuLabel == "1С:Предприятие 8.5 (x64)");
            Assert.Equal(common, item.Executable);
            Assert.True(item.Common);
        }
    }

    [Fact] public void TheMenuCollapsesBuildsOfOneFamilyUnderTheCommonStarterOfASingleRoot()
    {
        var common = File("c", "common", Name("1cestart"));
        var older = Installation("c", "8.3.24.1691");
        var newer = Installation("c", "8.3.27.1989");
        var menu = Assert.Single(Starters.Menu([older, newer]));
        Assert.Equal(common, menu.Executable);
        Assert.True(menu.Common);
        Assert.Equal(new Version(8, 3, 27, 1989), menu.Newest);
        Assert.Equal("1С:Предприятие 8.3 (x64)", menu.MenuLabel);
    }

    // Issue #3 comment of 20.12.2026: a newer family in the same root must not hide the builds of an older family
    // behind the root's common starter. The 8.3 x64 item takes the newest 8.3 installation, not an older standalone.
    [Fact] public void TheMenuOffersTheNewestBuildOfAFamilyEvenWhenACommonStarterServesANewerFamily()
    {
        File("c", "common", Name("1cestart"));
        var c85 = Installation("c", "8.5.1.100");
        Own("c", "8.5.1.100");
        var c83 = Installation("c", "8.3.27.2214");
        var c83s = Own("c", "8.3.27.2214");
        File("c-x86", "common", Name("1cestart"));
        var x85 = Installation("c-x86", "8.5.1.100", PlatformArchitecture.X86);
        Own("c-x86", "8.5.1.100");
        var d83 = Installation("d", "8.3.27.2130");
        var d83s = Own("d", "8.3.27.2130");
        var menu = Starters.Menu([c85, c83, x85, d83]);
        Assert.Equal(["1С:Предприятие 8.5 (x64)", "1С:Предприятие 8.5", "1С:Предприятие 8.3 (x64)"], menu.Select(x => x.MenuLabel));
        Assert.Equal(Path.Combine(folder, "c", "common", Name("1cestart")), menu[0].Executable);
        Assert.Equal(Path.Combine(folder, "c-x86", "common", Name("1cestart")), menu[1].Executable);
        Assert.Equal(c83s, menu[2].Executable);
        Assert.Equal(new Version(8, 3, 27, 2214), menu[2].Newest);
        Assert.NotEqual(d83s, menu[2].Executable);
    }

    [Fact] public void TheMenuNamesFamilyAndArchitectureAndPutsX64FirstOfEqualVersions()
    {
        var x86 = Installation("x86", "8.3.27.1989", PlatformArchitecture.X86);
        var arm = Installation("arm", "8.3.27.1989", PlatformArchitecture.Arm64);
        var x64 = Installation("x64", "8.3.27.1989", PlatformArchitecture.X64);
        var old = Installation("old", "8.2.19.106", PlatformArchitecture.X86);
        var menu = Starters.Menu([old, x86, arm, x64]);
        Assert.Equal(x64.Executable, menu[0].Executable);
        Assert.Equal(4, menu.Count);
        var x64Starter = menu[0];
        var armStarter = menu.Single(x => x.Architecture == PlatformArchitecture.Arm64);
        var x86Starter = menu.Single(x => x.Architecture == PlatformArchitecture.X86 && x.Newest.Minor == 3);
        var oldStarter = menu.Single(x => x.Newest.Minor == 2);
        Assert.Equal(["1С:Предприятие 8.3 (x64)", "1С:Предприятие 8.3 (ARM64)", "1С:Предприятие 8.3", "1С:Предприятие 8.2"],
            new[] { x64Starter.MenuLabel, armStarter.MenuLabel, x86Starter.MenuLabel, oldStarter.MenuLabel });
        Assert.Empty(Starters.Menu([]));
    }

    [Fact] public void TheMenuTakesANewerOwnStarterOfThePairOverAnOlderCommon()
    {
        File("c", "common", Name("1cestart"));
        var c85 = Installation("c", "8.5.1.100");
        Own("c", "8.5.1.100");
        var e85 = Installation("e", "8.5.2.1");
        var e85s = Own("e", "8.5.2.1");
        var menu = Assert.Single(Starters.Menu([c85, e85]));
        Assert.Equal(e85s, menu.Executable);
        Assert.Equal(new Version(8, 5, 2, 1), menu.Newest);
        Assert.False(menu.Common);
    }

    [Fact] public void TheMenuFallsBackToTheCommonStarterWhenTheInstallationHasNoOwnLauncher()
    {
        var common = File("c", "common", Name("1cestart"));
        var thin = Installation("c", "8.3.27.2214", PlatformArchitecture.X64, "1cv8c");
        var menu = Assert.Single(Starters.Menu([thin]));
        Assert.Equal(common, menu.Executable);
        Assert.True(menu.Common);
        Assert.Equal(new Version(8, 3, 27, 2214), menu.Newest);
    }

    // Issue #3, 20.12.2026: the full C tree and the earlier thin F tree have the same 8.5.4.2072 x64 pair.
    // The root's common 1cestart chooses F (the thin client without vrsbase.dll); the full installation's own
    // launcher must win regardless of the order in which the installations arrive.
    [Fact] public void TheMenuUsesTheOwnStarterOfTheFullTreeWhenAnotherTreeHasTheSamePair()
    {
        var common = File("c", "common", Name("1cestart"));
        var full = Installation("c", "8.5.4.2072");
        var fullOwn = Own("c", "8.5.4.2072");
        var thin = Installation("f", "8.5.4.2072", PlatformArchitecture.X64, "1cv8c");
        var thinOwn = Own("f", "8.5.4.2072");
        foreach (var order in new[] { new[] { full, thin }, new[] { thin, full } })
        {
            var menu = Assert.Single(Starters.Menu(order));
            Assert.Equal(fullOwn, menu.Executable);
            Assert.False(menu.Common);
            Assert.Equal(new Version(8, 5, 4, 2072), menu.Newest);
            Assert.Equal(PlatformArchitecture.X64, menu.Architecture);
            Assert.Equal("1С:Предприятие 8.5 (x64)", menu.MenuLabel);
            Assert.NotEqual(common, menu.Executable);
            Assert.NotEqual(thinOwn, menu.Executable);
        }
    }

    [Fact] public void TheMainButtonTakesTheOwnStarterOfTheFullTreeWhenAnotherTreeHasTheSamePair()
    {
        File("c", "common", Name("1cestart"));
        var full = Installation("c", "8.5.4.2072");
        var fullOwn = Own("c", "8.5.4.2072");
        var thin = Installation("f", "8.5.4.2072", PlatformArchitecture.X64, "1cv8c");
        Own("f", "8.5.4.2072");
        foreach (var order in new[] { new[] { full, thin }, new[] { thin, full } })
        {
            var found = Starters.Find(order);
            Assert.Contains(found, x => x.Executable == fullOwn);
            Assert.Equal(fullOwn, Starters.Choose(found, full.Executable)!.Executable);
            Assert.Equal(fullOwn, Starters.Choose(found, null)!.Executable);
        }
    }

    // Moving the 8.5 pair of a root to its own launcher must not make the root's common starter belong to its older
    // family: 8.3 still takes its own starter because the common one belongs to the root's newest pair, 8.5.
    [Fact] public void AConflictInOneFamilyDoesNotGiveCommonToAnotherFamilyOfTheRoot()
    {
        var common = File("c", "common", Name("1cestart"));
        var c85 = Installation("c", "8.5.1.1343");
        Own("c", "8.5.1.1343");
        var c83 = Installation("c", "8.3.27.2214");
        var c83Own = Own("c", "8.3.27.2214");
        var f85 = Installation("f", "8.5.4.2072");
        var f85Own = Own("f", "8.5.4.2072");
        var menu = Starters.Menu([c85, c83, f85]);
        Assert.Equal(["1С:Предприятие 8.5 (x64)", "1С:Предприятие 8.3 (x64)"], menu.Select(x => x.MenuLabel));
        Assert.Equal(f85Own, menu[0].Executable);
        Assert.Equal(c83Own, menu[1].Executable);
        Assert.False(menu[1].Common);
        Assert.NotEqual(common, menu[1].Executable);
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

    [Fact] public void AMenuStarterPinsItsArchitectureOnWindowsOnly()
    {
        File("1cv8", "common", Name("1cestart"));
        var starter = Starters.Find([Installation("1cv8", "8.3.27.1")])[0];
        var pinnedX64 = Starters.StartInfo(starter with { Architecture = PlatformArchitecture.X64 }, pinArchitecture: true);
        var pinnedX86 = Starters.StartInfo(starter with { Architecture = PlatformArchitecture.X86 }, pinArchitecture: true);
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(["/AppArch", "x86_64"], pinnedX64.ArgumentList);
            Assert.Equal(["/AppArch", "x86"], pinnedX86.ArgumentList);
            Assert.Equal("", pinnedX64.Arguments);
            Assert.False(pinnedX64.UseShellExecute);
            Assert.Equal(Path.GetDirectoryName(starter.Executable), pinnedX64.WorkingDirectory);
        }
        else
        {
            Assert.Empty(pinnedX64.ArgumentList);
            Assert.Empty(pinnedX86.ArgumentList);
        }
        Assert.Empty(Starters.StartInfo(starter with { Architecture = PlatformArchitecture.Arm64 }, pinArchitecture: true).ArgumentList);
        Assert.Empty(Starters.StartInfo(starter with { Architecture = PlatformArchitecture.Any }, pinArchitecture: true).ArgumentList);
        Assert.Empty(Starters.StartInfo(starter with { Architecture = PlatformArchitecture.X64 }, pinArchitecture: false).ArgumentList);
        Assert.Empty(Starters.StartInfo(starter).ArgumentList);
    }

    [Fact] public void TheButtonIsShownByDefault()
    {
        Assert.False(new Library().HideStarterButton);
        var store = new LibraryStore(Path.Combine(folder, "settings.json"));
        store.Save(new Library { HideStarterButton = true });
        Assert.True(store.Load().HideStarterButton);
    }
}
