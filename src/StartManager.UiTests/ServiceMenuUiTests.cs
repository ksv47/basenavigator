using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// «Сервис → Открыть служебный файл» and «Сервис → Каталог шаблонов конфигураций»: the submenu entries come from
// StartConfigs() and TemplateCatalog.Roots(); the folders and files are opened by the commands of the main window.
public sealed class ServiceMenuUiTests
{
    [AvaloniaFact]
    public void ServiceFilesMenuListsFilesWithTheirLabelsAndOpensTheChosenOne()
    {
        var opened = new List<string>();
        var files = new[]
        {
            new StartConfigFile("1CEStart.cfg (Roaming)", "/temp/roaming.cfg"),
            new StartConfigFile("1CEStart.cfg (ProgramData)", "/temp/programdata.cfg")
        };
        var menu = MainWindow.BuildServiceFilesMenu(files, opened.Add);
        Assert.Equal("Открыть служебный файл", AutomationProperties.GetName(menu));
        Assert.True(menu.IsEnabled);
        var items = menu.ItemsSource!.OfType<MenuItem>().ToList();
        Assert.Equal(["1CEStart.cfg (Roaming)", "1CEStart.cfg (ProgramData)"], items.Select(AutomationProperties.GetName));
        Assert.Equal(files.Select(x => x.Path), items.Select(x => (string)ToolTip.GetTip(x)!));
        items[0].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, items[0]));
        Assert.Equal(["/temp/roaming.cfg"], opened);
    }

    [AvaloniaFact]
    public void ServiceFilesMenuIsDisabledWithoutFiles()
    {
        var menu = MainWindow.BuildServiceFilesMenu([], _ => { });
        Assert.False(menu.IsEnabled);
        Assert.Empty(menu.ItemsSource!.OfType<MenuItem>());
        Assert.Equal("Файлы 1CEStart.cfg не найдены.", ToolTip.GetTip(menu));
    }

    [AvaloniaFact]
    public void TemplateFoldersMenuNumbersCatalogsAndOpensTheChosenFolder()
    {
        var opened = new List<string>();
        var roots = new[] { @"C:\templates", @"C:\ProgramData\tmplts" };
        var menu = MainWindow.BuildTemplateFoldersMenu(roots, opened.Add);
        Assert.Equal("Каталог шаблонов конфигураций", AutomationProperties.GetName(menu));
        Assert.True(menu.IsEnabled);
        var items = menu.ItemsSource!.OfType<MenuItem>().ToList();
        Assert.Equal([@"1: C:\templates", @"2: C:\ProgramData\tmplts"], items.Select(AutomationProperties.GetName));
        Assert.Equal(roots, items.Select(x => (string)ToolTip.GetTip(x)!));
        items[1].RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, items[1]));
        Assert.Equal([@"C:\ProgramData\tmplts"], opened);
    }

    [AvaloniaFact]
    public void TemplateFoldersMenuIsDisabledWithoutCatalogs()
    {
        var menu = MainWindow.BuildTemplateFoldersMenu([], _ => { });
        Assert.False(menu.IsEnabled);
        Assert.Empty(menu.ItemsSource!.OfType<MenuItem>());
        Assert.Equal("Каталоги шаблонов не заданы.", ToolTip.GetTip(menu));
    }
}
