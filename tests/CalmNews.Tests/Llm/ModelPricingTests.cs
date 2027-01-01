using CalmNews.Core.Llm;

namespace CalmNews.Tests.Llm;

public class ModelPricingTests
{
    [Fact]
    public void Prices_tokens_and_searches() =>
        // 1M in at 4 USD + 0.5M out at 20 USD + 100 searches at 10 USD per 1,000
        Assert.Equal(15m, ModelPricing.CostUsd("claude-opus-5-6", new LlmUsage(1_000_000, 500_000, 100)));

    [Fact]
    public void Unknown_model_has_no_price() =>
        Assert.Null(ModelPricing.CostUsd("neznamy", new LlmUsage(1, 1, 0)));
}
