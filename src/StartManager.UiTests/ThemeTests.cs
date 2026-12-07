using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Xunit;

namespace StartManager.UiTests;

public sealed class ThemeTests
{
    [AvaloniaFact]
    public void ThemeSwitchUpdatesPaletteAndKeepsTheRightPanelInside()
    {
        using var temp = new TempProfile(font22: true);
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));

        var light = UiColors.Surface.Color;
        try
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
            Headless.Pump(() => UiColors.Surface.Color != light);
            Assert.NotEqual(light, UiColors.Surface.Color);

            var right = Layout.RightPanel(window);
            var panel = Layout.InWindow(right, window);
            Assert.True(right.IsVisible);
            Assert.True(panel.Right <= window.ClientSize.Width + 0.5,
                $"right panel is clipped after the theme switch: {panel} vs {window.ClientSize}");
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
            Headless.Pump(() => UiColors.Surface.Color == light);
            window.Close();
        }
    }
}
