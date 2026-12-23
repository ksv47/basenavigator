using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class DatabaseCheckTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "bn-dbcheck-" + Guid.NewGuid().ToString("N"));
    private readonly string baseFolder;
    private readonly string bin;
    private readonly string executable;
    private readonly string utility;
    private readonly PlatformInstallation installation;

    public DatabaseCheckTests()
    {
        Directory.CreateDirectory(folder);
        baseFolder = Path.Combine(folder, "base"); Directory.CreateDirectory(baseFolder);
        File.WriteAllText(Path.Combine(baseFolder, "1Cv8.1CD"), "fixture");
        bin = Path.Combine(folder, "8.3.27.1989", "bin"); Directory.CreateDirectory(bin);
        executable = Path.Combine(bin, OperatingSystem.IsWindows() ? "1cv8.exe" : "1cv8");
        utility = Path.Combine(bin, OperatingSystem.IsWindows() ? "chdbfl.exe" : "chdbfl");
        File.WriteAllText(executable, "fixture"); File.WriteAllText(utility, "fixture");
        installation = new(executable, new Version(8, 3, 27, 1989), PlatformCatalog.NativeArchitecture);
    }
    public void Dispose() => Directory.Delete(folder, true);

    private BaseEntry Entry => new() { Name = "Nordwind", Kind = ConnectionKind.File, Location = baseFolder, PlatformVersion = "8.3" };

    [Fact]
    public void PlansTheDatabaseFileAndTheUtilityOfTheSelectedPlatform()
    {
        var plan = DatabaseCheck.Plan(new Library(), Entry, [installation]);
        Assert.Equal(Path.Combine(baseFolder, "1Cv8.1CD"), plan.DatabaseFile);
        Assert.Equal(utility, plan.Utility);
    }

    [Fact]
    public void RefusesServerAndWebBases()
    {
        foreach (var kind in new[] { ConnectionKind.Server, ConnectionKind.Web })
        {
            var entry = Entry with { Kind = kind, Location = kind == ConnectionKind.Server ? @"demo-server\base" : "https://demo-server/erp" };
            Assert.Equal(DatabaseCheck.FileKindText, Assert.Throws<ArgumentException>(() => DatabaseCheck.Plan(new Library(), entry, [installation])).Message);
        }
    }

    [Fact]
    public void ReportsAMissingDatabaseFileAPlatformOrTheUtility()
    {
        var empty = Path.Combine(folder, "empty"); Directory.CreateDirectory(empty);
        Assert.Contains("1Cv8.1CD", Assert.Throws<ArgumentException>(() => DatabaseCheck.Plan(new Library(), Entry with { Location = empty }, [installation])).Message);
        Assert.Contains("не указан полный путь", Assert.Throws<ArgumentException>(() => DatabaseCheck.Plan(new Library(), Entry with { Location = "relative" }, [installation])).Message);
        Assert.Throws<InvalidOperationException>(() => DatabaseCheck.Plan(new Library(), Entry with { PlatformVersion = "8.9" }, [installation]));
        File.Delete(utility);
        Assert.Contains(Path.GetFileName(utility), Assert.Throws<InvalidOperationException>(() => DatabaseCheck.Plan(new Library(), Entry, [installation])).Message);
    }

    [Fact]
    public void StartsTheUtilityWithoutArgumentsFromItsOwnFolder()
    {
        var plan = DatabaseCheck.Plan(new Library(), Entry, [installation]);
        var start = DatabaseCheck.StartInfo(plan);
        Assert.Equal(utility, start.FileName);
        Assert.Equal(bin, start.WorkingDirectory);
        Assert.False(start.UseShellExecute);
        Assert.Empty(start.ArgumentList);
    }

    [Fact]
    public void PastingNeedsWindows()
    {
        if (!OperatingSystem.IsWindows()) Assert.False(DatabaseCheck.PastePath(DatabaseCheck.WindowTitle, TimeSpan.Zero));
        else Assert.False(DatabaseCheck.PastePath("Без такого окна " + Guid.NewGuid(), TimeSpan.FromMilliseconds(10)));
    }
}
