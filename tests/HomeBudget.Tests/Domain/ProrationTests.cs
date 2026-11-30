using HomeBudget.Api.Domain.Recurrences;

namespace HomeBudget.Tests.Domain;

public sealed class ProrationTests
{
    [Fact]
    public void Unchanged_total_keeps_the_amounts() =>
        Proration.Distribute([-60m, -30m], -90m, -90m).ShouldBe([-60m, -30m]);

    [Fact]
    public void Rounding_goes_to_the_last_share() =>
        Proration.Distribute([-60m, -30m], -90m, -100m).ShouldBe([-66.67m, -33.33m]);

    [Fact]
    public void Shares_always_add_up_to_the_new_total()
    {
        var shares = Proration.Distribute([-33.33m, -33.33m, -33.34m], -100m, -10.01m);
        shares.Sum().ShouldBe(-10.01m);
        shares.ShouldAllBe(s => decimal.Round(s, 2) == s);
    }

    [Fact]
    public void Single_category_recurrence_allocates_the_whole_amount()
    {
        var categoryId = Guid.NewGuid();
        var recurrence = new Recurrence { Label = "Box", Amount = -30m, CategoryId = categoryId };
        recurrence.Allocate(-31m).ShouldBe([new RecurrenceAllocation(categoryId, -31m, null)]);
    }

    [Fact]
    public void Split_recurrence_keeps_its_memos_and_clears_its_single_category()
    {
        var recurrence = new Recurrence { Label = "Mutuelle", Amount = -90m, CategoryId = Guid.NewGuid() };
        recurrence.SetLines([new RecurrenceLine { Amount = -60m, Memo = "Adultes" }, new RecurrenceLine { Amount = -30m }]);

        recurrence.CategoryId.ShouldBeNull();
        recurrence.Allocate(-100m).ShouldBe([new RecurrenceAllocation(null, -66.67m, "Adultes"), new RecurrenceAllocation(null, -33.33m, null)]);
    }
}
