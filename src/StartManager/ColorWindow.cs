using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using StartManager.Core;

namespace StartManager;

/// <summary>
/// «Цвет шрифта»: a compact replacement of the original's system TColorDialog (smFormOptions, «Назначить цвет шрифта»).
/// The palette offers the usual colours at a glance, the field takes any #RRGGBB code, and «По умолчанию» returns an
/// empty value (no colour of its own). No new package: the palette and the code cover the choice.
/// </summary>
internal sealed class ColorWindow : Window
{
    /// <summary>The usual colours of the palette, eight per row: the greys first, then the hues, then their darker tones.</summary>
    private static readonly string[] Palette =
    [
        "#000000", "#262626", "#4D4D4D", "#737373", "#999999", "#BFBFBF", "#E6E6E6", "#FFFFFF",
        "#FF0000", "#FF8000", "#FFFF00", "#80FF00", "#00C000", "#00C080", "#00C0C0", "#0080FF",
        "#0000FF", "#8000FF", "#FF00FF", "#FF0080", "#800000", "#8A0D06", "#804000", "#808000",
        "#408000", "#008000", "#008040", "#008080", "#004080", "#000080", "#400080", "#800080",
        "#C00000", "#C06000", "#C0C000", "#60C000", "#00A000", "#00A060", "#00A0A0", "#0060C0",
        "#0000C0", "#6000C0", "#C000C0", "#C00060", "#566370", "#367BB0", "#23712F", "#AA2525"
    ];

    private readonly TextBox code = new() { MinWidth = 110 };
    private readonly TextBlock sample;
    private readonly TextBlock message;
    private readonly List<(Button Button, string Color)> swatches = [];
    private readonly bool allowDefault;
    private readonly Color fallback;

    /// <summary>null — the window was cancelled; empty — «по умолчанию»; #RRGGBB — the chosen colour.</summary>
    public string? Result { get; private set; }

    public ColorWindow(string caption, string current, Color fallbackColor, bool defaultAllowed, AppearanceSettings appearance)
    {
        allowDefault = defaultAllowed; fallback = fallbackColor;
        var type = UiTypography.From(appearance);
        Title = caption + " · БазоНавигатор";
        Width = 460; Height = 420; MinWidth = 380; MinHeight = 340;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false; CanMinimize = false; CanMaximize = false; ShowInTaskbar = false;

        var body = new StackPanel { Spacing = 10 };
        var grid = new Grid { ColumnDefinitions = new(string.Join(",", Enumerable.Repeat("Auto", 8))), RowDefinitions = new(string.Join(",", Enumerable.Repeat("Auto", 6))),
            ColumnSpacing = 4, RowSpacing = 4, HorizontalAlignment = HorizontalAlignment.Left };
        for (var i = 0; i < Palette.Length; i++)
        {
            var hex = Palette[i];
            var cellWidth = Math.Round(28 + Math.Max(0, type.DialogSize - 12) * 1.2); var cellHeight = Math.Round(cellWidth * 0.78);
            var button = new Button { Width = cellWidth, Height = cellHeight, MinHeight = 0, Padding = new Thickness(0), BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.Parse(hex)), BorderBrush = UiColors.Line, CornerRadius = new CornerRadius(2) };
            var tip = "Цвет " + hex; AutomationProperties.SetName(button, tip); ToolTip.SetTip(button, tip);
            button.Click += (_, _) => { code.Text = hex; RefreshPreview(); };
            swatches.Add((button, hex));
            Grid.SetColumn(button, i % 8); Grid.SetRow(button, i / 8); grid.Children.Add(button);
        }
        body.Children.Add(grid);

        code.Text = current;
        AutomationProperties.SetName(code, "Код цвета"); ToolTip.SetTip(code, "Код цвета: #RRGGBB, например #8A0D06");
        code.TextChanged += (_, _) => RefreshPreview();
        var codeRow = new Grid { ColumnDefinitions = new("Auto,Auto,*"), ColumnSpacing = 8 };
        var codeCaption = new TextBlock { Text = "Код цвета:", VerticalAlignment = VerticalAlignment.Center };
        codeRow.Children.Add(codeCaption); Grid.SetColumn(code, 1); codeRow.Children.Add(code);
        var hint = DialogLayout.Note("#RRGGBB", type.DialogSize); Grid.SetColumn(hint, 2); codeRow.Children.Add(hint);
        body.Children.Add(codeRow);

        sample = new TextBlock { Text = "Шрифт", FontSize = type.DialogSize + 3, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(sample, "Образец цвета");
        body.Children.Add(DialogLayout.Field("Образец:", sample));

        message = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = UiColors.Error };
        AutomationProperties.SetName(message, "Сообщение о цвете");

        var buttons = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 6 };
        if (allowDefault)
        {
            var reset = SettingsWindow.Command("По умолчанию", () => { Result = ""; Close(); });
            AutomationProperties.SetName(reset, "По умолчанию"); ToolTip.SetTip(reset, "Не задавать свой цвет: как у обычного текста");
            buttons.Children.Add(reset);
        }
        var ok = SettingsWindow.Command("ОК", Accept); ok.IsDefault = true; AutomationProperties.SetName(ok, "ОК");
        buttons.Children.Add(ok);
        var cancel = SettingsWindow.Command("Отмена", () => { Result = null; Close(); }); cancel.IsCancel = true;
        AutomationProperties.SetName(cancel, "Отмена");
        buttons.Children.Add(cancel);

        Content = BackupDialogs.WithHeading(BackupDialogs.Heading(caption, "", type.DialogSize), DialogLayout.Frame(body, buttons, message));
        type.ApplyDialog(this);
        MinWidth *= UiTypography.DialogScale(type.DialogSize); MinHeight *= UiTypography.DialogScale(type.DialogSize);
        Opened += (_, _) => { code.Focus(); code.SelectAll(); };
        RefreshPreview();
    }

    /// <summary>Opens the window above the owner; null stays for «Отмена».</summary>
    public static async Task<string?> Choose(Window owner, string caption, string current, Color fallback, bool allowDefault, AppearanceSettings appearance)
    {
        var dialog = new ColorWindow(caption, current, fallback, allowDefault, appearance);
        await dialog.ShowDialog(owner);
        return dialog.Result;
    }

    private void Accept()
    {
        var text = code.Text?.Trim() ?? "";
        if (text.Length == 0)
        {
            if (allowDefault) { Result = ""; Close(); return; }
            Fail("Введите код цвета.");
            return;
        }
        if (text[0] != '#') text = "#" + text;
        if (!ListColors.IsColor(text)) { Fail("Код цвета: #RRGGBB, например #8A0D06."); return; }
        Result = text.ToUpperInvariant();
        Close();
    }

    private void Fail(string text)
    {
        message.Text = text;
        message.IsVisible = true;
        code.Focus();
    }

    private void RefreshPreview()
    {
        var chosen = Current();
        var dark = Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
        var shown = chosen is { } hex ? ListColors.Readable(hex, dark) : null;
        sample.Foreground = shown is { } value ? new SolidColorBrush(Color.Parse(value)) : new SolidColorBrush(fallback);
        foreach (var (button, color) in swatches)
        {
            var match = chosen is not null && string.Equals(color, chosen, StringComparison.OrdinalIgnoreCase);
            button.BorderBrush = match ? UiColors.Text : UiColors.Line;
            button.BorderThickness = new Thickness(match ? 2 : 1);
        }
        message.Text = "";
        message.IsVisible = false;
    }

    /// <summary>The valid colour of the field, or null for empty or an incomplete code.</summary>
    private string? Current()
    {
        var text = code.Text?.Trim() ?? "";
        if (text.Length == 0) return null;
        if (text[0] != '#') text = "#" + text;
        return ListColors.IsColor(text) ? text.ToUpperInvariant() : null;
    }
}
