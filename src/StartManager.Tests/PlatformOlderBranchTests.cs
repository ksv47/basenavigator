using System.Buffers.Binary;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>Issue #2 «Не видит 8.2»: 8.2 installed into 1cv82 was not found, the branch 8.2 was offered 8.3 and its
/// «Выбор версии платформы» showed only 8.5 and 8.3.</summary>
public sealed class PlatformOlderBranchTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "bn-platform-82-" + Guid.NewGuid().ToString("N"));
    public PlatformOlderBranchTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    private static PlatformInstallation Client(string version, PlatformArchitecture architecture) =>
        new(Path.Combine(@"C:\1cv8", version, "bin", "1cv8.exe"), Version.Parse(version), architecture);
    private static readonly PlatformInstallation[] Installed =
    [
        Client("8.5.1.1343", PlatformArchitecture.X64), Client("8.3.24.1342", PlatformArchitecture.X86),
        Client("8.2.19.130", PlatformArchitecture.X86), Client("8.2.17.153", PlatformArchitecture.X86)
    ];

    [Fact] public void AnEmptyClientIn1cv82IsFoundByTheVersionOfItsFolder()
    {
        // The layout of the 8.2 installer: <Program Files (x86)>\1cv82\8.2.19.130\bin\1cv8.exe. An empty file has no FileVersion.
        var root = Path.Combine(folder, "1cv82");
        var client = Path.Combine(root, "8.2.19.130", "bin", OperatingSystem.IsWindows() ? "1cv8.exe" : "1cv8");
        Directory.CreateDirectory(Path.GetDirectoryName(client)!); File.WriteAllBytes(client, []);
        var scan = PlatformCatalog.Scan([root], configured: []);
        var found = Assert.Single(scan.Installations);
        Assert.Equal(Path.GetFullPath(client), found.Executable, ignoreCase: OperatingSystem.IsWindows());
        Assert.Equal(new Version(8, 2, 19, 130), found.Version);
        Assert.Empty(scan.Warnings);
        // An empty file has no readable architecture: a start on Windows does not take it, a real 1cv8.exe is a PE file (below).
        Assert.Equal(PlatformArchitecture.Any, found.Architecture);
    }

    /// <summary>A minimal client whose architecture <see cref="PlatformCatalog.ReadArchitecture"/> reads by itself: on Windows a PE
    /// header of x86 (machine 0x14c, as the 8.2 client), elsewhere an ELF header of the system's architecture. It has no version
    /// resource, so the version comes from the folder name.</summary>
    private string StubClient(string root, string version)
    {
        var windows = OperatingSystem.IsWindows();
        var path = Path.Combine(root, version, "bin", windows ? "1cv8.exe" : "1cv8");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[128];
        if (windows)
        {
            bytes[0] = (byte)'M'; bytes[1] = (byte)'Z';
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(60), 64);
            bytes[64] = (byte)'P'; bytes[65] = (byte)'E'; BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(68), 0x14c);
        }
        else
        {
            bytes[0] = 0x7f; bytes[1] = (byte)'E'; bytes[2] = (byte)'L'; bytes[3] = (byte)'F'; bytes[5] = 1;
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(18), PlatformCatalog.NativeArchitecture switch
            { PlatformArchitecture.Arm64 => (ushort)183, PlatformArchitecture.X86 => (ushort)3, _ => (ushort)62 });
        }
        File.WriteAllBytes(path, bytes);
        return Path.GetFullPath(path);
    }

    [Fact] public void TheScanned82ClientIsStartedByTheRule82AmongOtherFamilies()
    {
        var windows = OperatingSystem.IsWindows();
        var client82 = StubClient(Path.Combine(folder, "1cv82"), "8.2.19.130");
        var client83 = StubClient(Path.Combine(folder, "1cv8"), "8.3.24.1342");
        var client85 = StubClient(Path.Combine(folder, "1cv8"), "8.5.1.1343");
        var scan = PlatformCatalog.Scan([Path.Combine(folder, "1cv8"), Path.Combine(folder, "1cv82")], configured: []);
        Assert.Empty(scan.Warnings);
        Assert.Equal(3, scan.Installations.Count);
        var expected = windows ? PlatformArchitecture.X86 : PlatformCatalog.NativeArchitecture;
        Assert.All(scan.Installations, x => Assert.Equal(expected, x.Architecture));
        var found = Assert.Single(scan.Installations, x => x.Version == new Version(8, 2, 19, 130));
        Assert.Equal(client82, found.Executable, ignoreCase: windows);

        var comparer = windows ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        foreach (var (version, client) in new[] { ("8.2", client82), ("8.2.19", client82), ("8.3", client83), ("8.5", client85) })
        {
            Assert.Equal(client, PlatformCatalog.Select(new() { Version = version }, scan.Installations, PlatformCatalog.NativeArchitecture, windows).Executable, comparer);
            // The start of a base: the general rule (its record has only the family, which a common rule does not override).
            var library = new Library { PlatformRule = new() { Version = version } };
            var entry = new BaseEntry { Name = "Nordwind", Kind = ConnectionKind.File, Location = @"D:\Bases\Demo", PlatformVersion = version };
            Assert.Equal(client, PlatformCatalog.Resolve(library, entry, scan.Installations), comparer);
        }
        // The rule 8.3 never takes the 8.2 client, also when 8.3 is missing.
        var without83 = scan.Installations.Where(x => x.Version.Minor != 3).ToList();
        Assert.Throws<InvalidOperationException>(() => PlatformCatalog.Select(new() { Version = "8.3" }, without83, PlatformCatalog.NativeArchitecture, windows));
    }

    [Fact] public void TheStandardFoldersOfWindowsInclude1cv82And1cv81()
    {
        // The fixed roots built from the environment; they must be the exact start of one snapshot of StandardRoots. The
        // InstalledLocation folders of the machine's 1CEStart settings follow them and may be named anything (not read here).
        var expected = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            // ProgramW6432 when set: the 64-bit Program Files also for a 32-bit process.
            foreach (var programs in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetEnvironmentVariable("ProgramW6432") })
                if (!string.IsNullOrWhiteSpace(programs)) foreach (var name in new[] { "1cv8", "1cv82", "1cv81" }) expected.Add(Path.Combine(programs, name));
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (local.Length > 0) foreach (var name in new[] { "1cv8", "1cv8_x86", "1cv8_x64" }) expected.Add(Path.Combine(local, "Programs", name));
            Assert.Contains(expected, x => x.EndsWith("1cv82", StringComparison.Ordinal));
        }
        else expected.AddRange(["/opt/1cv8", "/opt/1C"]);
        var roots = PlatformCatalog.StandardRoots().ToList();
        Assert.True(roots.Count >= expected.Count, string.Join("; ", roots));
        Assert.Equal(expected, roots.Take(expected.Count), OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    }

    [Fact] public void TheVersionTreeOfABranchHasOnlyItsFamily()
    {
        var all = PlatformVersions.Build(Installed, PlatformBitFilter.All, descending: true, windows: true);
        Assert.Equal(["8.5", "8.3", "8.2"], all.Select(x => x.Version));

        var branch = Assert.Single(PlatformVersions.Build(Installed, PlatformBitFilter.All, descending: true, windows: true, family: "8.2"));
        Assert.Equal("8.2", branch.Version);
        Assert.Equal(["8.2.19.130", "8.2.17.153"], branch.Children.SelectMany(x => x.Children).Select(x => x.Version));
        Assert.Equal(["8.2.19.130"], PlatformVersions.Find([branch], "8.2.19.130", PlatformArchitecture.X86).Select(x => x.Version).Skip(2));

        // A branch with no installed version: nothing, not even the 8.3 offered to the general rule; no 8.2 build of x64 either.
        Assert.Empty(PlatformVersions.Build(Installed.Where(x => x.Version.Minor != 2), PlatformBitFilter.All, true, true, family: "8.2"));
        Assert.Empty(PlatformVersions.Build(Installed, PlatformBitFilter.X64, true, true, family: "8.2"));
        Assert.Empty(PlatformVersions.Build([], PlatformBitFilter.All, true, true, family: "8.3"));
        Assert.Equal(["8.5.1.1343"], Assert.Single(PlatformVersions.Build(Installed, PlatformBitFilter.All, true, true, family: "8.5"))
            .Children.SelectMany(x => x.Children).Select(x => x.Version));

        foreach (var bad in new[] { "8.2.19", "8", "9.2", "" })
            Assert.Throws<ArgumentException>(() => PlatformVersions.Build(Installed, PlatformBitFilter.All, true, true, family: bad));
    }

    [Fact] public void ANewRuleOfABranchStartsWithTheBranch()
    {
        foreach (var branch in PlatformBranches.Shown)
        {
            Assert.Equal(branch, PlatformBranches.DefaultRuleVersion(branch));
            // The version offered passes the check of the branch it belongs to.
            new BranchSettings { Branch = branch, PlatformRule = new() { Version = PlatformBranches.DefaultRuleVersion(branch) } }.Validate();
        }
        Assert.Equal("8.3", PlatformBranches.DefaultRuleVersion(null));
        Assert.Equal("8.3", PlatformBranches.DefaultRuleVersion("8.1"));
        Assert.Throws<ArgumentException>(() => new BranchSettings { Branch = "8.2", PlatformRule = new() { Version = "8.3" } }.Validate());
    }
}
