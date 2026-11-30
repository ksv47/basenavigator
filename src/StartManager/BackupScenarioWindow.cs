using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using StartManager.Core;

namespace StartManager;

/// <summary>
/// The original's «Сценарий резервирования» (FormBackupScripts.dfm, _Unit186.pas:16707-17892): the sections on the left — «Описание
/// сценария», «Шаблон имени архива», «Место назначения», «Параметры выгрузки» — with the caption of the chosen one above the page;
/// «Закрыть» on the left, «OK» and «Применить» on the right. Not shown, as decided for this program: the tab «FTP» (a stub in the
/// original), RAR and the section «Дополнительные действия» (disabled there). Shown although the original hides it: the panel
/// «Параметры архивирования» (compression and volumes of a ZIP); added: «Хранить копий». «Применить» and «OK» save at once.
/// </summary>
internal sealed class BackupScenarioWindow : Window
{
    public const string Caption = "Сценарий резервирования";
    private const string FolderMessage = "Каталог содержит некорректные символы!";
    private static readonly string[] Sections = ["Описание сценария", "Шаблон имени архива", "Место назначения", "Параметры выгрузки"];
    // The original's list of compression methods and of volume presets (cbCompression, cbSplitVolumePreset).
    private static readonly string[] Compressions = ["SAVE", "FAST", "NORMAL", "MAXIMUM", "ULTRA (много памяти)"];
    private static readonly string[] Splits = ["Без разделения", "Определить", "50 МБ", "100 МБ", "200 МБ", "500 МБ"];
    // What each macro stands for; the original's MemoInfo, in the order of BackupName.Macros.
    private static readonly string[] MacroHelp =
    [
        "{IBName} - Наименование информационной базы", "{Prefix} - Префикс из свойств информационной базы", "{Comp_Name} - Имя компьютера",
        "{Date2} - Дата в формате ГГММДД", "{Date4} - Дата в формате ГГГГММДД", "{Y2} - Год (две цифры)", "{Y4} - Год (четыре цифры)",
        "{MM} - Месяц (две цифры)", "{M} - Месяц", "{DD} - День (две цифры)", "{D} - День", "{HH} - Час (две цифры)", "{H} - Час",
        "{NN} - Минуты (две цифры)", "{N} - Минуты", "{SS} - Секунды (две цифры)", "{S} - Секунды"
    ];

    private BackupScenario scenario;
    private bool isNew, saving;
    private readonly Func<BackupScenario, Task<string?>> save;
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap, Foreground = UiColors.Error };
    private readonly ListBox navigation;
    private readonly TextBlock pageTitle = new() { FontWeight = FontWeight.SemiBold, Foreground = UiColors.SectionText, TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer page = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly Control[] pages;
    private readonly TextBox name, description, template, folder1, folder2, folder3;
    private readonly CheckBox useFolder1, useFolder2, useFolder3;
    private readonly RadioButton[] formats;
    private readonly ComboBox compression, split;
    private readonly NumericUpDown volumeSize, keepCopies;
    private readonly Control archivePanel;
    private readonly Control[] firstFields;
    private readonly Dictionary<BackupScenarioField, Control> fields;
    private BackupScenarioField? problemField;
    private readonly UiTypography typography;

    /// <summary>Whether a save succeeded while the window was open (the list behind it is read again).</summary>
    public bool Saved { get; private set; }

    /// <param name="save">Writes the scenario; returns the error to show or null.</param>
    public BackupScenarioWindow(BackupScenario scenario, bool isNew, Func<BackupScenario, Task<string?>> save, UiTypography typography)
    {
        this.scenario = scenario; this.isNew = isNew; this.save = save; this.typography = typography;
        Width = 640; Height = 420; MinWidth = 380; MinHeight = 320; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; CanMaximize = false; CanMinimize = false;
        UpdateTitle();
        Closing += (_, e) => { if (saving) e.Cancel = true; };

        // 1. «Описание сценария».
        name = Field("Наименование", scenario.Name);
        description = Field("Краткое описание", scenario.Description);
        var previousName = scenario.Name;
        name.TextChanged += (_, _) =>
        {
            var typed = name.Text ?? "";
            description.Text = BackupScenarioEdit.FollowName(description.Text ?? "", previousName, typed);
            previousName = typed;
        };
        var describe = Panel();
        describe.Children.Add(DialogLayout.Label("Наименование:")); describe.Children.Add(name);
        describe.Children.Add(DialogLayout.Label("Краткое описание:")); describe.Children.Add(description);
        // The paragraphs of the pages are the tips of their fields, shown also by the keyboard focus (step 3v).
        ToolTip.SetTip(description, "Пустое описание повторяет наименование."); DialogLayout.TipOnFocus(description);

        // 2. «Шаблон имени архива».
        template = Field("Шаблон имени файла архива", scenario.Template);
        template.LostFocus += (_, _) => ShowTemplateProblem();
        var naming = Panel();
        naming.Children.Add(DialogLayout.Label("Шаблон имени файла архива:")); naming.Children.Add(template);
        naming.Children.Add(DialogLayout.Label("В имени файла можно использовать следующие переменные:"));
        var help = new SelectableTextBlock { Text = string.Join(Environment.NewLine, MacroHelp), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(help, "Переменные шаблона имени файла");
        // On the window's colour in a frame, as the original's list of the variables (step 3v); it has no scroll of its own.
        naming.Children.Add(new Border { BorderBrush = UiColors.Line, BorderThickness = new Thickness(1), Background = UiColors.Surface, Padding = new Thickness(8, 6), Child = help });
        ToolTip.SetTip(template, "Точки заменяются на «-», расширение добавляется по формату выгрузки; при пустом префиксе начальный «_» убирается.");
        DialogLayout.TipOnFocus(template);

        // 3. «Место назначения»: the original's tab «Мой компьютер» (the tab «FTP» is not shown); its caption is not repeated —
        // the folders stand on the page at once (user's decision of 15.11, step 3v).
        useFolder1 = Check(" Выполнить выгрузку на компьютер или сетевой диск", scenario.UseFolder1, "Выполнить выгрузку на компьютер или сетевой диск");
        folder1 = FolderField("1. Каталог", scenario.Folder1);
        folder1.PlaceholderText = "Будет использован каталог по-умолчанию";
        ToolTip.SetTip(folder1, "Пусто — каталог из свойств базы, общий «Каталог по-умолчанию» или каталог Backup рядом с файловой базой");
        useFolder2 = Check(" 2. Каталог:", scenario.UseFolder2, "2. Каталог: использовать");
        folder2 = FolderField("2. Каталог", scenario.Folder2);
        useFolder3 = Check(" 3. Каталог:", scenario.UseFolder3, "3. Каталог: использовать");
        folder3 = FolderField("3. Каталог", scenario.Folder3);
        var otherCaption = DialogLayout.Label("Дополнительно выгрузить в другие каталоги:");
        var first = new StackPanel { Spacing = 6, Margin = new Thickness(16, 0, 0, 0) };
        first.Children.Add(DialogLayout.Label("1. Каталог:")); first.Children.Add(folder1);
        var others = new StackPanel { Spacing = 8, Margin = new Thickness(16, 0, 0, 0) };
        others.Children.Add(otherCaption);
        // «2./3. Каталог:» and the field on one row, as the original; the field goes under the flag only when it would be left too
        // narrow (DialogLayout.Inline; Grok audit 3v, P2: Field stacked them in the 640 window).
        others.Children.Add(Indented(DialogLayout.Inline(useFolder2, folder2)));
        others.Children.Add(Indented(DialogLayout.Inline(useFolder3, folder3)));
        void Refresh()
        {
            // As the original's FormRefresh: the flag enables the folders; «2.» and «3.» also need their own flags.
            var on = useFolder1.IsChecked == true;
            folder1.IsEnabled = useFolder2.IsEnabled = useFolder3.IsEnabled = otherCaption.IsEnabled = on;
            otherCaption.Opacity = on ? 1 : .6;
            folder2.IsEnabled = on && useFolder2.IsChecked == true;
            folder3.IsEnabled = on && useFolder3.IsChecked == true;
        }
        useFolder1.IsCheckedChanged += (_, _) => Refresh(); useFolder2.IsCheckedChanged += (_, _) => Refresh(); useFolder3.IsCheckedChanged += (_, _) => Refresh();
        Refresh();
        foreach (var (box, field) in new[] { (folder1, BackupScenarioField.Folder1), (folder2, BackupScenarioField.Folder2), (folder3, BackupScenarioField.Folder3) })
            box.LostFocus += (_, _) => ShowFolderProblem(box, field);
        var target = Panel();
        target.Children.Add(useFolder1); target.Children.Add(first); target.Children.Add(others);
        target.Children.Add(Muted("Допускается использование всех переменных, применяемых для шаблона имени файла архива. " +
            "Готовый файл копируется в отмеченные каталоги «2.» и «3.» после выгрузки."));

        // 4. «Параметры выгрузки»: the original's rgFormat without RAR, its panel «Параметры архивирования» shown, and «Хранить копий».
        var formatCaptions = new[] { "Выгрузка информационной базы (*.dt)", "Выгрузка структуры конфигурации (*.cf)",
            "Архивирование данных ZIP (*.zip)  [только для файлового варианта]" };
        formats = [.. formatCaptions.Select((caption, index) =>
        {
            var radio = new RadioButton { Content = DialogLayout.Label(caption), GroupName = "backup-format", IsChecked = (int)scenario.Format == index };
            AutomationProperties.SetName(radio, caption); return radio;
        })];
        compression = Choice("Сжатие", Compressions, (int)scenario.Compression);
        split = Choice("Разделение", Splits, (int)scenario.Split);
        // No range on the controls: a typed value out of range is refused by the check with its message, never clamped or reverted
        // silently into another policy (Grok audit, part 3).
        volumeSize = new NumericUpDown { Minimum = decimal.MinValue, Maximum = decimal.MaxValue, Increment = 1, FormatString = "0", Value = scenario.VolumeSize,
            ClipValueToMinMax = false, MinWidth = 120, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(volumeSize, "Размер тома, МБ");
        keepCopies = new NumericUpDown { Minimum = decimal.MinValue, Maximum = decimal.MaxValue, Increment = 1, FormatString = "0", Value = scenario.KeepCopies,
            ClipValueToMinMax = false, MinWidth = 120, HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(keepCopies, "Хранить копий");
        // Captions on the left of their fields, in the page's caption column. The original's «Разделение: [ ] Размер тома: [ ] МБ» row
        // does not fit the page of the 640 window (the volume went under its list and the caption hung between): «Размер тома:» has
        // its own row (step 3v, live check).
        split.HorizontalAlignment = HorizontalAlignment.Left; split.MinWidth = Math.Round(typography.DialogSize * 12);
        compression.HorizontalAlignment = HorizontalAlignment.Left; compression.MinWidth = split.MinWidth;
        var volumeRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        volumeRow.Children.Add(volumeSize);
        volumeRow.Children.Add(new TextBlock { Text = "МБ", VerticalAlignment = VerticalAlignment.Center });
        var archive = Panel();
        archive.Children.Add(DialogLayout.Field("Сжатие:", compression));
        archive.Children.Add(DialogLayout.Field("Разделение:", split));
        archive.Children.Add(DialogLayout.Field("Размер тома:", volumeRow));
        ToolTip.SetTip(split, "Тома — части «имя.zip.001», «.002»…; их открывает 7-Zip. Для форматов DT и CF эти параметры не применяются.");
        DialogLayout.TipOnFocus(split);
        // Groups with a line under the caption, as the base's properties (step 3a), for the original's GroupBoxes (step 3v).
        archivePanel = DialogLayout.Group("Параметры архивирования", archive, typography.DialogSize, line: true);
        void Archive()
        {
            // The panel stays in view; its fields apply to a ZIP only. «Размер тома» is for «Определить», as in the original.
            var zip = formats[2].IsChecked == true;
            compression.IsEnabled = split.IsEnabled = zip;
            // The whole row, so its caption «Размер тома:» and «МБ» are grey with the field (Linux check 3v, Н3).
            volumeRow.IsEnabled = zip && split.SelectedIndex == (int)BackupSplit.Custom;
        }
        foreach (var radio in formats) radio.IsCheckedChanged += (_, _) => Archive();
        split.SelectionChanged += (_, _) => Archive();
        Archive();
        var formatList = new StackPanel { Spacing = 6 };
        foreach (var radio in formats) formatList.Children.Add(radio);
        // The arrows move between the formats as in the original's radio group.
        foreach (var radio in formats)
            radio.KeyDown += (_, e) =>
            {
                var step = e.Key switch { Key.Down or Key.Right => 1, Key.Up or Key.Left => -1, _ => 0 };
                if (step == 0 || e.KeyModifiers != KeyModifiers.None) return;
                var next = formats[(Array.IndexOf(formats, radio) + step + formats.Length) % formats.Length];
                next.IsChecked = true; next.Focus(); e.Handled = true;
            };
        var keep = Panel();
        keep.Children.Add(DialogLayout.Field("Хранить копий:", keepCopies));
        ToolTip.SetTip(keepCopies, "0 — хранить все. После успешной выгрузки удаляются самые старые копии этой базы по этому сценарию сверх указанного числа " +
            "(только файлы из списка выгрузок, во всех каталогах сценария).");
        DialogLayout.TipOnFocus(keepCopies);
        var unload = new StackPanel { Spacing = 16 };
        unload.Children.Add(DialogLayout.Group("Варианты форматов выгрузки данных", formatList, typography.DialogSize, line: true));
        unload.Children.Add(archivePanel);
        unload.Children.Add(DialogLayout.Group("Хранение копий", keep, typography.DialogSize, line: true));
        // The captions of the page in one column by the right edge, as the base's properties (step 3v).
        unload.SetValue(DialogLayout.RightCaptionsProperty, true); DialogLayout.AlignCaptions(unload);

        pages = [describe, naming, target, unload];
        // Inside the frame of the page, as the pages of the base's properties (step 3v).
        foreach (var shown in pages) shown.Margin = new Thickness(8, 6, 8, 8);
        // The original's FormSetFocus: «1. Каталог» on the destination page when it can take the focus, else the flag above it.
        firstFields = [name, template, folder1, formats[0]];
        fields = new()
        {
            [BackupScenarioField.Name] = name, [BackupScenarioField.Description] = description, [BackupScenarioField.Template] = template,
            [BackupScenarioField.Folder1] = folder1, [BackupScenarioField.Folder2] = folder2, [BackupScenarioField.Folder3] = folder3,
            [BackupScenarioField.Format] = formats[0], [BackupScenarioField.VolumeSize] = volumeSize, [BackupScenarioField.KeepCopies] = keepCopies
        };
        // A problem shown goes as soon as the field it is about (or a control that decides it) changes (Grok audit, part 3).
        name.TextChanged += (_, _) => Changed(BackupScenarioField.Name);
        description.TextChanged += (_, _) => Changed(BackupScenarioField.Description);
        template.TextChanged += (_, _) => Changed(BackupScenarioField.Template);
        folder1.TextChanged += (_, _) => Changed(BackupScenarioField.Folder1);
        folder2.TextChanged += (_, _) => Changed(BackupScenarioField.Folder2);
        folder3.TextChanged += (_, _) => Changed(BackupScenarioField.Folder3);
        useFolder1.IsCheckedChanged += (_, _) => Changed(BackupScenarioField.Folder1, BackupScenarioField.Folder2, BackupScenarioField.Folder3);
        useFolder2.IsCheckedChanged += (_, _) => Changed(BackupScenarioField.Folder2);
        useFolder3.IsCheckedChanged += (_, _) => Changed(BackupScenarioField.Folder3);
        foreach (var radio in formats) radio.IsCheckedChanged += (_, _) => Changed(BackupScenarioField.Format, BackupScenarioField.VolumeSize);
        split.SelectionChanged += (_, _) => Changed(BackupScenarioField.VolumeSize);
        volumeSize.ValueChanged += (_, _) => Changed(BackupScenarioField.VolumeSize);
        keepCopies.ValueChanged += (_, _) => Changed(BackupScenarioField.KeepCopies);

        // The original's button group has no numbers; Alt+1…Alt+4 still choose the sections.
        navigation = new ListBox { ItemsSource = Sections, SelectedIndex = 0,
            Background = UiColors.Field, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1) };
        navigation.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((value, _) => DialogLayout.Label(value ?? ""));
        AutomationProperties.SetName(navigation, "Разделы сценария");
        ToolTip.SetTip(navigation, "Alt+1 — Описание сценария; Alt+2 — Шаблон имени архива; Alt+3 — Место назначения; Alt+4 — Параметры выгрузки");
        navigation.SelectionChanged += (_, _) => ShowSection(Math.Max(0, navigation.SelectedIndex), false);
        // The sections as the pressed buttons of the base's properties (step 3a).
        DialogLayout.Sections(navigation, typography);
        // The original's page control with hidden tabs: a 1 px frame round the page; its scroll bar always there, so a page that only
        // just fits does not switch between two layouts (as the base's properties, step 3v).
        page.VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Visible;
        var pageFrame = new Border { BorderBrush = UiColors.Line, BorderThickness = new Thickness(1), Child = page };
        // The title of the section across the window over the sections and the page, without a line (the original's lbTitle, step 3v).
        var body = new Grid { ColumnDefinitions = new("190,*"), RowDefinitions = new("Auto,Auto,*"), ColumnSpacing = 6, RowSpacing = 8 };
        // Bold, about 4/3 of the dialog font, as the headings of the backup windows and the new base window (Codex audit 3v, P3).
        pageTitle.FontWeight = FontWeight.Bold; pageTitle.FontSize = Math.Round(typography.DialogSize * 4 / 3);
        Grid.SetColumnSpan(pageTitle, 2); body.Children.Add(pageTitle);
        Grid.SetRow(navigation, 1); Grid.SetRowSpan(navigation, 2); body.Children.Add(navigation);
        Grid.SetRow(pageFrame, 1); Grid.SetColumn(pageFrame, 1); Grid.SetRowSpan(pageFrame, 2); body.Children.Add(pageFrame);
        // A narrow window puts the sections above the page, as the base properties do.
        body.SizeChanged += (_, _) =>
        {
            var narrow = body.Bounds.Width < 560;
            // At most 40 % of the window: a wider font (DejaVu on Linux at 22) made the column as wide as «Шаблон имени архива» and
            // left the page too narrow for its lists (Linux check 3v, Н1); a longer section name wraps instead.
            var width = Math.Min(Math.Max(170, Sections.Max(x => UiTypography.Measure(x, FontFamily, FontSize).Width) + 36), Math.Floor(body.Bounds.Width * 0.4));
            body.ColumnDefinitions[0].Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(width);
            body.ColumnDefinitions[1].Width = narrow ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
            body.ColumnSpacing = narrow ? 0 : 6;
            Grid.SetRowSpan(navigation, narrow ? 1 : 2); navigation.MaxHeight = narrow ? Math.Max(100, FontSize * 4 + 24) : double.PositiveInfinity;
            Grid.SetColumn(pageFrame, narrow ? 0 : 1); Grid.SetRow(pageFrame, narrow ? 2 : 1); Grid.SetRowSpan(pageFrame, narrow ? 1 : 2);
        };

        // As the original: «Закрыть» on the left, «OK» and «Применить» on the right.
        var close = SettingsWindow.Command("Закрыть", () => Close()); close.IsCancel = true;
        var ok = SettingsWindow.Command("OK", async () => { if (await Commit()) Close(); });
        var apply = SettingsWindow.Command("Применить", async () => await Commit());
        ToolTip.SetTip(ok, "Сохранить сценарий и закрыть окно · Ctrl+Enter");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 2 };
        actions.Children.Add(ok); actions.Children.Add(apply);
        // The message on one line between «Закрыть» and «OK», as the bottom bar of the base's properties (step 3v).
        var buttons = DialogLayout.Footer(this, message, close, actions, () => typography);
        // At least 8 × the font, as the buttons of the settings (step 3v).
        foreach (var button in new[] { close, ok, apply }) button.MinWidth = Math.Round(typography.DialogSize * 8);
        // The original's TabOrder: «OK», «Применить», then «Закрыть» (on the left).
        KeyboardNavigation.SetTabIndex(actions, 0); KeyboardNavigation.SetTabIndex(close, 1);
        Content = DialogLayout.Frame(body, buttons, scrollBody: false);

        KeyDown += async (_, e) =>
        {
            if (e.KeyModifiers == KeyModifiers.Alt && e.Key is >= Key.D1 and <= Key.D4) { navigation.SelectedIndex = e.Key - Key.D1; e.Handled = true; }
            else if (e.KeyModifiers == KeyModifiers.Alt && e.Key is >= Key.NumPad1 and <= Key.NumPad4) { navigation.SelectedIndex = e.Key - Key.NumPad1; e.Handled = true; }
            else if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control) { e.Handled = true; if (await Commit()) Close(); }
        };
        typography.ApplyDialog(this);
        MinWidth *= UiTypography.DialogScale(typography.DialogSize); MinHeight *= UiTypography.DialogScale(typography.DialogSize);
        // The least window keeps the three buttons in one row at any font, as «Выполнение сценария» (step 3v; at font 22 «Применить»
        // stood past the right edge): each is its text with the padding (10 + border) and its margin of 6, or 8 × the font; the gap
        // between «OK» and «Применить», the two gaps of the footer, the frame's margins and a little room.
        double ButtonWidth(string text) =>
            Math.Max(Math.Round(typography.DialogSize * 8), Math.Ceiling(UiTypography.Measure(text, typography.DialogFamily, typography.DialogSize).Width) + 22) + 6;
        MinWidth = Math.Max(MinWidth, Math.Ceiling(ButtonWidth("Закрыть") + ButtonWidth("OK") + ButtonWidth("Применить") + 2 + 16 + 24 + 8));
        ShowSection(0, false);
        Opened += (_, _) => Dispatcher.UIThread.Post(() => { name.Focus(); name.SelectAll(); }, DispatcherPriority.Input);
    }

    private void UpdateTitle() => Title = isNew ? Caption + " (Новый)" : Caption;

    private void ShowSection(int index, bool focus)
    {
        if (navigation.SelectedIndex != index) navigation.SelectedIndex = index;
        page.Content = pages[index]; pageTitle.Text = Sections[index];
        // The original's FormSetFocus: the first field of the section.
        if (focus) Focus(firstFields[index], index);
    }

    /// <summary>Focuses a field, or the first one of its section that can take the focus (a disabled «1. Каталог» gives it to its flag).</summary>
    private void Focus(Control target, int section) => Dispatcher.UIThread.Post(() =>
    {
        if (target.IsEffectivelyEnabled) target.Focus();
        else if (firstFields[section].IsEffectivelyEnabled) firstFields[section].Focus();
        else if (section == 2) useFolder1.Focus();
    }, DispatcherPriority.Input);

    private void ShowProblem(string text, BackupScenarioField field) { message.Foreground = UiColors.Error; message.Text = text; problemField = field; }

    private void Changed(params BackupScenarioField[] changed)
    {
        if (problemField is { } shown && changed.Contains(shown)) { message.Text = ""; problemField = null; }
    }

    /// <summary>The scenario as the fields give it; the ID and unknown fields stay.</summary>
    private BackupScenario Read() => scenario with
    {
        Name = Text(name), Description = Text(description), Template = Text(template),
        UseFolder1 = useFolder1.IsChecked == true, Folder1 = Text(folder1),
        UseFolder2 = useFolder2.IsChecked == true, Folder2 = Text(folder2),
        UseFolder3 = useFolder3.IsChecked == true, Folder3 = Text(folder3),
        Format = (BackupFormat)Math.Max(0, Array.FindIndex(formats, x => x.IsChecked == true)),
        Compression = (BackupCompression)Math.Max(0, compression.SelectedIndex), Split = (BackupSplit)Math.Max(0, split.SelectedIndex),
        // Commit refuses an empty or fractional number that applies (NumberProblem) before this; one that does not apply (the size of a
        // DT/CF or of an archive not split by «Определить») reads as an impossible value and keeps the saved one (Normalize, the model's check).
        VolumeSize = volumeSize.Value is { } volume && volume == decimal.Truncate(volume) && volume is >= 0 and <= BackupScenario.MaxVolumeSize ? (int)volume : -1,
        KeepCopies = keepCopies.Value is { } kept && kept == decimal.Truncate(kept) && kept is >= 0 and <= BackupScenario.MaxKeepCopies ? (int)kept : -1
    };

    // Also a stored text that came with control characters (an inactive folder included) is saved without them.
    private static string Text(TextBox box) => BackupScenarioEdit.WithoutControls(box.Text ?? "").Trim();

    private async Task<bool> Commit()
    {
        if (saving) return false;
        var zip = formats[2].IsChecked == true;
        var numbers = BackupScenarioEdit.NumberProblem(keepCopies.Value, volumeSize.Value, zip && split.SelectedIndex == (int)BackupSplit.Custom);
        var read = Read();
        // A size that does not apply and is not a valid number keeps the saved one, also for a ZIP not split by «Определить».
        if (read.VolumeSize < 0) read = read with { VolumeSize = scenario.VolumeSize };
        var next = BackupScenarioEdit.Normalize(read, scenario);
        if ((numbers ?? BackupScenarioEdit.Problem(next, OperatingSystem.IsWindows())) is { } problem)
        {
            ShowProblem(problem.Message, problem.Field);
            ShowSection(problem.Section, false);
            Focus(problem.Field == BackupScenarioField.Format ? formats.FirstOrDefault(x => x.IsChecked == true) ?? formats[0] : fields[problem.Field], problem.Section);
            return false;
        }
        saving = true; IsEnabledForSave(false);
        message.Foreground = UiColors.Muted; message.Text = "Сохранение сценария…"; problemField = null;
        try
        {
            var failure = await save(next);
            if (failure is not null) { message.Foreground = UiColors.Error; message.Text = failure; return false; }
            scenario = next; isNew = false; Saved = true; UpdateTitle();
            message.Foreground = UiColors.Muted; message.Text = "Сценарий сохранён.";
            return true;
        }
        finally { saving = false; IsEnabledForSave(true); }
    }

    private void IsEnabledForSave(bool enabled) { if (Content is Control content) content.IsEnabled = enabled; }

    private void ShowTemplateProblem()
    {
        if (BackupScenarioEdit.TemplateMessage(template.Text ?? "") is { } wrong) ShowProblem(wrong, BackupScenarioField.Template);
    }

    private void ShowFolderProblem(TextBox box, BackupScenarioField field)
    {
        if (box.IsEffectivelyEnabled && BackupScenarioEdit.InvalidFolder(box.Text ?? "", OperatingSystem.IsWindows())) ShowProblem(FolderMessage, field);
    }

    private static StackPanel Panel() => new() { Spacing = 8 };
    private static TextBlock Muted(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = UiColors.Muted };
    private static Control Indented(Control control) { control.Margin = new Thickness(16, 0, 0, 0); return control; }

    private static TextBox Field(string automation, string value)
    {
        var box = new TextBox { Text = value };
        AutomationProperties.SetName(box, automation);
        // Control characters (a pasted tab or line break) are dropped as they come in: the model refuses them in every field.
        box.TextChanged += (_, _) =>
        {
            if (box.Text is not { } text || BackupScenarioEdit.WithoutControls(text) is var clean && clean == text) return;
            var caret = Math.Max(0, box.CaretIndex - (text.Length - clean.Length));
            box.Text = clean; box.CaretIndex = Math.Min(caret, clean.Length);
        };
        return box;
    }

    private static CheckBox Check(string caption, bool on, string automation)
    {
        var box = new CheckBox { Content = DialogLayout.Label(caption), IsChecked = on };
        AutomationProperties.SetName(box, automation); return box;
    }

    private static ComboBox Choice(string automation, string[] items, int selected)
    {
        var box = new ComboBox { ItemsSource = items, SelectedIndex = Math.Clamp(selected, 0, items.Length - 1), HorizontalAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(box, automation); return box;
    }

    /// <summary>The original's TKAVButtonedEdit as the common path field (step 3v): a folder icon on the left and «…» inside on the right.</summary>
    private TextBox FolderField(string automation, string value)
    {
        var box = Field(automation, value);
        return DialogLayout.PathBox(box, "folder", typography.DialogIconSize, "Выбрать каталог: " + automation, async () =>
        {
            try
            {
                var chosen = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = automation, AllowMultiple = false });
                if (chosen.FirstOrDefault()?.TryGetLocalPath() is { } path) box.Text = path;
            }
            catch (Exception ex) { message.Foreground = UiColors.Error; message.Text = LegacyImport.ErrorMessage(ex); }
        });
    }
}
