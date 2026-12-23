using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using StartManager.Core;

namespace StartManager;

/// <summary>«Администрирование → Список параметров запуска»: the own launch keys in v8keys.smc next to the profile, added
/// to the catalog of the launch parameters window. Add/edit/delete rows; Save writes the file atomically with a .bak.
/// The fields edit the selected row: they are applied before saving, closing or switching rows, so typed text is not lost.</summary>
internal sealed class LaunchKeysWindow : Window
{
    private readonly string path;
    private readonly List<LaunchParameters.Parameter> entries;
    private List<LaunchParameters.Parameter> original;
    private readonly ObservableCollection<string> labels = [];
    private readonly ListBox list;
    private readonly TextBox key = new();
    private readonly TextBox description = new();
    private readonly TextBlock message = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button discard;
    private int shownIndex = -1;
    private bool updating;
    private bool unrecoverable;
    private bool discarding;

    private readonly LaunchKeysStore store;

    public static async Task Show(Window owner, UiTypography typography, string path)
    {
        var store = new LaunchKeysStore(path);
        var entries = store.Load();
        var dialog = new LaunchKeysWindow(typography, path, store, entries);
        await dialog.ShowDialog(owner);
    }

    internal LaunchKeysWindow(UiTypography typography, string path, LaunchKeysStore store, IReadOnlyList<LaunchParameters.Parameter> entries)
    {
        this.path = path; this.store = store;
        Title = "Список параметров запуска · БазоНавигатор";
        Width = 720; Height = 520; MinWidth = 460; MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanMinimize = false; CanMaximize = false; ShowInTaskbar = false;

        this.entries = [.. entries];
        original = [.. this.entries];
        list = new ListBox { ItemsSource = labels, Background = UiColors.Field, BorderBrush = UiColors.Line, BorderThickness = new Thickness(1), MinHeight = 130 };
        AutomationProperties.SetName(list, "Параметры запуска");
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
        key.PlaceholderText = "/Key"; AutomationProperties.SetName(key, "Параметр");
        description.PlaceholderText = "Описание параметра"; AutomationProperties.SetName(description, "Описание параметра");
        key.TextChanged += (_, _) => FieldsChanged();
        description.TextChanged += (_, _) => FieldsChanged();

        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(DialogLayout.Label("Собственные параметры запуска (файл v8keys.smc):"));
        body.Children.Add(list);
        body.Children.Add(DialogLayout.Field("Параметр:", key));
        body.Children.Add(DialogLayout.Field("Описание:", description));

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

        var heading = BackupDialogs.Heading("Список параметров запуска", path, typography.DialogSize);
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
            if (shownIndex >= 0 && shownIndex < entries.Count && FieldValue() != entries[shownIndex]) return true;
            return list.SelectedIndex < 0 && (!string.IsNullOrWhiteSpace(key.Text) || !string.IsNullOrWhiteSpace(description.Text));
        }
    }

    // The fields of the row they were filled from (not necessarily the current list selection during a rebuild).
    private LaunchParameters.Parameter FieldValue() => new(key.Text?.Trim() ?? "", description.Text?.Trim() ?? "", false);

    private void Fill(LaunchParameters.Parameter entry)
    {
        updating = true;
        try { key.Text = entry.Key; description.Text = entry.Description; }
        finally { updating = false; }
    }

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
                shownIndex = -1; list.SelectedIndex = -1; key.Text = ""; description.Text = "";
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

    private bool TryFields(out string parameter, out string text)
    {
        parameter = key.Text?.Trim() ?? ""; text = description.Text?.Trim() ?? "";
        if (!LaunchKeysFile.ValidKey(parameter)) { Error("Параметр должен начинаться с / или - и не содержать пробелов и знака =."); return false; }
        if (!LaunchKeysFile.ValidDescription(text)) { Error("Описание не должно содержать переводы строк."); return false; }
        return true;
    }

    // Transfers the fields into the selected row when they differ from it. Used by Save, Close and switching rows.
    private bool ApplyFields(int index)
    {
        if (index < 0 || index >= entries.Count) return true;
        var updated = FieldValue();
        if (updated == entries[index]) return true;
        if (!TryFields(out var parameter, out var text)) return false;
        if (entries.Where((_, i) => i != index).Any(x => x.Key.Equals(parameter, StringComparison.OrdinalIgnoreCase)))
        { Error($"Параметр «{parameter}» уже есть в списке."); return false; }
        entries[index] = new(parameter, text, false);
        RefreshLabel(index);
        return true;
    }

    private static string Label(LaunchParameters.Parameter entry) =>
        entry.Description.Length > 0 ? $"{entry.Key} — {entry.Description}" : entry.Key;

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
            if (string.IsNullOrWhiteSpace(key.Text) && string.IsNullOrWhiteSpace(description.Text)) return true;
            Error("Нажмите «Добавить», чтобы добавить параметр из полей, или очистите поля.");
            return false;
        }
        if (!ApplyFields(list.SelectedIndex)) return false;
        shownIndex = list.SelectedIndex;
        return true;
    }

    private void Error(string text) { message.Foreground = UiColors.Error; message.Text = text; }

    private void Unrecoverable(string text)
    {
        unrecoverable = true; discard.IsVisible = true;
        Error(text + " Чтобы закрыть окно без сохранения изменений, нажмите «Закрыть без сохранения».");
    }

    private void Add()
    {
        if (!TryFields(out var parameter, out var text)) return;
        if (entries.Any(x => x.Key.Equals(parameter, StringComparison.OrdinalIgnoreCase))) { Error($"Параметр «{parameter}» уже есть в списке."); return; }
        entries.Add(new(parameter, text, false)); if (!unrecoverable) message.Text = "";
        Rebuild(entries.Count - 1);
    }

    private void Edit()
    {
        var index = list.SelectedIndex;
        if (index < 0 || index >= entries.Count) { Error("Выберите параметр в списке."); return; }
        if (!TryFields(out var parameter, out var text)) return;
        if (entries.Where((_, i) => i != index).Any(x => x.Key.Equals(parameter, StringComparison.OrdinalIgnoreCase))) { Error($"Параметр «{parameter}» уже есть в списке."); return; }
        entries[index] = new(parameter, text, false); if (!unrecoverable) message.Text = "";
        Rebuild(index);
    }

    private void Remove()
    {
        var index = list.SelectedIndex;
        if (index < 0 || index >= entries.Count) { Error("Выберите параметр в списке."); return; }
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
        catch (Exception ex)
        {
            Error("Не удалось сохранить: " + LegacyImport.ErrorMessage(ex));
            return false;
        }
    }
}
