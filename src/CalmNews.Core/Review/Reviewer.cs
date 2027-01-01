using CalmNews.Core.Articles;
using CalmNews.Core.Llm;

namespace CalmNews.Core.Review;

public class Reviewer(ILlmClient llm, ModelSettings settings)
{
    private const int MaxSearches = 5;
    private const int MaxTokens = 32_000;

    // A review costs orders of magnitude more than a triage, so a failed one is left to an explicit re-run.
    private const int MaxAttempts = 1;

    public Task<LlmOutcome<EventReview>> ReviewAsync(
        IReadOnlyList<Article> articles, IReadOnlyDictionary<string, string> fullTexts, CancellationToken ct)
    {
        var request = new LlmRequest(
            settings.Model, settings.Effort, MaxTokens, ReviewPrompt.System, ReviewPrompt.User(articles, fullTexts),
            ReviewPrompt.Schema(), MaxSearches);
        return StructuredCall.RunAsync(
            llm, request,
            response => EventReview.Parse(response.Text, articles.Select(a => a.Url).Concat(response.SearchResultUrls)),
            MaxAttempts, ct);
    }
}
