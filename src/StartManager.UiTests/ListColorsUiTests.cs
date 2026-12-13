using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

/// <summary>«Цветовое оформление списка»: the colours of the names in the list, the page of «Стиль» and the colour window.</summary>
public sealed class ListColorsUiTests
{
    private static readonly Guid AlphaId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BetaId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid MissingId = Guid.Parse("33333333-3333-3333-3333-333333333333");

    private static void WriteList(string path, string root)
    {
        Directory.CreateDirectory(Path.Combine(root, "alpha"));
        Directory.CreateDirectory(Path.Combine(root, "beta"));
        File.WriteAllText(Path.Combine(root, "alpha", "1Cv8.1CD"), "");
        File.WriteAllText(Path.Combine(root, "beta", "1Cv8.1CD"), "");
        File.WriteAllText(path,
            $"[Alpha]\nConnect=File=\"{Path.Combine(root, "alpha")}\";\nID={AlphaId}\nVersion=8.3.27.1989\n" +
            $"[Beta]\nConnect=File=\"{Path.Combine(root, "beta")}\";\nID={BetaId}\nVersion=8.5.1.1343\n" +
            $"[Gone]\nConnect=File=\"{Path.Combine(root, "gone")}\";\nID={MissingId}\nVersion=8.3.27.1989\n", new UTF8Encoding(false));
    }

    private static MainWindow Open(TempProfile temp, AppearanceSettings appearance)
    {
        var store = new LibraryStore(temp.SettingsPath);
        store.Save(store.Load() with { Appearance = appearance });
        WriteList(temp.ListPath, temp.Root);
        var window = new MainWindow(temp.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading"));
        var list = Headless.Field<ListBox>(window, "bases");
        var information = Headless.Field<Dictionary<Guid, BaseInfo>>(window, "information");
        Headless.Pump(() => information.Count >= 3);
        return window;
    }

    private static object Row(ListBox list, string name, int index = 0) =>
        list.ItemsSource!.Cast<object>().Where(x => x.ToString()!.StartsWith(name, StringComparison.Ordinal)).ElementAt(index);

    private static TextBlock Label(ListBox list, object row)
    {
        Headless.Pump(() => list.ContainerFromItem(row) is Control);
        var container = Assert.IsAssignableFrom<Control>(list.ContainerFromItem(row));
        Headless.Pump(() => container.GetVisualDescendants().OfType<TextBlock>().Any());
        return container.GetVisualDescendants().OfType<TextBlock>().First(x => x.Text is { Length: > 0 });
    }

    private static Color NameColor(ListBox list, object row) =>
        Assert.IsAssignableFrom<SolidColorBrush>(Label(list, row).Foreground).Color;

    private static AppearanceSettings Coloured() => new()
    {
        Theme = AppearanceTheme.Light,
        ListColorsEnabled = true,
        FavoriteColorEnabled = true, FavoriteColor = "#8A0D06",
        Color85Enabled = true, Color85 = "#2F6DB3",
        Color83Enabled = true, Color83 = "#23712F"
    };

    [AvaloniaFact]
    public void TheVersionColoursAreAppliedByTheFamilyOfThePlatform()
    {
        using var temp = new TempProfile();
        var window = Open(temp, Coloured());
        var list = Headless.Field<ListBox>(window, "bases");
        Assert.Equal(Color.Parse("#23712F"), NameColor(list, Row(list, "Alpha")));
        Assert.Equal(Color.Parse("#2F6DB3"), NameColor(list, Row(list, "Beta")));
        window.Close();
    }

    [AvaloniaFact]
    public void TheMasterSwitchKeepsTheOrdinaryColourOfTheName()
    {
        using var temp = new TempProfile();
        var window = Open(temp, Coloured() with { ListColorsEnabled = false });
        var list = Headless.Field<ListBox>(window, "bases");
        Assert.Equal(UiColors.BaseText.Color, NameColor(list, Row(list, "Alpha")));
        Assert.Equal(UiColors.BaseText.Color, NameColor(list, Row(list, "Beta")));
        window.Close();
    }

    [AvaloniaFact]
    public void TheChosenColoursAreMadeReadableOnTheDarkField()
    {
        using var temp = new TempProfile();
        var window = Open(temp, Coloured() with { Theme = AppearanceTheme.Dark });
        var list = Headless.Field<ListBox>(window, "bases");
        var green = NameColor(list, Row(list, "Alpha"));
        Assert.NotEqual(Color.Parse("#23712F"), green);
        Assert.True(AppearanceSettings.Contrast($"#{green.R:X2}{green.G:X2}{green.B:X2}", "#20262D") >= 4.5);
        window.Close();
    }

    [AvaloniaFact]
    public void TheReadableColoursFollowASystemThemeFlip()
    {
        using var temp = new TempProfile();
        var window = Open(temp, Coloured() with { Theme = AppearanceTheme.System });
        var list = Headless.Field<ListBox>(window, "bases");
        var light = NameColor(list, Row(list, "Alpha"));
        try
        {
            Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
            Headless.Pump(() => NameColor(list, Row(list, "Alpha")) != light);
            var darkColor = NameColor(list, Row(list, "Alpha"));
            Assert.NotEqual(light, darkColor);
            Assert.True(AppearanceSettings.Contrast($"#{darkColor.R:X2}{darkColor.G:X2}{darkColor.B:X2}", "#20262D") >= 4.5);
        }
        finally { Application.Current!.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light; }
        window.Close();
    }

    [AvaloniaFact]
    public void ASelectedColouredRowKeepsTheReadableColourOfTheSelection()
    {
        using var temp = new TempProfile();
        var window = Open(temp, Coloured());
        var list = Headless.Field<ListBox>(window, "bases");
        var alpha = Row(list, "Alpha");
        list.SelectedItem = alpha;
        Headless.Pump(() => list.SelectedItem == alpha);
        Assert.Equal(UiColors.SelectedText.Color, NameColor(list, alpha));
        window.Close();
    }

    [AvaloniaFact]
    public void AMissingBaseUsesItsOwnColourAndFormat()
    {
        using var temp = new TempProfile();
        var appearance = new AppearanceSettings
        {
            Theme = AppearanceTheme.Light, MissingBaseColor = "#6B6B6B",
            MissingBaseBold = true, MissingBaseItalic = false, MissingBaseStrike = true
        };
        var window = Open(temp, appearance);
        var list = Headless.Field<ListBox>(window, "bases");
        var label = Label(list, Row(list, "Gone"));
        Assert.Equal(Color.Parse("#6B6B6B"), Assert.IsAssignableFrom<SolidColorBrush>(label.Foreground).Color);
        Assert.Equal(FontWeight.Bold, label.FontWeight);
        Assert.Equal(FontStyle.Normal, label.FontStyle);
        Assert.NotNull(label.TextDecorations);
        Assert.Contains(label.TextDecorations!, x => x.Location == TextDecorationLocation.Strikethrough);
        window.Close();
    }

    [AvaloniaFact]
    public void TheMarkOfAMissingBaseKeepsItsThemeColourByDefault()
    {
        using var temp = new TempProfile();
        var window = Open(temp, new AppearanceSettings { Theme = AppearanceTheme.Light });
        var list = Headless.Field<ListBox>(window, "bases");
        var label = Label(list, Row(list, "Gone"));
        Assert.Equal(UiColors.Error.Color, Assert.IsAssignableFrom<SolidColorBrush>(label.Foreground).Color);
        Assert.Equal(FontStyle.Italic, label.FontStyle);
        window.Close();
    }

    [AvaloniaFact]
    public void TheElementsOfTheFavouritesSectionUseTheFavouriteColour()
    {
        using var temp = new TempProfile();
        new ActivityStore(temp.SettingsPath).AddFavorites(ActivityStore.Source(temp.SettingsPath, temp.ListPath), [AlphaId]);
        var window = Open(temp, Coloured());
        var list = Headless.Field<ListBox>(window, "bases");
        Headless.Pump(() => list.ItemsSource!.Cast<object>().Any(IsFavoriteRow));
        var favorite = list.ItemsSource!.Cast<object>().First(IsFavoriteRow);
        Assert.StartsWith("Alpha", favorite.ToString());
        Assert.Equal(Color.Parse("#8A0D06"), NameColor(list, favorite));
        // The same base in its group keeps its star and the ordinary colour of the name.
        var inGroup = list.ItemsSource!.Cast<object>().Where(x => x.ToString()!.StartsWith("Alpha", StringComparison.Ordinal)).Last();
        Assert.False(IsFavoriteRow(inGroup));
        Assert.Equal(UiColors.BaseText.Color, NameColor(list, inGroup));
        window.Close();
    }

    private static bool IsFavoriteRow(object row) => (bool)row.GetType().GetProperty("FavoriteShortcut")!.GetValue(row)!;

    [AvaloniaFact]
    public void TheStylePageOffersTheColoursAndTheMasterSwitch()
    {
        var editor = new AppearanceEditor(new AppearanceSettings());
        var window = new Window { Content = editor, Width = 620, Height = 1000 };
        window.Show();
        Headless.Pump(() => window.Bounds.Width > 0);
        var use = CheckBoxNamed(window, "Использовать цветовое оформление списка");
        Assert.False(use.IsChecked);
        var favorite = CheckBoxNamed(window, "для элементов раздела \"Избранное\"");
        var v83 = CheckBoxNamed(window, "для элементов \"1С:Предприятие 8.3\"");
        Assert.False(favorite.IsEnabled);
        Assert.False(v83.IsEnabled);
        var missing = CheckBoxNamed(window, "Курсив");
        Assert.True(missing.IsEnabled);
        use.IsChecked = true;
        Assert.True(favorite.IsEnabled);
        Assert.True(v83.IsEnabled);
        Assert.Equal(["8.5", "8.4", "8.3", "8.2", "8.1"], ListColors.Branches);
        window.Close();
    }

    [AvaloniaFact]
    public void TheStylePageReadsTheSavedColoursAndTheResetTakesTheDefaults()
    {
        var editor = new AppearanceEditor(Coloured() with { MissingBaseBold = true, MissingBaseItalic = false });
        var window = new Window { Content = editor, Width = 620, Height = 1000 };
        window.Show();
        Headless.Pump(() => window.Bounds.Width > 0);
        var read = editor.ReadSettings();
        Assert.True(read.ListColorsEnabled); Assert.Equal("#8A0D06", read.FavoriteColor);
        Assert.True(read.Color83Enabled); Assert.Equal("#23712F", read.Color83);
        Assert.True(read.MissingBaseBold); Assert.False(read.MissingBaseItalic);
        var reset = window.GetVisualDescendants().OfType<Button>().First(x => TextOf(x) == "По умолчанию");
        reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var defaults = editor.ReadSettings();
        Assert.False(defaults.ListColorsEnabled);
        Assert.Equal("", defaults.FavoriteColor); Assert.Equal("", defaults.Color83);
        Assert.True(defaults.MissingBaseItalic); Assert.False(defaults.MissingBaseBold);
        window.Close();
    }

    private static CheckBox CheckBoxNamed(Window window, string name) =>
        window.GetVisualDescendants().OfType<CheckBox>().First(x => AutomationProperties.GetName(x) == name);

    private static string TextOf(Button button) => button.Content switch
    {
        TextBlock text => text.Text ?? "",
        string text => text,
        _ => ""
    };

    [AvaloniaFact]
    public void TheColourWindowPicksAPaletteColourAndAcceptsIt()
    {
        var window = new ColorWindow("Цвет шрифта", "", Colors.Black, defaultAllowed: true, new AppearanceSettings());
        window.Show();
        Headless.Pump(() => window.IsVisible);
        var swatch = window.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == "Цвет #8A0D06");
        swatch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var code = window.GetVisualDescendants().OfType<TextBox>().First(x => AutomationProperties.GetName(x) == "Код цвета");
        Assert.Equal("#8A0D06", code.Text);
        var ok = window.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == "ОК");
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("#8A0D06", window.Result);
    }

    [AvaloniaFact]
    public void TheColourRowsFitANarrowPageAtTheDialogFont22()
    {
        var editor = new AppearanceEditor(new AppearanceSettings { Dialogs = new FontPreference { Size = 22 } });
        var window = new Window { Content = editor, Width = 620, Height = 900 };
        window.Show();
        Headless.Pump(() => window.Bounds.Width > 0);
        Assert.False(CheckBoxNamed(window, "Использовать цветовое оформление списка").IsChecked);
        foreach (var name in new[]
                 {
                     "Цвет: для элементов раздела \"Избранное\"", "Цвет: для элементов \"1С:Предприятие 8.5\"",
                     "Цвет: Цвет отсутствующих:"
                 })
        {
            var button = window.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == name);
            var origin = button.TranslatePoint(new Point(0, 0), window);
            Assert.NotNull(origin);
            Assert.InRange(origin!.Value.X + button.Bounds.Width, 0, window.Bounds.Width + 0.5);
        }
        // The page scrolls; the format controls are present and reachable, not cut by the window.
        Assert.NotNull(CheckBoxNamed(window, "Зачёркнутый"));
        Assert.NotNull(CheckBoxNamed(window, "Полужирный"));
        window.Close();
    }

    [AvaloniaFact]
    public void TheColourWindowTakesACodeAndKeepsABadOneOpen()
    {
        var window = new ColorWindow("Цвет шрифта", "", Colors.Black, defaultAllowed: false, new AppearanceSettings());
        window.Show();
        Headless.Pump(() => window.IsVisible);
        var code = window.GetVisualDescendants().OfType<TextBox>().First(x => AutomationProperties.GetName(x) == "Код цвета");
        code.Text = "GG";
        var ok = window.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == "ОК");
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.True(window.IsVisible);
        Assert.Null(window.Result);
        code.Text = "102030";
        ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("#102030", window.Result);
    }

    [AvaloniaFact]
    public void TheDefaultButtonOfTheColourWindowReturnsAnEmptyColour()
    {
        var window = new ColorWindow("Цвет шрифта", "#23712F", Colors.Black, defaultAllowed: true, new AppearanceSettings());
        window.Show();
        Headless.Pump(() => window.IsVisible);
        var reset = window.GetVisualDescendants().OfType<Button>().First(x => AutomationProperties.GetName(x) == "По умолчанию");
        reset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal("", window.Result);
    }
}
