using System.Text.Json;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class GeneralSettingsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "general-settings-" + Guid.NewGuid().ToString("N"));
    private string Settings => Path.Combine(directory, "library.json");
    public GeneralSettingsTests() => Directory.CreateDirectory(directory);
    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public void LegacyProfileKeepsPreviousLaunchBehavior()
    {
        File.WriteAllText(Settings, "{\"future\":{\"value\":42}}");
        var store = new LibraryStore(Settings);
        var library = store.Load();
        Assert.Equal(AfterLaunchAction.KeepWindow, library.AfterLaunch);
        Assert.Equal(DoubleClickAction.Enterprise, library.DoubleClick);
        store.Save(library with { AfterLaunch = AfterLaunchAction.Minimize, DoubleClick = DoubleClickAction.Designer });
        var restored = new LibraryStore(Settings).Load();
        Assert.Equal(AfterLaunchAction.Minimize, restored.AfterLaunch);
        Assert.Equal(DoubleClickAction.Designer, restored.DoubleClick);
        Assert.Equal(42, restored.Extra!["future"].GetProperty("value").GetInt32());
    }

    [Fact]
    public void GeneralSettingsSurviveSourceSwitchWithoutChangingV8i()
    {
        var path = Path.Combine(directory, "shared.v8i");
        File.WriteAllText(path, "[Shared]\nConnect=Srvr=\"server\";Ref=\"base\";\nUnknown=keep\n");
        var before = File.ReadAllBytes(path);
        var store = new LibraryStore(Settings);
        var original = new Library { AfterLaunch = AfterLaunchAction.Minimize, DoubleClick = DoubleClickAction.Designer };
        store.Save(original);
        store.Save(new V8iStore(path).Load(LibrarySources.Select(store.Load(), Settings, path)));
        store.Save(LibrarySources.Select(store.Load(), Settings, ""));
        Assert.Equal(original.AfterLaunch, store.Load().AfterLaunch);
        Assert.Equal(original.DoubleClick, store.Load().DoubleClick);
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [Theory]
    [InlineData("AfterLaunch")]
    [InlineData("DoubleClick")]
    public void UnknownActionIsRejectedWithoutOverwritingProfile(string property)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, int> { [property] = 99 });
        File.WriteAllBytes(Settings, bytes);
        var store = new LibraryStore(Settings);
        Assert.Throws<InvalidDataException>(() => store.Load());
        Assert.Throws<InvalidDataException>(() => store.Save(new Library()));
        Assert.Equal(bytes, File.ReadAllBytes(Settings));
    }

    [Fact]
    public void CloseAfterLaunchPersistsWithoutLosingOtherPreferences()
    {
        var store = new LibraryStore(Settings);
        var library = new Library { AfterLaunch = AfterLaunchAction.Close, DoubleClick = DoubleClickAction.Designer,
            Extra = new() { ["Future"] = JsonSerializer.SerializeToElement(42) } };
        store.Save(library);
        var loaded = new LibraryStore(Settings).Load();
        Assert.Equal(AfterLaunchAction.Close, loaded.AfterLaunch);
        Assert.Equal(DoubleClickAction.Designer, loaded.DoubleClick);
        Assert.Equal(42, loaded.Extra!["Future"].GetInt32());
    }

    [Fact]
    public void ConcurrentSaveDoesNotLoseGeneralSettings()
    {
        var first = new LibraryStore(Settings); first.Save(new Library());
        var second = new LibraryStore(Settings); var stale = second.Load();
        first.Save(first.Load() with { AfterLaunch = AfterLaunchAction.Minimize });
        Assert.Throws<IOException>(() => second.Save(stale with { DoubleClick = DoubleClickAction.Designer }));
        Assert.Equal(AfterLaunchAction.Minimize, first.Load().AfterLaunch);
        Assert.Equal(DoubleClickAction.Enterprise, first.Load().DoubleClick);
    }

    // The profile keeps actions as numbers: «Свернуть в трэй» is stored apart from the number, so a profile written by this build
    // opens in the builds before the tray feature, whose enum knows 0–2 and refuses the whole profile for anything else with
    // «Неизвестное действие в общих настройках.» — where the choice could not even be undone (audit GLM-04 of 11.12).
    [Fact]
    public void AfterLaunchActionKeepsTheStoredNumbers()
    {
        Assert.Equal(0, (int)AfterLaunchAction.KeepWindow);
        Assert.Equal(1, (int)AfterLaunchAction.Minimize);
        Assert.Equal(2, (int)AfterLaunchAction.Close);
        Assert.Equal(3, (int)AfterLaunchAction.Tray);
        new LibraryStore(Settings).Save(new Library { AfterLaunch = AfterLaunchAction.Tray });
        using var json = JsonDocument.Parse(File.ReadAllBytes(Settings));
        // The number an older build reads: «Закрыть», never the 3 it would refuse, and the flag it keeps without knowing it.
        Assert.Equal(2, json.RootElement.GetProperty("AfterLaunch").GetInt32());
        Assert.True(json.RootElement.GetProperty("AfterLaunchTray").GetBoolean());
        Assert.Equal(AfterLaunchAction.Tray, new LibraryStore(Settings).Load().AfterLaunch);
    }

    // Such a build reads the profile, saves it again and keeps the unknown field (its [JsonExtensionData]): the choice comes back.
    [Fact]
    public void TrayChoiceSurvivesAProfileWrittenByTheBuildsWithoutIt()
    {
        new LibraryStore(Settings).Save(new Library { AfterLaunch = AfterLaunchAction.Tray });
        using (var json = JsonDocument.Parse(File.ReadAllBytes(Settings)))
        {
            var kept = json.RootElement.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone());
            File.WriteAllBytes(Settings, JsonSerializer.SerializeToUtf8Bytes(kept));
        }
        Assert.Equal(AfterLaunchAction.Tray, new LibraryStore(Settings).Load().AfterLaunch);
    }

    // A later choice of another action must not bring the tray back through the flag of the stored pair.
    [Fact]
    public void AnotherActionAfterTheTrayChoiceDoesNotBringItBack()
    {
        var store = new LibraryStore(Settings);
        store.Save(new Library { AfterLaunch = AfterLaunchAction.Tray });
        store.Save(store.Load() with { AfterLaunch = AfterLaunchAction.Close });
        using (var json = JsonDocument.Parse(File.ReadAllBytes(Settings)))
        {
            Assert.Equal(2, json.RootElement.GetProperty("AfterLaunch").GetInt32());
            Assert.False(json.RootElement.TryGetProperty("AfterLaunchTray", out var flag) && flag.GetBoolean());
        }
        Assert.Equal(AfterLaunchAction.Close, new LibraryStore(Settings).Load().AfterLaunch);
    }

    [Fact]
    public void TraySettingsOfAnOlderProfileStayOffAndNewOnesPersist()
    {
        File.WriteAllText(Settings, "{\"AfterLaunch\":2}");
        var store = new LibraryStore(Settings);
        var loaded = store.Load();
        Assert.Equal(AfterLaunchAction.Close, loaded.AfterLaunch);
        Assert.False(loaded.HideToTrayOnClose);
        Assert.False(loaded.HideToTrayOnMinimize);
        Assert.False(loaded.HideToTrayOnEscape);
        store.Save(loaded with { AfterLaunch = AfterLaunchAction.Tray, HideToTrayOnClose = true,
            HideToTrayOnMinimize = true, HideToTrayOnEscape = true });
        var restored = new LibraryStore(Settings).Load();
        Assert.Equal(AfterLaunchAction.Tray, restored.AfterLaunch);
        Assert.True(restored.HideToTrayOnClose);
        Assert.True(restored.HideToTrayOnMinimize);
        Assert.True(restored.HideToTrayOnEscape);
    }
}
