using FluentAssertions;
using LammeCAD.Domain.Articles;
using Xunit;

namespace LammeCAD.Domain.Tests.Articles;

public class CatalogRollbackTests
{
    private static Article A(string r, string d = "") => new() { Reference = r, Designation = d };
    private static CatalogVersion V(long id, CatalogChangeKind k = CatalogChangeKind.Edit) => new(id, DateTimeOffset.UnixEpoch, k, "v" + id, "", "", 0, 0, 0, 0);
    private static CatalogChange C(long v, Article? b, Article? a) => new(v, CatalogText.Key((a ?? b)!.Reference), b, a);

    [Fact]
    public void Restores_before_of_first_change_and_expects_after_of_last()
    {
        var x0 = A("X", "0"); var x1 = A("X", "1"); var x2 = A("X", "2");
        var cur = new InMemoryArticleCatalog([x2]);
        var plan = CatalogRollback.Plan(cur, [V(1, CatalogChangeKind.Create), V(2), V(3)], [C(2, x0, x1), C(3, x1, x2)], 1);
        plan.IsRefused.Should().BeFalse();
        plan.Upserts.Should().Equal(x0);
        plan.Expected.Should().Equal(x2);
        plan.Deletes.Should().BeEmpty();
    }

    [Fact]
    public void Article_created_after_target_is_deleted()
    {
        var y = A("Y");
        var plan = CatalogRollback.Plan(new InMemoryArticleCatalog([y]), [V(1, CatalogChangeKind.Create), V(2)], [C(2, null, y)], 1);
        plan.Deletes.Should().Equal("Y");
        plan.Upserts.Should().BeEmpty();
        plan.Expected.Should().Equal(y);
    }

    [Fact]
    public void Article_deleted_after_target_is_reinserted_expecting_absence()
    {
        var y = A("Y");
        var plan = CatalogRollback.Plan(new InMemoryArticleCatalog(), [V(1, CatalogChangeKind.Create), V(2)], [C(2, y, null)], 1);
        plan.Upserts.Should().Equal(y);
        plan.Expected.Should().Equal((Article?)null);
    }

    [Fact]
    public void Rollback_to_current_state_is_empty_and_idempotent()
    {
        var x0 = A("X", "0"); var x1 = A("X", "1");
        var plan = CatalogRollback.Plan(new InMemoryArticleCatalog([x1]), [V(1, CatalogChangeKind.Create), V(2)], [], 2);
        plan.Upserts.Should().BeEmpty(); plan.Deletes.Should().BeEmpty(); plan.IsRefused.Should().BeFalse();
        _ = x0;
    }

    [Fact]
    public void Key_changed_then_restored_to_same_value_is_a_noop()
    {
        var x0 = A("X", "0"); var x1 = A("X", "1");
        var plan = CatalogRollback.Plan(new InMemoryArticleCatalog([x0]), [V(1, CatalogChangeKind.Create), V(2), V(3)], [C(2, x0, x1), C(3, x1, x0)], 1);
        plan.Upserts.Should().BeEmpty();
    }

    [Fact]
    public void Updated_date_is_ignored_in_comparisons()
    {
        var x0 = A("X", "0") with { Updated = DateTimeOffset.UnixEpoch };
        var x1 = A("X", "1");
        var cur = new InMemoryArticleCatalog([x1 with { Updated = DateTimeOffset.UnixEpoch.AddDays(1) }]);
        CatalogRollback.Plan(cur, [V(1, CatalogChangeKind.Create), V(2)], [C(2, x0, x1)], 1).IsRefused.Should().BeFalse();
    }

    [Fact]
    public void Target_before_oldest_retained_is_allowed_unless_oldest_is_create()
    {
        var x0 = A("X", "0"); var x1 = A("X", "1");
        var cur = new InMemoryArticleCatalog([x1]);
        CatalogRollback.Plan(cur, [V(5), V(6)], [C(5, x0, x1)], 4).IsRefused.Should().BeFalse();
        CatalogRollback.Plan(cur, [V(5), V(6)], [C(5, x0, x1)], 3).IsRefused.Should().BeTrue();
        CatalogRollback.Plan(cur, [V(1, CatalogChangeKind.Create), V(2)], [C(2, x0, x1)], 0).IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Refuses_unknown_empty_or_unordered_history()
    {
        var cur = new InMemoryArticleCatalog();
        CatalogRollback.Plan(cur, [], [], 1).IsRefused.Should().BeTrue();
        CatalogRollback.Plan(cur, [V(1, CatalogChangeKind.Create), V(3)], [], 2).IsRefused.Should().BeTrue();
        CatalogRollback.Plan(cur, [V(2), V(1)], [], 1).IsRefused.Should().BeTrue();
        CatalogRollback.Plan(cur, [V(1, CatalogChangeKind.Create), V(1)], [], 1).IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Refuses_when_current_differs_from_history_or_chain_is_broken()
    {
        var x0 = A("X", "0"); var x1 = A("X", "1"); var x9 = A("X", "9");
        CatalogRollback.Plan(new InMemoryArticleCatalog([x9]), [V(1, CatalogChangeKind.Create), V(2)], [C(2, x0, x1)], 1).Refusals.Should().ContainSingle().Which.Should().Contain("X");
        CatalogRollback.Plan(new InMemoryArticleCatalog([x1]), [V(1, CatalogChangeKind.Create), V(2), V(3)], [C(2, x0, x9), C(3, x0, x1)], 1).IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Refuses_change_outside_range_or_unfolded_key()
    {
        var x0 = A("X", "0"); var x1 = A("X", "1");
        var cur = new InMemoryArticleCatalog([x1]);
        CatalogRollback.Plan(cur, [V(1, CatalogChangeKind.Create), V(2)], [C(1, x0, x1)], 1).IsRefused.Should().BeTrue();
        CatalogRollback.Plan(cur, [V(1, CatalogChangeKind.Create), V(2)], [new CatalogChange(2, "x", x0, x1)], 1).IsRefused.Should().BeTrue();
    }

    [Fact]
    public void Plan_is_deterministic_and_sorted_by_key()
    {
        var a0 = A("A", "0"); var b0 = A("B", "0"); var a1 = A("A", "1"); var b1 = A("B", "1");
        var cur = new InMemoryArticleCatalog([a1, b1]);
        var v = new[] { V(1, CatalogChangeKind.Create), V(2) };
        var p1 = CatalogRollback.Plan(cur, v, [C(2, b0, b1), C(2, a0, a1)], 1);
        var p2 = CatalogRollback.Plan(cur, v, [C(2, a0, a1), C(2, b0, b1)], 1);
        p1.Upserts.Select(x => x.Reference).Should().Equal("A", "B");
        p1.Should().Be(p2);
    }
}
