using System.Text.Json;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>«Назначить цвет» of a group: a local setting of the profile, kept by its list and never written into the .v8i.</summary>
public sealed class GroupColorTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "group-color-" + Guid.NewGuid().ToString("N"));
    private string Settings => Path.Combine(directory, "library.json");
    public GroupColorTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private static Library Sample() => new()
    {
        Groups = ["Архив", "Проекты"],
        Bases = [new BaseEntry { Name = "Бух", Kind = ConnectionKind.File, Location = @"D:\Bases\Buh", Group = "Проекты/Клиенты" }]
    };

    private string List(string name, string group = "Работа")
    {
        var path = Path.Combine(directory, name + ".v8i");
        File.WriteAllText(path, $"[{name}]\nConnect=Srvr=\"server\";Ref=\"base\";\nID={Guid.NewGuid()}\nFolder=/{group}\n");
        return path;
    }

    private const string GroupId = "33333333-3333-3333-3333-333333333333", BaseId = "11111111-1111-1111-1111-111111111111";
    private string ListWithGroupRecord()
    {
        var path = Path.Combine(directory, "ibases.v8i");
        File.WriteAllText(path, "[Бух]\r\nConnect=Srvr=\"srv\";Ref=\"acc\";\r\nID=" + BaseId + "\r\nFolder=/\r\n[Работа]\r\nID=" + GroupId + "\r\nFolder=/\r\n");
        return path;
    }

    private static void External(string path, string from, string to) => File.WriteAllText(path, File.ReadAllText(path).Replace(from, to));

    [Fact]
    public void PaletteHasTheSevenColoursOfTheBase()
    {
        Assert.Equal(7, BaseCategory.AllNames.Count);
        Assert.Equal(7, BaseCategory.AllColors.Count);
        Assert.Equal(["Коричневый", "Красный", "Оранжевый", "Сиреневый", "Голубой", "Зелёный", "Бирюзовый"], BaseCategory.AllNames);
        Assert.All(Enumerable.Range(1, BaseCategory.Max), value => Assert.NotNull(BaseCategory.Color(value)));
        Assert.Null(BaseCategory.Color(0));
        Assert.Null(BaseCategory.Color(BaseCategory.Max + 1));
    }

    [Fact]
    public void ColorIsSetReplacedAndClearedKeepingUnknownFields()
    {
        var library = Groups.WithColor(Sample(), "Проекты", 2);
        Assert.Equal(2, Groups.Color(library, "проекты"));
        var withExtra = library with { GroupColors = [library.GroupColors[0] with { Extra = new() { ["future"] = JsonSerializer.SerializeToElement(1) } }] };
        var replaced = Groups.WithColor(withExtra, "ПРОЕКТЫ", 5);
        Assert.Equal(5, Groups.Color(replaced, "Проекты"));
        Assert.Single(replaced.GroupColors);
        Assert.NotNull(replaced.GroupColors[0].Extra);
        Assert.Empty(Groups.WithColor(replaced, "Проекты", 0).GroupColors);
        Assert.Equal(0, Groups.Color(replaced, "Архив"));
        Assert.Throws<ArgumentException>(() => Groups.WithColor(Sample(), "Проекты", -1));
        Assert.Throws<ArgumentException>(() => Groups.WithColor(Sample(), "Проекты", BaseCategory.Max + 1));
        Assert.Throws<ArgumentException>(() => Groups.WithColor(Sample(), "", 2));
    }

    [Fact]
    public void RenameMovesTheColorsOfTheGroupAndItsSubgroups()
    {
        var library = Groups.WithColor(Groups.WithColor(Groups.WithColor(Sample(), "Архив", 1), "Проекты", 2), "Проекты/Клиенты", 4);
        var renamed = Groups.Rename(library, "Проекты", "Работа/Проекты");
        Assert.Equal(2, Groups.Color(renamed, "Работа/Проекты"));
        Assert.Equal(4, Groups.Color(renamed, "Работа/Проекты/Клиенты"));
        Assert.Equal(1, Groups.Color(renamed, "Архив"));
        Assert.Equal(0, Groups.Color(renamed, "Проекты"));
        Assert.Equal(["Архив", "Работа/Проекты", "Работа/Проекты/Клиенты"], renamed.GroupColors.Select(x => x.Group).OrderBy(x => x));
    }

    [Fact]
    public void RemovingAGroupDropsItsColorOnly()
    {
        var library = Groups.WithColor(Groups.WithColor(Sample(), "Архив", 2), "Проекты", 5);
        var removed = Groups.RemoveEmpty(library, "Архив");
        Assert.Equal(0, Groups.Color(removed, "Архив"));
        Assert.Equal(5, Groups.Color(removed, "Проекты"));
        // A group made again with the old name does not get the old colour back.
        Assert.Equal(0, Groups.Color(Groups.Rename(removed, "", "Архив"), "Архив"));
    }

    [Fact]
    public void FormattingTheListKeepsColorsWithTheirGroups()
    {
        var library = Groups.WithColor(Groups.WithColor(Sample() with { Groups = ["архив", "проекты"] }, "архив", 2), "проекты/клиенты", 4);
        var plan = ListFormatting.Plan(library, new NameFormat(NameCase.Upper));
        Assert.Equal(2, Groups.Color(plan.Library, "АРХИВ"));
        Assert.Equal(4, plan.Library.GroupColors.Single(x => x.Category == 4).Category);
        Assert.Contains(plan.Library.GroupColors, x => x.Group == "ПРОЕКТЫ/КЛИЕНТЫ" && x.Category == 4);
        Assert.DoesNotContain(plan.Library.GroupColors, x => x.Group == "архив");
    }

    [Fact]
    public void ProfileRoundTripKeepsColorsAndUnknownFields()
    {
        var store = new LibraryStore(Settings);
        var library = Groups.WithColor(Sample(), "Архив", 3);
        library = library with { GroupColors = [library.GroupColors[0] with { Extra = new() { ["future"] = JsonSerializer.SerializeToElement(7) } }] };
        store.Save(library);
        var loaded = store.Load();
        Assert.Equal(3, Groups.Color(loaded, "Архив"));
        Assert.Equal(7, Assert.Single(loaded.GroupColors).Extra!["future"].GetInt32());
        store.Save(Groups.WithColor(loaded, "Архив", 4));
        Assert.Equal(4, Groups.Color(store.Load(), "Архив"));
        Assert.Equal(7, Assert.Single(store.Load().GroupColors).Extra!["future"].GetInt32());
    }

    [Fact]
    public void ColorsBelongToTheirList()
    {
        var first = Path.Combine(directory, "first.v8i");
        var second = Path.Combine(directory, "second.v8i");
        var sources = new Dictionary<string, SourceSettings>
        {
            [ActivityStore.Source(Settings, first)] = new() { Groups = ["Архив"], GroupColors = [new GroupColor { Group = "Архив", Category = 2 }] },
            [ActivityStore.Source(Settings, second)] = new() { Groups = ["Склад"], GroupColors = [new GroupColor { Group = "Склад", Category = 6 }] }
        };
        var library = new Library { Sources = sources };
        var selected = LibrarySources.Select(library, Settings, first);
        Assert.Equal(2, Groups.Color(selected, "Архив"));
        var other = LibrarySources.Select(selected, Settings, second);
        Assert.Equal(0, Groups.Color(other, "Архив"));
        Assert.Equal(6, Groups.Color(other, "Склад"));
        var back = LibrarySources.Select(other, Settings, first);
        Assert.Equal(2, Groups.Color(back, "Архив"));
        Assert.Equal(0, Groups.Color(back, "Склад"));
        // Remember writes the current list's colours into its source record.
        var remembered = LibrarySources.Remember(Groups.WithColor(Sample() with { ListPath = first }, "Архив", 5), Settings);
        Assert.Equal(5, Assert.Single(remembered.Sources[ActivityStore.Source(Settings, first)].GroupColors).Category);
    }

    [Fact]
    public void ReconcileColorsFollowsAGroupRenamedByAnotherProgram()
    {
        var path = ListWithGroupRecord();
        var store = new V8iStore(path);
        var library = store.Load(new());
        var colored = Groups.WithColor(library, "Работа", 2);
        // A local colour is not written into the list; the group's existing record gives it its ID.
        var before = File.ReadAllBytes(path);
        var saved = store.Save(colored);
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(2, Groups.Color(saved, "Работа"));
        Assert.Equal(Guid.Parse(GroupId), Assert.Single(saved.GroupColors).Id);
        External(path, "[Работа]", "[Офис]");
        var reloaded = new V8iStore(path).Load(saved);
        Assert.Equal(2, Groups.Color(reloaded, "Офис"));
        Assert.Equal(0, Groups.Color(reloaded, "Работа"));
        Assert.Equal("Офис", Assert.Single(reloaded.GroupColors).Group);
    }

    [Fact]
    public void AGroupMadeAgainWithTheSameNameDoesNotGetTheColor()
    {
        var path = ListWithGroupRecord();
        var store = new V8iStore(path);
        var library = store.Load(new());
        var saved = store.Save(Groups.WithColor(library, "Работа", 2));
        External(path, GroupId, Guid.NewGuid().ToString());
        var reloaded = new V8iStore(path).Load(saved);
        Assert.Equal(0, Groups.Color(reloaded, "Работа"));
        Assert.Empty(reloaded.GroupColors);
    }

    [Fact]
    public void ColorFollowsAGroupRenameWhenThisSaveGoesOverIt()
    {
        var path = ListWithGroupRecord();
        var store = new V8iStore(path);
        var library = store.Save(Groups.WithColor(store.Load(new()), "Работа", 2));
        External(path, "[Работа]", "[Офис]");
        var next = library with { Bases = [library.Bases[0] with { Name = "Бухгалтерия" }] };
        Assert.Throws<ListChangedException>(() => store.Save(next));
        var (_, saved) = store.SaveOverExternalChange(next);
        Assert.Equal(2, Groups.Color(saved, "Офис"));
        Assert.Equal(0, Groups.Color(saved, "Работа"));
        Assert.Single(saved.GroupColors);
    }

    [Fact]
    public void ColorOfAGroupOfBasesOnlyStaysLocalAndNeedsARecordToFollowARename()
    {
        var path = List("Бух", "Проекты");
        var store = new V8iStore(path);
        var library = store.Load(new());
        var colored = Groups.WithColor(library, "Проекты", 4);
        var before = File.ReadAllBytes(path);
        var saved = store.Save(colored);
        // A colour does not make a group record of its own and does not rewrite the list.
        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Null(Assert.Single(saved.GroupColors).Id);
        Assert.Equal(4, Groups.Color(new V8iStore(path).Load(saved), "Проекты"));
        // Without a record ID an external rename cannot be matched: the colour is dropped on reload.
        File.WriteAllText(path, File.ReadAllText(path).Replace("Folder=/Проекты", "Folder=/Офис"));
        var reloaded = new V8iStore(path).Load(saved);
        Assert.Equal(0, Groups.Color(reloaded, "Офис"));
    }

    [Fact]
    public void GroupRecordIdIsReturnedOnlyWhenTheRecordIdIsUnambiguous()
    {
        var path = ListWithGroupRecord();
        var store = new V8iStore(path);
        store.Load(new());
        Assert.Equal(Guid.Parse(GroupId), store.GroupRecordId("Работа"));
        Assert.Equal(Guid.Parse(GroupId), store.GroupRecordId("работа"));
        Assert.Null(store.GroupRecordId("Нет"));
        // A group known only from Folder= of its bases has no record of its own.
        var basesOnly = List("Бух", "Проекты");
        var other = new V8iStore(basesOnly);
        other.Load(new());
        Assert.Null(other.GroupRecordId("Проекты"));
        // Two group records sharing one ID tell nothing about either.
        var shared = Path.Combine(directory, "shared.v8i");
        File.WriteAllText(shared, "[A]\r\nID=" + GroupId + "\r\nFolder=/\r\n[B]\r\nID=" + GroupId + "\r\nFolder=/\r\n");
        var both = new V8iStore(shared);
        both.Load(new());
        Assert.Null(both.GroupRecordId("A"));
        Assert.Null(both.GroupRecordId("B"));
    }

    [Fact]
    public void ReconcilePrefersTheRecordIdOverAPathOnlyColor()
    {
        var id = Guid.NewGuid();
        var result = Groups.ReconcileColors(
            [new GroupColor { Group = "A", Category = 2, Id = id }, new GroupColor { Group = "B", Category = 5 }],
            new Dictionary<string, Guid?> { ["B"] = id }, ["B"]);
        Assert.Equal(2, Assert.Single(result).Category);
        Assert.Equal("B", result[0].Group);
    }

    [Fact]
    public void SharedRecordIdKeepsTheColorWithItsPath()
    {
        var path = Path.Combine(directory, "ibases.v8i");
        File.WriteAllText(path, "[A]\r\nID=" + GroupId + "\r\nFolder=/\r\n[B]\r\nID=" + GroupId + "\r\nFolder=/\r\n");
        var store = new V8iStore(path);
        var library = Groups.WithColor(store.Load(new()), "A", 2);
        var saved = store.Save(library);
        Assert.Null(Assert.Single(saved.GroupColors).Id);
        var reloaded = new V8iStore(path).Load(saved);
        Assert.Equal(2, Groups.Color(reloaded, "A"));
        Assert.Equal(0, Groups.Color(reloaded, "B"));
        // A colour that had the shared ID follows its path and loses the ID.
        var bound = new Library { Groups = ["A"], GroupColors = [new GroupColor { Group = "A", Category = 2, Id = Guid.Parse(GroupId) }] };
        var kept = new V8iStore(path).Load(bound);
        Assert.Equal(2, Groups.Color(kept, "A"));
        Assert.Null(Assert.Single(kept.GroupColors).Id);
    }

    [Fact]
    public void ANewGroupRecordGivesItsIdToTheColor()
    {
        var path = Path.Combine(directory, "ibases.v8i");
        File.WriteAllText(path, "[Бух]\r\nConnect=Srvr=\"srv\";Ref=\"acc\";\r\nID=" + BaseId + "\r\nFolder=/Проекты\r\n");
        var store = new V8iStore(path);
        var library = store.Load(new());
        var colored = Groups.WithColor(library, "Проекты", 2);
        // Applying a group folder makes the record; the colour then takes its ID too.
        library = store.Save(Groups.WithFolder(colored, "Проекты", Path.Combine(directory, "base")));
        var id = Assert.Single(library.GroupColors).Id;
        Assert.NotNull(id);
        Assert.Contains("ID=" + id, File.ReadAllText(path));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("""[{"Group":null,"Category":2}]""")]
    [InlineData("""[{"Group":"","Category":2}]""")]
    [InlineData("""[{"Group":"/A","Category":2}]""")]
    [InlineData("""[{"Group":"A/","Category":2}]""")]
    [InlineData("""[{"Group":"A","Category":8}]""")]
    [InlineData("""[{"Group":"A","Category":-1}]""")]
    [InlineData("""[{"Group":"A","Category":2},{"Group":"a","Category":3}]""")]
    public void DamagedColorsAreRefused(string json)
    {
        File.WriteAllText(Settings, "{\"Version\":1,\"GroupColors\":" + json + "}");
        Assert.Throws<InvalidDataException>(() => new LibraryStore(Settings).Load());
        File.WriteAllText(Settings, "{\"Version\":1,\"Sources\":{\"local:x\":{\"GroupColors\":" + json + "}}}");
        Assert.Throws<InvalidDataException>(() => new LibraryStore(Settings).Load());
    }

    [Fact]
    public void LocalSnapshotStateKeepsColorsAndOlderSnapshotsHaveNone()
    {
        var library = Groups.WithColor(Sample(), "Архив", 2);
        var state = LocalListState.Read(LocalListState.Write(library));
        Assert.Equal(2, Assert.Single(state.GroupColors!).Category);
        Assert.Null(LocalListState.Read("{\"Bases\":[],\"Groups\":[]}"u8.ToArray()).GroupColors);
        Assert.Empty(Groups.ExistingColors(library.GroupColors, library with { Groups = [], Bases = [] }));
        Assert.Equal(2, Assert.Single(Groups.ExistingColors(library.GroupColors, library)).Category);
    }

    [Fact]
    public void LegacyImportAddsNoColorsAndKeepsLocalOnes()
    {
        var folder = Path.Combine(directory, "SMSettings");
        Directory.CreateDirectory(folder);
        var input = Path.Combine(folder, "input.v8i");
        File.WriteAllText(input, $"[Архив]\nID={Guid.NewGuid()}\nFolder=/\n[База]\nID={Guid.NewGuid()}\nConnect=Srvr=\"server\";Ref=\"base\";\nFolder=/Архив\n");
        var plain = LegacyImport.Preview(new Library(), input, folder, new());
        Assert.Empty(plain.Result.GroupColors);
        var local = new Library { Groups = ["Архив"], GroupColors = [new GroupColor { Group = "Архив", Category = 2 }] };
        var kept = LegacyImport.Preview(local, input, folder, new());
        Assert.Equal(2, Groups.Color(kept.Result, "Архив"));
        Assert.Single(kept.Result.GroupColors);
    }
}
