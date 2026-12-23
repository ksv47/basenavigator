using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using StartManager.Core;

namespace StartManager;

/// <summary>«Администрирование → Список конфигураций»: the configurations reference of Updates\v8updates.lst next to the
/// profile, with the fields of the original FormConfigsList. Unknown keys and sections of the file stay on saving.
/// The fields edit the selected row: they are applied before saving, closing or switching rows, so typed text is not lost.</summary>
internal sealed class ConfigurationListWindow : Window
{
    private readonly string path;
    private readonly List<ConfigurationReference> entries;
    private List<ConfigurationReference> original;
    private readonly ObservableCollection<string> labels = [];
    private readonly ListBox list;
    private readonly TextBox name = new(), configuration = new(), release = new(), platform = new(), country = new(), link = new();
    private readonly CheckBox useLink = new() { Content = "Использовать ссылку" };
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button discard;
    private int shownIndex = -1;
    private bool updating;
    private bool unrecoverable;
    private bool discarding;

    private readonly ConfigurationReferencesStore store;

    public static async Task Show(Window owner, UiTypography typography, string path)
    {
        var store = new ConfigurationReferencesStore(path);
        var entries = store.Load();
        var dialog = new ConfigurationListWindow(typography, path, store, entries);
        await dialog.ShowDialog(owner);
    }

    internal ConfigurationListWindow(UiTypography typography, string path, ConfigurationReferencesStore store, IReadOnlyList<ConfigurationReference> entries)
    {
        this.path = path; this.store = store;
        Title = "Список конфигураций · БазоНавигатор";
        Width = 760; Height = 620; MinWidth = 480; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanMinimize = false; CanMaximize = false; ShowInTaskbar = false;

        this.entries = [.. entries];
        original = [.. this.entries];
        list = new ListBox { ItemsSource = labels, Background = UiColors.Field, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1), MinHeight = 120 };
        AutomationProperties.SetName(list, "Список конфигураций");
        DialogLayout.YellowSelection(list);
        list.SelectionChanged += (_, _) =>
        {
            if (updating) return;
            var next = list.SelectedIndex;
            if (next < 0 || next >= this.entries.Count) return;
            // Keep the edits of the row shown before the switch; an invalid value keeps the selection on that row.
            if (shownIndex >= 0 && shownIndex < this.entries.Count && shownIndex != next && !ApplyFields(shownIndex))
            {
                updating = true; list.SelectedIndex = shownIndex; updating = false;
                return;
            }
            shownIndex = next;
            Fill(this.entries[next]);
        };
        AutomationProperties.SetName(name, "Наименование конфигурации"); name.PlaceholderText = "Например: Бухгалтерия предприятия";
        AutomationProperties.SetName(configuration, "Конфигурация"); configuration.PlaceholderText = "Например: Accounting";
        AutomationProperties.SetName(release, "Редакция"); release.PlaceholderText = "Например: 20";
        AutomationProperties.SetName(platform, "Версия платформы"); platform.PlaceholderText = "Например: 8.3";
        AutomationProperties.SetName(country, "Страна"); country.PlaceholderText = "Например: RU";
        AutomationProperties.SetName(link, "Ссылка"); link.PlaceholderText = "Например: accounting";
        AutomationProperties.SetName(useLink, "Использовать ссылку");
        foreach (var box in new[] { name, configuration, release, platform, country, link })
            box.TextChanged += (_, _) => FieldsChanged();
        useLink.IsCheckedChanged += (_, _) => FieldsChanged();

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(DialogLayout.Label("Список конфигураций (Updates\\v8updates.lst):"));
        body.Children.Add(list);
        body.Children.Add(DialogLayout.Field("Наименование:", name));
        body.Children.Add(DialogLayout.Field("Конфигурация:", configuration));
        body.Children.Add(DialogLayout.Field("Редакция:", release));
        body.Children.Add(DialogLayout.Field("Версия платформы:", platform));
        body.Children.Add(DialogLayout.Field("Страна:", country));
        body.Children.Add(DialogLayout.Field("Ссылка:", link));
        body.Children.Add(useLink);

        var rowButtons = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6 };
        rowButtons.Children.Add(SettingsWindow.Command("Добавить", Add));
        rowButtons.Children.Add(SettingsWindow.Command("Изменить", Edit));
        rowButtons.Children.Add(SettingsWindow.Command("Удалить", Remove));
        body.Children.Add(rowButtons);

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        discard = SettingsWindow.Command("Закрыть без сохранения", DiscardAndClose);
        discard.IsVisible = false;
        buttons.Children.Add(discard);
        var close = SettingsWindow.Command("Закрыть", CloseOrSave); close.IsCancel = true;
        var save = SettingsWindow.Command("Сохранить", () => { Save(); }); save.IsDefault = true;
        buttons.Children.Add(close); buttons.Children.Add(save);

        var heading = BackupDialogs.Heading("Список конфигураций", path, typography.DialogSize);
        Content = BackupDialogs.WithHeading(heading, DialogLayout.Frame(body, buttons, message));
        typography.ApplyDialog(this);
        Closing += (_, e) =>
        {
            if (discarding) return;
            if (Dirty && (unrecoverable || !Save())) e.Cancel = true;
        };
        Rebuild(entries.Count > 0 ? 0 : -1);
    }

    private bool Dirty
    {
        get
        {
            if (!entries.SequenceEqual(original)) return true;
            if (shownIndex >= 0 && shownIndex < entries.Count && ReadFields(entries[shownIndex].Id) != entries[shownIndex]) return true;
            return list.SelectedIndex < 0 && (FieldsEntered());
        }
    }

    private bool FieldsEntered() => useLink.IsChecked == true || new[] { name, configuration, release, platform, country, link }.Any(x => !string.IsNullOrWhiteSpace(x.Text));

    private ConfigurationReference ReadFields(string id) => new(id, name.Text?.Trim() ?? "", configuration.Text?.Trim() ?? "",
        release.Text?.Trim() ?? "", platform.Text?.Trim() ?? "", country.Text?.Trim() ?? "", link.Text?.Trim() ?? "", useLink.IsChecked == true);

    private void Fill(ConfigurationReference entry)
    {
        var was = updating; updating = true;
        try
        {
            name.Text = entry.Name; configuration.Text = entry.Configuration; release.Text = entry.Release;
            platform.Text = entry.Platform; country.Text = entry.Country; link.Text = entry.Link; useLink.IsChecked = entry.UseLink;
        }
        finally { updating = was; }
    }

    private static string Label(ConfigurationReference entry) =>
        entry.Name + (entry.Configuration.Length > 0 ? " — " + entry.Configuration : "") + (entry.Release.Length > 0 ? " (" + entry.Release + ")" : "");

    private void Rebuild(int selected)
    {
        var was = updating; updating = true;
        try
        {
            labels.Clear();
            foreach (var entry in entries) labels.Add(Label(entry));
            if (entries.Count > 0)
            {
                shownIndex = Math.Clamp(selected, 0, entries.Count - 1);
                list.SelectedIndex = shownIndex;
                Fill(entries[shownIndex]);
            }
            else
            {
                shownIndex = -1; list.SelectedIndex = -1;
                foreach (var box in new[] { name, configuration, release, platform, country, link }) box.Text = "";
                useLink.IsChecked = false;
            }
        }
        finally { updating = was; }
    }

    private void FieldsChanged()
    {
        if (updating) return;
        // The row is not updated while typing (Add would then clash with the edited row); Save and switching rows apply it.
        if (!unrecoverable) message.Text = "";
    }

    private void Error(string text) { message.Foreground = UiColors.Error; message.Text = text; }

    private void Unrecoverable(string text)
    {
        unrecoverable = true; discard.IsVisible = true;
        Error(text + " Чтобы закрыть окно без сохранения изменений, нажмите «Закрыть без сохранения».");
    }

    // Transfers the fields into the selected row when they differ from it. Used by Save, Close and switching rows.
    private bool ApplyFields(int index)
    {
        if (index < 0 || index >= entries.Count) return true;
        var updated = ReadFields(entries[index].Id);
        if (updated == entries[index]) return true;
        try { updated.Validate(); }
        catch (ArgumentException ex)
        {
            // The section ID is not editable in this window: a record with an invalid ID cannot be saved at all.
            if (!ConfigurationReference.ValidId(entries[index].Id)) Unrecoverable("Не удалось сохранить: " + ex.Message);
            else Error(ex.Message);
            return false;
        }
        entries[index] = updated;
        RefreshLabel(index);
        return true;
    }

    // Replacing an item of the bound collection resets the ListBox selection: keep the selection (and no Fill) here.
    private void RefreshLabel(int index)
    {
        var selected = list.SelectedIndex;
        var was = updating; updating = true;
        try
        {
            labels[index] = Label(entries[index]);
            if (list.SelectedIndex != selected) list.SelectedIndex = selected;
        }
        finally { updating = was; }
    }

    private bool SyncFields()
    {
        if (list.SelectedIndex < 0)
        {
            if (!FieldsEntered()) return true;
            Error("Нажмите «Добавить», чтобы добавить конфигурацию из полей, или очистите поля.");
            return false;
        }
        if (!ApplyFields(list.SelectedIndex)) return false;
        shownIndex = list.SelectedIndex;
        return true;
    }

    private void Add()
    {
        var entry = ReadFields(Guid.NewGuid().ToString());
        try { entry.Validate(); }
        catch (ArgumentException ex) { Error(ex.Message); return; }
        entries.Add(entry); if (!unrecoverable) message.Text = "";
        Rebuild(entries.Count - 1);
    }

    private void Edit()
    {
        var index = list.SelectedIndex;
        if (index < 0 || index >= entries.Count) { Error("Выберите конфигурацию в списке."); return; }
        var entry = ReadFields(entries[index].Id);
        try { entry.Validate(); }
        catch (ArgumentException ex) { Error(ex.Message); return; }
        entries[index] = entry; if (!unrecoverable) message.Text = "";
        Rebuild(index);
    }

    private void Remove()
    {
        var index = list.SelectedIndex;
        if (index < 0 || index >= entries.Count) { Error("Выберите конфигурацию в списке."); return; }
        entries.RemoveAt(index); if (!unrecoverable) message.Text = "";
        Rebuild(Math.Min(index, entries.Count - 1));
    }

    private void CloseOrSave()
    {
        if (Dirty && (unrecoverable || !Save())) return;
        Close();
    }

    private void DiscardAndClose()
    {
        discarding = true;
        Close();
    }

    private bool Save()
    {
        if (!SyncFields()) return false;
        if (!Dirty)
        {
            message.Foreground = UiColors.Muted; message.Text = "Изменений нет: " + path;
            return true;
        }
        try
        {
            store.Save(entries);
            original = [.. entries]; unrecoverable = false; discard.IsVisible = false;
            message.Foreground = UiColors.Muted; message.Text = "Сохранено: " + path;
            return true;
        }
        catch (AdminListConflictException ex)
        {
            Unrecoverable("Не удалось сохранить: " + LegacyImport.ErrorMessage(ex));
            return false;
        }
        catch (ArgumentException ex) when (entries.Any(x => !ConfigurationReference.ValidId(x.Id)))
        {
            Unrecoverable("Не удалось сохранить: " + LegacyImport.ErrorMessage(ex));
            return false;
        }
        catch (Exception ex)
        {
            Error("Не удалось сохранить: " + LegacyImport.ErrorMessage(ex));
            return false;
        }
    }
}
