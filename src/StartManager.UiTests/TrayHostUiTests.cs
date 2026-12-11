using Xunit;

namespace StartManager.UiTests;

// The Linux host probe after the live check of 11.12: KDE's watcher (kded) answers «a host is registered» unconditionally, so the
// live host bus name decides there, while other watchers (the GNOME AppIndicator extension is the host itself) keep their own
// answer. The decision is a pure function: a headless run has no session bus and could not ask one.
public sealed class TrayHostUiTests
{
    private static readonly string[] OnlyItems = ["org.kde.StatusNotifierItem-4321-0"];

    // A live host name makes the icon available even when the owner is unknown (and always when the watcher is kded).
    [Fact]
    public void ALiveHostNameMakesTheIconAvailable()
    {
        Assert.Equal(TrayHost.TrayHostState.Available, TrayHost.Decide(true, ["org.kde.StatusNotifierHost-1234"], false));
        Assert.Equal(TrayHost.TrayHostState.Available, TrayHost.Decide(true, ["org.freedesktop.StatusNotifierHost-77"], false));
        Assert.Equal(TrayHost.TrayHostState.Available, TrayHost.Decide(true, ["org.kde.StatusNotifierHost-1234"], true));
    }

    // The defect of the live check: kded says a host is registered, no host name exists, and the window was hidden without an icon.
    [Fact]
    public void TheKdeWatcherWithoutALiveHostIsStale()
    {
        Assert.Equal(TrayHost.TrayHostState.Stale, TrayHost.Decide(true, OnlyItems, true));
        Assert.Equal(TrayHost.TrayHostState.Stale, TrayHost.Decide(true, [], true));
        Assert.Equal(TrayHost.TrayHostState.Stale, TrayHost.Decide(true, null, true));
    }

    // The GNOME extension is the host itself and owns no org.kde.StatusNotifierHost name: its answer must stay trusted.
    [Fact]
    public void AnotherWatcherKeepsItsRegisteredAnswer()
    {
        Assert.Equal(TrayHost.TrayHostState.Available, TrayHost.Decide(true, OnlyItems, false));
        Assert.Equal(TrayHost.TrayHostState.Available, TrayHost.Decide(true, [], false));
    }

    // A watcher that reports no host at all still means no icon, whatever names happen to be on the bus.
    [Fact]
    public void ARegisteredHostIsRequired()
    {
        Assert.Equal(TrayHost.TrayHostState.Unavailable, TrayHost.Decide(false, ["org.kde.StatusNotifierHost-1"], false));
        Assert.Equal(TrayHost.TrayHostState.Unavailable, TrayHost.Decide(false, OnlyItems, true));
    }

    // Only an exact prefix of a host bus name counts: items and lookalike services are not hosts.
    [Fact]
    public void OnlyHostNamesCount()
    {
        Assert.False(TrayHost.HasLiveHostName(null));
        Assert.False(TrayHost.HasLiveHostName(["org.kde.StatusNotifierHost"]));
        Assert.False(TrayHost.HasLiveHostName(["org.kde.StatusNotifierHosts-1"]));
        Assert.False(TrayHost.HasLiveHostName(["org.kde.StatusNotifierItem-1-0"]));
        Assert.True(TrayHost.HasLiveHostName(["org.kde.StatusNotifierHost-1"]));
        Assert.True(TrayHost.HasLiveHostName(["org.freedesktop.StatusNotifierHost-1"]));
    }

    // The owner of the KDE watcher name: kded5 in Plasma 5, kded6 in Plasma 6 — exact names only, or a lookalike process
    // would turn hiding off (audit R7-01).
    [Fact]
    public void KdedIsRecognisedByItsProcessName()
    {
        Assert.True(TrayHost.IsKdedProcess("kded5"));
        Assert.True(TrayHost.IsKdedProcess("kded6"));
        Assert.False(TrayHost.IsKdedProcess("kded"));
        Assert.False(TrayHost.IsKdedProcess("kded-helper"));
        Assert.False(TrayHost.IsKdedProcess("kded6-helper"));
        Assert.False(TrayHost.IsKdedProcess("gnome-shell"));
        Assert.False(TrayHost.IsKdedProcess("plasmashell"));
        Assert.False(TrayHost.IsKdedProcess(null));
    }
}
