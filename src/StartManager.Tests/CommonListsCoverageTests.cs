using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>The common lists of 1CEStart outside the plain case: files of the settings that are missing, a folder instead of a
/// file, quoted and relative names, a loop of references and the own parameters of a base of a common list
/// (coverage task 09.12.2026).</summary>
public sealed class CommonListsCoverageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "bn-common-" + Guid.NewGuid().ToString("N"));
    public CommonListsCoverageTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    private string PathOf(string name) => System.IO.Path.Combine(root, name);
    private string Write(string name, string text) { var path = PathOf(name); File.WriteAllText(path, text); return path; }

    [Fact]
    public void MissingPathsAreAbsentAndNoStartSettingsMeansNoLists()
    {
        Assert.Empty(CommonLists.Discover([]));
        Assert.Empty(CommonLists.Discover([PathOf("missing.cfg")]));
    }

    [Fact]
    public void RelativeQuotedAndFolderLocationsAreResolved()
    {
        var dir = PathOf("dir");
        Directory.CreateDirectory(dir);
        File.WriteAllText(System.IO.Path.Combine(dir, "1CEStart.cfg"), "CommonInfoBases=three.v8i\n");
        var cfg = Write("1CEStart.cfg", "CommonInfoBases=one.v8i\nCommonInfoBases=\"two.v8i\"\nCommonInfoBases=one.v8i\n" +
            "CommonCfgLocation=dir\nCommonCfgLocation=missing-dir\n");
        var lists = CommonLists.Discover([cfg]);
        Assert.Contains(PathOf("one.v8i"), lists);
        Assert.Contains(PathOf("two.v8i"), lists);
        // The same list named twice is given once.
        Assert.Single(lists, x => x.EndsWith("one.v8i", StringComparison.Ordinal));
        // A folder names the settings file of the same name in it.
        Assert.Contains(System.IO.Path.Combine(dir, "three.v8i"), lists);
    }

    [Fact]
    public void InvalidNamesAreSkipped()
    {
        if (!OperatingSystem.IsWindows()) return; // the characters of Windows only
        var cfg = Write("1CEStart.cfg", "CommonInfoBases=bad|name.v8i\n");
        Assert.Empty(CommonLists.Discover([cfg]));
    }

    [Fact]
    public void UnreadableSettingsAreNamedAndStopTheCopy()
    {
        // A folder in place of a settings file cannot be read: the knowledge is incomplete.
        var unreadable = new List<string>();
        Assert.Empty(CommonLists.Discover([root], unreadable));
        Assert.Single(unreadable);
        Assert.Contains("не прочитаны", Assert.Throws<IOException>(() => CommonLists.GuardedFromCopy([], [root])).Message);
    }

    [Fact]
    public void OwnParametersOfACommonBaseGoToTheProfile()
    {
        var list = PathOf("common.v8i");
        var entry = new BaseEntry { Name = "Общая", Kind = ConnectionKind.Server, Location = "demo-server\\demo" };
        var common = new CommonBase(entry, list, PersistentId: true);
        var key = ActivityStore.Source(PathOf("profile.json"), list);
        // Nothing saved for the list yet: a record is added for the base.
        var added = CommonLists.WithParameters(new Library(), PathOf("profile.json"), common, "-RunModeOrdinaryApplication");
        var record = Assert.Single(added.Sources[key].Bases);
        Assert.Equal(entry.Id, record.Id);
        Assert.Equal("-RunModeOrdinaryApplication", record.AdditionalParameters);
        // The same instance when nothing changes.
        var same = CommonLists.WithParameters(added, PathOf("profile.json"), common, "-RunModeOrdinaryApplication");
        Assert.Same(added, same);
        // A stored record keeps its other settings and gets the new string.
        var stored = new Library { Sources = { [key] = new SourceSettings { Bases = [entry with { Comment = "своё" }] } } };
        var changed = CommonLists.WithParameters(stored, PathOf("profile.json"), common, "-New");
        var changedRecord = Assert.Single(changed.Sources[key].Bases);
        Assert.Equal("своё", changedRecord.Comment);
        Assert.Equal("-New", changedRecord.AdditionalParameters);
        // A record without a written ID is computed and changes with the record: no own string.
        Assert.Contains("нет постоянного ID", Assert.Throws<InvalidOperationException>(() =>
            CommonLists.WithParameters(new Library(), PathOf("profile.json"), common with { PersistentId = false }, "-New")).Message);
    }

    [Fact]
    public void ListFileOfABaseShowsTheCommonListOrTheOpenOne()
    {
        var common = new CommonBase(new BaseEntry { Name = "x" }, PathOf("common.v8i"), true);
        Assert.Equal(PathOf("common.v8i"), CommonLists.ListFileOf(common, PathOf("open.v8i")));
        Assert.Equal(PathOf("open.v8i"), CommonLists.ListFileOf(null, PathOf("open.v8i")));
        Assert.Null(CommonLists.ListFileOf(null, ""));
    }
}


