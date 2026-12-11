using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// The items of the icon's menu are a plain model, so the menu itself is checked without the platform icon (reports/tray-20261210).
public sealed class TrayMenuTests
{
    private static TrayMenuSubmenu Submenu(string header, IReadOnlyList<TrayMenuItem>? items = null) =>
        Assert.IsType<TrayMenuSubmenu>(Assert.Single(items ?? TrayMenu.Build(null),
            x => x is TrayMenuSubmenu s && s.Header == header));

    [Fact]
    public void MenuRepeatsTheOrderAndTheActionsOfTheOriginal()
    {
        var items = TrayMenu.Build(null);
        Assert.Collection(items,
            first => Assert.Equal((TrayMenu.OpenMainWindowText, TrayMenuAction.OpenMainWindow),
                (Assert.IsType<TrayMenuCommand>(first).Header, Assert.IsType<TrayMenuCommand>(first).Action)),
            second => Assert.Equal(TrayMenu.FavoritesText, Assert.IsType<TrayMenuSubmenu>(second).Header),
            third => Assert.IsType<TrayMenuSeparator>(third),
            fourth => Assert.Equal((TrayMenu.SettingsFolderText, TrayMenuAction.OpenSettingsFolder),
                (Assert.IsType<TrayMenuCommand>(fourth).Header, Assert.IsType<TrayMenuCommand>(fourth).Action)),
            fifth => Assert.Equal((TrayMenu.ExitText, TrayMenuAction.Exit),
                (Assert.IsType<TrayMenuCommand>(fifth).Header, Assert.IsType<TrayMenuCommand>(fifth).Action)));
    }

    [Fact]
    public void EmptyFavoritesSayThatTheListIsEmpty()
    {
        var favorites = Submenu(TrayMenu.FavoritesText);
        var label = Assert.IsType<TrayMenuLabel>(Assert.Single(favorites.Items));
        Assert.Equal(TrayMenu.EmptyFavoritesText, label.Header);
        Assert.Empty(TrayMenu.Build([]).OfType<TrayMenuSubmenu>().Single().Items.OfType<TrayMenuCommand>());
    }

    [Fact]
    public void ABlankFavoriteIsNotShown()
    {
        var favorites = Submenu(TrayMenu.FavoritesText, TrayMenu.Build([new TrayFavorite(" ", Guid.NewGuid(), "source")]));
        Assert.IsType<TrayMenuLabel>(Assert.Single(favorites.Items));
    }

    [Fact]
    public void EachFavoriteOffersEnterpriseAndDesignerWithItsIdentity()
    {
        var source = ActivityStore.Source("C:\\profile\\library.json", "");
        var nordwind = new TrayFavorite("Nordwind", Guid.NewGuid(), source);
        var demo = new TrayFavorite("Demo", Guid.NewGuid(), source, DesignerAllowed: false);
        var favorites = Submenu(TrayMenu.FavoritesText, TrayMenu.Build([nordwind, demo]));

        Assert.Equal(["Demo", "Nordwind"], favorites.Items.OfType<TrayMenuSubmenu>().Select(x => x.Header));
        var demoItems = favorites.Items.OfType<TrayMenuSubmenu>().First().Items.OfType<TrayMenuCommand>().ToList();
        Assert.Collection(demoItems,
            enterprise => Assert.Equal((TrayMenu.EnterpriseText, TrayMenuAction.LaunchEnterprise, true),
                (enterprise.Header, enterprise.Action, enterprise.Enabled)),
            designer => Assert.Equal((TrayMenu.DesignerText, TrayMenuAction.LaunchDesigner, false),
                (designer.Header, designer.Action, designer.Enabled)));
        Assert.Same(demo, demoItems[0].Favorite);
        Assert.Same(demo, demoItems[1].Favorite);

        var nordwindItems = favorites.Items.OfType<TrayMenuSubmenu>().Last().Items.OfType<TrayMenuCommand>().ToList();
        Assert.All(nordwindItems, x => Assert.True(x.Enabled));
        Assert.Equal(nordwind.Id, nordwindItems[0].Favorite!.Id);
        Assert.Equal(source, nordwindItems[0].Favorite!.Source);
    }

    [Fact]
    public void FavoritesAreOrderedByNameAndTheSameNameKeepsItsBases()
    {
        var first = new TrayFavorite("Альфа", Guid.NewGuid(), "source");
        var second = new TrayFavorite("Бета", Guid.NewGuid(), "source");
        var third = new TrayFavorite("Альфа", Guid.NewGuid(), "source");
        var favorites = Submenu(TrayMenu.FavoritesText, TrayMenu.Build([second, first, third]));
        Assert.Equal(["Альфа", "Альфа", "Бета"], favorites.Items.OfType<TrayMenuSubmenu>().Select(x => x.Header));
    }
}
