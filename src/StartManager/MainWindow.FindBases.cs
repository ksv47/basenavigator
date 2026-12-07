using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using StartManager.Core;

namespace StartManager;

// The original's «Найти информационную базу в списке ▸» and «Поиск информационных баз на компьютере» (FormSearchBases).
public sealed partial class MainWindow
{
    private MenuItem FindInListMenu()
    {
        MenuItem Item(string label, System.Action action)
        {
            var item = new MenuItem { Header = MenuHeader(label), Classes = { "scaled" }, IsEnabled = !loadFailed && !closed };
            AutomationProperties.SetName(item, label); item.Click += (_, _) => action(); return item;
        }
        var menu = new MenuItem { Header = MenuHeader("Найти информационную базу в списке"), Classes = { "scaled" }, ItemsSource = new[]
        {
            Item("По идентификатору (ID)…", FindById),
            Item("По вхождению в строке соединения", () => { SetSearchMode(SearchMode.Connection); search.Focus(); search.SelectAll(); })
        } };
        AutomationProperties.SetName(menu, "Найти информационную базу в списке");
        return menu;
    }

    private static readonly Regex GuidText = new(@"[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}", RegexOptions.CultureInvariant);

    // Any text with an ID is accepted: the ID itself, a line of .v8i or the path of a cache folder named by it.
    private async void FindById()
    {
        var dialog = new Window { Title = "Найти информационную базу по ID", Width = 520, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanMaximize = false, CanMinimize = false };
        var field = new TextBox { PlaceholderText = "00000000-0000-0000-0000-000000000000" };
        AutomationProperties.SetName(field, "Идентификатор базы");
        var heading = BackupDialogs.Heading("Поиск информационной базы по идентификатору", "", typography.DialogSize);
        var panel = DialogLayout.Rows();
        panel.Children.Add(DialogLayout.Field("ID:", field));
        panel.Children.Add(DialogLayout.Note("Можно вставить строку списка .v8i или путь каталога кэша 1С: из текста берётся первый идентификатор.",
            typography.DialogSize));
        var error = new TextBlock { Foreground = UiColors.Error, TextWrapping = TextWrapping.Wrap };
        BaseEntry? found = null;
        var buttons = new WrapPanel { Orientation = Orientation.Horizontal };
        var cancel = Action("Отмена", () => dialog.Close()); cancel.IsCancel = true;
        var find = Action("Найти", () =>
        {
            var match = GuidText.Match(field.Text ?? "");
            if (!match.Success) { error.Text = "В тексте нет идентификатора."; return; }
            var id = Guid.Parse(match.Value);
            found = ShownBases().FirstOrDefault(x => x.Id == id);
            if (found is null) { error.Text = $"В этом списке нет базы с ID {id}."; return; }
            dialog.Close();
        });
        find.IsDefault = true;
        buttons.Children.Add(cancel); buttons.Children.Add(find);
        dialog.Content = BackupDialogs.WithHeading(heading, DialogLayout.Frame(panel, buttons, error));
        typography.ApplyDialog(dialog);
        // The window is fixed-size, as the report says (3a audit); its heading has no second line.
        dialog.CanResize = false;
        dialog.Opened += (_, _) => field.Focus();
        await dialog.ShowDialog(this);
        if (found is null || closed) { RestoreListFocus(); return; }
        // The base is shown wherever it is: the search is cleared and its groups are opened.
        search.Text = ""; collapsedSections.Remove(LibrarySection.All);
        foreach (var group in collapsed.Where(x => Groups.Contains(x, found.Group)).ToList()) collapsed.Remove(group);
        BuildRows(found.Id.ToString());
        bases.ScrollIntoView(bases.SelectedItem!);
        RestoreListFocus();
        status.Text = $"Найдена база: {found.Name}.";
    }

    private sealed class FoundRow(FoundBase found)
    {
        public FoundBase Found { get; } = found;
        public bool Checked { get; set; } = true;
    }

    private async void SearchBasesOnComputer()
    {
        if (loadFailed || reading || closed || ListLocked()) return;
        // The original's minimum is 658×450; the two groups of the tabs need a little more at our fonts, so the columns do not clip.
        var dialog = new Window { Title = "Поиск информационных баз", Width = 760, Height = 560, MinWidth = 740, MinHeight = 460,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanMaximize = false, CanMinimize = false };
        var roots = new ObservableCollection<string>(BaseFinder.DefaultRoots());
        var results = new ObservableCollection<FoundRow>();
        CancellationTokenSource? running = null;
        var adding = false;

        // A command of the dialogs with an icon before its caption, as the original's tool buttons; the caption stays the
        // accessible name, so the window checks and the screen readers find the command by the text they know.
        TextBlock Face(Button button, string icon, string text, double size)
        {
            var face = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 6 };
            var glyph = UiIcons.Create(icon, size); glyph.VerticalAlignment = VerticalAlignment.Center;
            var caption = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(caption, 1); face.Children.Add(glyph); face.Children.Add(caption);
            button.Content = face; button.HorizontalContentAlignment = HorizontalAlignment.Left;
            AutomationProperties.SetName(button, text);
            return caption;
        }

        // «Пути поиска»
        var paths = new ListBox { ItemsSource = roots, Height = 110, Background = UiColors.Field, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1) };
        AutomationProperties.SetName(paths, "Пути поиска");
        // The folders as the main list's rows: the yellow selection and rows that follow the dialog font.
        DialogLayout.YellowSelection(paths);
        var addPath = Action("Добавить…", async () =>
        {
            var folders = await dialog.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Папка для поиска", AllowMultiple = true });
            foreach (var folder in folders) if (folder.TryGetLocalPath() is { } path && !roots.Contains(path)) roots.Add(path);
        });
        var removePath = Action("Удалить", () => { if (paths.SelectedItem is string path) roots.Remove(path); });
        Face(addPath, "folder-add", "Добавить…", typography.DialogIconSize);
        Face(removePath, "folder-remove", "Удалить", typography.DialogIconSize);
        var pathButtons = new StackPanel { Spacing = 6 }; pathButtons.Children.Add(addPath); pathButtons.Children.Add(removePath);
        // The original's folder list (ListViewFolders) has one column, «Папка»: a header over the folders as the results' one.
        var pathHeader = new Border { Background = UiColors.Button, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1, 1, 1, 0),
            Child = new TextBlock { Text = "Папка", FontWeight = FontWeight.SemiBold, Margin = new Thickness(7, 3, 7, 3) } };
        var pathTable = new DockPanel(); DockPanel.SetDock(pathHeader, Dock.Top); pathTable.Children.Add(pathHeader); pathTable.Children.Add(paths);
        var pathRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        pathRow.Children.Add(pathTable); Grid.SetColumn(pathButtons, 1); pathRow.Children.Add(pathButtons);

        // «Правила добавления»
        var usePrefix = new CheckBox { Content = "Префикс:", IsChecked = true };
        var prefix = new TextBox { Text = "new_", Width = 120 };
        var addDate = new CheckBox { Content = "Дату изменения", IsChecked = true };
        var names = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var control in new Control[] { usePrefix, prefix, addDate })
        { control.Margin = new Thickness(0, 0, 10, 4); control.VerticalAlignment = VerticalAlignment.Center; names.Children.Add(control); }
        // As the original: «1С:Предприятие 8.x»; 8.5 is ours (platform-folders-20261010).
        var version = new ComboBox { ItemsSource = new[] { "8.3", "8.5", "8.2", "8.1" }.Select(x => "1С:Предприятие " + x).ToList(), SelectedIndex = 0 };
        AutomationProperties.SetName(version, "Версия платформы новых баз");
        // As the original (rgGroup.ItemIndex = 0): «Создать новую группу» is chosen, its name is typed by the user.
        var newGroup = new RadioButton { Content = "Создать новую группу:", GroupName = "found-group", IsChecked = true };
        var groupName = new TextBox { PlaceholderText = "Введите название группы" };
        var existing = new RadioButton { Content = "Добавить в существующую:", GroupName = "found-group" };
        var groupChoice = new ComboBox { ItemsSource = new[] { "/" }.Concat(Groups.All(library)).ToList(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        var selectedGroup = (bases.SelectedItem as LibraryRow)?.Group;
        if (!string.IsNullOrEmpty(selectedGroup)) groupChoice.SelectedItem = selectedGroup;
        AutomationProperties.SetName(groupName, "Название новой группы"); AutomationProperties.SetName(groupChoice, "Существующая группа");
        // The original's «Правила добавления»: the group of the found bases on the left, the version and the name additions
        // on the right (the same two columns as its radio group and fields).
        var place = DialogLayout.Rows();
        place.Children.Add(newGroup); place.Children.Add(groupName); place.Children.Add(existing); place.Children.Add(groupChoice);
        var placeGroup = DialogLayout.Group("Группа размещения подключаемых информационных баз", place, typography.DialogSize, line: true);
        var additions = new StackPanel { Spacing = 8 };
        additions.Children.Add(DialogLayout.Field("Версия:", version));
        additions.Children.Add(DialogLayout.Group("Добавить к имени информационной базы", names, typography.DialogSize, line: true));
        var addRow = new Grid { ColumnDefinitions = new("3*,2*"), ColumnSpacing = 18 };
        addRow.Children.Add(placeGroup); Grid.SetColumn(additions, 1); addRow.Children.Add(additions);
        var rules = new StackPanel { Spacing = 8 }; rules.Children.Add(addRow);

        // As the original's TPageControl: square tabs with thin borders, the chosen one white and joined to the white page.
        // The page frame and the tabs are built here; Fluent's selected pipe is switched off below.
        TabItem Tab(string header, Control content)
        {
            var page = new Border { Background = UiColors.Field, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1),
                Padding = new Thickness(8), Child = content };
            var item = new TabItem { Header = header, Content = page, FontSize = typography.DialogSize, MinHeight = 0,
                CornerRadius = new CornerRadius(0) };
            item.Styles.Add(new Style(s => s.OfType<TabItem>())
            { Setters = {
                new Setter(TemplatedControl.BackgroundProperty, UiColors.Surface),
                new Setter(TemplatedControl.ForegroundProperty, UiColors.Text),
                new Setter(TemplatedControl.BorderBrushProperty, UiColors.Line),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(9, 4)) } });
            item.Styles.Add(new Style(s => s.OfType<TabItem>().Class(":selected"))
            { Setters = {
                new Setter(TemplatedControl.BackgroundProperty, UiColors.Field),
                // No bottom border and one pixel more bottom padding: the white tab covers the page's top line under itself,
                // and both chosen and other tabs keep the same height.
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1, 1, 1, 0)),
                new Setter(TemplatedControl.PaddingProperty, new Thickness(9, 4, 9, 5)) } });
            return item;
        }
        // «Правила поиска», as the original: the date of the last change and the size of the file.
        var anyDate = new RadioButton { Content = "Любая дата", GroupName = "found-date", IsChecked = true };
        var notLater = new RadioButton { Content = "Не позднее:", GroupName = "found-date" };
        var date = new CalendarDatePicker { SelectedDate = DateTime.Today, IsEnabled = false, SelectedDateFormat = CalendarDatePickerFormat.Short };
        AutomationProperties.SetName(date, "Дата изменения не позднее");
        notLater.IsCheckedChanged += (_, _) => date.IsEnabled = notLater.IsChecked == true;
        var anySize = new RadioButton { Content = "Любой размер", GroupName = "found-size", IsChecked = true };
        var givenSize = new RadioButton { Content = "Указанный размер:", GroupName = "found-size" };
        var condition = new ComboBox { ItemsSource = new[] { "Больше чем", "Меньше чем", "Равен" }, SelectedIndex = 0, IsEnabled = false };
        var megabytes = new NumericUpDown { Minimum = 0, Maximum = 10_000_000, Increment = 10, Value = 0, FormatString = "0", IsEnabled = false, MinWidth = 120 };
        AutomationProperties.SetName(condition, "Условие размера"); AutomationProperties.SetName(megabytes, "Размер, МБ");
        givenSize.IsCheckedChanged += (_, _) => condition.IsEnabled = megabytes.IsEnabled = givenSize.IsChecked == true;
        var dateBox = new StackPanel { Spacing = 6 }; dateBox.Children.Add(anyDate);
        var dateRow = new WrapPanel { Orientation = Orientation.Horizontal }; notLater.Margin = new Thickness(0, 0, 8, 0); dateRow.Children.Add(notLater); dateRow.Children.Add(date); dateBox.Children.Add(dateRow);
        var sizeBox = new StackPanel { Spacing = 6 }; sizeBox.Children.Add(anySize);
        var sizeRow = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var control in new Control[] { givenSize, condition, megabytes, DialogLayout.Label("МБ") }) { control.Margin = new Thickness(0, 0, 8, 4); control.VerticalAlignment = VerticalAlignment.Center; sizeRow.Children.Add(control); }
        sizeBox.Children.Add(sizeRow);
        var dateGroup = DialogLayout.Group("Дата изменения файла", dateBox, typography.DialogSize, line: true);
        var sizeGroup = DialogLayout.Group("Размер файла", sizeBox, typography.DialogSize, line: true);
        // Two groups side by side, as the original's radio groups; the right one is the wider (1 : 2).
        var searchRules = new Grid { ColumnDefinitions = new("1*,2*"), ColumnSpacing = 18 };
        searchRules.Children.Add(dateGroup); Grid.SetColumn(sizeGroup, 1); searchRules.Children.Add(sizeGroup);
        FoundFilter Filter() => new(notLater.IsChecked == true ? date.SelectedDate : null,
            givenSize.IsChecked == true ? (SizeCondition)(condition.SelectedIndex + 1) : SizeCondition.Any, (double)(megabytes.Value ?? 0));
        var tabs = new TabControl { ItemsSource = new[] { Tab("Пути поиска", pathRow), Tab("Правила поиска", new ScrollViewer { Content = searchRules }),
            Tab("Правила добавления", new ScrollViewer { Content = rules }) }, Padding = new Thickness(0) };
        // The tabs are laid over the page's top border by one pixel: the white chosen tab covers the line under itself, the
        // grey tabs keep it with their own bottom borders, and outside the tabs the page frame's line is visible. The tab
        // strip (PART_ItemsPresenter, which the Fluent 12.1.6 template does have) is painted before the page host
        // (PART_SelectedContentHost), so it needs ZIndex 1 for its one-pixel overlap to stay over the border; the margin
        // below only creates that overlap. Audit 06.12: the earlier "dead style" remark was wrong (P2-1).
        tabs.Resources["TabControlTopPlacementItemMargin"] = new Thickness(0, 0, 0, -1);
        tabs.Styles.Add(new Style(s => s.OfType<TabControl>().Template().OfType<ItemsPresenter>().Name("PART_ItemsPresenter"))
        { Setters = { new Setter(Panel.ZIndexProperty, 1) } });
        // The pipe's theme style is a pseudoclass style (a trigger), so it is switched off by a style of the same kind.
        tabs.Styles.Add(new Style(s => s.OfType<TabItem>().Class(":selected").Template().OfType<Border>().Name("PART_SelectedPipe"))
        { Setters = { new Setter(IsVisibleProperty, false) } });

        // Results
        var list = new ListBox { ItemsSource = results, Background = UiColors.Field, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1) };
        AutomationProperties.SetName(list, "Найденные информационные базы");
        DialogLayout.YellowSelection(list);
        var sizeWidth = Math.Ceiling(UiTypography.Measure("999,99 МБ", typography.DialogFamily, typography.DialogSize).Width) + 4;
        var dateWidth = Math.Ceiling(UiTypography.Measure("00.00.00", typography.DialogFamily, typography.DialogSize).Width) + 4;
        var checkWidth = Math.Ceiling(typography.DialogSize * 2) + 4;
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<FoundRow>((row, _) =>
        {
            if (row is null) return new TextBlock();
            var check = new CheckBox { IsChecked = row.Checked, VerticalAlignment = VerticalAlignment.Center, MinWidth = 0, Padding = new Thickness(0) };
            check.IsCheckedChanged += (_, _) => row.Checked = check.IsChecked == true;
            // Fixed size and date columns keep the rows aligned, as the columns of the original's list view.
            var grid = new Grid { ColumnDefinitions = new($"{checkWidth},2*,{sizeWidth},{dateWidth},3*"), ColumnSpacing = 10 };
            grid.Children.Add(check);
            TextBlock Cell(string text, int column, bool right = false)
            {
                var cell = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = right ? TextAlignment.Right : TextAlignment.Left };
                ToolTip.SetTip(cell, text); Grid.SetColumn(cell, column); grid.Children.Add(cell); return cell;
            }
            Cell(Path.GetFileName(row.Found.Folder), 1); Cell(SizeFormat.Short(row.Found.Size), 2, true);
            Cell(row.Found.Modified.ToString("dd.MM.yy"), 3); Cell(row.Found.Folder, 4);
            AutomationProperties.SetName(check, row.Found.Folder);
            return grid;
        });
        // The status bar of the original (StatusBar1): the message of the search, the number of found bases and its time.
        var statusMessage = new TextBlock { Text = "Нажмите кнопку «Найти» для начала поиска", VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(7, 0, 8, 0), Classes = { "single" } };
        var statusCount = new TextBlock { Text = "0", VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
            MinWidth = Math.Round(typography.DialogSize * 4) };
        var statusTime = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center,
            MinWidth = Math.Round(typography.DialogSize * 5) };
        void SetStatus(string text) { statusMessage.Text = text; ToolTip.SetTip(statusMessage, text); }
        ToolTip.SetTip(statusMessage, "Уже добавленные в список базы в результаты не попадают.");
        var statusRow = new Grid { ColumnDefinitions = new("*,Auto,Auto") };
        statusRow.Children.Add(statusMessage); Grid.SetColumn(statusCount, 1); statusRow.Children.Add(statusCount);
        Grid.SetColumn(statusTime, 2); statusRow.Children.Add(statusTime);
        var statusBar = new Border { Background = UiColors.Surface, BorderBrush = UiColors.Line, BorderThickness = new Thickness(0, 1, 0, 0),
            MinHeight = Math.Round(typography.DialogSize * 1.7), Child = statusRow };
        var watch = new System.Diagnostics.Stopwatch();

        void Redraw() { list.ItemsSource = null; list.ItemsSource = results; }
        // The original's result panel: the two flat icon tools (actCheckAll/actUncheckAll), «Список баз:» and the list the
        // found bases are added to (ToolBarResult, Label4 and cbV8iList of FormSearchBases). Our program writes to one list
        // at a time, so the choice shows that list.
        Button Tool(string tip, string icon, System.Action run)
        {
            var button = new Button { IsEnabled = false };
            button.Click += (_, _) => run();
            DialogLayout.Icon(button, icon, tip, typography.DialogIconSize, flat: true);
            return button;
        }
        var checkAll = Tool("Включить все", "check-all", () => { foreach (var row in results) row.Checked = true; Redraw(); });
        var uncheckAll = Tool("Отключить все", "uncheck-all", () => { foreach (var row in results) row.Checked = false; Redraw(); });
        results.CollectionChanged += (_, _) =>
        {
            checkAll.IsEnabled = uncheckAll.IsEnabled = results.Count > 0;
            statusCount.Text = results.Count.ToString();
        };
        var resultTools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        resultTools.Children.Add(checkAll); resultTools.Children.Add(uncheckAll);
        var targetList = sharedList is not null ? library.ListPath : "Локальный список БазоНавигатора";
        var listChoice = new ComboBox { ItemsSource = new[] { targetList }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
            MinWidth = 0, ItemTemplate = DialogLayout.OneLine };
        AutomationProperties.SetName(listChoice, "Список баз для добавления");
        ToolTip.SetTip(listChoice, "Список информационных баз, в который добавляются найденные базы");
        var resultsBar = new Grid { ColumnDefinitions = new("Auto,Auto,*"), ColumnSpacing = 8, VerticalAlignment = VerticalAlignment.Center };
        resultsBar.Children.Add(resultTools);
        var listLabel = new TextBlock { Text = "Список баз:", VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(listLabel, 1); resultsBar.Children.Add(listLabel);
        Grid.SetColumn(listChoice, 2); resultsBar.Children.Add(listChoice);

        var body = new Grid { RowDefinitions = new("Auto,Auto,Auto,*"), RowSpacing = 8 };
        Grid.SetRow(tabs, 1); body.Children.Add(tabs);
        Grid.SetRow(resultsBar, 2); body.Children.Add(resultsBar);
        // As the original's list view: headers «Наименование / Размер / Дата / Папка» over the same columns.
        var header = new Grid { ColumnDefinitions = new($"{checkWidth},2*,{sizeWidth},{dateWidth},3*"), ColumnSpacing = 10, Margin = new Thickness(13, 3, 13, 3) };
        foreach (var (caption, column, right) in new[] { ("Наименование", 1, false), ("Размер", 2, true), ("Дата", 3, false), ("Папка", 4, false) })
        {
            var cell = new TextBlock { Text = caption, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = right ? TextAlignment.Right : TextAlignment.Left };
            Grid.SetColumn(cell, column); header.Children.Add(cell);
        }
        var table = new DockPanel();
        var headerFrame = new Border { Child = header, Background = UiColors.Button, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1, 1, 1, 0) };
        DockPanel.SetDock(headerFrame, Dock.Top); table.Children.Add(headerFrame); table.Children.Add(list);
        // The results and the status bar share the rest of the window, as the list and StatusBar1 of the original.
        var resultsArea = new Grid { RowDefinitions = new("*,Auto") };
        resultsArea.Children.Add(table); Grid.SetRow(statusBar, 1); resultsArea.Children.Add(statusBar);
        Grid.SetRow(resultsArea, 3); body.Children.Add(resultsArea);

        // The two handlers use each other's button, so both are assigned after the handlers exist; a click can only come
        // from the finished dialog, hence the null-forgiving uses inside the handlers.
        Button? start = null, apply = null;
        TextBlock? startCaption = null;
        start = Action("Найти", async () =>
        {
            if (running is not null) { running.Cancel(); return; }
            if (roots.Count == 0) { SetStatus("Добавьте хотя бы одну папку для поиска."); return; }
            running = new CancellationTokenSource(); var token = running.Token;
            startCaption!.Text = "Остановить"; AutomationProperties.SetName(start!, "Остановить");
            apply!.IsEnabled = false; results.Clear(); watch.Restart(); statusTime.Text = ""; SetStatus("Выполняется поиск…");
            var snapshot = library.Bases.ToList(); var folders = roots.ToList(); var filter = Filter();
            var visited = 0; var found = 0;
            var timer = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(300), Avalonia.Threading.DispatcherPriority.Background,
                (_, _) => SetStatus($"Выполняется поиск… Проверено папок: {Volatile.Read(ref visited)}. Найдено: {found}."));
            timer.Start();
            try
            {
                await Task.Run(() =>
                {
                    var listed = BaseFinder.ListedFolders(snapshot);
                    foreach (var item in BaseFinder.Scan(folders, token, count => Volatile.Write(ref visited, count)))
                    {
                        if (BaseFinder.Listed(listed, item.Folder) || !filter.Matches(item)) continue;
                        Avalonia.Threading.Dispatcher.UIThread.Post(() => { results.Add(new FoundRow(item)); found++; });
                    }
                }, token);
                SetStatus($"Поиск завершен. Проверено папок: {visited}.");
            }
            catch (OperationCanceledException) { SetStatus($"Поиск остановлен. Проверено папок: {visited}."); }
            catch (Exception ex) { SetStatus("Поиск прерван: " + LegacyImport.ErrorMessage(ex)); }
            finally
            {
                timer.Stop(); watch.Stop(); running = null;
                startCaption!.Text = "Найти"; AutomationProperties.SetName(start!, "Найти");
                apply.IsEnabled = true;
                statusTime.Text = watch.Elapsed.TotalSeconds.ToString("0.000", CultureInfo.CurrentCulture) + " с";
            }
        });
        startCaption = Face(start, "search-computer", "Найти", typography.DialogIconSize);
        apply = Action("Добавить в список информационных баз", async () =>
        {
            if (adding || running is not null) return;
            var chosen = results.Where(x => x.Checked).ToList();
            if (chosen.Count == 0) { SetStatus("Отметьте базы, которые нужно добавить."); return; }
            string group;
            try { group = newGroup.IsChecked == true ? Groups.Normalize(groupName.Text ?? "") : (groupChoice.SelectedItem as string ?? "/") == "/" ? "" : (string)groupChoice.SelectedItem!; }
            catch (ArgumentException ex) { SetStatus(LegacyImport.ErrorMessage(ex)); return; }
            if (newGroup.IsChecked == true && group.Length == 0) { SetStatus("Введите название новой группы."); return; }
            var text = usePrefix.IsChecked == true ? prefix.Text ?? "" : "";
            // The list may have changed while searching: a base added meanwhile is not added twice.
            var already = BaseFinder.ListedFolders(library.Bases);
            var entries = chosen.Where(x => !BaseFinder.Listed(already, x.Found.Folder)).Select(x => new BaseEntry
            {
                Name = BaseFinder.Name(x.Found, text, addDate.IsChecked == true), Kind = ConnectionKind.File, Location = x.Found.Folder,
                Group = group, PlatformVersion = (version.SelectedItem as string)?.Replace("1С:Предприятие ", "") ?? "8.3"
            }).ToList();
            adding = true; apply!.IsEnabled = false;
            try
            {
                foreach (var entry in entries) entry.Validate();
                var groups = group.Length > 0 && !Groups.All(library).Contains(group, StringComparer.OrdinalIgnoreCase) ? library.Groups.Append(group).ToList() : library.Groups;
                if (entries.Count > 0 && await Persist(library with { Bases = [.. library.Bases, .. entries], Groups = groups }))
                {
                    foreach (var row in chosen) results.Remove(row);
                    collapsed.Clear(); collapsedSections.Clear(); Refresh(entries[0].Id);
                    SetStatus($"Добавлено баз: {entries.Count}." + (chosen.Count > entries.Count ? $" Уже были в списке: {chosen.Count - entries.Count}." : ""));
                    status.Text = $"Добавлено найденных баз: {entries.Count}. " + SourceDescription();
                }
                else if (entries.Count == 0) SetStatus("Отмеченные базы уже есть в списке.");
                else SetStatus(status.Text ?? "Не удалось сохранить.");
            }
            catch (ArgumentException ex) { SetStatus(LegacyImport.ErrorMessage(ex)); }
            finally { adding = false; apply.IsEnabled = running is null; }
        });
        Face(apply, "add-to-list", "Добавить в список информационных баз", typography.DialogIconSize);
        var close = Action("Закрыть", () => dialog.Close()); close.IsCancel = true;
        // The original's command bar (tlCommands): «Найти» and «Добавить в список информационных баз» as flat buttons with
        // their icons above the tabs, a divider between them; «Закрыть» stays in the footer as in the other dialogs.
        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal };
        DialogLayout.Flat(start); start.Margin = new Thickness(0, 0, 6, 6); toolbar.Children.Add(start);
        toolbar.Children.Add(new Border { Width = 1, Height = Math.Round(typography.DialogSize * 1.5), Background = UiColors.Line,
            Margin = new Thickness(2, 4, 8, 0), VerticalAlignment = VerticalAlignment.Top });
        DialogLayout.Flat(apply); apply.Margin = new Thickness(0, 0, 6, 6); toolbar.Children.Add(apply);
        Grid.SetRow(toolbar, 0); body.Children.Add(toolbar);
        var footer = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        footer.Children.Add(close);
        dialog.Closing += (_, e) => { if (adding) e.Cancel = true; else running?.Cancel(); };
        // Compact rows, as the original's list views.
        dialog.Styles.Add(new Style(s => s.OfType<ListBoxItem>()) { Setters = { new Setter(ListBoxItem.PaddingProperty, new Thickness(6, 3)) } });
        // The heading of the dialogs (steps 3v, 4): the window and the list the found bases are added to.
        var heading = BackupDialogs.Heading("Поиск информационных баз", targetList, typography.DialogSize);
        dialog.Content = BackupDialogs.WithHeading(heading, DialogLayout.Frame(body, footer, scrollBody: false));
        typography.ApplyDialog(dialog);
        // The minimum follows the dialog font too: ApplyDialog scales the size, not the limits (audit P4-1 of 06.12).
        dialog.MinWidth *= UiTypography.DialogScale(typography.DialogSize);
        dialog.MinHeight *= UiTypography.DialogScale(typography.DialogSize);
        // The second line of the heading (the list being searched) stays one line with the path ellipsis, as in the other dialogs.
        BackupDialogs.KeepSingleLines(dialog);
        await dialog.ShowDialog(this);
        RestoreListFocus();
    }
}
