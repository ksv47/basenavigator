namespace StartManager.Core;

/// <summary>What a line of the icon's menu does: the original's smTrayMenuRespond (Actions 0–2 and 5). The screenshot and the
/// temporary lock of the original are other items of its plan and are not here.</summary>
public enum TrayMenuAction
{
    /// <summary>«Открыть главное окно»: the window comes back to the screen, normal and on top (the original's TrayShow).</summary>
    OpenMainWindow,
    /// <summary>«Каталог настроек»: the folder of the profile in the file manager (the original's Action 5).</summary>
    OpenSettingsFolder,
    /// <summary>«Выход»: the program ends, as the original's btnExitClick.</summary>
    Exit,
    /// <summary>1С:Предприятие of a favorite base (the original's RunConfig 0/1: a double click or the enterprise mode).</summary>
    LaunchEnterprise,
    /// <summary>Конфигуратор of a favorite base (the original's RunConfig 2).</summary>
    LaunchDesigner
}

/// <summary>A favorite base of the icon's menu. The ID with the key of its list (<see cref="ActivityStore.Source"/>) finds the
/// base again after the list was reloaded; <see cref="DesignerAllowed"/> is false for a base on a web server, where the
/// configurator does not connect.</summary>
public sealed record TrayFavorite(string Name, Guid Id, string Source, bool DesignerAllowed = true)
{
    public override string ToString() => Name;
}

/// <summary>A line of the icon's menu: a command, a submenu or a line that cannot be chosen.</summary>
public abstract record TrayMenuItem;

/// <summary>A line with an action; <see cref="Favorite"/> names the base of the launch actions, null for the commands of the
/// program itself.</summary>
public sealed record TrayMenuCommand(string Header, TrayMenuAction Action, TrayFavorite? Favorite = null, bool Enabled = true)
    : TrayMenuItem;

/// <summary>A line that only opens a submenu: a native menu has no other way to group the favorites of a list.</summary>
public sealed record TrayMenuSubmenu(string Header, IReadOnlyList<TrayMenuItem> Items) : TrayMenuItem;

/// <summary>A line that cannot be chosen: the empty favorites (the original's «Список избранных не заполнен»).</summary>
public sealed record TrayMenuLabel(string Header) : TrayMenuItem;

/// <summary>A separating line.</summary>
public sealed record TrayMenuSeparator : TrayMenuItem;

/// <summary>
/// The items of the icon's menu, built from the favorites of the open list (a plain model, so the menu is covered by unit tests:
/// the platform icon itself is not available to the headless tests). The order repeats the original's menu: the main window, the
/// favorites, the settings folder and the exit; each favorite is a submenu of «1С:Предприятие» and «Конфигуратор», because a
/// native menu cannot start a base from the line itself and offer both modes at once.
/// </summary>
public static class TrayMenu
{
    public const string OpenMainWindowText = "Открыть главное окно";
    public const string FavoritesText = "Избранные";
    public const string EmptyFavoritesText = "Список избранных не заполнен";
    public const string SettingsFolderText = "Каталог настроек";
    public const string ExitText = "Выход";
    public const string EnterpriseText = "1С:Предприятие";
    public const string DesignerText = "Конфигуратор";

    public static IReadOnlyList<TrayMenuItem> Build(IEnumerable<TrayFavorite>? favorites)
    {
        var list = (favorites ?? []).Where(x => !string.IsNullOrWhiteSpace(x.Name))
            .OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.Id)
            .ToList();
        return
        [
            new TrayMenuCommand(OpenMainWindowText, TrayMenuAction.OpenMainWindow),
            new TrayMenuSubmenu(FavoritesText, Favorites(list)),
            new TrayMenuSeparator(),
            new TrayMenuCommand(SettingsFolderText, TrayMenuAction.OpenSettingsFolder),
            new TrayMenuCommand(ExitText, TrayMenuAction.Exit)
        ];
    }

    private static IReadOnlyList<TrayMenuItem> Favorites(IReadOnlyList<TrayFavorite> favorites)
    {
        if (favorites.Count == 0) return [new TrayMenuLabel(EmptyFavoritesText)];
        return [.. favorites.Select(favorite => (TrayMenuItem)new TrayMenuSubmenu(favorite.Name,
        [
            new TrayMenuCommand(EnterpriseText, TrayMenuAction.LaunchEnterprise, favorite),
            new TrayMenuCommand(DesignerText, TrayMenuAction.LaunchDesigner, favorite, favorite.DesignerAllowed)
        ]))];
    }
}
