using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

public sealed class AutostartSettingsUiTests
{
    private sealed class FakeAutostart : IAutostartRegistration
    {
        public AutostartStatus State = AutostartStatus.Off();
        public AutostartStatus EnableResult = AutostartStatus.On("test");
        public AutostartStatus DisableResult = AutostartStatus.Off();
        public List<string> Calls = [];

        public AutostartStatus Read() => State;

        public AutostartStatus Enable(string executable, string settingsPath, bool minimized)
        {
            Calls.Add("enable:" + minimized + ":" + settingsPath);
            State = EnableResult;
            return State;
        }

        public AutostartStatus Disable()
        {
            Calls.Add("disable");
            State = DisableResult;
            return State;
        }
    }

    private static SettingsWindow Open(TempProfile temp, Library library, IAutostartRegistration? autostart,
        Action<Library>? written = null)
    {
        var window = new SettingsWindow(library, temp.SettingsPath, "general",
            (_, _, _) => Task.FromResult<(Library Library, V8iStore? Source)>((library, null)),
            (draft, _, _) => { written?.Invoke(draft); return Task.FromResult<(Library Library, string? Warning)>((draft, null)); },
            autostart: autostart);
        window.Show();
        Headless.Pump(() => window.IsVisible && window.Bounds.Width > 0);
        return window;
    }

    private static void Apply(SettingsWindow window)
    {
        var apply = window.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == "Применить");
        apply.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Headless.Pump(() => Headless.Field<TextBlock>(window, "message").Text is { Length: > 0 });
    }

    [AvaloniaFact]
    public void WithoutARegistrationTheCheckboxIsDisabledAndExplained()
    {
        using var temp = new TempProfile();
        var library = new LibraryStore(temp.SettingsPath).Load();
        var window = Open(temp, library, null);
        Assert.False(Headless.Field<CheckBox>(window, "autoStart").IsEnabled);
        Assert.False(Headless.Field<CheckBox>(window, "autoStartMinimize").IsEnabled);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text?.Contains("Автозапуск на этой системе недоступен", StringComparison.Ordinal) == true);
        window.Close();
    }

    [AvaloniaFact]
    public void AutostartIsOfferedNestedAndSaved()
    {
        using var temp = new TempProfile();
        var library = new LibraryStore(temp.SettingsPath).Load();
        var fake = new FakeAutostart();
        Library? written = null;
        var window = Open(temp, library, fake, value => written = value);

        var autoStart = Headless.Field<CheckBox>(window, "autoStart");
        var minimize = Headless.Field<CheckBox>(window, "autoStartMinimize");
        Assert.False(autoStart.IsChecked == true);
        Assert.False(minimize.IsChecked == true);
        Assert.False(minimize.IsEnabled);

        autoStart.IsChecked = true;
        Headless.Pump(() => minimize.IsEnabled);
        minimize.IsChecked = true;
        Headless.Pump(() => true);

        var monitor = Headless.Field<ComboBox>(window, "monitorChoice");
        Assert.Equal("Автоопределение", monitor.ItemsSource!.Cast<string>().First());
        if (monitor.ItemCount > 1) monitor.SelectedIndex = 1;
        Headless.Pump(() => true);

        Apply(window);

        Assert.NotNull(written);
        Assert.True(written!.AutoStartMinimized);
        Assert.Contains(fake.Calls, call => call.StartsWith("enable:True:", StringComparison.Ordinal));
        Assert.Equal(AutostartKind.On, fake.State.Kind);
        // The rebuilt page reads the state that is now in the system.
        Assert.True(Headless.Field<CheckBox>(window, "autoStart").IsChecked == true);
        Assert.True(Headless.Field<CheckBox>(window, "autoStartMinimize").IsChecked == true);
        Assert.True(Headless.Field<CheckBox>(window, "autoStartMinimize").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void AForeignEntryIsExplainedAndNeverTouched()
    {
        using var temp = new TempProfile();
        var library = new LibraryStore(temp.SettingsPath).Load();
        var fake = new FakeAutostart
        {
            State = AutostartStatus.Foreign("other", "Запись автозапуска сделана не БазоНавигатором."),
            EnableResult = AutostartStatus.Foreign("other", "Запись автозапуска сделана не БазоНавигатором."),
        };
        var window = Open(temp, library, fake);

        Assert.False(Headless.Field<CheckBox>(window, "autoStart").IsChecked == true);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text?.Contains("не БазоНавигатором", StringComparison.Ordinal) == true);
        Apply(window);
        Assert.DoesNotContain("disable", fake.Calls);

        Headless.Field<CheckBox>(window, "autoStart").IsChecked = true;
        Headless.Pump(() => true);
        Apply(window);
        Assert.Contains(fake.Calls, call => call.StartsWith("enable:", StringComparison.Ordinal));
        Assert.Equal(AutostartKind.Foreign, fake.State.Kind);
        Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text?.Contains("не БазоНавигатором", StringComparison.Ordinal) == true);
        window.Close();
    }

    [AvaloniaFact]
    public void ADisconnectedMonitorStaysAndDoesNotMarkThePageDirty()
    {
        using var temp = new TempProfile();
        var saved = new MonitorChoice { Name = "NO-SUCH-MONITOR", X = 5000, Y = 5000, Width = 800, Height = 600 };
        var library = new LibraryStore(temp.SettingsPath).Load();
        new LibraryStore(temp.SettingsPath).Save(library with { Monitor = saved });
        library = new LibraryStore(temp.SettingsPath).Load();

        Library? written = null;
        var window = Open(temp, library, new FakeAutostart(), value => written = value);
        Assert.True(string.IsNullOrEmpty(Headless.Field<TextBlock>(window, "message").Text));
        var monitor = Headless.Field<ComboBox>(window, "monitorChoice");
        Assert.Contains("не подключён", (string)monitor.SelectedItem!);
        Apply(window);
        Assert.Equal(saved, written!.Monitor);
        window.Close();
    }

    [AvaloniaFact]
    public void TheMonitorOfAConnectedScreenIsSaved()
    {
        using var temp = new TempProfile();
        var library = new LibraryStore(temp.SettingsPath).Load();
        Library? written = null;
        var window = Open(temp, library, new FakeAutostart(), value => written = value);
        var screens = MonitorScreens.All(window.Screens);
        Assert.NotEmpty(screens);
        var monitor = Headless.Field<ComboBox>(window, "monitorChoice");
        Assert.Equal(screens.Count + 1, monitor.ItemCount);
        monitor.SelectedIndex = 1;
        Headless.Pump(() => true);
        Apply(window);
        Assert.Equal(screens[0], written!.Monitor);
        window.Close();
    }
}
