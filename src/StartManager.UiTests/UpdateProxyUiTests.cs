using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// Issue #8: the page «Прокси» of the settings.
public sealed class UpdateProxyUiTests
{
    private static void Read(SettingsWindow window) => Headless.Pump(() => Headless.Field<Task>(window, "proxyPasswordRead").IsCompleted);

    private static SettingsWindow Open(TempProfile temp, bool wait = true)
    {
        var store = new LibraryStore(temp.SettingsPath);
        var library = store.Load();
        var window = new SettingsWindow(library, temp.SettingsPath, "proxy",
            (_, _, _) => Task.FromResult<(Library Library, V8iStore? Source)>((library, null)),
            (draft, _, _) => { store.Save(draft); return Task.FromResult<(Library Library, string? Warning)>((draft, null)); });
        window.Show();
        Headless.Pump(() => window.IsVisible && window.Bounds.Width > 0);
        if (wait) Read(window);
        return window;
    }

    private static TextBox Box(SettingsWindow window, string field) => Headless.Field<TextBox>(window, field);
    private static RadioButton Way(SettingsWindow window, string field) => Headless.Field<RadioButton>(window, field);

    // TextChanged of a TextBox comes later, through the dispatcher.
    private static string Apply(SettingsWindow window)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == "Применить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Headless.Pump(() => !Headless.Field<bool>(window, "busy"));
        Read(window);
        return Headless.Field<TextBlock>(window, "message").Text ?? "";
    }

    [AvaloniaFact]
    public void TheManualProxyIsSavedAndItsPasswordGoesToTheVault()
    {
        using var temp = new TempProfile();
        var window = Open(temp);
        try
        {
            Assert.True(Way(window, "proxySystem").IsChecked);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), x => x.Text == "ПРОКСИ");
            Assert.False(Box(window, "proxyServer").IsEffectivelyEnabled);
            Way(window, "proxyManual").IsChecked = true;
            Headless.Pump(() => Box(window, "proxyServer").IsEffectivelyEnabled);
            // An incomplete proxy is not saved.
            Assert.Contains("укажите адрес и порт", Apply(window));
            Assert.Equal(UpdateProxyMode.System, new LibraryStore(temp.SettingsPath).Load().UpdateProxy.Mode);

            Box(window, "proxyServer").Text = "proxy.example"; Box(window, "proxyPort").Text = "3128";
            Box(window, "proxyPassword").Text = "secret-1";
            Assert.Contains("укажите пользователя", Apply(window));
            Box(window, "proxyUser").Text = "ivan";
            Assert.Equal("secret-1", Box(window, "proxyPassword").Text);
            Assert.Equal("Настройки сохранены.", Apply(window));
            var saved = new LibraryStore(temp.SettingsPath).Load().UpdateProxy;
            Assert.Equal((UpdateProxyMode.Manual, "proxy.example", "3128", "ivan"), (saved.Mode, saved.Server, saved.Port, saved.User));
            Assert.DoesNotContain("secret-1", File.ReadAllText(temp.SettingsPath));
            Assert.Equal("secret-1", UpdateProxy.SavedPassword(saved, temp.SettingsPath));

            // The rebuilt page has the password hidden; another setting saved later leaves it.
            Assert.Equal("secret-1", Box(window, "proxyPassword").Text);
            Assert.NotEqual('\0', Box(window, "proxyPassword").PasswordChar);
            Way(window, "proxyNone").IsChecked = true;
            Assert.Equal("Настройки сохранены.", Apply(window));
            Assert.Equal("secret-1", UpdateProxy.SavedPassword(saved, temp.SettingsPath));
        }
        finally { window.Close(); }
    }

    // A password saved for one proxy is not offered to another.
    [AvaloniaFact]
    public void AnotherServerNeedsItsPasswordAgain()
    {
        using var temp = new TempProfile();
        var settings = new UpdateProxySettings { Mode = UpdateProxyMode.Manual, Server = "proxy.example", Port = "3128", User = "ivan" };
        var store = new LibraryStore(temp.SettingsPath);
        store.Save(store.Load() with { UpdateProxy = settings });
        UpdateProxy.SavePassword(settings, temp.SettingsPath, "secret-1");
        var window = Open(temp);
        try
        {
            Assert.Equal("secret-1", Box(window, "proxyPassword").Text);
            Box(window, "proxyServer").Text = "other.example";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal("", Box(window, "proxyPassword").Text ?? "");
            Assert.Equal("Настройки сохранены.", Apply(window));
            var saved = new LibraryStore(temp.SettingsPath).Load().UpdateProxy;
            Assert.Null(UpdateProxy.SavedPassword(saved, temp.SettingsPath));
            Assert.Null(UpdateProxy.SavedPassword(settings, temp.SettingsPath));
        }
        finally { window.Close(); }
    }

    // The folder of the settings answers slowly: the window opens and works, and what was typed meanwhile is not lost.
    [AvaloniaFact]
    public void ASlowVaultDoesNotHoldTheWindow()
    {
        using var temp = new TempProfile();
        var settings = new UpdateProxySettings { Mode = UpdateProxyMode.Manual, Server = "proxy.example", Port = "3128", User = "ivan" };
        var store = new LibraryStore(temp.SettingsPath);
        store.Save(store.Load() with { UpdateProxy = settings });
        UpdateProxy.SavePassword(settings, temp.SettingsPath, "secret-1");
        using var gate = new ManualResetEventSlim();
        var ui = Environment.CurrentManagedThreadId; var onUi = false;
        SettingsWindow.BeforeProxyVault = () => { onUi |= Environment.CurrentManagedThreadId == ui; if (!onUi) gate.Wait(TimeSpan.FromSeconds(20)); };
        SettingsWindow? window = null;
        try
        {
            window = Open(temp, wait: false);
            Assert.False(Headless.Field<Task>(window, "proxyPasswordRead").IsCompleted);
            Assert.Equal("", Box(window, "proxyPassword").Text ?? "");
            gate.Set(); Read(window);
            Assert.Equal("secret-1", Box(window, "proxyPassword").Text);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            // The password that appeared is not a change of the user.
            Assert.Equal("", Headless.Field<TextBlock>(window, "message").Text ?? "");

            gate.Reset();
            Box(window, "proxyPassword").Text = "secret-2";
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == "Применить").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Headless.Pump(() => new LibraryStore(temp.SettingsPath).Load().UpdateProxy.Mode == UpdateProxyMode.Manual);
            Assert.True(Headless.Field<bool>(window, "busy"));
            gate.Set();
            Headless.Pump(() => !Headless.Field<bool>(window, "busy")); Read(window);
            Assert.Equal("secret-2", UpdateProxy.SavedPassword(settings, temp.SettingsPath));
            Assert.False(onUi);
        }
        finally { gate.Set(); SettingsWindow.BeforeProxyVault = null; window?.Close(); }
    }

    // The password is typed and removed again before the saved one is read: the removal counts.
    [AvaloniaFact]
    public void APasswordClearedDuringTheReadIsRemoved()
    {
        using var temp = new TempProfile();
        var settings = new UpdateProxySettings { Mode = UpdateProxyMode.Manual, Server = "proxy.example", Port = "3128", User = "ivan" };
        var store = new LibraryStore(temp.SettingsPath);
        store.Save(store.Load() with { UpdateProxy = settings });
        UpdateProxy.SavePassword(settings, temp.SettingsPath, "secret-1");
        using var gate = new ManualResetEventSlim();
        SettingsWindow.BeforeProxyVault = () => gate.Wait(TimeSpan.FromSeconds(20));
        SettingsWindow? window = null;
        try
        {
            window = Open(temp, wait: false);
            Box(window, "proxyPassword").Text = "x"; Box(window, "proxyPassword").Text = "";
            gate.Set(); Read(window);
            Assert.Equal("", Box(window, "proxyPassword").Text ?? "");
            Assert.Equal("Настройки сохранены.", Apply(window));
            Assert.Null(UpdateProxy.SavedPassword(settings, temp.SettingsPath));
        }
        finally { gate.Set(); SettingsWindow.BeforeProxyVault = null; window?.Close(); }
    }

    // A vault without its key: the page opens, other settings are saved and the vault is not touched.
    [AvaloniaFact]
    public void AnUnreadablePasswordDoesNotStopTheSettings()
    {
        using var temp = new TempProfile();
        var settings = new UpdateProxySettings { Mode = UpdateProxyMode.Manual, Server = "proxy.example", Port = "3128", User = "ivan" };
        var store = new LibraryStore(temp.SettingsPath);
        store.Save(store.Load() with { UpdateProxy = settings });
        UpdateProxy.SavePassword(settings, temp.SettingsPath, "secret-1");
        var vault = new PasswordVault(temp.SettingsPath);
        File.Delete(vault.KeyPath);
        var before = File.ReadAllText(vault.PathName);
        var window = Open(temp);
        try
        {
            Assert.Contains("не читается", Box(window, "proxyPassword").PlaceholderText);
            Assert.Equal("Настройки сохранены.", Apply(window));
            Assert.Equal(before, File.ReadAllText(vault.PathName));
            Box(window, "proxyPassword").Text = "secret-2";
            Assert.Contains("пароль прокси — нет", Apply(window));
            Assert.Equal(before, File.ReadAllText(vault.PathName));
        }
        finally { window.Close(); }
    }
}
