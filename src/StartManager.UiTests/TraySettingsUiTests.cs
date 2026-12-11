using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// Stage 1 of the tray: the «Общие» page offers the original's three hiding checkboxes and «Свернуть в трэй» after a launch,
// and «Применить» writes them to the profile. The tray icon itself is created by the main window (a later stage).
public sealed class TraySettingsUiTests
{
    [AvaloniaFact]
    public void TraySettingsAreOfferedAndSavedThroughTheSettingsWindow()
    {
        using var temp = new TempProfile();
        var library = new LibraryStore(temp.SettingsPath).Load();
        Library? written = null;
        var window = new SettingsWindow(library, temp.SettingsPath, "general",
            (_, _, _) => Task.FromResult<(Library Library, V8iStore? Source)>((library, null)),
            (draft, _, _) => { written = draft; return Task.FromResult<(Library Library, string? Warning)>((draft, null)); });
        window.Show();
        Headless.Pump(() => window.IsVisible && window.Bounds.Width > 0);

        var afterLaunch = Headless.Field<ComboBox>(window, "afterLaunch");
        Assert.Equal(["Свернуть в панель задач", "Свернуть в трэй", "Закрыть БазоНавигатор", "Ничего не делать"],
            afterLaunch.ItemsSource!.Cast<string>());
        Assert.Equal(3, afterLaunch.SelectedIndex); // «Ничего не делать»: the default profile
        var hideOnClose = Headless.Field<CheckBox>(window, "hideOnClose");
        var hideOnMinimize = Headless.Field<CheckBox>(window, "hideOnMinimize");
        var hideOnEscape = Headless.Field<CheckBox>(window, "hideOnEscape");
        Assert.False(hideOnClose.IsChecked == true);
        Assert.False(hideOnMinimize.IsChecked == true);
        Assert.False(hideOnEscape.IsChecked == true);

        afterLaunch.SelectedIndex = 1;
        hideOnClose.IsChecked = true;
        hideOnMinimize.IsChecked = true;
        hideOnEscape.IsChecked = true;
        Headless.Pump(() => true);

        var apply = window.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == "Применить");
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Headless.Pump(() => Headless.Field<TextBlock>(window, "message").Text == "Настройки сохранены.");

        Assert.NotNull(written);
        Assert.Equal(AfterLaunchAction.Tray, written!.AfterLaunch);
        Assert.True(written.HideToTrayOnClose);
        Assert.True(written.HideToTrayOnMinimize);
        Assert.True(written.HideToTrayOnEscape);
        // The rebuilt page shows the saved state, not the state before «Применить».
        Assert.Equal(1, Headless.Field<ComboBox>(window, "afterLaunch").SelectedIndex);
        Assert.True(Headless.Field<CheckBox>(window, "hideOnClose").IsChecked == true);

        window.Close();
    }

    // Stage 3: without the icon the checkboxes cannot work; the group says so instead of promising a hiding that will not happen.
    [AvaloniaFact]
    public void TheHidingGroupSaysThatTheIconIsMissing()
    {
        using var temp = new TempProfile();
        var library = new LibraryStore(temp.SettingsPath).Load();
        SettingsWindow Open(bool trayAvailable)
        {
            var window = new SettingsWindow(library, temp.SettingsPath, "general",
                (_, _, _) => Task.FromResult<(Library Library, V8iStore? Source)>((library, null)),
                (draft, _, _) => Task.FromResult<(Library Library, string? Warning)>((draft, null)), trayAvailable);
            window.Show();
            Headless.Pump(() => window.IsVisible && window.Bounds.Width > 0);
            return window;
        }
        static bool SaysTheIconIsMissing(SettingsWindow window) => window.GetVisualDescendants().OfType<TextBlock>()
            .Any(x => x.Text?.Contains("не будет скрываться в трэй", StringComparison.Ordinal) == true);

        var withIcon = Open(trayAvailable: true);
        Assert.False(SaysTheIconIsMissing(withIcon));
        withIcon.Close();

        var withoutIcon = Open(trayAvailable: false);
        Assert.True(SaysTheIconIsMissing(withoutIcon));
        withoutIcon.Close();
    }
}
