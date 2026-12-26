using System.Reflection;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using StartManager.Core;
using Xunit;

namespace StartManager.UiTests;

// «Сворачивать все группы при запуске»: at a start all groups are closed while the sections stay open; the previous
// view stays as it was when the switch is off, and «Применить» changes the open window at once.
public sealed class CollapseGroupsUiTests
{
    private static readonly Guid RootId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ArchiveId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid NestedId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid WarehouseId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private sealed class Profile : IDisposable
    {
        public string Root { get; }
        public string SettingsPath { get; }
        public Library Library { get; }
        public string Source => ActivityStore.Source(SettingsPath, "");

        public Profile(bool collapse, bool font22 = false, bool mixedCase = false)
        {
            Root = Path.Combine(Path.GetTempPath(), "bn-collapse-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            SettingsPath = Path.Combine(Root, "library.json");
            var appearance = new AppearanceSettings { Theme = AppearanceTheme.Light, CollapseGroupsOnStart = collapse };
            if (font22)
                appearance = appearance with
                {
                    List = new FontPreference { Size = 22 }, Interface = new FontPreference { Size = 22 },
                    Headers = new FontPreference { Size = 22 }, Dialogs = new FontPreference { Size = 22 }
                };
            Library = new Library
            {
                UpdateMode = UpdateMode.Off,
                Appearance = appearance,
                Groups = mixedCase ? ["Team", "Team/Sub", "Склад"] : ["Архив", "Архив/Бухгалтерия", "Склад"],
                Bases =
                [
                    new() { Id = RootId, Name = "Корневая", Kind = ConnectionKind.File, Location = @"D:\Bases\Root" },
                    new() { Id = ArchiveId, Name = "Архивная", Kind = ConnectionKind.File, Location = @"D:\Bases\Archive", Group = mixedCase ? "team" : "Архив" },
                    new() { Id = NestedId, Name = "Вложенная", Kind = ConnectionKind.File, Location = @"D:\Bases\Nested", Group = mixedCase ? "team/Sub" : "Архив/Бухгалтерия" },
                    new() { Id = WarehouseId, Name = "Складская", Kind = ConnectionKind.File, Location = @"D:\Bases\Warehouse", Group = "Склад" }
                ]
            };
            new LibraryStore(SettingsPath).Save(Library);
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch { }
        }
    }

    private static MainWindow Open(Profile profile)
    {
        var window = new MainWindow(profile.SettingsPath);
        window.Show();
        Headless.Pump(() => !Headless.Field<bool>(window, "reading") && Headless.Field<Library>(window, "library").Bases.Count == 4);
        return window;
    }

    private static void Close(MainWindow window)
    {
        window.Close();
        Headless.Pump(() => Headless.Field<bool>(window, "closed"));
    }

    private static List<string> RowNames(MainWindow window) =>
        Headless.Field<ListBox>(window, "bases").ItemsSource!.Cast<object>().Select(x => x.ToString()!).ToList();

    private static string SelectedRow(MainWindow window) =>
        Headless.Field<ListBox>(window, "bases").SelectedItem?.ToString() ?? "";

    private static CheckBox CollapseChoice(Window dialog) =>
        dialog.GetVisualDescendants().OfType<CheckBox>().Single(x => AutomationProperties.GetName(x) == "Сворачивать все группы при запуске");

    private static Button ApplyButton(Window dialog) =>
        dialog.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetName(x) == "Применить");

    [AvaloniaFact]
    public void StartupWithSavedViewCollapsesAllGroupsKeepsSectionsOpenAndSelectsTopLevelGroup()
    {
        using var profile = new Profile(collapse: true);
        new ActivityStore(profile.SettingsPath).SaveView(new ListView(profile.Source)
        {
            Selected = NestedId.ToString(),
            Collapsed = ["Склад"],
            CollapsedSections = ["Favorites", "All", "Orphans"]
        });
        var window = Open(profile);
        try
        {
            var rows = RowNames(window);
            Assert.Contains("ИЗБРАННОЕ", rows);
            Assert.Contains("ИНФОРМАЦИОННЫЕ БАЗЫ  [4]", rows);
            Assert.Contains("Архив  (2)", rows);
            Assert.Contains("Склад  (1)", rows);
            Assert.Contains("Корневая", rows);
            Assert.DoesNotContain("Бухгалтерия  (1)", rows);
            Assert.DoesNotContain("Архивная", rows);
            Assert.DoesNotContain("Вложенная", rows);
            Assert.DoesNotContain("Складская", rows);
            Assert.Equal("Архив  (2)", SelectedRow(window));

            var collapsed = Headless.Field<HashSet<string>>(window, "collapsed");
            Assert.Equal(3, collapsed.Count);
            foreach (var group in Groups.All(profile.Library)) Assert.Contains(group, collapsed);
            Assert.Empty(Headless.Field<System.Collections.IEnumerable>(window, "collapsedSections").Cast<object>());

            // F12 expands all groups again; F11 collapses them as «Свернуть все» does.
            window.KeyPressQwerty(PhysicalKey.F12, RawInputModifiers.None);
            Headless.Pump(() => Headless.Field<HashSet<string>>(window, "collapsed").Count == 0);
            rows = RowNames(window);
            Assert.Contains("Бухгалтерия  (1)", rows);
            Assert.Contains("Архивная", rows);
            Assert.Contains("Вложенная", rows);
            Assert.Contains("Складская", rows);

            window.KeyPressQwerty(PhysicalKey.F11, RawInputModifiers.None);
            Headless.Pump(() => Headless.Field<HashSet<string>>(window, "collapsed").Count == 3);
            rows = RowNames(window);
            Assert.Contains("Архив  (2)", rows);
            Assert.DoesNotContain("Вложенная", rows);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void StartupWithoutSavedViewStillCollapsesAllGroups()
    {
        using var profile = new Profile(collapse: true);
        var window = Open(profile);
        try
        {
            var rows = RowNames(window);
            Assert.Contains("Архив  (2)", rows);
            Assert.Contains("Склад  (1)", rows);
            Assert.Contains("Корневая", rows);
            Assert.DoesNotContain("Вложенная", rows);
            Assert.DoesNotContain("Складская", rows);
            Assert.Equal(3, Headless.Field<HashSet<string>>(window, "collapsed").Count);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void SettingOffRestoresTheSavedViewAsBefore()
    {
        using var profile = new Profile(collapse: false);
        new ActivityStore(profile.SettingsPath).SaveView(new ListView(profile.Source)
        {
            Selected = "group:Склад",
            Collapsed = ["Архив"]
        });
        var window = Open(profile);
        try
        {
            var rows = RowNames(window);
            Assert.Contains("Склад  (1)", rows);
            Assert.Contains("Складская", rows);
            Assert.Contains("Архив  (2)", rows);
            Assert.DoesNotContain("Архивная", rows);
            Assert.DoesNotContain("Вложенная", rows);
            Assert.Equal("Склад  (1)", SelectedRow(window));
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void StartupCollapsesGroupsEvenWhenTheSavedViewIsUnreadable()
    {
        using var profile = new Profile(collapse: true);
        File.WriteAllText(profile.SettingsPath + ".activity.json", "broken");
        var window = Open(profile);
        try
        {
            Assert.Contains("Архив  (2)", RowNames(window));
            Assert.DoesNotContain("Вложенная", RowNames(window));
            Assert.Equal(3, Headless.Field<HashSet<string>>(window, "collapsed").Count);
            Assert.False(Headless.Field<bool>(window, "viewRestored"));
            Assert.Contains("Избранное и история недоступны", Headless.Field<TextBlock>(window, "status").Text);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void TogglingInSettingsAndApplyingChangesTheCurrentWindowAndProfile()
    {
        foreach (var font22 in new[] { false, true })
        {
            using var profile = new Profile(collapse: false, font22: font22);
            var window = Open(profile);
            try
            {
                Assert.Contains("Вложенная", RowNames(window));
                typeof(MainWindow).GetMethod("OpenPreferences", BindingFlags.NonPublic | BindingFlags.Instance)!
                    .Invoke(window, ["appearance"]);
                Headless.Pump(() => window.OwnedWindows.Count > 0);
                var dialog = Assert.Single(window.OwnedWindows);
                Headless.Pump(() => dialog.IsVisible && dialog.Bounds.Width > 0 && !Headless.Field<bool>(dialog, "busy"));
                Assert.NotNull(dialog);

                var check = CollapseChoice(dialog);
                Assert.False(check.IsChecked == true);
                Assert.Contains("F11", ToolTip.GetTip(check)?.ToString() ?? "");
                check.IsChecked = true;
                Headless.Pump(() => CollapseChoice(dialog).IsChecked == true);
                ApplyButton(dialog).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Headless.Pump(() => !Headless.Field<bool>(dialog, "busy") && !Headless.Field<bool>(window, "reading") &&
                    Headless.Field<Library>(window, "library").Appearance.CollapseGroupsOnStart &&
                    Headless.Field<HashSet<string>>(window, "collapsed").Count == 3);
                Assert.Contains("Архив  (2)", RowNames(window));
                Assert.DoesNotContain("Вложенная", RowNames(window));
                Assert.True(new LibraryStore(profile.SettingsPath).Load().Appearance.CollapseGroupsOnStart);
                // «Применить» saves only the profile; the view is written on close as before.
                Assert.Empty(new ActivityStore(profile.SettingsPath).Load().Views);
                // The rebuilt page shows the saved choice.
                check = CollapseChoice(dialog);
                Assert.True(check.IsChecked == true);

                check.IsChecked = false;
                Headless.Pump(() => CollapseChoice(dialog).IsChecked == false);
                ApplyButton(dialog).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Headless.Pump(() => !Headless.Field<bool>(dialog, "busy") && !Headless.Field<bool>(window, "reading") &&
                    !Headless.Field<Library>(window, "library").Appearance.CollapseGroupsOnStart &&
                    Headless.Field<HashSet<string>>(window, "collapsed").Count == 0);
                Assert.Contains("Вложенная", RowNames(window));
                Assert.False(new LibraryStore(profile.SettingsPath).Load().Appearance.CollapseGroupsOnStart);

                dialog.Close();
                Headless.Pump(() => window.OwnedWindows.Count == 0);
            }
            finally { if (window.OwnedWindows.Count > 0) window.OwnedWindows[0].Close(); Close(window); }
        }
    }

    [AvaloniaFact]
    public void TurningTheSettingOffAgainRestoresTheSavedViewInsteadOfExpandingIt()
    {
        using var profile = new Profile(collapse: false);
        new ActivityStore(profile.SettingsPath).SaveView(new ListView(profile.Source)
        {
            Selected = "group:Склад",
            Collapsed = ["Архив"],
            CollapsedSections = ["Favorites"]
        });
        var window = Open(profile);
        try
        {
            Assert.Contains("Складская", RowNames(window));
            Assert.DoesNotContain("Архивная", RowNames(window));
            Assert.Equal(["Favorites"], Headless.Field<System.Collections.IEnumerable>(window, "collapsedSections").Cast<object>().Select(x => x.ToString()));
            typeof(MainWindow).GetMethod("OpenPreferences", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(window, ["appearance"]);
            Headless.Pump(() => window.OwnedWindows.Count > 0);
            var dialog = Assert.Single(window.OwnedWindows);
            Headless.Pump(() => dialog.IsVisible && dialog.Bounds.Width > 0 && !Headless.Field<bool>(dialog, "busy"));
            Assert.NotNull(dialog);

            CollapseChoice(dialog).IsChecked = true;
            Headless.Pump(() => CollapseChoice(dialog).IsChecked == true);
            ApplyButton(dialog).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Headless.Pump(() => !Headless.Field<bool>(dialog, "busy") && !Headless.Field<bool>(window, "reading") &&
                Headless.Field<Library>(window, "library").Appearance.CollapseGroupsOnStart &&
                Headless.Field<HashSet<string>>(window, "collapsed").Count == 3);
            Assert.DoesNotContain("Складская", RowNames(window));
            Assert.Empty(Headless.Field<System.Collections.IEnumerable>(window, "collapsedSections").Cast<object>());

            CollapseChoice(dialog).IsChecked = false;
            Headless.Pump(() => CollapseChoice(dialog).IsChecked == false);
            ApplyButton(dialog).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Headless.Pump(() => !Headless.Field<bool>(dialog, "busy") && !Headless.Field<bool>(window, "reading") &&
                !Headless.Field<Library>(window, "library").Appearance.CollapseGroupsOnStart &&
                Headless.Field<HashSet<string>>(window, "collapsed").Count == 1);
            var collapsed = Headless.Field<HashSet<string>>(window, "collapsed");
            Assert.Contains("Архив", collapsed);
            Assert.DoesNotContain("Склад", collapsed);
            Assert.Equal(["Favorites"], Headless.Field<System.Collections.IEnumerable>(window, "collapsedSections").Cast<object>().Select(x => x.ToString()));
            var rows = RowNames(window);
            Assert.Contains("Складская", rows);
            Assert.Contains("Архив  (2)", rows);
            Assert.DoesNotContain("Архивная", rows);
            Assert.DoesNotContain("Вложенная", rows);
            Assert.Equal("Склад  (1)", SelectedRow(window));

            dialog.Close();
            Headless.Pump(() => window.OwnedWindows.Count == 0);
        }
        finally { if (window.OwnedWindows.Count > 0) window.OwnedWindows[0].Close(); Close(window); }
    }

    [AvaloniaFact]
    public void StartupSelectionUsesTheTreeSpellingOfAMixedCaseGroup()
    {
        using var profile = new Profile(collapse: true, mixedCase: true);
        new ActivityStore(profile.SettingsPath).SaveView(new ListView(profile.Source) { Selected = NestedId.ToString() });
        var window = Open(profile);
        try
        {
            Assert.Contains("Team  (2)", RowNames(window));
            Assert.Equal("Team  (2)", SelectedRow(window));
            var collapsed = Headless.Field<HashSet<string>>(window, "collapsed");
            Assert.Contains("Team", collapsed);
            Assert.Contains("Team/Sub", collapsed);
        }
        finally { Close(window); }
    }

    [AvaloniaFact]
    public void ApplyingAnUnrelatedSettingDoesNotReapplyTheSavedView()
    {
        using var profile = new Profile(collapse: false);
        new ActivityStore(profile.SettingsPath).SaveView(new ListView(profile.Source)
        {
            Selected = "group:Склад",
            Collapsed = ["Архив"]
        });
        var window = Open(profile);
        try
        {
            Assert.DoesNotContain("Архивная", RowNames(window));
            typeof(MainWindow).GetMethod("OpenPreferences", BindingFlags.NonPublic | BindingFlags.Instance)!
                .Invoke(window, ["appearance"]);
            Headless.Pump(() => window.OwnedWindows.Count > 0);
            var dialog = Assert.Single(window.OwnedWindows);
            Headless.Pump(() => dialog.IsVisible && dialog.Bounds.Width > 0 && !Headless.Field<bool>(dialog, "busy"));
            var tooltips = dialog.GetVisualDescendants().OfType<CheckBox>().Single(x => AutomationProperties.GetName(x) == "Отображать всплывающие подсказки");
            Assert.True(tooltips.IsChecked == true);
            tooltips.IsChecked = false;
            Headless.Pump(() => dialog.GetVisualDescendants().OfType<CheckBox>().Any(x => AutomationProperties.GetName(x) == "Отображать всплывающие подсказки" && x.IsChecked == false));
            ApplyButton(dialog).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Headless.Pump(() => !Headless.Field<bool>(dialog, "busy") && !Headless.Field<bool>(window, "reading") &&
                !Headless.Field<Library>(window, "library").Appearance.ListTooltips);
            // An unrelated Apply keeps its previous behavior: the saved view is not applied and the groups open.
            Assert.Empty(Headless.Field<HashSet<string>>(window, "collapsed"));
            Assert.Contains("Архивная", RowNames(window));
            Assert.Contains("Вложенная", RowNames(window));
            dialog.Close();
            Headless.Pump(() => window.OwnedWindows.Count == 0);
        }
        finally { if (window.OwnedWindows.Count > 0) window.OwnedWindows[0].Close(); Close(window); }
    }
}
