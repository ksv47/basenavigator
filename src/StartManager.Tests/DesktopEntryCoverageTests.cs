using System.Diagnostics;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// Branch coverage of DesktopEntry: an asset path beside a root, an icon folder that cannot be created, a junction that
// occupies the entry, and an icon whose type is told otherwise when it is hashed.
public sealed class DesktopEntryCoverageTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "bn-desktopcov-" + Guid.NewGuid().ToString("N"));
    private string Data => Path.Combine(directory, "data");
    private string Program => Path.Combine(directory, "Базо Навигатор", "BaseNavigator");
    private Func<string, string?> Variables => name => name == "XDG_DATA_HOME" ? Data : null;
    private string Entry => DesktopEntry.EntryPath(Data);
    private string Icon => DesktopEntry.IconPath(Data);

    public DesktopEntryCoverageTests()
    {
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Program)!, "Assets"));
        File.WriteAllBytes(Program, []);
    }

    public void Dispose() => Directory.Delete(directory, true);

    [Fact] public void AnAssetPathOfAProgramWithoutAFolderLiesBesideTheRoot()
    {
        var root = Path.GetPathRoot(Path.GetFullPath(directory))!;
        Assert.Null(Path.GetDirectoryName(root));
        Assert.Equal(Path.Combine("Assets", DesktopEntry.IconName + ".png"), DesktopEntry.AssetPath(root));
    }

    // The icon folder cannot be created (a file occupies its place): the entry is written without a hash and the failure
    // is reported as the icon that was not written.
    [Fact] public void AnIconFolderThatCannotBeCreatedLeavesTheEntryWithoutAHash()
    {
        File.WriteAllBytes(DesktopEntry.AssetPath(Program), [1, 2, 3]);
        Directory.CreateDirectory(Data);
        File.WriteAllText(Path.Combine(Data, "icons"), "occupied");
        var failure = Assert.Throws<IconNotWrittenException>(() => DesktopEntry.Install(Program, Variables));
        Assert.True(failure.Reason is IOException or UnauthorizedAccessException);
        // The entry itself was written first, and it lists no hash of an icon that is not there.
        Assert.Equal(DesktopEntry.Content(Program, true), File.ReadAllText(Entry));
        Assert.DoesNotContain(DesktopEntry.IconHashKey, File.ReadAllText(Entry));
        Assert.False(File.Exists(Path.Combine(Data, "icons", "hicolor", "256x256", "apps", DesktopEntry.IconName + ".png")));
    }

    // A junction is a link like a symbolic link (it needs no privilege on Windows): the refused entry is not touched.
    [Fact] public void ADirectoryJunctionAtTheEntryPathIsRefusedAsALink()
    {
        if (!OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Entry)!);
        var target = Path.Combine(directory, "linked-target"); Directory.CreateDirectory(target);
        Junction(Entry, target);
        try
        {
            var problem = "Файл " + Entry + " — символическая ссылка; БазоНавигатор его не изменяет.";
            Assert.Equal(problem, Assert.Throws<InvalidOperationException>(() => DesktopEntry.Install(Program, Variables)).Message);
            Assert.False(DesktopEntry.IsOwn(Entry));
            Assert.Equal((false, problem), DesktopEntryCommand.State(Variables));
            Assert.True(Directory.Exists(target));
            Assert.False(File.Exists(Path.Combine(Data, "applications", DesktopEntry.FileName)));
        }
        finally { Directory.Delete(Entry); }
    }

    // An icon that is hashed as a non-regular file is not ours: it stays, and the entry records no hash.
    // The probe first calls the icon a regular file (the refusal) and then a FIFO (the hash): a type that changed between
    // the check and the read must not make the icon ours.
    [Fact] public void AnIconThatIsNoRegularFileWhenHashedIsNotOurs()
    {
        File.WriteAllBytes(DesktopEntry.AssetPath(Program), [1, 2, 3]);
        Directory.CreateDirectory(Path.GetDirectoryName(Icon)!);
        File.WriteAllBytes(Icon, [7]);
        var calls = 0;
        try
        {
            DesktopEntry.TypeProbe = path => path == Icon
                ? Interlocked.Increment(ref calls) == 1 ? DesktopEntry.RegularType : 0x1000 // S_IFIFO
                : DesktopEntry.RegularType;
            var (entry, note) = DesktopEntry.Install(Program, Variables);
            Assert.Equal(Entry, entry);
            Assert.Equal("Значок " + Icon + " не наш — оставлен.", note);
        }
        finally { DesktopEntry.TypeProbe = null; }
        Assert.Equal([7], File.ReadAllBytes(Icon));
        Assert.Equal(DesktopEntry.Content(Program, true), File.ReadAllText(Entry));
        Assert.DoesNotContain(DesktopEntry.IconHashKey, File.ReadAllText(Entry));
    }

    private static void Junction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { "/c", "mklink", "/J", link, target }) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!; process.WaitForExit(10_000);
        Assert.Equal(0, process.ExitCode);
        Assert.NotNull(new DirectoryInfo(link).LinkTarget);
    }
}
