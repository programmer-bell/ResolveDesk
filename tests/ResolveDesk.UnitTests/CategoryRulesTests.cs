using ResolveDesk.Domain.Categories;

namespace ResolveDesk.UnitTests;

public class CategoryRulesTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void Invalid_names_are_rejected(string? name)
    {
        var errors = CategoryRules.ValidateName(name);

        Assert.Single(errors);
    }

    [Fact]
    public void A_name_within_the_limit_is_accepted()
    {
        var errors = CategoryRules.ValidateName("  Hardware  ");

        Assert.Empty(errors);
    }
}
