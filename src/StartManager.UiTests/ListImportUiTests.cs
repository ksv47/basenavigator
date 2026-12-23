using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace StartManager.UiTests;

// «Сервис → Список информационных баз ▸ → Загрузить список информационных баз из файла…»: the command is in the menu
// after saving a copy and is available only while the list can be changed.
public sealed class ListImportUiTests
{
    private const string LoadLabel = "Загрузить список информационных баз из файла…";

    private static MenuItem ListMenu(MainWindow window)
    {
        var method = typeof(MainWindow).GetMethod("ListMenu", BindingFlags.NonPublic | BindingFlags.Instance)!;
        return Assert.IsType<MenuItem>(method.Invoke(window, null));
    }

    private static MenuItem Item(MainWindow window, string label) =>
        ListMenu(window).ItemsSource!.OfType<MenuItem>().First(x => AutomationProperties.GetName(x) == label);

    private static void Close(MainWindow window)
    {
        window.Close();
        Headless.Pump(() => true);
    }

    [AvaloniaFact]
    public void LoadFromFileStandsAfterSaveAndIsEnabledOnAWritableList()
    {
        using var temp = new TempProfile();
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        try
        {
            var items = ListMenu(window).ItemsSource!.OfType<Control>().ToList();
            var save = items.OfType<MenuItem>().First(x => (AutomationProperties.GetName(x) ?? "").StartsWith("Сохранить список", StringComparison.Ordinal));
            var load = items.OfType<MenuItem>().First(x => AutomationProperties.GetName(x) == LoadLabel);
            Assert.True(load.IsEnabled);
            Assert.True(items.IndexOf(load) > items.IndexOf(save));
            Assert.IsType<Separator>(items[items.IndexOf(load) + 1]);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void LoadFromFileIsDisabledForAReadOnlyList()
    {
        // root writes whatever the permissions say: the refusal cannot be shown under it.
        if (!OperatingSystem.IsWindows() && Environment.UserName == "root") return;
        using var temp = new TempProfile();
        File.SetAttributes(temp.ListPath, FileAttributes.ReadOnly);
        try
        {
            var window = new MainWindow(temp.SettingsPath);
            window.Show();
            Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
            try { Assert.False(Item(window, LoadLabel).IsEnabled); }
            finally { Close(window); }
        }
        finally { File.SetAttributes(temp.ListPath, FileAttributes.Normal); }
    }
}
