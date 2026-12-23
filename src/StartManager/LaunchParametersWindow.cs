using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using StartManager.Core;

namespace StartManager;

internal sealed class LaunchParametersWindow : Window
{
    /// <param name="editString">The window of «…» at «Дополнительные параметры» of the properties (the original's FormSelectParams
    /// opened by edtParamsRightButtonClick): nothing is launched, «Продолжить» gives back the string (<see cref="string"/>) for
    /// the field. The original shows its check boxes there too but takes only the string back; here they are hidden.</param>
    /// <remarks>The look of the original's form (step 3 of reports/settings-look-20261111/plan.md, comparison
    /// reports/launch-look-20261129/compare.md): the white heading with the base's name, «Строка параметров» above its field with «×»,
    /// the catalog filling the height with the description of the selected key under it, the check boxes under a line, «Использовать
    /// версию» with one editable list on the line of the buttons. The window applies <paramref name="typography"/> itself: its least
    /// size follows the font.</remarks>
    private static IReadOnlyList<LaunchParameters.Parameter> ReadCustomKeys(string? keysFile)
    {
        if (keysFile is null) return [];
        try { return new LaunchKeysStore(keysFile).Load(); }
        // A damaged UTF-8 file with a BOM must not block the window: the built-in catalog stays (G4 of the Grok review).
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.DecoderFallbackException) { return []; }
    }

    public LaunchParametersWindow(BaseEntry entry, bool designer, UiTypography typography, bool editString = false, string? keysFile = null)
    {
        Title = designer ? "Параметры запуска конфигуратора" : "Параметры запуска 1С:Предприятие 8";
        // As the original FormSelectParams: client 543×464 at 8 pt, the least 400×450, only «×» in the title bar.
        Width = 560; Height = 470; MinWidth = 400; MinHeight = 420;
        CanMaximize = false; CanMinimize = false;
        // Without the launch check boxes the window is as tall as its content: no empty space above the buttons (Linux re-check 27.10).
        if (editString) { SizeToContent = SizeToContent.Height; MinHeight = 300; }
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var error = new TextBlock { Foreground = UiColors.Error };

        // «Строка параметров» above its field, «×» inside clears it (the original's edtParams with its right button).
        var parameters = new TextBox { Text = entry.EffectiveParameters };
        AutomationProperties.SetName(parameters, "Строка параметров");
        ToolTip.SetTip(parameters, editString
            ? "Значения с пробелами заключайте в двойные кавычки. «Продолжить» переносит строку в свойства базы; она сохраняется кнопкой «Сохранить»."
            : "Значения с пробелами заключайте в двойные кавычки. Настройки этого окна действуют только на один запуск.");
        DialogLayout.TipOnFocus(parameters);
        parameters.InnerRightContent = DialogLayout.Ellipsis("Очистить строку параметров", () =>
        {
            parameters.Text = ""; parameters.Focus(); return Task.CompletedTask;
        }, "×");
        var top = new StackPanel { Spacing = 4 };
        top.Children.Add(DialogLayout.Label("Строка параметров"));
        top.Children.Add(parameters);
        top.Children.Add(ParameterHint.For(parameters));

        // The built-in keys and the own dictionary of «Список параметров запуска» (v8keys.smc); a built-in key wins a duplicate.
        var custom = ReadCustomKeys(keysFile);
        var catalog = LaunchParameters.Catalog.Concat(custom.Where(x => !LaunchParameters.Catalog.Any(y => y.Key.Equals(x.Key, StringComparison.OrdinalIgnoreCase)))).ToList();
        var keys = new ListBox { ItemsSource = catalog, SelectedIndex = 0, MinHeight = 80,
            Background = UiColors.Field, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1) };
        AutomationProperties.SetName(keys, "Справочник параметров запуска");
        // The rows of the original's grid: a line and a little room; the selected one yellow, as the main list (step 3v, «Список выгрузок»).
        var line = Math.Ceiling(UiTypography.Measure("Йру", typography.DialogFamily, typography.DialogSize).Height);
        keys.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
            { Setters = { new Setter(ListBoxItem.PaddingProperty, new Thickness(6, 1)), new Setter(Layoutable.MinHeightProperty, line + 5) } });
        DialogLayout.YellowSelection(keys);
        // «Параметр | Описание» as the original grid; the key column follows the font, a long description ends with an ellipsis.
        // The width is taken from the font each key cell actually has (the dialog font is applied after the cells are made) and in its
        // weight, and follows a change of it: /DebuggerURL at 22 pt no longer pushes its description out of line (Linux check 27.10).
        void FitKey(TextBlock cell)
        {
            void Fit() => cell.MinWidth = catalog.Select(x => x.Key).Append("Параметр").Max(x => new FormattedText(x,
                System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(cell.FontFamily, FontStyle.Normal, cell.FontWeight),
                cell.FontSize, Brushes.Black).Width) + 8;
            cell.AttachedToVisualTree += (_, _) => Fit();
            cell.PropertyChanged += (_, e) =>
            {
                if (e.Property == TextBlock.FontSizeProperty || e.Property == TextBlock.FontFamilyProperty || e.Property == TextBlock.FontWeightProperty) Fit();
            };
        }
        keys.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<LaunchParameters.Parameter>((item, _) =>
        {
            var row = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 10 };
            var key = new TextBlock { Text = item?.Key }; FitKey(key);
            var description = new TextBlock { Text = item?.Description, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(row, item?.Description);
            row.Children.Add(key); row.Children.Add(description); Grid.SetColumn(description, 1); return row;
        });
        // The original grid's headers «Параметр | Описание параметра»; the columns of the rows (6 px padding, the key's width).
        var keysHeader = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 10, Margin = new Thickness(7, 2, 7, 2) };
        var keyCaption = new TextBlock { Text = "Параметр" }; FitKey(keyCaption);
        var descriptionCaption = new TextBlock { Text = "Описание параметра" };
        keysHeader.Children.Add(keyCaption); Grid.SetColumn(descriptionCaption, 1); keysHeader.Children.Add(descriptionCaption);
        var header = new Border { Child = keysHeader, Background = UiColors.Button, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1, 1, 1, 0),
            Margin = new Thickness(0, 4, 0, -6) };
        // The original's lbStatus: the selected key and its description, grey, under the grid; a long one wraps to a second line.
        var described = new TextBlock { Foreground = UiColors.Muted, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
        AutomationProperties.SetName(described, "Описание выбранного параметра");
        void Describe() => described.Text = keys.SelectedItem is LaunchParameters.Parameter shown ? shown.Key + " — " + shown.Description : "";

        // No placeholder: it was cut in the narrow field beside «Добавить параметр» (Linux re-check 27.10); the caption says it.
        var value = new TextBox();
        AutomationProperties.SetName(value, "Значение параметра");
        ToolTip.SetTip(value, "Значение выбранного параметра: добавляется после ключа");
        var add = SettingsWindow.Command("Добавить параметр", () => { });
        add.Margin = default; add.HorizontalContentAlignment = HorizontalAlignment.Center;
        keys.SelectionChanged += (_, _) => { value.IsEnabled = keys.SelectedItem is LaunchParameters.Parameter { Value: true }; Describe(); };
        Describe();
        add.Click += (_, _) =>
        {
            if (keys.SelectedItem is not LaunchParameters.Parameter selected) return;
            var suffix = selected.Key + (selected.Value ? " " + LaunchParameters.Quote(value.Text ?? "") : "");
            parameters.Text = string.IsNullOrWhiteSpace(parameters.Text) ? suffix : parameters.Text.TrimEnd() + " " + suffix;
            error.Text = ""; parameters.Focus(); parameters.CaretIndex = parameters.Text.Length;
        };
        keys.DoubleTapped += (_, _) => add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var valueRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8 };
        valueRow.Children.Add(value); valueRow.Children.Add(add); Grid.SetColumn(add, 1);

        var admin = new CheckBox { Content = DialogLayout.Label("Запустить от имени администратора"),
            IsVisible = OperatingSystem.IsWindows(), IsEnabled = !Core.Launcher.IsElevated() };
        // A base started as administrator always is: the box is on and locked, as the original's FAppRunAsAdmin.
        if (entry.RunAsAdmin && OperatingSystem.IsWindows()) { admin.IsChecked = true; admin.IsEnabled = false; }
        var useProcessing = new CheckBox { Content = DialogLayout.Label("Запустить обработку:"),
            IsChecked = entry.ExternalProcessing.Length > 0, IsEnabled = !designer };
        AutomationProperties.SetName(useProcessing, "Запустить обработку");
        ToolTip.SetTip(useProcessing, designer ? "Внешняя обработка выполняется только в режиме 1С:Предприятия" : "Запустить внешнюю обработку при открытии базы");
        ToolTip.SetShowOnDisabled(useProcessing, true);
        var processing = new ProcessingEditor(this, entry.ExternalProcessing, error);
        processing.IsEnabled = !designer && useProcessing.IsChecked == true;
        useProcessing.IsCheckedChanged += (_, _) => processing.IsEnabled = !designer && useProcessing.IsChecked == true;
        // The original's PanelEpf: a line above, then the two check boxes.
        var launchRows = new StackPanel { Spacing = 6 };
        launchRows.Children.Add(admin);
        launchRows.Children.Add(DialogLayout.Inline(useProcessing, processing));
        var launchOnly = new Border { Child = launchRows, BorderBrush = UiColors.Line, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 8, 0, 0), Margin = new Thickness(0, 4, 0, 0), IsVisible = !editString };

        // «Использовать версию:» and one list of the installed versions, which also takes a typed 8.3 or 8.3.27 (the original's
        // chkUseVersion and cbVersions on the line of the buttons; decision of the user 29.11).
        var useVersion = new CheckBox { Content = DialogLayout.Label("Использовать версию:"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(useVersion, "Использовать версию");
        var version = new ComboBox { IsEditable = true, IsEnabled = false, Width = Math.Round(typography.DialogSize * 11), VerticalAlignment = VerticalAlignment.Center,
            Text = entry.PlatformRule?.Version ?? (PlatformCatalog.IsVersion(entry.PlatformVersion) ? entry.PlatformVersion : "8.3") };
        AutomationProperties.SetName(version, "Версия платформы для одного запуска");
        ToolTip.SetTip(version, "8.3 / 8.3.27 — новейшая подходящая версия; полный номер — точное совпадение. Разрядность — как в индивидуальном правиле базы, иначе автоматически.");
        ToolTip.SetShowOnDisabled(version, true);
        DialogLayout.TipOnFocus(version);
        // The text part of an editable list is a TextBox of its template: disabled, it painted the face of the window over the list's
        // own edge. It stays transparent, so the list looks as any disabled field.
        version.Resources["TextControlBackgroundDisabled"] = Brushes.Transparent;
        version.Resources["TextControlBorderBrushDisabled"] = Brushes.Transparent;
        version.VerticalContentAlignment = VerticalAlignment.Center;
        useVersion.IsCheckedChanged += (_, _) => version.IsEnabled = useVersion.IsChecked == true;
        var versionRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, IsVisible = !editString };
        versionRow.Children.Add(useVersion); versionRow.Children.Add(version);

        var cancel = SettingsWindow.Command("Отмена", Close); cancel.IsCancel = true;
        var launch = SettingsWindow.Command("Продолжить", () => { }); launch.IsDefault = true;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var button in new[] { cancel, launch })
        {
            button.Margin = default; button.MinWidth = Math.Round(typography.DialogSize * 8); button.HorizontalContentAlignment = HorizontalAlignment.Center;
            buttons.Children.Add(button);
        }
        // The catalog takes the height the window has; the rest keeps its own.
        var body = new Grid { RowDefinitions = new("Auto,Auto,*,Auto,Auto,Auto"), RowSpacing = 6 };
        var valueField = DialogLayout.Field("Значение:", valueRow);
        Control[] rows = [top, header, keys, described, valueField, launchOnly];
        for (var i = 0; i < rows.Length; i++) { Grid.SetRow(rows[i], i); body.Children.Add(rows[i]); }
        // From the properties the window is as tall as its content: the catalog asks for seven rows (it shrinks with the window).
        if (editString) keys.MaxHeight = 7 * (line + 5) + 2;

        var preparing = false;
        Closing += (_, e) => { if (preparing) e.Cancel = true; };
        launch.Click += async (_, _) =>
        {
            if (preparing) return;
            try
            {
                var text = parameters.Text ?? "";
                LaunchParameters.Validate(text);
                if (editString) { Close(text); return; }
                PlatformRule? platform = useVersion.IsChecked == true
                    ? (entry.PlatformRule ?? new PlatformRule()) with { Version = version.Text?.Trim() ?? "" } : null;
                platform?.Validate();
                var processingPath = useProcessing.IsChecked == true && !designer ? processing.PathText : "";
                if (useProcessing.IsChecked == true && !designer && processingPath.Length == 0)
                    throw new ArgumentException("Укажите файл внешней обработки или снимите флажок её запуска.");
                var options = new LaunchOptions(text, processingPath) { Platform = platform, Elevated = admin.IsChecked == true };
                preparing = true; body.IsEnabled = versionRow.IsEnabled = buttons.IsEnabled = false;
                await Task.Run(() => LaunchParameters.ValidateProcessing(processingPath));
                preparing = false; Close(options);
            }
            catch (Exception ex) { error.Text = LegacyImport.ErrorMessage(ex); }
            finally { preparing = false; body.IsEnabled = versionRow.IsEnabled = buttons.IsEnabled = true; }
        };

        // The original's bottom panel: «Использовать версию» at the left, the buttons at the right; a narrow window puts the version
        // above the buttons. A message (an error, rare) shows above the line only when there is one: the bar keeps no empty line for it.
        var bottom = new Grid { ColumnDefinitions = new("*,Auto"), RowDefinitions = new("Auto,Auto") };
        versionRow.HorizontalAlignment = HorizontalAlignment.Left;
        bottom.Children.Add(versionRow); Grid.SetColumn(buttons, 1); bottom.Children.Add(buttons);
        void Arrange()
        {
            if (bottom.Bounds.Width <= 0) return;
            var apart = versionRow.IsVisible && versionRow.DesiredSize.Width + buttons.DesiredSize.Width + 12 > bottom.Bounds.Width + 0.5;
            Grid.SetRow(buttons, apart ? 1 : 0); Grid.SetColumnSpan(versionRow, apart ? 2 : 1);
            buttons.Margin = apart ? new Thickness(0, 6, 0, 0) : default;
        }
        bottom.SizeChanged += (_, _) => Arrange();
        versionRow.SizeChanged += (_, _) => Arrange(); buttons.SizeChanged += (_, _) => Arrange();
        var heading = BackupDialogs.Heading(entry.Name, "", typography.DialogSize);
        // The catalog takes the free height, but never less than its least: when the window is lower than that (a short screen lowers
        // the least size, UiTypography.FitOnScreenChanges; an error above the line takes height) the page scrolls instead of its rows
        // overlapping (Codex audit 3g, P2).
        var page = new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        void FitBody()
        {
            var view = page.Viewport.Height;
            if (view <= 0 || double.IsNaN(view)) return;
            // Every row definition has its gap, the row of the hidden check boxes too (Codex recheck 3g, P3).
            var need = rows.Where(x => x != keys && x.IsVisible).Sum(x => x.DesiredSize.Height)
                + keys.MinHeight + body.RowSpacing * (body.RowDefinitions.Count - 1);
            var height = Math.Max(view, Math.Ceiling(need));
            if (double.IsNaN(body.Height) || Math.Abs(body.Height - height) > 0.5) body.Height = height;
        }
        page.SizeChanged += (_, _) => FitBody();
        foreach (var row in rows.Where(x => x != keys)) row.SizeChanged += (_, _) => FitBody();
        Content = BackupDialogs.WithHeading(heading, DialogLayout.Frame(page, new StackPanel { Children = { bottom } }, error, scrollBody: false));
        typography.ApplyDialog(this);
        error.TextWrapping = TextWrapping.Wrap;
        // «×» as large as the original's icon, not a small letter.
        if (parameters.InnerRightContent is Button { Content: TextBlock clear }) clear.FontSize = Math.Round(typography.DialogSize * 1.3);
        BackupDialogs.KeepSingleLines(this);
        described.TextWrapping = TextWrapping.Wrap;
        // The least size grows with the font, as step 3b: the original's at the default font, else enough field rows for everything.
        var scale = UiTypography.DialogScale(typography.DialogSize);
        MinWidth = Math.Round(MinWidth * scale);
        MinHeight = Math.Max(Math.Round(MinHeight * scale), (editString ? 15 : 19) * typography.ControlHeight);
        Opened += (_, _) => parameters.Focus();
        if (!editString) Opened += async (_, _) =>
        {
            try
            {
                var found = await Task.Run(() => PlatformCatalog.Scan(executables: [entry.Executable]));
                if (!IsVisible) return;
                // Filling the list keeps the typed or saved text: an editable list could take another value otherwise.
                var typed = version.Text;
                version.ItemsSource = found.Installations.Select(x => x.Version).Distinct().OrderDescending().Select(x => x.ToString()).ToArray();
                version.Text = typed;
            }
            catch (Exception ex) { if (IsVisible) error.Text = "Поиск версий не выполнен: " + LegacyImport.ErrorMessage(ex); }
        };
    }
}

/// <summary>Shows under a parameters field that a switch has probably lost its value. Saving and launching stay allowed.</summary>
internal static class ParameterHint
{
    public static TextBlock For(TextBox parameters)
    {
        var hint = new TextBlock { Foreground = UiColors.Error, TextWrapping = TextWrapping.Wrap, IsVisible = false };
        void Update()
        {
            var warning = parameters.IsEnabled ? LaunchParameters.MissingValueWarning(parameters.Text ?? "") : null;
            hint.Text = warning ?? ""; hint.IsVisible = warning is not null;
        }
        parameters.TextChanged += (_, _) => Update();
        parameters.PropertyChanged += (_, e) => { if (e.Property == Avalonia.Input.InputElement.IsEnabledProperty) Update(); };
        Update();
        return hint;
    }
}

/// <summary>The same path picker in the base properties and the one-time launch dialog: «…» inside the field opens the choice
/// of a file, as the original's buttoned edit (edtEpfAddon, edtEpfFile).</summary>
internal sealed class ProcessingEditor : Decorator
{
    private readonly TextBox path;
    public string PathText => path.Text?.Trim() ?? "";
    public ProcessingEditor(Window owner, string initial, TextBlock error)
    {
        path = new TextBox { Text = initial, PlaceholderText = "Пусто — не запускать обработку" };
        AutomationProperties.SetName(path, "Внешняя обработка");
        path.InnerRightContent = DialogLayout.Ellipsis("Выбрать файл внешней обработки (*.epf, *.erf)", async () =>
        {
            try
            {
                var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    Title = "Внешняя обработка", AllowMultiple = false,
                    FileTypeFilter = [new FilePickerFileType("Обработка 1С") { Patterns = ["*.epf", "*.erf"] }, FilePickerFileTypes.All]
                });
                if (files.FirstOrDefault()?.TryGetLocalPath() is { } selected) path.Text = selected;
            }
            catch (Exception ex) { error.Text = LegacyImport.ErrorMessage(ex); }
        });
        Child = path;
    }
}
