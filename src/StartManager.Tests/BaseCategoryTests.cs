using System.Text;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>«Назначить цвет» of the original: the palette of its menu and the colour as a local setting of the base.</summary>
public sealed class BaseCategoryTests : IDisposable
{
    private static readonly Guid Id = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private readonly string root = Path.Combine(Path.GetTempPath(), "bn-category-" + Guid.NewGuid().ToString("N"));
    private string Settings => Path.Combine(root, "Settings", "library.json");

    public BaseCategoryTests() => Directory.CreateDirectory(Path.GetDirectoryName(Settings)!);
    public void Dispose() => Directory.Delete(root, true);

    private static BaseEntry Entry(int category) => new()
    {
        Id = Id, Name = "База", Kind = ConnectionKind.File, Location = @"D:\Bases\Demo", Category = category
    };

    [Fact] public void ThePaletteIsTheColoursOfTheOriginal()
    {
        Assert.Equal(7, BaseCategory.Max);
        Assert.Equal(["Коричневый", "Красный", "Оранжевый", "Сиреневый", "Голубой", "Зелёный", "Бирюзовый"], BaseCategory.AllNames);
        Assert.Equal(["#CA7038", "#E65363", "#F68157", "#E04FF0", "#4FAFF0", "#44C25E", "#46BEBB"], BaseCategory.AllColors);
        for (var category = 1; category <= BaseCategory.Max; category++)
        {
            Assert.Equal(BaseCategory.AllNames[category - 1], BaseCategory.Name(category));
            Assert.Equal(BaseCategory.AllColors[category - 1], BaseCategory.Color(category));
        }
        // «Стандартный» and something unknown have no colour of their own.
        Assert.Null(BaseCategory.Name(0)); Assert.Null(BaseCategory.Color(0));
        Assert.Null(BaseCategory.Name(-1)); Assert.Null(BaseCategory.Color(8));
    }

    [Fact] public void TheProfileKeepsTheColourAndRefusesAnUnknownOne()
    {
        var store = new LibraryStore(Settings);
        store.Save(new Library { Bases = [Entry(4)] });
        Assert.Equal(4, Assert.Single(new LibraryStore(Settings).Load().Bases).Category);
        // «Стандартный» is the default of a record of an older build.
        store.Save(new Library { Bases = [Entry(0)] });
        Assert.Equal(0, Assert.Single(new LibraryStore(Settings).Load().Bases).Category);
        var text = File.ReadAllText(Settings).Replace("\"Category\": 0", "\"Category\": 9");
        Assert.Contains("\"Category\": 9", text);
        File.WriteAllText(Settings, text);
        Assert.Contains("категория", Assert.Throws<ArgumentException>(() => new LibraryStore(Settings).Load()).Message);
    }

    [Fact] public void ASharedListTakesTheColourFromTheProfileAndTheFileKeepsItOut()
    {
        var list = Path.Combine(root, "ibases.v8i");
        File.WriteAllText(list, $"[База]\r\nConnect=File=\"D:\\\\Bases\\\\Demo\";\r\nID={Id}\r\n", new UTF8Encoding(false));
        var store = new V8iStore(list);
        var loaded = store.Load(new Library { Bases = [Entry(2)] });
        Assert.Equal(2, Assert.Single(loaded.Bases).Category);
        // The colour is a local setting: a save of the list as it was read does not write it and leaves the file byte for byte.
        var before = File.ReadAllBytes(list);
        store.Save(loaded);
        Assert.Equal(before, File.ReadAllBytes(list));
    }

    [Fact] public void TheColourIsALocalSettingOfTheRecord()
    {
        // A shared list read again keeps the colour of the profile; a dialog opened before the change gives its own choice back
        // and keeps another one the file got meanwhile when the dialog did not touch it.
        var current = Entry(5);
        var readAgain = Entry(0);
        Assert.Equal(5, Assert.Single(BaseEdit.KeepLocal([readAgain], [current])).Category);
        Assert.Equal(6, BaseEdit.OnCurrent([current], current, current with { Category = 6 })!.Category);
        Assert.Equal(3, BaseEdit.OnCurrent([current with { Category = 3 }], current, current)!.Category);
        // A copy of a base keeps the colour of its own.
        Assert.Equal(5, BaseDuplicate.Clone(current, "Копия", @"D:\Bases\Copy").Category);
    }
}
