using System.Text.Json;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>«Закладки 1–9» of the activity file: the original's nine slots per list, one base per slot, local like favorites.</summary>
public sealed class BookmarksTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "BaseNavigator-bookmarks-" + Guid.NewGuid().ToString("N"));
    private string Settings => Path.Combine(directory, "library.json");
    private ActivityStore Store => new(Settings);

    public BookmarksTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public void AutoMarkTakesTheFirstFreeSlotAndTheSecondPressRemovesIt()
    {
        var store = Store; var id = Guid.NewGuid();
        var first = store.ToggleBookmark("list", id);
        Assert.Equal(1, first.Index);
        Assert.Equal(new Bookmark("list", 1, id), Assert.Single(first.Activity.Bookmarks));

        var second = store.ToggleBookmark("list", id);
        Assert.Equal(0, second.Index);
        Assert.Empty(second.Activity.Bookmarks);
    }

    [Fact]
    public void AllNineSlotsAreFilledInOrderAndAFullListChangesNothing()
    {
        var store = Store; var ids = Enumerable.Range(0, 10).Select(_ => Guid.NewGuid()).ToList();
        for (var index = 1; index <= 9; index++) Assert.Equal(index, store.ToggleBookmark("list", ids[index - 1]).Index);

        var full = store.ToggleBookmark("list", ids[9]);
        Assert.Equal(0, full.Index);
        Assert.Equal(9, full.Activity.Bookmarks.Count);

        // The mark of a marked base is still removed when all slots are taken.
        Assert.Equal(0, store.ToggleBookmark("list", ids[0]).Index);
        Assert.Equal(8, Store.Load().Bookmarks.Count);
    }

    [Fact]
    public void AssignReplacesTheSlotMovesTheBaseAndTheSameSlotRemovesTheMark()
    {
        var store = Store; var first = Guid.NewGuid(); var second = Guid.NewGuid();
        var assigned = store.AssignBookmark("list", 3, first);
        Assert.False(assigned.Cleared); Assert.Null(assigned.ReplacedId);
        Assert.Equal(new Bookmark("list", 3, first), Assert.Single(assigned.Activity.Bookmarks));

        // The same base and slot: the original's actBookmarkExecute removes the mark.
        var cleared = store.AssignBookmark("list", 3, first);
        Assert.True(cleared.Cleared); Assert.Empty(cleared.Activity.Bookmarks);

        // Another slot of the same base moves it, the old slot stays empty.
        store.AssignBookmark("list", 2, first);
        var moved = store.AssignBookmark("list", 7, first);
        Assert.Null(moved.ReplacedId);
        Assert.Equal(new Bookmark("list", 7, first), Assert.Single(moved.Activity.Bookmarks));

        // An occupied slot is replaced after the caller's question.
        store.AssignBookmark("list", 7, second);
        var replaced = store.AssignBookmark("list", 7, first);
        Assert.False(replaced.Cleared); Assert.Equal(second, replaced.ReplacedId);
        Assert.Equal(new Bookmark("list", 7, first), Assert.Single(replaced.Activity.Bookmarks));
    }

    [Fact]
    public void ClearRemovesOnlyTheSlotsOfItsList()
    {
        var store = Store; var one = Guid.NewGuid(); var two = Guid.NewGuid();
        store.AssignBookmark("one", 1, one);
        store.AssignBookmark("two", 1, two);
        var cleared = store.ClearBookmarks("one");
        Assert.Equal(new Bookmark("two", 1, two), Assert.Single(cleared.Bookmarks));
        Assert.Equal(new Bookmark("two", 1, two), Assert.Single(Store.Load().Bookmarks));
    }

    [Fact]
    public void TheMarksSurviveAReloadWithTheirUnknownFields()
    {
        var store = Store; var marked = Guid.NewGuid(); var other = Guid.NewGuid();
        File.WriteAllText(store.PathName, $$"""
            {"Version":1,"Favorites":[],"History":[],"Bookmarks":[{"Source":"list","Index":4,"Id":"{{marked}}","Colour":"red"}]}
            """);

        var loaded = Store.Load();
        Assert.Equal("red", Assert.Single(loaded.Bookmarks).Extra!["Colour"].GetString());
        // A write of another slot keeps the unknown field of the record that is already there.
        Store.AssignBookmark("list", 5, other);
        var again = Store.Load().Bookmarks.Single(x => x.Index == 4);
        Assert.Equal("red", again.Extra!["Colour"].GetString());
    }

    [Fact]
    public void DamagedRecordsAreDroppedAndDoNotBlockFavorites()
    {
        var favorite = Guid.NewGuid(); var valid = Guid.NewGuid();
        var broken = Guid.NewGuid();
        File.WriteAllText(Store.PathName, $$"""
            {"Version":1,"Favorites":[{"Source":"list","Id":"{{favorite}}"}],"History":[],"Bookmarks":[
              {"Source":"list","Index":3,"Id":"{{valid}}"},
              {"Source":"list","Index":3,"Id":"{{broken}}"},
              {"Source":"list","Index":10,"Id":"{{broken}}"},
              {"Source":"list","Index":0,"Id":"{{broken}}"},
              {"Source":"","Index":1,"Id":"{{broken}}"},
              {"Source":"list","Index":1,"Id":"00000000-0000-0000-0000-000000000000"},
              null, "text"
            ]}
            """);
        var data = Store.Load();
        Assert.Equal(new Bookmark("list", 3, valid), Assert.Single(data.Bookmarks));
        Assert.Equal(favorite, Assert.Single(data.Favorites).Id);

        foreach (var text in new[] { "{\"Bookmarks\":null}", "{\"Bookmarks\":\"text\"}" })
        {
            File.WriteAllText(Store.PathName, text);
            Assert.Empty(Store.Load().Bookmarks);
            Assert.Empty(Store.Load().Favorites);
        }
    }

    [Fact]
    public void AnInvalidSlotIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Store.AssignBookmark("list", 0, Guid.NewGuid()));
        Assert.Throws<ArgumentOutOfRangeException>(() => Store.AssignBookmark("list", 10, Guid.NewGuid()));
    }

    [Fact]
    public void ALaunchRecordKeepsTheMarks()
    {
        var store = Store; var id = Guid.NewGuid();
        store.AssignBookmark("list", 1, id);
        store.Record("list", new BaseEntry { Id = id, Name = "Nordwind", Kind = ConnectionKind.File, Location = "D:\\Bases\\Demo" }, designer: false);
        var data = Store.Load();
        Assert.Equal(new Bookmark("list", 1, id), Assert.Single(data.Bookmarks));
        Assert.Single(data.History);
    }
}
