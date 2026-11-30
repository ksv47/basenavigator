using System.Data.Common;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using StartManager.Core;

namespace StartManager;

/// <param name="Entry">A created base (already on disk), or the connection to attach (to be completed in the properties).</param>
/// <param name="Notice">What of the user's connection string was not taken (only the folder is), said in the next window.</param>
internal sealed record NewBaseResult(BaseEntry Entry, bool Created, string? Notice = null);

/// <summary>The original's «Размещение информационной базы» (FormSelectNew): a panel that drops from the «+» button with the place —
/// this computer, a server, a web server — as three tiles and a button for each platform to create the base for.</summary>
internal static class NewBasePlacement
{
    public static Task<(ConnectionKind Kind, string Family)?> Show(Control anchor, UiTypography typography, IReadOnlyList<string> families)
    {
        var done = new TaskCompletionSource<(ConnectionKind, string)?>();
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, ShowMode = FlyoutShowMode.Standard };
        var kind = ConnectionKind.File;
        (ConnectionKind, string)? choice = null;
        var places = new[] { ("Компьютер", "place-computer", ConnectionKind.File), ("Сервер", "place-server", ConnectionKind.Server), ("Web-сервер", "place-web", ConnectionKind.Web) };
        var tiles = new List<(ToggleButton Tile, ConnectionKind Kind)>();
        void Mark() { foreach (var (tile, value) in tiles) { tile.IsChecked = value == kind; tile.BorderBrush = value == kind ? UiColors.SectionText : UiColors.Line; } }
        // The tiles wrap under a large font rather than widen the panel past the screen.
        var row = new WrapPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, ItemSpacing = 10, LineSpacing = 10 };
        foreach (var (text, icon, value) in places)
        {
            var face = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            face.Children.Add(new Border { Child = UiIcons.Create(icon, typography.DialogSize * 2.4), HorizontalAlignment = HorizontalAlignment.Center });
            face.Children.Add(new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Center });
            var tile = new ToggleButton { Content = face, MinWidth = typography.DialogSize * 6, Padding = new Thickness(8, 8, 8, 6), BorderThickness = new Thickness(2),
                Background = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Center };
            AutomationProperties.SetName(tile, text);
            // A tile is chosen, never unchosen: clicking the chosen one keeps it.
            tile.Click += (_, _) => { kind = value; Mark(); };
            tiles.Add((tile, value)); row.Children.Add(tile);
        }
        Mark();
        var body = new StackPanel { Spacing = 10, Width = Math.Clamp(typography.DialogSize * 23, 300, 420) };
        body.Children.Add(DialogLayout.Section("Размещение информационной базы", row));
        var platforms = new StackPanel { Spacing = 6 };
        foreach (var family in families)
        {
            // The panel closes first and hands the choice on when it has closed: the next window never opens under a panel still shown.
            var button = SettingsWindow.Command("1С:Предприятие " + family, () => { choice = (kind, family); flyout.Hide(); });
            button.HorizontalAlignment = HorizontalAlignment.Stretch; button.HorizontalContentAlignment = HorizontalAlignment.Center; button.Margin = new Thickness(0);
            platforms.Children.Add(button);
        }
        body.Children.Add(DialogLayout.Section("Создать для платформы", platforms));
        var cancel = SettingsWindow.Command("Отмена", () => flyout.Hide());
        cancel.HorizontalAlignment = HorizontalAlignment.Center; cancel.Margin = new Thickness(0); cancel.MinWidth = 90;
        body.Children.Add(new Border { BorderBrush = UiColors.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 8, 0, 0), Child = cancel });
        flyout.Content = new Border { Background = UiColors.Surface, Padding = new Thickness(4), Child = body };
        body.SetValue(TextElement.FontFamilyProperty, typography.DialogFamily); body.SetValue(TextElement.FontSizeProperty, typography.DialogSize);
        body.SetValue(TextElement.ForegroundProperty, UiColors.Text);
        // Escape, a click outside, «Отмена»: closed with nothing chosen.
        flyout.Closed += (_, _) => done.TrySetResult(choice);
        flyout.Opened += (_, _) => tiles[0].Tile.Focus();
        flyout.ShowAt(anchor);
        return done.Task;
    }
}

/// <summary>The original's «Создание информационной базы» (FormNewBase): the place and the version, then one of four ways — connect an
/// existing base, make an empty one, make one from an installed template, make one and load a dump or a configuration. The base is made
/// by the platform itself (<see cref="InfobaseCreation"/>); nothing is added to the list until the platform says it is done.</summary>
internal static class NewBaseWindow
{
    private enum Page { Ways, Template, Load }

    public static async Task<NewBaseResult?> Show(Window owner, UiTypography typography, Library library, ConnectionKind kind, string family,
        IReadOnlyList<PlatformInstallation> installations, string group)
    {
        var onServer = kind == ConnectionKind.Server;
        // Compact as the original's 524×433 and resizable, without «Свернуть» and «Развернуть» (BorderIcons = [biSystemMenu]; step 3b).
        var dialog = new Window { Title = $"1С:Предприятие {family}", Width = 560, Height = 470,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanMaximize = false, CanMinimize = false };
        var page = Page.Ways;
        var running = false;
        CancellationTokenSource? cancelRun = null;
        var state = new NewBaseConnection(kind);

        var heading = new TextBlock { Text = onServer ? "Создание информационной базы на сервере" : "Создание информационной базы локально",
            // As the original's lbTitle: bold, blue, about 4/3 of the text (16 px at 11).
            FontWeight = FontWeight.Bold, Foreground = UiColors.SectionText, FontSize = Math.Round(typography.DialogSize * 4 / 3), TextWrapping = TextWrapping.Wrap };
        var location = new TextBox { PlaceholderText = onServer ? "сервер\\имя_базы" : (OperatingSystem.IsWindows() ? @"D:\Базы\Новая" : "/home/user/bases/new") };
        AutomationProperties.SetName(location, "Размещение информационной базы");
        // The folder of the group (its own or its parent's, the original's GetParentFolder), else «Единый каталог информационных баз» of the
        // settings: a new file base is proposed there; the name of the base is added by hand.
        var proposed = Groups.InheritedFolder(library, group) is { Length: > 0 } groupFolder ? groupFolder : library.BasesFolder;
        if (!onServer && proposed.Length > 0) location.Text = Path.EndsInDirectorySeparator(proposed) ? proposed : proposed + Path.DirectorySeparatorChar;
        var families = installations.Select(x => $"{x.Version.Major}.{x.Version.Minor}").Append(family).Distinct()
            .OrderByDescending(x => Version.Parse(x)).ToList();
        var version = new ComboBox { ItemsSource = families, SelectedItem = family, MinWidth = 90 };
        AutomationProperties.SetName(version, "Версия платформы");
        // The string is shown as it goes to 1C (values in single quotes); it is read-only until the pencil opens it. A server base keeps
        // the edited string whole (the DBMS and the database are written there); a file base takes its folder back into the place.
        // A monospace face where every platform has one: Avalonia does not expand the fontconfig alias «monospace», so on Linux the string
        // came in DejaVu Sans and '' looked like " (Linux check of step 3b, Н1); the families of the usual distributions are named.
        var connection = new TextBox { IsReadOnly = true,
            FontFamily = new FontFamily("Consolas, Menlo, DejaVu Sans Mono, Liberation Mono, Noto Sans Mono, Ubuntu Mono, Courier New, monospace") };
        // As the original's btndtConnectString: on the face of the window with grey text while it only shows the string, a field again
        // once the pencil opens it. Fluent paints the states from these resources, so local colours would not hold under the pointer.
        void ConnectionFace()
        {
            foreach (var state in new[] { "", "PointerOver", "Focused" })
            {
                if (connection.IsReadOnly) { connection.Resources["TextControlBackground" + state] = UiColors.Surface; connection.Resources["TextControlForeground" + state] = UiColors.Muted; }
                else { connection.Resources.Remove("TextControlBackground" + state); connection.Resources.Remove("TextControlForeground" + state); }
            }
            // No caret in the closed string (its focus came by the pencil inside it: Linux check 4 of step 3b); selecting and Ctrl+C stay.
            if (connection.IsReadOnly) connection.CaretBrush = Brushes.Transparent; else connection.ClearValue(TextBox.CaretBrushProperty);
        }
        AutomationProperties.SetName(connection, "Строка соединения");
        var message = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = UiColors.Error };
        // The notices (grey): what of a string was not taken, a string made again. Apart from the messages (red: refusals and failures), so a
        // page change or a run, which clear the message, do not lose them (Grok audit of step 3b, P2 and P3).
        var hint = new TextBlock();
        // A paste refused for its line break (Linux check 3 of step 3b, Н1): the field stays open with its text and the reason stands until
        // that text is changed (typed, a one-line paste) or the place is; meanwhile leaving the field (to «Подробнее…» too) applies
        // nothing, and Enter, a way or «Создать» say the reason again and do not start. So what stood in the field before the refused
        // paste is never taken silently.
        // Kept apart from the message: a page change, a load option or a template choice clear the message, never this reason (Codex
        // recheck 3 of step 3b); the bottom line shows it after the message.
        var refusedPaste = new TextBlock();

        // The fields show the state; their own writes are not taken for the user's edits. TextChanged comes asynchronously, after the
        // write (Avalonia 12 docs; a flag set around the write does not hold then), so a text equal to the state is not an edit.
        void Show()
        {
            if (location.Text != state.Location) location.Text = state.Location;
            connection.Text = state.Text; connection.IsReadOnly = !state.Editable; ConnectionFace();
            // A closed string keeps no selection: grey text on the selection colour could not be read (Linux check 2 of step 3b, Н2).
            if (connection.IsReadOnly) connection.ClearSelection();
            // A closed field has no refused paste left (applied, pasted by «Вставить», made again from the place).
            if (!state.Editable) refusedPaste.Text = "";
        }
        // Nor after the focus comes to it or to the pencil and «Вставить» inside it (Tab): the text box selects all on a focus by Tab and
        // the buttons' GotFocus bubbles to it (Linux check 3, Н2). Cleared after that selection; a selection by the mouse stays possible.
        connection.GotFocus += (_, _) =>
        { if (connection.IsReadOnly) Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (connection.IsReadOnly) connection.ClearSelection(); }); };
        var remade = onServer ? "Строка соединения сформирована заново по полю «Сервер и имя базы в кластере»."
            : "Строка соединения сформирована заново по полю «Размещение информационной базы».";
        location.TextChanged += (_, _) =>
        {
            if ((location.Text ?? "") == state.Location) return;
            var dropped = state.SetLocation(location.Text ?? "");
            refusedPaste.Text = "";
            Show();
            // The notice of a dropped string stays while the place is typed; other messages and notices go.
            message.Text = "";
            if (dropped) hint.Text = remade; else if (hint.Text != remade) hint.Text = "";
        };
        connection.TextChanged += (_, _) =>
        {
            if ((connection.Text ?? "") == state.Text) return;
            // The changed text ends a refused paste and its reason.
            if (refusedPaste.Text is { Length: > 0 } && message.Text == refusedPaste.Text) message.Text = "";
            refusedPaste.Text = ""; state.EditText(connection.Text ?? "");
        };
        state.SetLocation(location.Text ?? ""); Show();

        // The buttons inside the connection string, as the original's: flat icons with its hints (the accessible names are ours).
        Button Small(string icon, string name, string tip, Action action)
        {
            var button = new Button { VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(button, name);
            DialogLayout.Icon(button, icon, tip, typography.DialogSize, flat: true);
            button.Click += (_, _) => action(); return button;
        }
        // As the original: the caption above the field, the folder and «…» inside it (the one path field of the dialogs, step 3a), the
        // version to the right in the same row.
        if (!onServer)
            DialogLayout.PathBox(location, "folder", typography.DialogIconSize, "Выбрать каталог…", async () =>
            {
                try
                {
                    var folders = await dialog.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Каталог новой информационной базы", AllowMultiple = false });
                    if (folders.FirstOrDefault()?.TryGetLocalPath() is { } path) location.Text = path;
                }
                catch (Exception ex) { message.Text = LegacyImport.ErrorMessage(ex); }
            });
        StackPanel Above(string caption, Control field) { var column = new StackPanel { Spacing = 3 }; column.Children.Add(DialogLayout.Label(caption)); column.Children.Add(field); return column; }
        var placeRow = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 10 };
        placeRow.Children.Add(Above(onServer ? "Сервер и имя базы в кластере:" : "Размещение информационной базы:", location));
        var versionColumn = Above("Версия:", version); Grid.SetColumn(versionColumn, 1); placeRow.Children.Add(versionColumn);
        var edit = Small("pencil", "Изменить строку соединения", "Редактировать строку",
            () => { state.BeginEdit(); connection.IsReadOnly = !state.Editable; ConnectionFace(); connection.Focus(); });
        // The pencil for a file base too, as the original (decision of the user 14.11.2026).
        connection.InnerLeftContent = edit;
        // A file base: the open string is done with when the field is left, Enter is pressed or any way or «Создать» starts (a button
        // invoked without taking the focus too) — its folder goes into the place and the string is made from it again; the parameters
        // not taken are a notice that stays. A string that names no file base stays as typed with the reason, and the way does not start.
        bool ApplyString()
        {
            if (onServer || !state.Editable) return true;
            if (refusedPaste.Text is { Length: > 0 } refused) { message.Text = refused; return false; }
            try { var notice = state.Apply(); Show(); message.Text = ""; hint.Text = notice ?? ""; return true; }
            catch (ArgumentException ex) { message.Text = ex.Message; return false; }
        }
        // Only the field's own loss of the focus: LostFocus bubbles from the pencil inside it too, and the pencil, focused by its click and
        // handing the focus to the field, would close the string it has just opened.
        connection.LostFocus += (_, e) => { if (ReferenceEquals(e.Source, connection)) ApplyString(); };
        connection.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter && !onServer && state.Editable) { ApplyString(); e.Handled = true; } };
        // The open field is one line: a pasted text with a line break was cut to its first line without a word (Linux check 2, Н1). The
        // paste is read here: such a text is refused with the reason, any other goes in as typed (one input, the selection replaced).
        connection.PastingFromClipboard += async (_, e) =>
        {
            e.Handled = true;
            try
            {
                if (TopLevel.GetTopLevel(dialog)?.Clipboard is not { } clipboard || await clipboard.TryGetTextAsync() is not { Length: > 0 } pasted) return;
                var text = pasted.TrimEnd('\r', '\n');
                if (text.Any(char.IsControl))
                {
                    refusedPaste.Text = "Строка соединения не должна содержать переносы строк: вставьте одну строку или исправьте строку в поле.";
                    message.Text = refusedPaste.Text; return;
                }
                connection.RaiseEvent(new Avalonia.Input.TextInputEventArgs { RoutedEvent = Avalonia.Input.InputElement.TextInputEvent, Source = connection, Text = text });
            }
            catch (Exception ex) { message.Text = LegacyImport.ErrorMessage(ex); }
        };
        // As the original: «Вставить» takes a connection string from the clipboard into the place (the string itself stays selectable for
        // Ctrl+C). A server string with other parameters (the DBMS, the database…) is kept whole as an edited string, as after the pencil.
        var paste = Small("paste", "Вставить строку соединения", "Вставить из буфера обмена", async () =>
        {
            PastedConnection pasted;
            try
            {
                if (TopLevel.GetTopLevel(dialog)?.Clipboard is not { } clipboard) { message.Text = "Буфер обмена недоступен."; return; }
                pasted = BaseClipboard.Paste(await clipboard.TryGetTextAsync(), kind);
            }
            catch (ArgumentException ex) { message.Text = ex.Message; return; }
            catch (Exception ex) { message.Text = LegacyImport.ErrorMessage(ex); return; }
            state.Paste(pasted); Show();
            message.Text = ""; hint.Text = pasted.Notice ?? "";
        });
        connection.InnerRightContent = paste;
        var top = new StackPanel { Spacing = 8 };
        top.Children.Add(heading);
        top.Children.Add(placeRow);
        top.Children.Add(connection);

        // ---- the pages
        var content = new ContentControl();
        var ways = new StackPanel { Spacing = 10 };
        var templatePage = new StackPanel { Spacing = 8 };
        var loadPage = new StackPanel { Spacing = 8 };

        // A button with an icon before its caption; its accessible name is the caption.
        // A grid, not a horizontal panel: the caption wraps to the button's width (a way was cut at font 22 in the smallest window).
        Grid Face(string icon, string text)
        {
            var face = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8 };
            var glyph = UiIcons.Create(icon, typography.DialogSize + 2); glyph.VerticalAlignment = VerticalAlignment.Center;
            var caption = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            Grid.SetColumn(caption, 1); face.Children.Add(glyph); face.Children.Add(caption);
            return face;
        }
        // The four ways of the original: large buttons with an arrow (475×43, 16 px at a text of 11), in the frame of the pages.
        Button Way(string text, Action action)
        {
            var b = SettingsWindow.Command(text, action); b.Content = Face("way", text); b.FontSize = Math.Round(typography.DialogSize * 4 / 3);
            b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0);
            b.MinHeight = Math.Round(typography.ControlHeight * 2); b.Padding = new Thickness(16, 4); return b;
        }

        // Template page: the installed templates as vendor → solution → version.
        var tree = new TreeView { Background = UiColors.Field, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1), MinHeight = 170 };
        AutomationProperties.SetName(tree, "Установленные шаблоны");
        // The rows and the selection of the dialogs' trees (step 3a: the group choice).
        DialogLayout.CompactTree(tree, typography); DialogLayout.YellowSelection(tree);
        // The folders of the templates under the tree, as the original's lbTemplatePath: a grey note.
        var templateNote = DialogLayout.Note("", typography.DialogSize);
        var templates = Array.Empty<InfobaseTemplate>() as IReadOnlyList<InfobaseTemplate>;
        void ShowTemplates(TemplateScan scan)
        {
            templates = scan.Templates;
            // The accessible name of an item is its caption (a string header is not announced by itself).
            static TreeViewItem Item(string header, object? tag = null) { var item = new TreeViewItem { Header = header, Tag = tag, IsExpanded = true }; AutomationProperties.SetName(item, header); return item; }
            // A version shows the platform its manifest names, grey, as the original: «3.1.12.205 (8.3)».
            static TreeViewItem Leaf(InfobaseTemplate template)
            {
                var item = Item(template.Label, template);
                if (template.Platform.Length == 0) return item;
                var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                header.Children.Add(new TextBlock { Text = template.Label });
                header.Children.Add(new TextBlock { Text = $"({template.Platform})", Foreground = UiColors.Muted });
                item.Header = header; AutomationProperties.SetName(item, $"{template.Label} ({template.Platform})"); return item;
            }
            var vendors = templates.GroupBy(x => x.Vendor).Select(vendor =>
            {
                var solutions = vendor.GroupBy(x => x.Solution).Select(solution =>
                { var item = Item(solution.Key); item.ItemsSource = solution.Select(Leaf).ToList(); return item; }).ToList();
                var group = Item(vendor.Key); group.ItemsSource = solutions; return group;
            }).ToList();
            tree.ItemsSource = vendors;
            templateNote.Text = (templates.Count == 0 ? "Установленные шаблоны не найдены. " : "") + (scan.Truncated ? "Показаны не все шаблоны: поиск остановлен по пределу. " : "") +
                "Каталоги шаблонов: " + string.Join("; ", TemplateCatalog.Roots()) + ".";
        }
        templatePage.Children.Add(DialogLayout.Label("Выберите поставляемую конфигурацию или демонстрационный пример для ознакомления"));
        templatePage.Children.Add(tree); templatePage.Children.Add(templateNote);

        // Load page: a dump, a configuration, or nothing.
        TextBox fileBox(string name) { var box = new TextBox(); AutomationProperties.SetName(box, name); return box; }
        var dumpBox = fileBox("Файл выгрузки информационной базы"); var configurationBox = fileBox("Файл конфигурации");
        var loadDump = new RadioButton { Content = DialogLayout.Label("Загрузить информационную базу (*.dt)"), GroupName = "new-base-load", IsChecked = true };
        var loadConfiguration = new RadioButton { Content = DialogLayout.Label("Загрузить конфигурацию (*.cf)"), GroupName = "new-base-load" };
        var loadNothing = new RadioButton { Content = DialogLayout.Label("Создать пустую информационную базу и ничего не загружать"), GroupName = "new-base-load" };
        // As the original's edtFileDt and edtFileCf: the file icon and «…» inside the field (the one path field of the dialogs, step 3a).
        Control Pick(TextBox box, string title, string pattern)
        {
            box.Margin = new Thickness(24, 0, 0, 0);
            return DialogLayout.PathBox(box, "file", typography.DialogIconSize, "Выбрать файл…", async () =>
            {
                try
                {
                    var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, AllowMultiple = false,
                        FileTypeFilter = [new FilePickerFileType(title) { Patterns = [pattern] }, FilePickerFileTypes.All] });
                    if (files.FirstOrDefault()?.TryGetLocalPath() is { } path) box.Text = path;
                }
                catch (Exception ex) { message.Text = LegacyImport.ErrorMessage(ex); }
            });
        }
        loadPage.Children.Add(loadDump); loadPage.Children.Add(Pick(dumpBox, "Выгрузка данных (*.dt)", "*.dt"));
        loadPage.Children.Add(loadConfiguration); loadPage.Children.Add(Pick(configurationBox, "Выгрузка конфигурации (*.cf)", "*.cf"));
        loadPage.Children.Add(loadNothing);
        loadDump.IsCheckedChanged += (_, _) => message.Text = ""; loadConfiguration.IsCheckedChanged += (_, _) => message.Text = ""; loadNothing.IsCheckedChanged += (_, _) => message.Text = "";

        // The run's progress, the message and the notice are kept apart (a failure clears the progress and keeps the message); the bottom
        // bar shows one line of them: the message (red: a refusal or a failure) when there is one, else the progress, else the notice (grey).
        var status = new TextBlock();
        var line = new TextBlock { Foreground = UiColors.Muted };
        void ShowLine()
        {
            var shown = message.Text is { Length: > 0 } ? message.Text : refusedPaste.Text;
            var failed = shown is { Length: > 0 };
            line.Text = failed ? shown : status.Text is { Length: > 0 } progress ? progress : hint.Text;
            line.Foreground = failed ? UiColors.Error : UiColors.Muted;
        }
        hint.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) ShowLine(); };
        refusedPaste.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) ShowLine(); };
        message.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) ShowLine(); };
        status.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) ShowLine(); };
        var create = SettingsWindow.Command("Создать", () => { });
        var cancel = SettingsWindow.Command("Отмена", () => { });
        cancel.IsCancel = true; create.IsDefault = true; create.FontWeight = FontWeight.Bold; create.Content = Face("way", "Создать");
        // The accessible name follows the caption: the same button cancels, goes back or interrupts a run.
        void SetCancel(string text) { cancel.Content = Face(text == "Назад" ? "back" : "close", text); AutomationProperties.SetName(cancel, text); }
        // As the original, «Создать» waits for a template to be chosen on the template page.
        void UpdateCreate() => create.IsEnabled = !running && (page != Page.Template || (tree.SelectedItem as TreeViewItem)?.Tag is InfobaseTemplate);
        tree.SelectionChanged += (_, _) => { UpdateCreate(); message.Text = ""; };
        // The frame of the original's page control around every page (its tabs are hidden).
        var pagesFrame = new Border { BorderBrush = UiColors.Line, BorderThickness = new Thickness(1), Padding = new Thickness(14, 12), Child = content };
        // The message of a failed run stays when the controls come back (keepMessage); a page change clears it.
        void ShowPage(Page next, bool keepMessage = false)
        {
            page = next; if (!keepMessage) message.Text = "";
            content.Content = next switch { Page.Template => templatePage, Page.Load => loadPage, _ => ways };
            create.IsVisible = next != Page.Ways;
            SetCancel(next == Page.Ways ? "Отмена" : "Назад");
            UpdateCreate();
        }

        // ---- what the platform is asked for
        string? ClientOf()
        {
            try
            {
                var probe = new BaseEntry { Name = "new", Kind = kind, Location = "x", PlatformRule = new PlatformRule { Version = version.SelectedItem as string ?? family } };
                return PlatformCatalog.Resolve(library, probe, installations, designer: true);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException) { message.Text = ex.Message; return null; }
        }
        NewBaseRequest? Request(NewBaseSource source, string file)
        {
            if (ClientOf() is not { } client) return null;
            string place, connectionString;
            try { (place, connectionString) = state.ForRequest(); }
            catch (ArgumentException ex) { message.Text = ex.Message; return null; }
            return new NewBaseRequest { Client = client, Kind = kind, Source = source, SourceFile = file, Location = place, ConnectionString = connectionString };
        }
        string NameOf(NewBaseRequest request)
        {
            // The name of the folder, or of the base in the cluster (the original names a new base so); the target is the one the platform got.
            var target = InfobaseCreation.ToEntry(request, "x", "", "").Location;
            var raw = request.Kind == ConnectionKind.File ? Path.GetFileName(Path.TrimEndingDirectorySeparator(target)) : target[(target.IndexOf('\\') + 1)..];
            var name = raw.Length > 0 ? raw : "Новая информационная база";
            var taken = library.Bases.Select(x => x.Name).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
            var candidate = name; var n = 1;
            while (taken.Contains(candidate)) candidate = name + "_" + n++;
            return candidate;
        }

        async Task Make(NewBaseRequest request)
        {
            running = true; message.Text = ""; status.Text = "Подготовка…";
            content.IsEnabled = top.IsEnabled = create.IsEnabled = false; SetCancel("Прервать");
            cancelRun = new CancellationTokenSource();
            try
            {
                var plan = InfobaseCreation.Plan(request);
                var result = await InfobaseCreation.Run(plan, text => status.Text = text, cancel: cancelRun.Token);
                if (result.Success)
                {
                    var entry = InfobaseCreation.ToEntry(request, NameOf(request), group, version.SelectedItem as string ?? family);
                    running = false; dialog.Close(new NewBaseResult(entry, true, state.Notice)); return;
                }
                message.Text = result.Message; status.Text = "";
            }
            catch (ArgumentException ex) { message.Text = ex.Message; status.Text = ""; }
            catch (Exception ex) { message.Text = Launcher.ErrorMessage(ex); status.Text = ""; }
            finally
            {
                if (running) { running = false; content.IsEnabled = top.IsEnabled = create.IsEnabled = true; ShowPage(page, keepMessage: true); }
                cancelRun?.Dispose(); cancelRun = null;
            }
        }
        async void Create()
        {
            if (running || !ApplyString()) return;
            switch (page)
            {
                case Page.Template:
                    if ((tree.SelectedItem as TreeViewItem)?.Tag is not InfobaseTemplate template) { message.Text = "Выберите шаблон: версию решения в списке."; return; }
                    if (Request(NewBaseSource.Template, template.File) is { } t) await Make(t);
                    break;
                case Page.Load:
                    var source = loadDump.IsChecked == true ? NewBaseSource.LoadDump : loadConfiguration.IsChecked == true ? NewBaseSource.LoadConfiguration : NewBaseSource.Empty;
                    var file = source == NewBaseSource.LoadDump ? dumpBox.Text?.Trim() ?? "" : source == NewBaseSource.LoadConfiguration ? configurationBox.Text?.Trim() ?? "" : "";
                    if (Request(source, file) is { } l) await Make(l);
                    break;
            }
        }
        create.Click += (_, _) => Create();
        cancel.Click += (_, _) =>
        {
            if (running) { cancelRun?.Cancel(); return; }
            if (page != Page.Ways) ShowPage(Page.Ways); else dialog.Close(null);
        };

        // 1. connect an existing base: no creation; the properties window finishes it
        ways.Children.Add(Way("1. Подключить существующую информационную базу", () =>
        {
            if (!ApplyString()) return;
            string text;
            try { text = state.ConnectTarget(); }
            catch (ArgumentException ex) { message.Text = ex.Message; return; }
            if (onServer && text.IndexOf('\\') is var split && (split <= 0 || split == text.Length - 1)) { message.Text = "Укажите сервер и имя базы в кластере: сервер\\имя."; return; }
            if (text.Length == 0) { message.Text = "Укажите размещение информационной базы."; return; }
            dialog.Close(new NewBaseResult(new BaseEntry { Name = "", Group = group, Kind = kind, Location = text, PlatformVersion = version.SelectedItem as string ?? family }, false, state.Notice));
        }));
        // 2. an empty one
        ways.Children.Add(Way("2. Создать пустую информационную базу", async () => { if (!running && ApplyString() && Request(NewBaseSource.Empty, "") is { } r) await Make(r); }));
        // 3. from a template
        ways.Children.Add(Way("3. Создать информационную базу из шаблона", async () =>
        {
            if (running || !ApplyString()) return;
            // The search is read-only and bounded, but a slow folder must not freeze the window: it runs apart and can be interrupted.
            running = true; message.Text = ""; status.Text = "Поиск установленных шаблонов…";
            content.IsEnabled = top.IsEnabled = create.IsEnabled = false; SetCancel("Прервать");
            cancelRun = new CancellationTokenSource(); var token = cancelRun.Token;
            TemplateScan? scan = null;
            try { scan = await Task.Run(() => TemplateCatalog.ScanAll(cancel: token), token); }
            catch (OperationCanceledException) { message.Text = "Поиск шаблонов прерван."; }
            catch (Exception ex) { message.Text = LegacyImport.ErrorMessage(ex); }
            finally
            {
                running = false; cancelRun?.Dispose(); cancelRun = null; status.Text = "";
                content.IsEnabled = top.IsEnabled = create.IsEnabled = true;
            }
            if (scan is null) { ShowPage(Page.Ways, keepMessage: true); return; }
            ShowTemplates(scan);
            if (scan.Templates.Count == 0) { ShowPage(Page.Ways, keepMessage: true); message.Text = templateNote.Text; return; }
            ShowPage(Page.Template);
        }));
        // 4. create and load
        ways.Children.Add(Way("4. Создать и загрузить информационную базу", () => { if (ApplyString()) ShowPage(Page.Load); }));

        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(top); body.Children.Add(pagesFrame);
        // As the original: «Отмена» at the left, «Создать» at the right, no line over them; the message line between them (the bottom bar
        // of the base properties, one line with «Подробнее…») in place of the original's status bar under the buttons.
        var footer = DialogLayout.Footer(dialog, line, cancel, create, () => typography);
        dialog.Content = DialogLayout.Frame(body, footer, line: false);
        foreach (var button in new[] { cancel, create }) button.MinWidth = Math.Round(typography.DialogSize * 8);
        typography.ApplyDialog(dialog);
        // The least size grows with the dialog font, as the base properties' (step 3a).
        var scale = UiTypography.DialogScale(typography.DialogSize);
        dialog.MinWidth = Math.Round(460 * scale); dialog.MinHeight = Math.Max(Math.Round(380 * scale), Math.Round(typography.ControlHeight * 12));
        ShowPage(Page.Ways);
        dialog.Closing += (_, e) => { if (running) { e.Cancel = true; cancelRun?.Cancel(); } };
        dialog.Opened += (_, _) => location.Focus();
        return await dialog.ShowDialog<NewBaseResult?>(owner);
    }
}
