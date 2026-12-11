using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using StartManager.Core;

namespace StartManager;

public sealed partial class MainWindow
{
    private Button? cacheButton;
    private Control? toolbarPanel;
    // The cache panel keeps its choice until the program closes; the original checks the user cache by default.
    private bool cacheUser = true, cacheProgram, cacheBusy;

    private async void OpenBaseFolder(BaseEntry entry, BaseCacheKind kind)
    {
        var persistent = PersistentIdentity(entry);
        var folders = await Task.Run(() => BaseCache.Find(entry, persistent, kind));
        if (closed) return;
        // 1C creates the folder at the first start of the base.
        if (folders.Count == 0) { status.Text = "Каталог базы ещё не создан: 1С создаёт его при первом запуске."; return; }
        try
        {
            if (!await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folders[0]))) status.Text = $"Не удалось открыть каталог {folders[0]}.";
        }
        catch (Exception ex) { AppLog.Warning("folder.open.failed", ex); status.Text = $"Не удалось открыть каталог {folders[0]}: {ex.Message}"; }
    }

    // As the original «Очистка временных файлов (Cache)»: a panel under the broom button, for the selected base
    // or for all bases of the list. Sizes are shown before anything is removed.
    private void ClearBaseCache()
    {
        if (closed || cacheButton is null) return;
        if (cacheBusy) { status.Text = "Очистка временных файлов ещё выполняется."; return; }
        if (loadFailed || reading) { status.Text = MainCommands.BusyText; return; }
        var roots = BaseCacheRoots.Current;
        // Layout of FormCLearCache.dfm (step 3д, 08.12.2026): the bold title with a line under it; on the left the accounts with
        // the sizes line under them; on the right classic tabs joined to a page with the platform version, the two check boxes and
        // the two buttons with brushes. The long explanation lives in the tooltips (as the dialogs since step 3v), the bottom line
        // shows a message only when there is one.
        var panelType = typography with { DialogSize = typography.InterfaceSize, DialogFamily = typography.Family };
        double Text(string value) => UiTypography.Measure(value, panelType.Family, panelType.InterfaceSize).Width;
        // The original's proportions: the accounts column about 16 × the font (196 px in the original), the right one fits its
        // longest caption; together they never leave the main window, whatever the interface font.
        var leftWanted = Math.Ceiling(panelType.InterfaceSize * 17.8);
        var rightWanted = Math.Ceiling(Math.Max(Text("Для текущей базы") + Text("Для всех баз") + panelType.InterfaceSize * 4,
            Text("Выполнить выборочную очистку") + panelType.IconSize + panelType.InterfaceSize * 3.6));
        // The panel opens under the toolbar button: the width left of the window from that button bounds it as well.
        var host = (Panel)(toolbarPanel ?? cacheButton.Parent!);
        var hostLeft = host.TranslatePoint(new Point(0, 0), this)?.X ?? 0;
        var room = Math.Max(320, Bounds.Width - hostLeft - 12) - 20 - 12;
        var fits = leftWanted + rightWanted <= room;
        // The floors give way when even a narrow window is left: the panel never leaves the window (audit P4-1).
        var leftWidth = (int)(fits ? leftWanted : Math.Clamp(Math.Round(room * .38), 120, Math.Max(120, room - 120)));
        var rightWidth = (int)(fits ? rightWanted : Math.Max(80, room - leftWidth));
        var panel = new Grid { ColumnDefinitions = new($"{leftWidth},*"), RowDefinitions = new("Auto,Auto,Auto"), ColumnSpacing = 12,
            Margin = new Thickness(10, 8) };
        // A plain popup: a Fluent flyout limits the width to 456 px and clips the panel at larger fonts.
        var popup = new Popup { Placement = PlacementMode.BottomEdgeAlignedLeft, IsLightDismissEnabled = true,
            // Popup content does not inherit the window font: the panel sets the interface font explicitly below.
            Child = new Border { Background = UiColors.Surface, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1),
                BoxShadow = BoxShadows.Parse("0 3 8 0 #40000000"), Child = panel } };
        // The compact fields, lists and check boxes of the dialogs (step 3a): the panel follows the interface font, so that is its
        // dialog font.
        DialogLayout.Compact(panel, panelType);
        var header = new Grid { ColumnDefinitions = new("*,Auto") };
        header.Children.Add(new TextBlock { Text = "Очистка временных файлов (Cache)", FontWeight = FontWeight.Bold, FontSize = panelType.InterfaceSize + 2,
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
        var close = new Button { Content = UiIcons.Create("close", 12), Padding = new Thickness(6, 4), MinHeight = 0, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        AutomationProperties.SetName(close, "Закрыть панель очистки"); close.Click += (_, _) => popup.IsOpen = false;
        Grid.SetColumn(close, 1); header.Children.Add(close);
        // The line under the title, as the original's Bevel.
        var headerFrame = new Border { BorderBrush = UiColors.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 6), Margin = new Thickness(0, 0, 0, 8), Child = header };
        Grid.SetColumnSpan(headerFrame, 2); panel.Children.Add(headerFrame);

        // The original's «Учетные записи» as its list view: a check box in every row and the yellow selection of the dialogs.
        // This user is checked; another account (Windows, from ProfileList) only for an administrator, and only its program cache
        // (Local) is cleared — never its settings (decision of the user 11.10.2026).
        var accountList = CacheAccounts.List().ToList();
        var accounts = new ListBox { Background = UiColors.Field, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1),
            Height = Math.Round(Math.Min((panelType.CheckRowHeight + 3) * 7, Bounds.Height * .35)), HorizontalAlignment = HorizontalAlignment.Stretch };
        accounts.Styles.Add(new Style(s => s.OfType<ListBoxItem>())
        { Setters = { new Setter(ListBoxItem.PaddingProperty, new Thickness(4, 0)), new Setter(Layoutable.MinHeightProperty, 0d) } });
        DialogLayout.YellowSelection(accounts);
        AutomationProperties.SetName(accounts, "Учетные записи");
        var elevated = Core.Launcher.IsElevated();
        var accountBoxes = new List<(CacheAccount Account, CheckBox Box)>();
        var accountRows = new List<Control>();
        foreach (var account in accountList)
        {
            var box = new CheckBox { Content = account.Name, IsChecked = account.Current, IsEnabled = account.Current || elevated, MinHeight = 0,
                // The row stays clickable to the right of the check box: the original's list selects a row and checks it separately.
                HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(box, "Учётная запись " + account.Name);
            ToolTip.SetTip(box, account.Current ? account.Profile
                : elevated ? account.Profile + "\nТолько программный кэш (Local); настройки пользователя не трогаются."
                : "Нужны права администратора: запустите БазоНавигатор от имени администратора.");
            accountBoxes.Add((account, box)); accountRows.Add(box);
        }
        accounts.ItemsSource = accountRows;
        var sizes = new TextBlock { Foreground = UiColors.Text, TextWrapping = TextWrapping.Wrap };
        var leftColumn = new StackPanel { Spacing = 4 };
        leftColumn.Children.Add(new TextBlock { Text = "Учетные записи", FontWeight = FontWeight.SemiBold });
        leftColumn.Children.Add(accounts);
        leftColumn.Children.Add(sizes);
        Grid.SetRow(leftColumn, 1); panel.Children.Add(leftColumn);

        var rightColumn = new StackPanel { Spacing = 8, Width = rightWidth };
        Grid.SetRow(rightColumn, 1); Grid.SetColumn(rightColumn, 1); panel.Children.Add(rightColumn);
        var scopeIndex = 0;
        // Classic tabs: the chosen one covers the page's top border and joins it, the other keeps the line (as the original's
        // PageControl; the same technique as the tabs of the search window). The strip is painted after the page for that overlap.
        var scope = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, -1) };
        var tabs = new List<Button>();
        foreach (var caption in new[] { "Для текущей базы", "Для всех баз" })
        {
            var tab = new Button { Content = caption, Padding = new Thickness(10, 2), MinHeight = 0, CornerRadius = new CornerRadius(0),
                BorderBrush = UiColors.Line, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(tab, caption);
            tabs.Add(tab); scope.Children.Add(tab);
        }
        // The original's «Версия»: all families or one; 8.3 and newer live in 1cv8, 8.2 in 1cv82, 8.1 in 1cv81. Every family is offered:
        // another account may have a folder this one has not. As in the original, the choice is for «Для всех баз» only.
        var families = BaseCacheRoots.Families.ToList();
        var version = new ComboBox { ItemsSource = new[] { "Для всех версий платформы 8.x" }.Concat(families.Select(x => "1С:Предприятие " + (x == "8.3" ? "8.3 и новее" : x))).ToList(),
            SelectedIndex = 0, IsEnabled = false, HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(version, "Версия платформы");
        var page = new Border { Background = UiColors.Surface, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 4), Child = version };
        var tabArea = new Grid { RowDefinitions = new("Auto,Auto") };
        tabArea.Children.Add(page); Grid.SetRow(page, 1);
        tabArea.Children.Add(scope); scope.ZIndex = 1;
        rightColumn.Children.Add(tabArea);
        var target = new TextBlock { Foreground = UiColors.SectionText, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
        rightColumn.Children.Add(target);
        var user = new CheckBox { Content = "Настройки пользователя (Roaming)", IsChecked = cacheUser, MinHeight = 0 };
        var program = new CheckBox { Content = "Программный Cache (Local)", IsChecked = cacheProgram, MinHeight = 0 };
        AutomationProperties.SetName(user, "Настройки пользователя"); AutomationProperties.SetName(program, "Программный кэш");
        rightColumn.Children.Add(user); rightColumn.Children.Add(program);
        Button Brush(string icon, string caption)
        {
            var button = new Button { Padding = new Thickness(8, 5), HorizontalAlignment = HorizontalAlignment.Stretch, Background = UiColors.Button,
                BorderBrush = UiColors.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(0), MaxWidth = rightWidth };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            content.Children.Add(UiIcons.Create(icon, panelType.IconSize));
            content.Children.Add(new TextBlock { Text = caption, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            button.Content = content; AutomationProperties.SetName(button, caption); return button;
        }
        var run = Brush("clear", "Выполнить выборочную очистку");
        // As the original: both buttons take the check boxes; «выборочная» keeps the settings files (*.pfl, *.reg) of 1C,
        // «грубая» removes the folders with everything in them. The warnings about the open 1C and the lost settings are in the
        // tooltips of the check boxes and the buttons (decision of the user 08.12; before, an always visible paragraph).
        // Honest about the platforms: Windows refuses to remove a folder held by 1C; Linux checks the open files of the
        // processes it can see, which misses 1C of another user or computer on a shared folder.
        var closedOneC = OperatingSystem.IsWindows() ? "Закройте 1С с этими базами: занятые файлы не удаляются."
            : "Закройте 1С с этими базами: каталоги с файлами, открытыми вашими процессами, не удаляются.";
        ToolTip.SetTip(user, "Настройки пользователя 1С (Roaming): формы, отчёты и сохранённые пароли 1С. Выборочная очистка оставляет их, грубая удаляет.");
        ToolTip.SetTip(program, "Программный кэш 1С (Local): 1С создаёт его заново при следующем запуске.");
        ToolTip.SetTip(run, "Удаление файлов с сохранением свойств профилей 1С (*.pfl). " + closedOneC);
        var hard = Brush("clear-hard", "Выполнить грубую очистку");
        ToolTip.SetTip(hard, "Удаление каталогов со всем содержимым." +
            (roots.Shared ? " Программный кэш и в грубой очистке удаляется без файлов настроек." : "") + " " + closedOneC);
        rightColumn.Children.Add(run); rightColumn.Children.Add(hard);
        // The line of a message under both columns: hidden while it is empty, as the footers of the dialogs since step 3a.
        var message = new TextBlock { TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = UiColors.Muted, VerticalAlignment = VerticalAlignment.Center };
        var messageFrame = new Border { BorderBrush = UiColors.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 4, 0, 0), Margin = new Thickness(0, 8, 0, 0),
            Child = message, IsVisible = false };
        Grid.SetRow(messageFrame, 2); Grid.SetColumnSpan(messageFrame, 2); panel.Children.Add(messageFrame);
        void Say(string text, bool error = false)
        {
            messageFrame.IsVisible = text.Length > 0; message.Text = text;
            if (text.Length > 0) ToolTip.SetTip(message, text); else ToolTip.SetTip(message, null);
            message.Foreground = error ? UiColors.Error : UiColors.Muted;
        }

        IReadOnlyList<BaseEntry> Bases() => scopeIndex == 1 ? library.Bases.ToList()
            : bases.SelectedItem is LibraryRow { Entry: { } entry } ? [entry] : [];
        // A folder with the roots it lies under: every account and family has its own.
        IReadOnlyList<(string Folder, BaseCacheRoots Roots)> programFolders = [], userFolders = [];
        // Sizes of what each button removes: «выборочная» keeps the settings files, «грубая» takes the whole folders.
        long programSize = 0, userSize = 0, programSelective = 0, userSelective = 0;
        var generation = 0; var busy = false;
        void Update()
        {
            var any = user.IsChecked == true && userFolders.Count > 0 || program.IsChecked == true && programFolders.Count > 0;
            run.IsEnabled = hard.IsEnabled = !busy && any;
        }
        // The roots of the checked accounts in the chosen family; the user settings only of this user.
        List<(BaseCacheRoots Roots, bool Own)> Targets()
        {
            var chosen = scopeIndex == 0 || version.SelectedIndex <= 0 ? families : [families[version.SelectedIndex - 1]];
            var result = new List<(BaseCacheRoots, bool)>();
            foreach (var (account, box) in accountBoxes.Where(x => x.Box.IsChecked == true))
                foreach (var family in chosen)
                    if (BaseCacheRoots.For(family, account.Current ? null : account.Profile) is { } r) result.Add((r, account.Current));
            return result;
        }
        async void Measure()
        {
            var current = ++generation; var items = Bases();
            var persistent = items.ToDictionary(x => x.Id, PersistentIdentity);
            target.Text = scopeIndex == 1 ? $"Все базы списка: {items.Count}" : items.Count == 1 ? items[0].Name : "Выберите базу в списке.";
            programFolders = userFolders = []; Update();
            sizes.Text = "Поиск каталогов…";
            var targets = Targets();
            var found = await Task.Run(() =>
            {
                var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
                var p = targets.SelectMany(t => items.SelectMany(x => BaseCache.Find(x, persistent[x.Id], BaseCacheKind.Program, t.Roots)).Select(f => (f, t.Roots)))
                    .DistinctBy(x => x.f, comparer).ToList();
                var u = targets.Where(t => t.Own).SelectMany(t => items.SelectMany(x => BaseCache.Find(x, persistent[x.Id], BaseCacheKind.UserSettings, t.Roots)).Select(f => (f, t.Roots)))
                    .DistinctBy(x => x.f, comparer).ToList();
                return (p, u, P: p.Sum(x => BaseCache.Size(x.f, BaseCacheKind.Program, x.Roots)), U: u.Sum(x => BaseCache.Size(x.f, BaseCacheKind.UserSettings, x.Roots)),
                    Ps: p.Sum(x => BaseCache.Size(x.f, BaseCacheKind.Program, x.Roots, true)), Us: u.Sum(x => BaseCache.Size(x.f, BaseCacheKind.UserSettings, x.Roots, true)));
            });
            if (current != generation) return;
            (programFolders, userFolders) = (found.p, found.u); (programSize, userSize, programSelective, userSelective) = (found.P, found.U, found.Ps, found.Us);
            string Describe(int count, long size, long kept) => count == 0 ? "нет" : $"каталогов: {count}, {FormatSize(size)} (выборочно {FormatSize(kept)})";
            var others = accountBoxes.Count(x => x.Box.IsChecked == true && !x.Account.Current);
            sizes.Text = $"Roaming: {Describe(userFolders.Count, found.U, found.Us)} · Local: {Describe(programFolders.Count, found.P, found.Ps)}" +
                (others > 0 ? $" · других учётных записей: {others} (только Local)" : "");
            // The warning about the data stays first, the folders of the account follow (the paragraph moved here, 08.12).
            ToolTip.SetTip(user, "Настройки пользователя 1С (Roaming): формы, отчёты и сохранённые пароли 1С. Выборочная очистка оставляет их, грубая удаляет." +
                (userFolders.Count > 0 ? "\n" + string.Join("\n", userFolders.Select(x => x.Folder)) : ""));
            ToolTip.SetTip(program, "Программный кэш 1С (Local): 1С создаёт его заново при следующем запуске." +
                (programFolders.Count > 0 ? "\n" + string.Join("\n", programFolders.Select(x => x.Folder)) : ""));
            Update();
        }
        // Any new choice drops the message of the previous run: the sizes line follows the choice again.
        user.IsCheckedChanged += (_, _) => { cacheUser = user.IsChecked == true; Say(""); Update(); };
        program.IsCheckedChanged += (_, _) => { cacheProgram = program.IsChecked == true; Say(""); Update(); };
        version.SelectionChanged += (_, _) => { Say(""); Measure(); };
        foreach (var (_, box) in accountBoxes) box.IsCheckedChanged += (_, _) => { Say(""); Measure(); };
        void ScopeChanged() => version.IsEnabled = scopeIndex == 1 && !busy;
        run.Click += (_, _) => Clear(user.IsChecked == true, program.IsChecked == true, selective: true);
        hard.Click += (_, _) => Clear(user.IsChecked == true, program.IsChecked == true, selective: false);
        async void Clear(bool removeUser, bool removeProgram, bool selective)
        {
            if (busy || cacheBusy) return;
            var (u, p) = (userFolders, programFolders);
            // The user settings (*.pfl: forms, reports, passwords remembered by 1C) are not recreated: the rough clearing asks first.
            // The selective one keeps them; the program cache is rebuilt by 1C and goes without a question.
            if (removeUser && !selective && u.Count > 0)
            {
                popup.IsLightDismissEnabled = false;
                bool confirmed;
                try
                {
                    confirmed = await ConfirmDanger("Будут удалены настройки пользователя 1С (Roaming) для " +
                        (scopeIndex == 1 ? $"всех баз списка ({Bases().Count})." : $"базы «{target.Text}»."),
                        [$"Каталогов: {u.Count}, {FormatSize(userSize)}" + (removeProgram && p.Count > 0 ? $"; вместе с программным кэшем: {p.Count}, {FormatSize(programSize)}." : "."),
                         "Сохранённые настройки форм, отчётов и списков 1С будут потеряны; восстановить их нельзя.",
                         "Выполнить очистку?"], "Да, удалить");
                }
                finally { popup.IsLightDismissEnabled = true; }
                if (!confirmed) { status.Text = "Очистка отменена."; return; }
            }
            // While removing, the panel stays open and a second clearing cannot start; the result always reaches the status line.
            busy = cacheBusy = true; popup.IsLightDismissEnabled = false;
            scope.IsEnabled = close.IsEnabled = user.IsEnabled = program.IsEnabled = version.IsEnabled = accounts.IsEnabled = false; Update();
            try
            {
                var outcome = await Task.Run(() =>
                {
                    var results = new List<BaseCacheResult>();
                    if (removeProgram)
                        foreach (var group in p.GroupBy(x => x.Roots))
                            results.Add(BaseCache.Clear(group.Select(x => x.Folder), BaseCacheKind.Program, group.Key, selective));
                    // With a shared folder the user settings removal takes the whole folder, the cache included.
                    if (removeUser)
                        foreach (var group in u.GroupBy(x => x.Roots))
                            results.Add(BaseCache.Clear(group.Select(x => x.Folder).Where(Directory.Exists), BaseCacheKind.UserSettings, group.Key, selective));
                    return (Removed: results.Sum(x => x.Removed), Failed: results.SelectMany(x => x.Failed).ToList());
                });
                AppLog.Info("cache.clear");
                var summary = outcome.Failed.Count == 0 ? $"Очищено каталогов: {outcome.Removed}."
                    : $"Очищено каталогов: {outcome.Removed}; не удалось: {outcome.Failed.Count} — вероятно, база открыта в 1С.";
                // The panel keeps one line: the folders that failed are in its tooltip and in the status line of the window.
                Say(outcome.Failed.Count == 0 ? summary : summary + " " + string.Join("; ", outcome.Failed), outcome.Failed.Count > 0);
                status.Text = summary;
            }
            catch (Exception ex)
            {
                AppLog.Error("cache.clear.failed", ex);
                status.Text = "Очистка прервана: " + LegacyImport.ErrorMessage(ex);
                Say(status.Text, error: true);
            }
            finally
            {
                busy = cacheBusy = false; popup.IsLightDismissEnabled = true;
                scope.IsEnabled = close.IsEnabled = user.IsEnabled = program.IsEnabled = accounts.IsEnabled = true; ScopeChanged();
                // «Выход» of the icon asked during the cleanup waits for its end (audit TRAY-01).
                ExitWhenRequested();
            }
            Measure();
        }
        // Classic tabs: the chosen one merges with the page under it (no bottom border), the other keeps the line.
        void ShowTabs()
        {
            for (var i = 0; i < tabs.Count; i++)
            {
                var chosen = i == scopeIndex;
                tabs[i].Background = chosen ? UiColors.Surface : UiColors.Button;
                tabs[i].FontWeight = chosen ? FontWeight.SemiBold : FontWeight.Normal;
                tabs[i].BorderThickness = new Thickness(1, 1, 1, chosen ? 0 : 1);
                // The chosen tab has no bottom border, so the extra pixel of padding keeps both tabs the same height and their
                // tops level, while its own background still covers the page's top border.
                tabs[i].Padding = chosen ? new Thickness(10, 2, 10, 3) : new Thickness(10, 2);
                tabs[i].VerticalAlignment = VerticalAlignment.Bottom;
            }
        }
        ShowTabs();
        for (var index = 0; index < tabs.Count; index++)
        {
            var tab = tabs[index]; var value = index;
            tab.Click += (_, _) => { scopeIndex = value; Say(""); ShowTabs(); ScopeChanged(); Measure(); };
        }
        popup.Opened += (_, _) => { Say(""); Measure(); };
        panel.SetValue(Avalonia.Controls.Documents.TextElement.FontFamilyProperty, panelType.Family);
        panel.SetValue(Avalonia.Controls.Documents.TextElement.FontSizeProperty, panelType.InterfaceSize);
        panel.SetValue(Avalonia.Controls.Documents.TextElement.ForegroundProperty, UiColors.Text);
        popup.PlacementTarget = host; host.Children.Add(popup);
        popup.Closed += (_, _) => host.Children.Remove(popup);
        popup.IsOpen = true;
    }
}
