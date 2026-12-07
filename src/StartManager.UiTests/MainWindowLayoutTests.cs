using Avalonia.Headless.XUnit;
using Xunit;

namespace StartManager.UiTests;

public sealed class MainWindowLayoutTests
{
    [AvaloniaFact]
    public void RightPanelAndLaunchButtonsStayInsideMinimumWindowAtFont22()
    {
        using var temp = new TempProfile(font22: true);
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));

        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        Headless.Pump(() => window.Bounds.Width > 0 && window.Bounds.Height > 0);
        Assert.InRange(window.Bounds.Width, window.MinWidth - 1, window.MinWidth + 1);
        Assert.InRange(window.Bounds.Height, window.MinHeight - 1, window.MinHeight + 1);

        var right = Layout.RightPanel(window);
        var panel = Layout.InWindow(right, window);
        Assert.True(right.IsVisible, "right launch panel is hidden");
        Assert.True(right.Bounds.Width > 0, "right launch panel has no width");
        Assert.True(panel.Left >= -0.5, $"right panel starts outside the window: {panel}");
        Assert.True(panel.Right <= window.ClientSize.Width + 0.5,
            $"right panel is clipped by the client area: {panel} vs {window.ClientSize}");

        foreach (var prefix in new[] { "1С:Предприятие", "Конфигуратор" })
        {
            var button = Layout.LaunchButton(window, prefix);
            Assert.NotNull(button);
            Assert.True(button!.IsVisible, $"launch button is hidden: {prefix}");
            var rect = Layout.InWindow(button, window);
            Assert.True(rect.Left >= -0.5 && rect.Right <= window.ClientSize.Width + 0.5,
                $"launch button is outside the client area: {prefix} {rect} vs {window.ClientSize}");
            Assert.True(rect.Top >= -0.5 && rect.Bottom <= window.ClientSize.Height + 0.5,
                $"launch button is outside the client height: {prefix} {rect} vs {window.ClientSize}");
        }

        window.Close();
    }

    [AvaloniaFact]
    public void RightPanelKeepsItsWidthWhenTheWindowIsWide()
    {
        using var temp = new TempProfile();
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));

        var right = Layout.RightPanel(window);
        var initial = right.Bounds.Width;
        window.Width = 1100;
        Headless.Pump(() => window.Bounds.Width >= 1099);
        var wider = right.Bounds.Width;
        Assert.True(Math.Abs(initial - wider) < 1,
            $"right panel width changed from {initial} to {wider} when the window grew");
        Assert.True(wider > 0);
        window.Close();
    }
}
