using System.Text;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// The own launch keys of v8keys.smc appear in the catalog of «Параметры запуска» beside the built-in keys; a built-in key
// wins a duplicate of the same name.
public sealed class AdminListsUiTests
{
    private static Button ButtonNamed(Window window, string name) =>
        window.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetName(x) == name);

    private static TextBox BoxNamed(Window window, string name) =>
        window.GetVisualDescendants().OfType<TextBox>().Single(x => AutomationProperties.GetName(x) == name);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static string NewFolder(string prefix)
    {
        var folder = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    [AvaloniaFact]
    public void LaunchParametersCatalogAddsOwnKeysFromV8keysAndKeepsBuiltInDuplicates()
    {
        var folder = NewFolder("bn-ui-keys-");
        try
        {
            var path = Path.Combine(folder, "v8keys.smc");
            File.WriteAllText(path, "/Demo=Демо-параметр\r\n/Debug=Своё описание\r\n", new UTF8Encoding(true));
            var window = new LaunchParametersWindow(new BaseEntry { Name = "Nordwind" }, false, UiTypography.Default, editString: true, keysFile: path);
            window.Show();
            Headless.Pump(() => window.IsVisible);
            try
            {
                var keys = window.GetVisualDescendants().OfType<ListBox>().Single(x => AutomationProperties.GetName(x) == "Справочник параметров запуска");
                var catalog = keys.ItemsSource!.Cast<LaunchParameters.Parameter>().ToList();
                Assert.Contains(catalog, x => x.Key == "/Demo" && x.Description == "Демо-параметр");
                Assert.Equal("Запустить клиент в режиме отладки", catalog.Single(x => x.Key == "/Debug").Description);
                Assert.DoesNotContain(catalog, x => x.Description == "Своё описание");
            }
            finally { window.Close(); Headless.Pump(() => true); }
        }
        finally { Directory.Delete(folder, true); }
    }

    // A UTF-8 BOM followed by an invalid byte used to throw out of the constructor and block the window.
    [AvaloniaFact]
    public void LaunchParametersCatalogStaysUsableWithDamagedUtf8BomKeysFile()
    {
        var folder = NewFolder("bn-ui-keys-bad-");
        try
        {
            var path = Path.Combine(folder, "v8keys.smc");
            File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, 0xC3, 0x28, 0x2F, 0x41, 0x3D, 0x42]);
            var window = new LaunchParametersWindow(new BaseEntry { Name = "Nordwind" }, false, UiTypography.Default, editString: true, keysFile: path);
            window.Show();
            Headless.Pump(() => window.IsVisible);
            try
            {
                var keys = window.GetVisualDescendants().OfType<ListBox>().Single(x => AutomationProperties.GetName(x) == "Справочник параметров запуска");
                var catalog = keys.ItemsSource!.Cast<LaunchParameters.Parameter>().ToList();
                Assert.Contains(catalog, x => x.Key == "/Debug");
                Assert.DoesNotContain(catalog, x => x.Key == "/A");
            }
            finally { window.Close(); Headless.Pump(() => true); }
        }
        finally { Directory.Delete(folder, true); }
    }

    // Save and Close take the text from the fields of the selected row; unchanged Save keeps the file byte for byte.
    [AvaloniaFact]
    public void LaunchKeysWindowSavesEditedFieldsAndKeepsUnchangedFile()
    {
        var folder = NewFolder("bn-ui-launchkeys-");
        try
        {
            var path = Path.Combine(folder, "v8keys.smc");
            File.WriteAllText(path, "; comment\r\n/A=Alpha\r\n/B=Beta\r\nbroken\r\n", new UTF8Encoding(true));
            var before = File.ReadAllBytes(path);
            var store = new LaunchKeysStore(path);
            var window = new LaunchKeysWindow(UiTypography.Default, path, store, store.Load());
            window.Show();
            Headless.Pump(() => window.IsVisible);
            try
            {
                Click(ButtonNamed(window, "Сохранить"));
                Assert.Equal(before, File.ReadAllBytes(path));
                Assert.Contains("Изменений нет", Headless.Field<TextBlock>(window, "message").Text);

                BoxNamed(window, "Параметр").Text = "/A2";
                BoxNamed(window, "Описание параметра").Text = "Новое";
                Click(ButtonNamed(window, "Сохранить"));
                var text = File.ReadAllText(path, Encoding.UTF8);
                Assert.Contains("/A2=Новое\r\n", text);
                Assert.Contains("/B=Beta\r\n", text);
                Assert.Contains("Сохранено", Headless.Field<TextBlock>(window, "message").Text);
                Assert.Equal(["/A2 — Новое", "/B — Beta"], Headless.Field<ListBox>(window, "list").ItemsSource!.Cast<string>());
                window.Close();
                Headless.Pump(() => !window.IsVisible);
            }
            finally { if (window.IsVisible) window.Close(); }
        }
        finally { Directory.Delete(folder, true); }
    }

    // Moving to another row keeps the edits of the row shown before it instead of wiping the fields.
    [AvaloniaFact]
    public void LaunchKeysWindowKeepsFieldEditsWhenSwitchingRows()
    {
        var folder = NewFolder("bn-ui-launchkeys-switch-");
        try
        {
            var path = Path.Combine(folder, "v8keys.smc");
            File.WriteAllText(path, "/A=Alpha\r\n/B=Beta\r\n", new UTF8Encoding(true));
            var store = new LaunchKeysStore(path);
            var window = new LaunchKeysWindow(UiTypography.Default, path, store, store.Load());
            window.Show();
            Headless.Pump(() => window.IsVisible);
            try
            {
                var description = BoxNamed(window, "Описание параметра");
                description.Text = "Changed";
                Headless.Field<ListBox>(window, "list").SelectedIndex = 1;
                Assert.Equal("/B", BoxNamed(window, "Параметр").Text);
                Assert.Equal("Beta", description.Text);
                Assert.Equal(["/A — Changed", "/B — Beta"], Headless.Field<ListBox>(window, "list").ItemsSource!.Cast<string>());
                Headless.Field<ListBox>(window, "list").SelectedIndex = 0;
                Assert.Equal("Changed", description.Text);
                window.Close();
                Headless.Pump(() => !window.IsVisible);
                Assert.Contains("/A=Changed\r\n", File.ReadAllText(path, Encoding.UTF8));
            }
            finally { if (window.IsVisible) window.Close(); }
        }
        finally { Directory.Delete(folder, true); }
    }

    // An external change makes saving impossible: the window stays open with an explicit way to close without saving.
    [AvaloniaFact]
    public void LaunchKeysWindowCanBeClosedWithoutSavingAfterConflict()
    {
        var folder = NewFolder("bn-ui-launchkeys-conflict-");
        try
        {
            var path = Path.Combine(folder, "v8keys.smc");
            File.WriteAllText(path, "/A=Alpha\r\n", new UTF8Encoding(true));
            var store = new LaunchKeysStore(path);
            var window = new LaunchKeysWindow(UiTypography.Default, path, store, store.Load());
            window.Show();
            Headless.Pump(() => window.IsVisible);
            try
            {
                BoxNamed(window, "Параметр").Text = "/A2";
                File.WriteAllText(path, "/Other=Чужое\r\n", new UTF8Encoding(true));
                Click(ButtonNamed(window, "Сохранить"));
                Assert.True(window.IsVisible);
                var discard = ButtonNamed(window, "Закрыть без сохранения");
                Assert.True(discard.IsVisible);
                Assert.Contains("Закрыть без сохранения", Headless.Field<TextBlock>(window, "message").Text);
                // Add/Edit/Remove must not hide the unrecoverable error and its discard hint.
                BoxNamed(window, "Параметр").Text = "/New";
                BoxNamed(window, "Описание параметра").Text = "Новое";
                Click(ButtonNamed(window, "Добавить"));
                Assert.Contains("Закрыть без сохранения", Headless.Field<TextBlock>(window, "message").Text);
                Assert.True(discard.IsVisible);
                Click(ButtonNamed(window, "Закрыть"));
                Assert.True(window.IsVisible);
                Assert.Equal("/Other=Чужое\r\n", File.ReadAllText(path, Encoding.UTF8));
                Click(discard);
                Headless.Pump(() => !window.IsVisible);
            }
            finally { if (window.IsVisible) window.Close(); }
        }
        finally { Directory.Delete(folder, true); }
    }

    [AvaloniaFact]
    public void ConfigurationListWindowSavesEditedFields()
    {
        var folder = NewFolder("bn-ui-configs-");
        try
        {
            var path = Path.Combine(folder, "Updates", "v8updates.lst");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "[demo]\r\nDescr=Старое\r\nConfigName=Demo\r\nCustom=keep\r\n", new UTF8Encoding(true));
            var store = new ConfigurationReferencesStore(path);
            var window = new ConfigurationListWindow(UiTypography.Default, path, store, store.Load());
            window.Show();
            Headless.Pump(() => window.IsVisible);
            try
            {
                BoxNamed(window, "Наименование конфигурации").Text = "Новое";
                Click(ButtonNamed(window, "Сохранить"));
                Assert.Equal(["Новое — Demo"], Headless.Field<ListBox>(window, "list").ItemsSource!.Cast<string>());
                window.Close();
                Headless.Pump(() => !window.IsVisible);
                var text = File.ReadAllText(path, Encoding.UTF8);
                Assert.Contains("Descr=Новое", text);
                Assert.Contains("Custom=keep", text);
            }
            finally { if (window.IsVisible) window.Close(); }
        }
        finally { Directory.Delete(folder, true); }
    }

    // The section ID is not editable: a loaded section with an invalid ID stops saving, but not closing without saving.
    [AvaloniaFact]
    public void ConfigurationListWindowWithInvalidSectionIdCanBeClosedWithoutSaving()
    {
        var folder = NewFolder("bn-ui-configs-id-");
        try
        {
            var path = Path.Combine(folder, "Updates", "v8updates.lst");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "[ ]\r\nDescr=Bad\r\n", new UTF8Encoding(true));
            var before = File.ReadAllBytes(path);
            var store = new ConfigurationReferencesStore(path);
            var window = new ConfigurationListWindow(UiTypography.Default, path, store, store.Load());
            window.Show();
            Headless.Pump(() => window.IsVisible);
            try
            {
                BoxNamed(window, "Наименование конфигурации").Text = "Новое";
                Click(ButtonNamed(window, "Сохранить"));
                Assert.True(window.IsVisible);
                Assert.Equal(before, File.ReadAllBytes(path));
                var discard = ButtonNamed(window, "Закрыть без сохранения");
                Assert.True(discard.IsVisible);
                Click(ButtonNamed(window, "Добавить"));
                Assert.Contains("Закрыть без сохранения", Headless.Field<TextBlock>(window, "message").Text);
                Assert.True(discard.IsVisible);
                Click(ButtonNamed(window, "Закрыть"));
                Assert.True(window.IsVisible);
                Click(discard);
                Headless.Pump(() => !window.IsVisible);
                Assert.Equal(before, File.ReadAllBytes(path));
            }
            finally { if (window.IsVisible) window.Close(); }
        }
        finally { Directory.Delete(folder, true); }
    }
}
