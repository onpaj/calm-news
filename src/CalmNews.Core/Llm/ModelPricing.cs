namespace CalmNews.Core.Llm;

/// <summary>List prices in USD, December 2026 (chapter 9 of the implementation plan).</summary>
public static class ModelPricing
{
    private const decimal TokensPerUnit = 1_000_000m;
    private const decimal UsdPerSearch = 10m / 1_000m;

    private static readonly Dictionary<string, (decimal Input, decimal Output)> UsdPerMillionTokens = new()
    {
        ["claude-haiku-5-5"] = (0.10m, 0.50m),
        ["claude-sonnet-5-6"] = (2m, 10m),
        ["claude-opus-5-6"] = (4m, 20m),
        ["text-embedding-3-small"] = (0.02m, 0m),
    };

    public static decimal? CostUsd(string model, LlmUsage usage) =>
        UsdPerMillionTokens.TryGetValue(model, out var price)
            ? (usage.InputTokens * price.Input + usage.OutputTokens * price.Output) / TokensPerUnit
              + usage.Searches * UsdPerSearch
            : null;
}
