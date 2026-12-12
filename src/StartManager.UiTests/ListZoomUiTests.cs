using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

/// <summary>Ctrl+wheel over the list: the font of the list grows and shrinks in the original's steps, the wheel without
/// Ctrl keeps scrolling, and the chosen size is written to the profile when the window closes (as the original writes
/// its Environment on close).</summary>
public sealed class ListZoomUiTests
{
    private static (MainWindow Window, ListBox List) Open(TempProfile temp)
    {
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        return (window, Headless.Field<ListBox>(window, "bases"));
    }

    private static void Wheel(MainWindow window, ListBox list, double delta, RawInputModifiers modifiers)
    {
        var point = list.TranslatePoint(new Point(Math.Min(20, list.Bounds.Width / 2), Math.Min(20, list.Bounds.Height / 2)), window)
            ?? new Point(100, 100);
        window.MouseWheel(point, new Vector(0, delta), modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static double ListSize(MainWindow window) => Headless.Field<UiTypography>(window, "typography").ListSize;

    [AvaloniaFact]
    public void CtrlWheelChangesTheListFontAndTheSizeSurvivesARestart()
    {
        using var temp = new TempProfile();
        var (window, list) = Open(temp);
        Assert.Equal(13, ListSize(window));

        // 13 > 12: the original's step is 2.
        Wheel(window, list, 1, RawInputModifiers.Control);
        Assert.Equal(15, ListSize(window));
        Assert.Equal("Размер шрифта: 15.", Headless.Field<TextBlock>(window, "status").Text);

        // A wheel without Ctrl belongs to the list's scrolling, not to the zoom.
        Wheel(window, list, -1, RawInputModifiers.None);
        Assert.Equal(15, ListSize(window));

        // The original saves FontSize on close; the reopened window reads it back.
        window.Close();
        Headless.Pump(() => true);
        var (reopened, _) = Open(temp);
        Assert.Equal(15, ListSize(reopened));
        reopened.Close();
        Headless.Pump(() => true);
    }

    [AvaloniaFact]
    public void FractionsOfANotchZoomOnlyWhenTheyAddUpToAWholeOne()
    {
        using var temp = new TempProfile();
        var (window, list) = Open(temp);
        for (var i = 0; i < 3; i++) Wheel(window, list, 0.25, RawInputModifiers.Control);
        Assert.Equal(13, ListSize(window));
        Wheel(window, list, 0.25, RawInputModifiers.Control);
        Assert.Equal(15, ListSize(window));
        window.Close();
        Headless.Pump(() => true);
    }

    [AvaloniaFact]
    public void ZoomStopsAtTheListProfileBounds()
    {
        using var temp = new TempProfile();
        var (window, list) = Open(temp);
        for (var i = 0; i < 12; i++) Wheel(window, list, -1, RawInputModifiers.Control);
        Assert.Equal(10, ListSize(window));
        Assert.Equal("Достигнут предельный размер шрифта: 10.", Headless.Field<TextBlock>(window, "status").Text);
        for (var i = 0; i < 12; i++) Wheel(window, list, 1, RawInputModifiers.Control);
        Assert.Equal(22, ListSize(window));
        Assert.Equal("Достигнут предельный размер шрифта: 22.", Headless.Field<TextBlock>(window, "status").Text);
        window.Close();
    }
}
