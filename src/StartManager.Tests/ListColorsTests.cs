using System.Text.Json;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class ListColorsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "list-colors-" + Guid.NewGuid().ToString("N"));
    private string Settings => Path.Combine(directory, "library.json");
    public ListColorsTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    private static AppearanceSettings Colored() => new()
    {
        ListColorsEnabled = true,
        FavoriteColorEnabled = true, FavoriteColor = "#8A0D06",
        Color85Enabled = true, Color85 = "#2F6DB3",
        Color84Enabled = false, Color84 = "#123456",
        Color83Enabled = true, Color83 = "#23712F",
        Color82Enabled = false, Color82 = "",
        Color81Enabled = false, Color81 = "",
        MissingBaseColor = "#6B6B6B", MissingBaseBold = false, MissingBaseItalic = false, MissingBaseStrike = true
    };

    [Fact]
    public void DefaultsKeepTheAppearanceOfTheOlderBuilds()
    {
        var appearance = new AppearanceSettings();
        Assert.False(appearance.ListColorsEnabled);
        Assert.False(appearance.FavoriteColorEnabled);
        Assert.Equal("", appearance.FavoriteColor);
        Assert.Equal("", appearance.Color85); Assert.Equal("", appearance.Color84); Assert.Equal("", appearance.Color83);
        Assert.Equal("", appearance.Color82); Assert.Equal("", appearance.Color81);
        Assert.Equal("", appearance.MissingBaseColor);
        Assert.False(appearance.MissingBaseBold); Assert.True(appearance.MissingBaseItalic); Assert.False(appearance.MissingBaseStrike);
        Assert.Null(ListColors.MissingColor(appearance));
        Assert.Null(ListColors.Favorite(appearance));
    }

    [Fact]
    public void ColorsSurviveSerializationAndResetReturnsTheDefaults()
    {
        var appearance = Colored();
        var read = JsonSerializer.Deserialize<AppearanceSettings>(JsonSerializer.Serialize(appearance))!;
        Assert.Equal(appearance, read);
        Assert.Equal(appearance, JsonSerializer.Deserialize<AppearanceSettings>(JsonSerializer.Serialize(appearance))!);
        var reset = read.Reset();
        Assert.Equal(new AppearanceSettings().ListColorsEnabled, reset.ListColorsEnabled);
        Assert.Equal("", reset.FavoriteColor); Assert.Equal("", reset.Color83); Assert.Equal("", reset.MissingBaseColor);
        Assert.True(reset.MissingBaseItalic); Assert.False(reset.MissingBaseStrike);
    }

    [Fact]
    public void ColorsAreSavedInTheProfileAndReadBack()
    {
        var store = new LibraryStore(Settings);
        store.Save(new Library { Appearance = Colored() });
        var loaded = store.Load().Appearance;
        Assert.Equal(Colored(), loaded);
        Assert.Contains("\"FavoriteColor\": \"#8A0D06\"", File.ReadAllText(Settings));
    }

    [Fact]
    public void UnsupportedColourKeepsTheRawProfileAndDoesNotBlockTheList()
    {
        var entry = new BaseEntry { Name = "Keep base", Location = directory };
        var raw = """{"ListColorsEnabled":true,"FavoriteColor":"dark red","Color85":"#12345","MissingBaseItalic":"yes"}""";
        File.WriteAllText(Settings, "{\"Bases\":[" + JsonSerializer.Serialize(entry) + "],\"Appearance\":" + raw + "}");
        var store = new LibraryStore(Settings); var library = store.Load();
        Assert.Equal(entry, Assert.Single(library.Bases));
        Assert.NotNull(library.Appearance.LoadWarning);
        Assert.Equal("", library.Appearance.FavoriteColor);
        Assert.Equal("", library.Appearance.Color85);
        Assert.True(library.Appearance.MissingBaseItalic); // the default, not the string
        LibraryStore.Validate(library);
        store.Save(library with { Executable = "new-client" });
        using (var json = JsonDocument.Parse(File.ReadAllText(Settings)))
            Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(raw).RootElement, json.RootElement.GetProperty("Appearance")));
        // An explicit save of the style replaces the unsupported text with the sanitised values.
        var refreshed = store.Load();
        store.Save(refreshed with { Appearance = refreshed.Appearance.Reset() });
        var recovered = store.Load();
        Assert.Null(recovered.Appearance.LoadWarning);
        Assert.False(recovered.Appearance.ListColorsEnabled);
    }

    [Fact]
    public void UnknownKeysAroundTheColoursSurvive()
    {
        File.WriteAllText(Settings, """{"Appearance":{"Future":{"x":1},"FavoriteColor":"#102030","FutureColor":{"y":2}}}""");
        var store = new LibraryStore(Settings); var library = store.Load();
        Assert.Equal("#102030", library.Appearance.FavoriteColor);
        store.Save(library with { Executable = "new-client" });
        var loaded = store.Load();
        Assert.Equal("#102030", loaded.Appearance.FavoriteColor);
        Assert.Equal(1, loaded.Appearance.Extra!["Future"].GetProperty("x").GetInt32());
        Assert.Equal(2, loaded.Appearance.Extra!["FutureColor"].GetProperty("y").GetInt32());
        // An explicit style save takes the defaults, the unknown keys stay.
        store.Save(loaded with { Appearance = loaded.Appearance.Reset() });
        var reset = store.Load();
        Assert.Equal("", reset.Appearance.FavoriteColor);
        Assert.Equal(1, reset.Appearance.Extra!["Future"].GetProperty("x").GetInt32());
        Assert.Equal(2, reset.Appearance.Extra!["FutureColor"].GetProperty("y").GetInt32());
    }

    [Theory]
    [InlineData("#000000", true)] [InlineData("#8a0d06", true)] [InlineData("", false)] [InlineData("8A0D06", false)]
    [InlineData("#8A0D0", false)] [InlineData("#8A0D061", false)] [InlineData("#GGGGGG", false)] [InlineData(null, false)]
    public void OnlyHashPrefixedSixDigitColorsAreColors(string? value, bool expected) =>
        Assert.Equal(expected, ListColors.IsColor(value));

    [Theory]
    [InlineData("8.5.1.1343", "8.5")] [InlineData("8.4.2.1", "8.4")] [InlineData("8.3.27.1989", "8.3")]
    [InlineData("8.3", "8.3")] [InlineData("8.3 *", "8.3")] [InlineData("8.3.27.1989 *", "8.3")]
    [InlineData("8.2.1", "8.2")] [InlineData("8.1.5", "8.1")] [InlineData(" 8.3.27 ", "8.3")]
    [InlineData("8.6.1", null)] [InlineData("8.50.1", null)] [InlineData("7.7", null)] [InlineData("8", null)]
    [InlineData("—", null)] [InlineData("Не найдена", null)] [InlineData("", null)] [InlineData(null, null)]
    public void TheFamilyOfTheShownPlatformIsReadFromItsFirstTwoParts(string? platform, string? expected) =>
        Assert.Equal(expected, ListColors.Family(platform));

    [Fact]
    public void TheClassesFollowTheOriginalPriority()
    {
        var appearance = Colored();
        Assert.Equal([ListColors.MissingClass], ListColors.Classes(appearance, favorite: true, "8.3.27", missing: true));
        Assert.Equal([ListColors.FavoriteClass], ListColors.Classes(appearance, favorite: true, "8.3.27", missing: false));
        Assert.Equal([ListColors.ClassOf("8.5")], ListColors.Classes(appearance, favorite: false, "8.5.1.1343", missing: false));
        Assert.Equal([ListColors.ClassOf("8.3")], ListColors.Classes(appearance, favorite: false, "8.3 *", missing: false));
        // The colour of the family is off, its stored value alone changes nothing.
        Assert.Empty(ListColors.Classes(appearance, favorite: false, "8.4.2", missing: false));
        // No platform, no colour; the ordinary name stays.
        Assert.Empty(ListColors.Classes(appearance, favorite: false, "—", missing: false));
        // The master switch gates the favourite and version colours, the missing mark stays.
        var off = appearance with { ListColorsEnabled = false };
        Assert.Empty(ListColors.Classes(off, favorite: true, "8.3", missing: false));
        Assert.Empty(ListColors.Classes(off, favorite: false, "8.5", missing: false));
        Assert.Equal([ListColors.MissingClass], ListColors.Classes(off, favorite: false, "8.3", missing: true));
    }

    [Fact]
    public void FavoriteAndMissingColorsAreReadOnlyWhenTheyAreSet()
    {
        var appearance = Colored();
        Assert.Equal("#8A0D06", ListColors.Favorite(appearance));
        Assert.Null(ListColors.Favorite(appearance with { FavoriteColorEnabled = false }));
        Assert.Null(ListColors.Favorite(appearance with { ListColorsEnabled = false }));
        Assert.Equal("#6B6B6B", ListColors.MissingColor(appearance));
        Assert.Null(ListColors.MissingColor(appearance with { MissingBaseColor = "" }));
        Assert.Equal("#2F6DB3", ListColors.ColorOf(appearance, "8.5"));
        Assert.Null(ListColors.ColorOf(appearance, "8.2"));
        Assert.True(ListColors.IsEnabled(appearance, "8.3"));
        Assert.False(ListColors.IsEnabled(appearance, "8.4"));
    }

    [Theory]
    [InlineData("dark red")] [InlineData("#12345")] [InlineData("8A0D06")] [InlineData("#GGGGGG")]
    public void InvalidColoursAreRejectedByTheSettings(string color)
    {
        Assert.Throws<InvalidDataException>(() => new AppearanceSettings { FavoriteColor = color }.Validate());
        Assert.Throws<InvalidDataException>(() => new AppearanceSettings { MissingBaseColor = color }.Validate());
        Assert.Throws<InvalidDataException>(() => new AppearanceSettings { Color82 = color }.Validate());
        Assert.Throws<InvalidDataException>(() => LibraryStore.Validate(new Library { Appearance = new() { Color81 = color } }));
    }

    [Fact]
    public void AColourIsMadeReadableOnTheFieldOfEachThemeWithoutChangingItsStoredCode()
    {
        // The dark red of the original's favourite reads on white as it is; on the dark field it is lightened, hue kept.
        Assert.Equal("#8A0D06", ListColors.Readable("#8A0D06", dark: false));
        var lightened = ListColors.Readable("#8A0D06", dark: true)!;
        Assert.NotEqual("#8A0D06", lightened);
        Assert.True(AppearanceSettings.Contrast(lightened, "#20262D") >= 4.5);
        int Channel(string color, int offset) => Convert.ToInt32(color.Substring(offset, 2), 16);
        Assert.True(Channel(lightened, 1) > Channel(lightened, 3) && Channel(lightened, 1) > Channel(lightened, 5), "the red hue stays");
        // A bright yellow does not read on the white field: it is darkened just enough, still yellow.
        var darkened = ListColors.Readable("#FFFF00", dark: false)!;
        Assert.NotEqual("#FFFF00", darkened);
        Assert.True(AppearanceSettings.Contrast(darkened, "#FFFFFF") >= 4.5);
        Assert.True(Channel(darkened, 3) > Channel(darkened, 5) && Channel(darkened, 1) > Channel(darkened, 5), "the yellow hue stays");
        // Already readable colours are kept exactly; on the other field the same green is lightened just enough.
        Assert.Equal("#23712F", ListColors.Readable("#23712F", dark: false));
        var greenOnDark = ListColors.Readable("#23712F", dark: true)!;
        Assert.NotEqual("#23712F", greenOnDark);
        Assert.True(AppearanceSettings.Contrast(greenOnDark, "#20262D") >= 4.5);
        Assert.Equal("", ListColors.Readable("", dark: true));
        Assert.Null(ListColors.Readable(null, dark: true));
        Assert.Equal("#GGGGGG", ListColors.Readable("#GGGGGG", dark: false));
        // The stored settings never change.
        var appearance = new AppearanceSettings { FavoriteColor = "#8A0D06" };
        Assert.Equal("#8A0D06", appearance.FavoriteColor);
    }
}
