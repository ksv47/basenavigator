using StartManager.Core;
using Xunit;

namespace StartManager.Tests;

// The manual order of the bases (OrderInTree of the original): the alphabetical sort of the list is off, the rows are moved
// by the mouse; the values are whole numbers 1..N of the group that changed.
public sealed class ListOrderTests
{
    private static BaseEntry Base(string name, string group = "", double? order = null) =>
        new() { Name = name, Kind = ConnectionKind.File, Location = @"C:\bases\" + name, Group = group, OrderInTree = order };
    private static string[] Names(IEnumerable<BaseEntry> entries) => [.. entries.Select(x => x.Name)];
    private static double?[] Orders(IEnumerable<BaseEntry> entries) => [.. entries.Select(x => x.OrderInTree)];

    [Fact] public void WithoutValuesTheFileOrderStays()
        => Assert.Equal(["A", "B", "C"], Names(ListOrder.Ordered([Base("A"), Base("B"), Base("C")])));

    [Fact] public void ValuesSortAscendingAndBasesWithoutOneFollowInFileOrder()
    {
        var bases = new[] { Base("NoValue", order: null), Base("Third", order: 30), Base("First", order: 10), Base("Second", order: 20) };
        Assert.Equal(["First", "Second", "Third", "NoValue"], Names(ListOrder.Ordered(bases)));
        // Equal values keep the file order.
        Assert.Equal(["A", "B"], Names(ListOrder.Ordered([Base("A", order: 5), Base("B", order: 5)])));
    }

    [Fact] public void MovingUpInsideTheGroupRenumbersIt()
    {
        var bases = new[] { Base("A", "G", 1), Base("B", "G", 2), Base("C", "G", 3) };
        var moved = ListOrder.Move(bases, bases[2].Id, bases[0].Id, after: false);
        Assert.Equal(["C", "A", "B"], Names(ListOrder.Ordered(moved)));
        Assert.Equal([1d, 2d, 3d], Orders(ListOrder.Ordered(moved)));
    }

    [Fact] public void MovingDownAfterATargetRenumbersIt()
    {
        var bases = new[] { Base("A", "G", 1), Base("B", "G", 2), Base("C", "G", 3) };
        var moved = ListOrder.Move(bases, bases[0].Id, bases[2].Id, after: true);
        Assert.Equal(["B", "C", "A"], Names(ListOrder.Ordered(moved)));
        Assert.Equal([1d, 2d, 3d], Orders(ListOrder.Ordered(moved)));
    }

    [Fact] public void MovingToAnotherGroupChangesTheGroupAndRenumbersBoth()
    {
        var target = Base("T", "B", 2);
        var bases = new[] { Base("A", "A", 7), Base("A2", "A", 9), target, Base("B2", "B", 3) };
        var moved = ListOrder.Move(bases, bases[0].Id, target.Id, after: true);
        Assert.Equal("B", moved.Single(x => x.Id == bases[0].Id).Group);
        Assert.Equal(["T", "A", "B2"], Names(ListOrder.Ordered(moved.Where(x => x.Group == "B"))));
        Assert.Equal([1d, 2d, 3d], Orders(ListOrder.Ordered(moved.Where(x => x.Group == "B"))));
        // The group that lost the base keeps its own values.
        Assert.Equal(9d, moved.Single(x => x.Name == "A2").OrderInTree);
    }

    [Fact] public void AppendingPutsTheBaseLastEvenWhenItAlreadyIsThere()
    {
        var bases = new[] { Base("A", "G", 2), Base("B", "G", 1), Base("C", "G") };
        var moved = ListOrder.Append(bases, bases[1].Id, "G");
        Assert.Equal(["A", "C", "B"], Names(ListOrder.OrderedInGroup(moved, "G")));
        Assert.Equal([1d, 2d, 3d], Orders(ListOrder.OrderedInGroup(moved, "G")));
    }

    [Fact] public void MovingAMissingBaseChangesNothing()
    {
        var bases = new[] { Base("A", "G", 1) };
        Assert.Same(bases, ListOrder.Move(bases, Guid.NewGuid(), bases[0].Id, after: false));
        Assert.Same(bases, ListOrder.Move(bases, bases[0].Id, Guid.NewGuid(), after: false));
        Assert.Same(bases, ListOrder.Append(bases, Guid.NewGuid(), "G"));
    }

    [Fact] public void RenumberSetsOnlyTheGivenGroupAndOnlyChangedNumbers()
    {
        var bases = new[] { Base("A", "G", 1), Base("B", "G", 9), Base("X", "H", 4) };
        var next = ListOrder.Renumber(bases, "G", [bases[1].Id, bases[0].Id]);
        Assert.Equal([2d, 1d], Orders(next.Where(x => x.Group == "G")));
        Assert.Equal(4d, next.Single(x => x.Group == "H").OrderInTree);
        // A number that already matches gives no new object.
        Assert.Same(bases[2], next.Single(x => x.Group == "H"));
        Assert.Same(bases[0], ListOrder.Renumber(bases, "G", [bases[0].Id, bases[1].Id])[0]);
    }
}
