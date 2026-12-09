using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// Branch coverage of TemplateCatalog: the default catalogs of the start settings, the limits of the walk at every level,
// and the edges of a manifest (comments, empty values, an oversized file, a folder without a vendor).
public sealed class TemplateCatalogCoverageTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "bn-tmplcov-" + Guid.NewGuid().ToString("N"));
    public TemplateCatalogCoverageTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    private string Make(string relative, params string[] files)
    {
        var path = Path.Combine(folder, relative.Replace('\\', Path.DirectorySeparatorChar)); Directory.CreateDirectory(path);
        foreach (var file in files) File.WriteAllText(Path.Combine(path, file), "fixture");
        return path;
    }

    private static StringComparer Comparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static string StandardCatalog => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "1C", "1cv8", "tmplts")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".1cv8", "1C", "1cv8", "tmplts");

    private static bool HasStandardHome => (OperatingSystem.IsWindows()
        ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
        : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)).Length > 0;

    // Without an explicit settings file the 1CEStart settings are read (null side of the parameter) and the standard catalog
    // of the platform is added last; every root is a full path and no root is repeated.
    [Fact] public void DefaultRootsUseTheStartSettingsAndTheStandardCatalog()
    {
        var roots = TemplateCatalog.Roots().ToArray();
        Assert.All(roots, root => Assert.True(Path.IsPathFullyQualified(root), root));
        Assert.Equal(roots.Length, roots.Distinct(Comparer).Count());
        if (HasStandardHome) Assert.Contains(StandardCatalog, roots);
    }

    // A configured catalog equal to the standard one is listed once, and on Windows the environment variables of the
    // settings are expanded before the path is used.
    [Fact] public void ConfiguredRootsExpandTheEnvironmentAndMergeWithTheStandardOne()
    {
        var config = Path.Combine(folder, "1cestart.cfg");
        var configured = OperatingSystem.IsWindows()
            ? "\"%TEMP%\\bn-tmplcov-expanded\"\r\nConfigurationTemplatesLocation=" + StandardCatalog + "\r\n"
            : "ConfigurationTemplatesLocation=" + StandardCatalog + "\r\n";
        File.WriteAllText(config, "ConfigurationTemplatesLocation=" + configured);
        var roots = TemplateCatalog.Roots([config]).ToArray();
        Assert.All(roots, root => Assert.True(Path.IsPathFullyQualified(root), root));
        // The catalog of the settings and the standard one are one folder: it is looked into once.
        Assert.Equal(roots.Length, roots.Distinct(Comparer).Count());
        if (HasStandardHome) Assert.Single(roots, root => Comparer.Equals(root, StandardCatalog));
        if (OperatingSystem.IsWindows())
        {
            // The configured line is "%TEMP%\bn-tmplcov-expanded": a fully qualified root ending with that folder proves the
            // environment variable was expanded. The exact TEMP value, its short 8.3 form and the trailing separator differ
            // between machines, so comparing the whole path with a separately computed one is not a stable check.
            var temp = Environment.GetEnvironmentVariable("TEMP");
            if (!string.IsNullOrWhiteSpace(temp) && Path.IsPathFullyQualified(temp))
                Assert.Contains(roots, root => string.Equals(
                    Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                    "bn-tmplcov-expanded", StringComparison.OrdinalIgnoreCase));
        }
    }

    // Scan asks the default catalogs when no roots are given; the limits stop the walk before any folder is opened.
    [Fact] public void ScanWithoutRootsUsesTheDefaultCatalogsAndCanBeStoppedAtZero()
    {
        var none = TemplateCatalog.ScanAll(null, limit: 0);
        Assert.True(none.Truncated);
        Assert.Empty(none.Templates);
    }

    // The result limit is checked inside a version folder and inside a solution: a version with several folders and a
    // solution with several folders stop as soon as the limit is reached.
    [Fact] public void TheResultLimitStopsTheVersionAndSolutionLoops()
    {
        // Two version folders of one solution: the second version is not opened after the first template.
        Make(@"versions\v\s\1_0", "1cv8.cf");
        Make(@"versions\v\s\2_0", "1cv8.cf");
        var versions = TemplateCatalog.ScanAll([Path.Combine(folder, "versions")], limit: 1);
        Assert.True(versions.Truncated); Assert.Single(versions.Templates);

        // Two solutions of one vendor: the second solution is not opened after the first template.
        Make(@"solutions\v\one\1_0", "1cv8.cf");
        Make(@"solutions\v\two\1_0", "1cv8.cf");
        var solutions = TemplateCatalog.ScanAll([Path.Combine(folder, "solutions")], limit: 1);
        Assert.True(solutions.Truncated); Assert.Single(solutions.Templates);
    }

    // A root that is no path at all is skipped: the enumeration of a folder refuses it before anything is looked into.
    [Fact] public void ARootThatIsNoPathIsSkipped()
    {
        var scan = TemplateCatalog.ScanAll(["", Path.Combine(folder, "no-such-root")]);
        Assert.False(scan.Truncated);
        Assert.Empty(scan.Templates);
    }

    // A manifest larger than the bound is not a manifest: the files of the folder are the templates, as without one.
    [Fact] public void AnOversizedManifestIsNotRead()
    {
        var version = Make(@"big\v\s\1_0", "1cv8.cf");
        File.WriteAllText(Path.Combine(version, "1cv8.mft"), new string('x', 64 * 1024 + 1));
        var one = Assert.Single(TemplateCatalog.Scan([Path.Combine(folder, "big")]));
        Assert.Equal(("v", "s", "1.0", Path.Combine(version, "1cv8.cf")), (one.Vendor, one.Solution, one.Version, one.File));
    }

    // Comments, blank lines, a section that is no template, empty Version and Vendor values, a two-part catalog and a
    // non-numeric version: the folders name the template, a named manifest names its place, and the walk still sorts what
    // it found.
    [Fact] public void ManifestCommentsEmptyValuesAndFolderFallbacks()
    {
        var version = Make(@"m\Vendor\Solution\9_beta", "a.cf");
        File.WriteAllText(Path.Combine(version, "1cv8.mft"),
            "# a hash comment\r\n; a semicolon comment\r\n\r\nVersion=\r\nVendor=\r\n[Other]\r\nCatalog=G/N\r\nSource=a.cf\r\n" +
            "[Config1]\r\nCatalog=Alone\r\nSource=a.cf\r\n[Config2]\r\nCatalog=Group/Shop\r\nSource=a.cf\r\n");
        // A manifest with both values: the section's own group and the version of the manifest.
        var named = Make(@"m\Acme\Shop\2_0", "b.cf");
        File.WriteAllText(Path.Combine(named, "1cv8.mft"), "Vendor=Acme\r\nVersion=2.0.1\r\n[Config1]\r\nCatalog=Own\r\nSource=b.cf\r\n");
        var found = TemplateCatalog.Scan([Path.Combine(folder, "m")]);
        Assert.Equal(3, found.Count);
        // The empty Version falls back to the folder name («9_beta» → «9.beta»); the empty Vendor to the vendor folder.
        var alone = Assert.Single(found, x => x.Solution == "Alone");
        Assert.Equal(("Vendor", "Alone", "9.beta"), (alone.Vendor, alone.Solution, alone.Version));
        var group = Assert.Single(found, x => x.Solution == "Shop");
        Assert.Equal(("Group", "Shop", "9.beta"), (group.Vendor, group.Solution, group.Version));
        var acme = Assert.Single(found, x => x.Vendor == "Acme");
        Assert.Equal(("Acme", "Own", "2.0.1", Path.Combine(named, "b.cf")), (acme.Vendor, acme.Solution, acme.Version, acme.File));
    }

    // A folder that is only a name has no vendor above it: the internal manifest reader leaves the vendor empty
    // instead of failing, and takes the version from the folder name.
    [Fact] public void ManifestOfAFolderWithoutVendorKeepsTheVendorEmpty()
    {
        var version = Make(@"direct\v\s\1_0", "a.cf");
        var file = Path.Combine(version, "a.cf");
        var manifest = Path.Combine(version, "1cv8.mft");
        File.WriteAllText(manifest, "Version=\r\n[Config1]\r\nCatalog=Alone\r\nSource=a.cf\r\n");
        var byFolder = Assert.Single(TemplateCatalog.FromManifest(manifest, version, [file]));
        Assert.Equal("v", byFolder.Vendor);
        // Path.GetDirectoryName of a bare folder name is empty and its own name has no folder: the vendor stays empty.
        var bare = Assert.Single(TemplateCatalog.FromManifest(manifest, "1_0", [file]));
        Assert.Equal("", bare.Vendor);
        Assert.Equal("1.0", bare.Version);
        Assert.Equal("Alone", bare.Solution);
    }

    // Versions are numbers, not text: parts of different length are compared by their values, a non-numeric part counts
    // as -1, and equal numbers are ordered by the folder.
    [Fact] public void VersionsOfDifferentLengthsAreComparedNumerically()
    {
        Make(@"ver\v\s\1", "1cv8.cf");
        Make(@"ver\v\s\1_0", "1cv8.cf");
        Make(@"ver\v\s\1_0_0_1", "1cv8.cf");
        Make(@"ver\v\s\1_0_1", "1cv8.cf");
        Make(@"ver\v\s\2_beta", "1cv8.cf");
        var versions = TemplateCatalog.Scan([Path.Combine(folder, "ver")]).Select(x => x.Version).ToArray();
        Assert.Equal(["2.beta", "1.0.1", "1.0.0.1", "1", "1.0"], versions);
    }
}
