using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// The decision to hide the window into the notification icon (reports/tray-20261210/plan.md, stage 3): which setting belongs to
// which event, and what keeps the window on the screen. The platform icon itself is not part of this model.
public sealed class TrayHidingTests
{
    private static Library Profile(bool close = false, bool minimize = false, bool escape = false) =>
        new() { HideToTrayOnClose = close, HideToTrayOnMinimize = minimize, HideToTrayOnEscape = escape };

    private static bool Hides(Library profile, TrayHideReason reason, TrayHideState? state = null) =>
        TrayHiding.ShouldHide(profile, reason, state ?? new TrayHideState(TrayAvailable: true));

    [Fact]
    public void ADefaultProfileHidesNothing()
    {
        var profile = Profile();
        foreach (var reason in Enum.GetValues<TrayHideReason>())
        {
            Assert.False(TrayHiding.Enabled(profile, reason));
            Assert.False(Hides(profile, reason));
        }
    }

    [Theory]
    [InlineData(TrayHideReason.Close)]
    [InlineData(TrayHideReason.Minimize)]
    [InlineData(TrayHideReason.Escape)]
    public void EachSettingBelongsToItsOwnEvent(TrayHideReason enabled)
    {
        var profile = enabled switch
        {
            TrayHideReason.Close => Profile(close: true),
            TrayHideReason.Minimize => Profile(minimize: true),
            _ => Profile(escape: true)
        };
        Assert.True(TrayHiding.Enabled(profile, enabled));
        Assert.True(Hides(profile, enabled));
        foreach (var other in Enum.GetValues<TrayHideReason>().Where(x => x != enabled))
        {
            Assert.False(TrayHiding.Enabled(profile, other));
            Assert.False(Hides(profile, other));
        }
    }

    [Fact]
    public void WithoutTheIconTheWindowStays()
    {
        var profile = Profile(close: true, minimize: true, escape: true);
        foreach (var reason in Enum.GetValues<TrayHideReason>())
            Assert.False(Hides(profile, reason, new TrayHideState(TrayAvailable: false)));
    }

    [Fact]
    public void AnEndingProgramNeverHides()
    {
        var profile = Profile(close: true, minimize: true, escape: true);
        foreach (var reason in Enum.GetValues<TrayHideReason>())
            Assert.False(Hides(profile, reason, new TrayHideState(TrayAvailable: true, Exiting: true)));
    }

    [Fact]
    public void EscapeStaysWithAnOpenPopupAndWithATextField()
    {
        var profile = Profile(close: true, minimize: true, escape: true);
        Assert.False(Hides(profile, TrayHideReason.Escape, new TrayHideState(TrayAvailable: true, PopupOpen: true)));
        Assert.False(Hides(profile, TrayHideReason.Escape, new TrayHideState(TrayAvailable: true, TextInputFocused: true)));
        // Only Escape gives its key away: the closing button and minimizing hide as usual in any state.
        var everything = new TrayHideState(TrayAvailable: true, PopupOpen: true, TextInputFocused: true);
        Assert.True(Hides(profile, TrayHideReason.Close, everything));
        Assert.True(Hides(profile, TrayHideReason.Minimize, everything));
    }

    [Fact]
    public void AnUnknownReasonIsRejected() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TrayHiding.Enabled(Profile(), (TrayHideReason)99));
}
