using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace StartManager.UiTests;

public sealed class SmokeTests
{
    [AvaloniaFact]
    public void MainWindowCanBeCreatedWithTemporaryProfile()
    {
        using var temp = new TempProfile();
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        Assert.True(window.IsVisible);
        var bases = Headless.Field<ListBox>(window, "bases");
        Assert.NotEmpty(bases.ItemsSource?.Cast<object>() ?? []);
        window.Close();
    }
}
