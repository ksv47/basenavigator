using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using StartManager.Core;

namespace StartManager;

public sealed partial class MainWindow
{
    private bool killingProcesses;
    private bool checkingDatabase;
    private bool reRegisteringCom;

    // The original's «Сервис» menu under the arrow of the list heading.
    private void ShowServiceMenu(Control anchor)
    {
        var menu = ClassicMenu("Сервис");
        var kill = new MenuItem { Header = MenuHeader("Завершение процессов «1С:Предприятие 8»…"), Classes = { "scaled" }, IsEnabled = !killingProcesses };
        AutomationProperties.SetName(kill, "Завершение процессов «1С:Предприятие 8»");
        kill.Click += (_, _) => KillClientProcesses();
        // The original's order: the list, finding a base in it, then the search on the computer and ending the processes.
        var searchBases = new MenuItem { Header = MenuHeader("Поиск информационных баз на компьютере…"), Classes = { "scaled" }, IsEnabled = !loadFailed && !reading && ReadOnlyList is null };
        AutomationProperties.SetName(searchBases, "Поиск информационных баз на компьютере");
        searchBases.Click += (_, _) => SearchBasesOnComputer();
        // As the original: the folders of 1C, the list, finding a base, the installed versions, the search, ending the processes.
        MenuItem Plain(string label, System.Action action)
        {
            var item = new MenuItem { Header = MenuHeader(label), Classes = { "scaled" } };
            AutomationProperties.SetName(item, label.TrimEnd('…')); item.Click += (_, _) => action(); return item;
        }
        var roots = BaseCacheRoots.Current;
        // The original's «Восстановить версию» (actAppRollback) of the system menu; without its Ctrl+Alt+B (the user's choice 15.10).
        var restore = Plain("Восстановить версию…", ShowRestoreVersion);
        restore.IsEnabled = !restoringVersion;
        var checkDatabase = Plain("Запустить проверку физической целостности файла БД", CheckDatabaseIntegrity);
        checkDatabase.IsEnabled = !loadFailed && !reading;
        var items = new List<Control> { AdminMenu(), new Separator() };
        // The original's actCOMReinit: Windows only, administrator rights (UAC is asked by regsvr32 with runas).
        if (OperatingSystem.IsWindows())
        {
            items.Add(Plain("Перерегистрация COM класса", ReRegisterComClass)); items.Add(new Separator());
        }
        items.AddRange(new Control[]
        {
            ServiceFilesMenu(), new Separator(), TemplateFoldersMenu(), new Separator(),
            Plain("Каталог настроек пользователя (Roaming)", () => OpenFolder(roots.User)), Plain("Каталог программного кэша (Local)", () => OpenFolder(roots.Program)),
            new Separator(), ListMenu(), FindInListMenu(), new Separator(), Plain("Список установленных версий 1С:Предприятие 8", OpenVersions),
            new Separator(), checkDatabase, new Separator(), searchBases, new Separator(), kill,
            // The original opens these from its system menu (Alt+F11), which is not carried over: they end the service menu.
            new Separator(), CommandItem(MainCommand.ShortHelp, CurrentState(), ShowShortHelp),
            restore, Plain("О программе…", ShowAbout)
        });
        menu.ItemsSource = items;
        menu.Placement = PlacementMode.BottomEdgeAlignedLeft;
        menu.Closed += (_, _) => RestoreListFocus();
        menu.Open(anchor);
    }

    // The original's «Открыть служебный файл»: the 1CEStart settings that exist are opened in the text editor.
    private MenuItem ServiceFilesMenu() =>
        BuildServiceFilesMenu(PlatformCatalog.StartConfigs().Where(x => File.Exists(x.Path)).ToList(), OpenServiceFile);

    internal static MenuItem BuildServiceFilesMenu(IReadOnlyList<StartConfigFile> files, System.Action<string> open)
    {
        var menu = new MenuItem { Header = MenuHeader("Открыть служебный файл"), Classes = { "scaled" } };
        AutomationProperties.SetName(menu, "Открыть служебный файл");
        menu.ItemsSource = files.Select(file =>
        {
            var item = new MenuItem { Header = MenuHeader(file.Label), Classes = { "scaled" } };
            AutomationProperties.SetName(item, file.Label);
            ToolTip.SetTip(item, file.Path);
            item.Click += (_, _) => open(file.Path);
            return (Control)item;
        }).ToList();
        menu.IsEnabled = files.Count > 0;
        if (files.Count == 0) ToolTip.SetTip(menu, "Файлы 1CEStart.cfg не найдены.");
        return menu;
    }

    // The original's «Каталог шаблонов конфигураций»: each catalog of TemplateCatalog (configured in 1CEStart and the default one).
    private MenuItem TemplateFoldersMenu() => BuildTemplateFoldersMenu(TemplateCatalog.Roots().ToList(), folder => OpenFolder(folder));

    internal static MenuItem BuildTemplateFoldersMenu(IReadOnlyList<string> roots, System.Action<string> open)
    {
        var menu = new MenuItem { Header = MenuHeader("Каталог шаблонов конфигураций"), Classes = { "scaled" } };
        AutomationProperties.SetName(menu, "Каталог шаблонов конфигураций");
        menu.ItemsSource = roots.Select((root, index) =>
        {
            var label = $"{index + 1}: {root}";
            var item = new MenuItem { Header = MenuHeader(label), Classes = { "scaled" } };
            AutomationProperties.SetName(item, label);
            ToolTip.SetTip(item, root);
            item.Click += (_, _) => open(root);
            return (Control)item;
        }).ToList();
        menu.IsEnabled = roots.Count > 0;
        if (roots.Count == 0) ToolTip.SetTip(menu, "Каталоги шаблонов не заданы.");
        return menu;
    }

    private async void OpenServiceFile(string path)
    {
        try
        {
            if (!await ListEditor.Open(Launcher, path))
            {
                AppLog.Warning("service.file.open_failed", new IOException("Система не открыла файл: " + path));
                status.Text = $"Не удалось открыть {path}.";
                ShowForDialog();
                return;
            }
            status.Text = $"Файл открыт в редакторе: {path}. Изменения применятся после следующего запуска 1С:Предприятия и перезапуска БазоНавигатора.";
        }
        catch (Exception ex)
        {
            AppLog.Warning("service.file.open_failed", ex);
            status.Text = $"Не удалось открыть {path}: {ex.Message}";
            ShowForDialog();
        }
    }

    // The original's «Администрирование» submenu: «Список конфигураций» (Updates\v8updates.lst) and «Список параметров
    // запуска» (v8keys.smc), both next to the profile.
    private MenuItem AdminMenu()
    {
        MenuItem Item(string label, System.Action action)
        {
            var item = new MenuItem { Header = MenuHeader(label), Classes = { "scaled" } };
            AutomationProperties.SetName(item, label); item.Click += (_, _) => action(); return item;
        }
        var menu = new MenuItem
        {
            Header = MenuHeader("Администрирование"), Classes = { "scaled" },
            ItemsSource = new Control[] { Item("Список конфигураций", ShowConfigurationList), Item("Список параметров запуска", ShowLaunchKeys) }
        };
        AutomationProperties.SetName(menu, "Администрирование");
        return menu;
    }

    private async void ShowConfigurationList()
    {
        if (closed) return;
        try { await ConfigurationListWindow.Show(this, typography, ConfigurationReferences.PathOf(store.PathName)); }
        catch (Exception ex)
        {
            AppLog.Warning("admin.configurations.failed", ex);
            status.Text = "Список конфигураций не открыт: " + LegacyImport.ErrorMessage(ex);
            ShowForDialog();
        }
        finally { RestoreListFocus(); }
    }

    private async void ShowLaunchKeys()
    {
        if (closed) return;
        try { await LaunchKeysWindow.Show(this, typography, LaunchKeysFile.PathOf(store.PathName)); }
        catch (Exception ex)
        {
            AppLog.Warning("admin.launch_keys.failed", ex);
            status.Text = "Список параметров запуска не открыт: " + LegacyImport.ErrorMessage(ex);
            ShowForDialog();
        }
        finally { RestoreListFocus(); }
    }

    // The original's «Перерегистрация COM класса» (actCOMReinit, FormV8MSCServer mode 2): choose comcntr.dll of an
    // installed platform and run regsvr32 /s for all users with administrator rights.
    private async void ReRegisterComClass()
    {
        if (!OperatingSystem.IsWindows()) { status.Text = "Перерегистрация COM-класса доступна только в Windows."; return; }
        if (closed || reRegisteringCom) return;
        reRegisteringCom = true;
        try
        {
            var components = await Task.Run(() => ComRegistration.Components(PlatformCatalog.Scan().Installations));
            if (closed) return;
            if (components.Count == 0)
            {
                status.Text = "Установленные платформы 1С с файлом comcntr.dll не найдены.";
                await BackupDialogs.Inform(this, typography, "Перерегистрация COM класса", status.Text, error: true);
                return;
            }
            var chosen = await ComRegistrationWindow.Choose(this, typography, components);
            if (chosen is null || closed) return;
            status.Text = $"Перерегистрация COM класса: {chosen.Path}. Windows запрашивает права администратора…";
            using var process = System.Diagnostics.Process.Start(ComRegistration.ReRegister(chosen))
                ?? throw new InvalidOperationException("Не удалось запустить regsvr32.");
            AppLog.Info("com.registration.started");
            await process.WaitForExitAsync();
            if (closed) return;
            if (process.ExitCode == 0)
            {
                AppLog.Info("com.registration.done");
                status.Text = $"COM-класс перерегистрирован: {chosen.Path}.";
            }
            else
            {
                AppLog.Warning("com.registration.failed", new IOException($"regsvr32 завершился с кодом {process.ExitCode}: {chosen.Path}"));
                status.Text = $"Перерегистрация COM класса не выполнена (regsvr32, код {process.ExitCode}): {chosen.Path}.";
                ShowForDialog();
            }
        }
        // ERROR_CANCELLED: the user declined the administrator prompt.
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            AppLog.Info("com.registration.cancelled");
            status.Text = "Перерегистрация COM класса отменена: запрос прав администратора отклонён.";
        }
        catch (Exception ex)
        {
            AppLog.Warning("com.registration.failed", ex);
            status.Text = "Перерегистрация COM класса не выполнена: " + LegacyImport.ErrorMessage(ex);
            ShowForDialog();
        }
        finally { reRegisteringCom = false; RestoreListFocus(); }
    }

    // The original's «Запустить проверку физической целостности файла БД» (actCheckDB1): chdbfl of the base's platform
    // with the path of its 1Cv8.1CD copied to the clipboard and pasted into the utility window when it appears.
    private async void CheckDatabaseIntegrity()
    {
        if (loadFailed || reading || closed || checkingDatabase) return;
        if (Selected() is not { } entry) return;
        if (entry.Kind != ConnectionKind.File) { status.Text = DatabaseCheck.FileKindText; ShowForDialog(); return; }
        checkingDatabase = true;
        try
        {
            var plan = await Task.Run(() => DatabaseCheck.Plan(library, entry));
            if (closed) return;
            var copied = false;
            try
            {
                if (Clipboard is { } clipboard) { await clipboard.SetTextAsync(plan.DatabaseFile); copied = true; }
            }
            catch (Exception ex) { AppLog.Warning("database.check.clipboard_failed", ex); }
            if (closed) return;
            using (DatabaseCheck.Start(plan)) { }
            AppLog.Info("database.check.started");
            status.Text = $"Запущена проверка физической целостности файла БД: {plan.Utility}. " +
                (copied ? "Путь к файлу 1Cv8.1CD скопирован в буфер обмена; если поле в окне утилиты не заполнилось само, вставьте его Ctrl+V."
                        : $"Путь к файлу: {plan.DatabaseFile}.");
            if (copied && OperatingSystem.IsWindows())
                _ = Task.Run(() =>
                {
                    var pasted = DatabaseCheck.PastePath(DatabaseCheck.WindowTitle, TimeSpan.FromSeconds(5));
                    AppLog.Info(pasted ? "database.check.paste.done" : "database.check.paste.skipped");
                });
        }
        catch (Exception ex)
        {
            AppLog.Warning("database.check.failed", ex);
            status.Text = "Проверка не запущена: " + LegacyImport.ErrorMessage(ex);
            ShowForDialog();
        }
        finally { checkingDatabase = false; }
    }

    private bool restoringVersion;

    // «Восстановление версии»: the chosen archived version is prepared now and put in place by the helper after the program closes.
    private async void ShowRestoreVersion()
    {
        if (closed || restoringVersion) return;
        restoringVersion = true;
        try
        {
            var repository = library.UpdateRepository; var keep = library.KeepVersions;
            Updater Create() => Program.CreateUpdater(repository, keep);
            var chosen = await RestoreVersionWindow.Choose(this, typography, Create);
            if (chosen is null || closed) return;
            status.Text = $"Подготовка возврата версии {chosen.Version}…";
            try
            {
                updateNotice = await Task.Run(() => RestoreVersionWindow.Restore(Create(), chosen, Program.CurrentVersion));
                AppLog.Info("update.files_changed");
                if (!closed && !reading && !writing) status.Text = SourceDescription();
            }
            catch (Exception ex)
            {
                AppLog.Warning("update.failed", ex);
                if (!closed) status.Text = "Восстановление версии не выполнено: " + LegacyImport.ErrorMessage(ex);
            }
        }
        catch (Exception ex) { AppLog.Warning("update.failed", ex); if (!closed) status.Text = "Не удалось открыть окно восстановления версии: " + ex.Message; }
        finally { restoringVersion = false; if (!closed) RestoreListFocus(); }
    }

    private async void OpenFolder(string folder)
    {
        try
        {
            // The answer is the status line, which a window hidden in the tray does not show: the window comes back for it (GLM-10).
            if (!Directory.Exists(folder)) { status.Text = $"Каталог ещё не создан: {folder}. 1С создаёт его при первом запуске."; ShowForDialog(); return; }
            if (!await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder))) { status.Text = $"Не удалось открыть каталог {folder}."; ShowForDialog(); }
        }
        catch (Exception ex) { AppLog.Warning("folder.open.failed", ex); status.Text = $"Не удалось открыть каталог {folder}: {ex.Message}"; ShowForDialog(); }
    }

    // As the original: a strong warning, the choice «Нет, я не уверен» by default, then the count of ended processes.
    // Unlike the original the processes are found first, so the warning names them and nothing is asked when there are none.
    private async void KillClientProcesses()
    {
        if (killingProcesses || closed) return;
        killingProcesses = true;
        try
        {
            var found = await Task.Run(() => ClientProcesses.Find());
            if (found.Count == 0) { status.Text = "Процессы, относящиеся к «1С:Предприятие 8», не найдены."; return; }
            var names = string.Join(", ", found.GroupBy(ClientProcesses.Name, StringComparer.OrdinalIgnoreCase)
                .Select(x => x.Count() == 1 ? x.Key : $"{x.Key} ×{x.Count()}"));
            var identities = found.Select(ClientProcesses.Identity).ToHashSet();
            foreach (var process in found) process.Dispose();
            if (!await ConfirmKill(found.Count, names)) { status.Text = "Завершение процессов отменено."; return; }
            // The question may stay open for minutes: only the confirmed processes that still run are ended.
            AppLog.Info("processes.kill.begin");
            var result = await Task.Run(() => ClientProcesses.EndConfirmed(identities));
            AppLog.Info("processes.kill.done");
            status.Text = result.Status(identities.Count);
        }
        catch (Exception ex) { AppLog.Warning("processes.kill.failed", ex); status.Text = "Не удалось завершить процессы: " + ex.Message; }
        finally { killingProcesses = false; }
    }

    private Task<bool> ConfirmKill(int count, string names) => ConfirmDanger(
        "Внимание! Будут принудительно завершены все запущенные процессы «1С:Предприятие 8» этого пользователя.",
        [$"Найдено процессов: {count} ({names}).",
         "Выполняйте эту операцию, только если сеансы зависли и не отвечают. Несохранённые данные во всех " +
         "открытых сеансах 1С, включая конфигуратор, будут потеряны.",
         "Завершить процессы «1С:Предприятие 8»?"],
        "Да, завершить");

    // A dangerous action: the safe answer is on the left, the default one and Escape; the action is on the right.
    private async Task<bool> ConfirmDanger(string heading, IEnumerable<string> lines, string action, Window? owner = null)
    {
        var confirmed = await MessageBoxes.Show(owner ?? this, typography, "Подтверждение", "warning", MessageBoxes.Text(heading, lines),
            [new MessageBoxes.Choice<bool>("Нет, я не уверен", false) { Default = true, Cancel = true }, new(action, true)], false, split: true, width: 560);
        RestoreListFocus();
        return confirmed;
    }
}
