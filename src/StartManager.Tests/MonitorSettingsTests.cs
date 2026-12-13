using System.Text.Json;
using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

public sealed class MonitorSettingsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "bn-monitor-" + Guid.NewGuid().ToString("N"));
    private string Settings => Path.Combine(directory, "library.json");

    public MonitorSettingsTests() => Directory.CreateDirectory(directory);
    public void Dispose() { try { Directory.Delete(directory, true); } catch { } }

    [Fact]
    public void MonitorAndTheMinimizedAutostartSurviveReload()
    {
        var store = new LibraryStore(Settings);
        var monitor = new MonitorChoice { Name = "DELL U2720Q", X = -2560, Y = 0, Width = 2560, Height = 1440 };
        store.Save(new Library { Monitor = monitor, AutoStartMinimized = true });

        var loaded = new LibraryStore(Settings).Load();
        Assert.Equal(monitor, loaded.Monitor);
        Assert.True(loaded.AutoStartMinimized);
    }

    [Fact]
    public void AnOlderProfileHasAutomaticMonitorAndNoMinimizing()
    {
        File.WriteAllText(Settings, "{\"AfterLaunch\":0,\"Future\":42}");
        var loaded = new LibraryStore(Settings).Load();
        Assert.Null(loaded.Monitor);
        Assert.False(loaded.AutoStartMinimized);
        Assert.Equal(42, loaded.Extra!["Future"].GetInt32());
    }

    [Fact]
    public void AnUnknownFieldNextToTheMonitorIsKept()
    {
        new LibraryStore(Settings).Save(new Library
        {
            Monitor = new MonitorChoice { Name = "", X = 0, Y = 0, Width = 1920, Height = 1080 },
            Extra = new() { ["Future"] = JsonSerializer.SerializeToElement("keep") },
        });
        var loaded = new LibraryStore(Settings).Load();
        Assert.NotNull(loaded.Monitor);
        Assert.Equal("keep", loaded.Extra!["Future"].GetString());
    }

    [Theory]
    [InlineData("{\"Name\":\"bad\\nname\",\"Width\":1920,\"Height\":1080}")]
    [InlineData("{\"Name\":\"monitor\",\"Width\":0,\"Height\":1080}")]
    [InlineData("{\"Name\":\"monitor\",\"Width\":1920,\"Height\":-1}")]
    [InlineData("{\"Name\":\"monitor\",\"Width\":1920,\"Height\":1080,\"X\":1000001}")]
    public void A_DamagedMonitorIsRejectedWithoutOverwritingTheProfile(string monitor)
    {
        var text = "{\"Monitor\":" + monitor + "}";
        File.WriteAllText(Settings, text);
        var store = new LibraryStore(Settings);
        Assert.Throws<InvalidDataException>(() => store.Load());
        Assert.Throws<InvalidDataException>(() => store.Save(new Library()));
        Assert.Equal(text, File.ReadAllText(Settings));
    }
}
