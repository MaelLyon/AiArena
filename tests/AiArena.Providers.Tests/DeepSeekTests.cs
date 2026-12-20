namespace AiArena.Providers.Tests;

public class DeepSeekTests
{
    [Theory]
    [InlineData("deepseek-flash")]
    [InlineData("deepseek-v4-pro")]
    public void DeepSeek_models_are_priced_so_the_budget_counts_them(string model) =>
        Assert.NotNull(PricingCatalog.CreateDefault().FindExact(model));

    [Fact]
    public void DeepSeek_is_a_known_provider_read_from_its_own_key()
    {
        Assert.Contains("deepseek", ChatModelFactory.Providers);
        Assert.Equal(["DEEPSEEK_API_KEY"], ChatModelFactory.KeyVariables["deepseek"]);
    }
}
