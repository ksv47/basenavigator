using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

/// <summary>The lock file 1Cv8.cdn outside the normal record: a damaged text, the tail of unknown fields, the description of each
/// state, the message placeholders and the refusals of the write (coverage task 09.12.2026).</summary>
public sealed class InfobaseLockCoverageTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "bn-lock-" + Guid.NewGuid().ToString("N"));
    public InfobaseLockCoverageTests() => Directory.CreateDirectory(root);
    public void Dispose() { try { Directory.Delete(root, true); } catch (IOException) { } }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{\"начало")]
    [InlineData("{\"a\"")]
    [InlineData("{\"a\" 1}")]
    [InlineData("{}")]
    [InlineData("{1,20200101000000}")]
    [InlineData("{\"1\",20200101000000,20200101000000,\"m\",\"c\"}")]
    [InlineData("{1,20200101000000x,20200101000000,\"m\",\"c\"}")]
    [InlineData("{1,20200101000000,20200101000000,\"m\",\"c\",{}}")]
    [InlineData("{1,20200101000000,20200101000000,\"m\",\"c\",\"p\",{{}")]
    public void DamagedTextIsRefused(string text) =>
        Assert.Contains("повреждён", Assert.Throws<InvalidDataException>(() => InfobaseLock.Parse(text)).Message);

    [Fact]
    public void TailFieldsAndFramesAreKept()
    {
        var plain = InfobaseLock.Parse("{1,20240101120000,20250101120000,\"Закрыто на праздники\",\"код\",\"параметр\",{\"x\":1}}");
        Assert.True(plain.On);
        Assert.Equal(new DateTime(2024, 1, 1, 12, 0, 0), plain.Start);
        Assert.Equal(new DateTime(2025, 1, 1, 12, 0, 0), plain.End);
        Assert.Equal("Закрыто на праздники", plain.Message);
        Assert.Equal("код", plain.Code);
        Assert.Equal("параметр", plain.Parameter);
        Assert.Equal("{\"x\":1}", plain.Tail);
        Assert.False(plain.Framed);
        // The text written back keeps the tail and the doubled quotes.
        var text = (plain with { Message = "он сказал \"да\"" }).Format();
        Assert.Contains("{\"x\":1}", text);
        Assert.Contains("он сказал \"\"да\"\"", text);
        Assert.Equal(plain with { Message = "он сказал \"да\"" }, InfobaseLock.Parse(text));

        // The original frames the message with a line; reading takes the frame off.
        var frame = new string('=', 50);
        var framed = InfobaseLock.Parse("{0,00010101000000,00010101000000,\"" + frame + "\r\nТекст\r\n" + frame + "\",\"c\",\"\"}");
        Assert.True(framed.Framed);
        Assert.Equal("Текст", framed.Message);
        var roundTrip = InfobaseLock.Parse(framed.Format());
        Assert.True(roundTrip.Framed);
        Assert.Equal("Текст", roundTrip.Message);
    }

    [Fact]
    public void StateAndPlaceholdersAreDescribed()
    {
        var now = new DateTime(2026, 12, 9, 12, 0, 0);
        var off = new InfobaseLock(false, null, null, "m", "c");
        Assert.Contains("выключена", off.Describe(now));
        var expired = new InfobaseLock(true, null, now.AddHours(-1), "m", "c");
        Assert.Contains("истекла", expired.Describe(now));
        var future = new InfobaseLock(true, now.AddHours(1), null, "m", "c");
        Assert.Contains("начнётся", future.Describe(now));
        Assert.Contains("действует", new InfobaseLock(true, null, null, "m", "c").Describe(now));

        Assert.Equal("с 09.12.2026 11:00:00", InfobaseLock.Expand("с {ДатаНач}", now.AddHours(-1), null));
        Assert.Equal("до <Дата не определена>", InfobaseLock.Expand("до {ДатаКон}", null, null));
        Assert.Equal("x 09.12.2026 12:00:00 y <Дата не определена>", InfobaseLock.Expand("x {DateB} y {DateE}", now, null));
    }

    [Fact]
    public void WriteAndRemoveRefuseAChangedOrMissingFolder()
    {
        Assert.Throws<DirectoryNotFoundException>(() => new InfobaseLock(true, null, null, "m", "c").Write(Path.Combine(root, "missing"), null));
        var lockFile = new InfobaseLock(true, null, null, "m", "c");
        lockFile.Write(root, null);
        Assert.Equal("m", InfobaseLock.Read(root)!.Message);
        Assert.Throws<InfobaseLockChangedException>(() => lockFile.Write(root, "другой текст"));
        Assert.Throws<InfobaseLockChangedException>(() => InfobaseLock.Remove(root, "другой текст"));
        InfobaseLock.Remove(root, File.ReadAllText(InfobaseLock.PathIn(root)));
        Assert.Null(InfobaseLock.Read(root));
        // No file is not an error for the removal.
        InfobaseLock.Remove(root, null);
    }
}

